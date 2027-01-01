using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using BeamRacer.Libretro.Abi;
using NesCore.Systems;

namespace BeamRacer.Libretro;

/// <summary>
/// The libretro core behind the exported functions (<see cref="Exports"/>): one BeamRacer core (<see cref="IConsoleCore"/>) made
/// by <see cref="CoreFactory"/>, driven one frame per retro_run with the frontend's input, its picture handed over in XRGB8888
/// (RGB565 when the frontend refuses that), its sound as 16-bit stereo at 48 kHz, its memories as fixed mirrors
/// (<see cref="MemoryMirror"/>) and its states in a fixed-size envelope (<see cref="StateSize"/>). libretro allows one core per
/// process image, so this is a singleton (<see cref="Current"/>).
/// </summary>
public sealed unsafe partial class RetroCore : IDisposable
{
    /// <summary>The loaded game's core, or null between retro_unload_game and retro_load_game.</summary>
    public static RetroCore? Current { get; private set; }

    /// <summary>The families this build runs (one in a family DLL, every one in the "all" build).</summary>
    public static readonly IReadOnlyList<CoreFamily> Built = [.. CoreFamily.All.Where(f => CoreFactory.Builds(f.Id))];

    static readonly byte[] StateMagic = "BRLR"u8.ToArray();
    const int StateHeader = 12; // magic, kind (0 portable, 1 raw), 3 spare bytes, payload length
    static RetroPixelFormat _format = RetroPixelFormat.Xrgb8888;
    static bool _bitmasks;
    static readonly List<IntPtr> _strings = [];
    static readonly uint[] _devices = Enumerable.Repeat(RetroDevice.Joypad, 8).ToArray();

    readonly IConsoleCore _core;
    readonly PadMap[] _pads;
    readonly float[] _samples = new float[16384];
    readonly short[] _pcm = new short[16384];
    ushort[] _rgb565 = [];
    readonly List<MemoryMirror> _mirrors = [];
    readonly MemoryMirror? _save, _system, _video;
    readonly MemoryStream _raw = new();
    int _lastW, _lastH;
    bool _ranFrame;

    RetroCore(IConsoleCore core)
    {
        _core = core;
        _pads = [.. Enumerable.Range(0, Math.Min(core.Input.Ports.Count, 8)).Select(p => PadMap.For(core, p))];
        if (core.BatteryRam is { Length: > 0 } battery)
            _save = Add(new MemoryMirror("save", battery.Length,
                d => core.BatteryRam?.AsSpan(0, Math.Min(d.Length, core.BatteryRam.Length)).CopyTo(d),
                (o, s) => { if (core.BatteryRam is { } b && o + s.Length <= b.Length) s.CopyTo(b.AsSpan(o)); }));
        var spaces = core.Memory;
        _system = MirrorOf(spaces.FirstOrDefault(s => s.Kind == MemoryKind.WorkRam));
        _video = MirrorOf(spaces.FirstOrDefault(s => s.Kind == MemoryKind.VideoRam));
        foreach (var s in spaces.Where(s => s.Kind == MemoryKind.WorkRam).Skip(1)) MirrorOf(s);
        foreach (var m in _mirrors) m.Pull();
        StateSize = ComputeStateSize();
    }

    MemoryMirror Add(MemoryMirror m) { _mirrors.Add(m); return m; }

    MemoryMirror? MirrorOf(MemorySpace? s)
    {
        if (s == null || s.Size == 0) return null;
        var m = Add(new MemoryMirror(s.Name, s.Size, d => s.PeekBlock(0, d), s.CanWrite ? (o, b) => s.PokeBlock(o, b) : null));
        _spaceOf[m] = s;
        return m;
    }

    readonly Dictionary<MemoryMirror, MemorySpace> _spaceOf = [];

    /// <summary>The core (tests).</summary>
    public IConsoleCore Core => _core;
    /// <summary>The byte count retro_serialize_size reports: the same for the whole session (run-ahead and netplay need that).</summary>
    public int StateSize { get; }

    // ------------------------------------------------------------------ environment set-up (retro_set_environment)

    /// <summary>Tells the frontend the options and what the core can do; called from retro_set_environment.</summary>
    public static void Announce()
    {
        var options = Built.SelectMany(f => f.Options).ToList();
        var vars = new RetroVariable[options.Count + 1];
        for (int i = 0; i < options.Count; i++) vars[i] = new RetroVariable { Key = Utf8(options[i].Key), Value = Utf8(options[i].Declaration) };
        fixed (RetroVariable* p = vars) Frontend.Env(RetroEnvironment.SetVariables, p);
        byte yes = 1;
        Frontend.Env(RetroEnvironment.SetSupportAchievements, &yes);
        ulong quirks = 0; // states are complete, fixed in size and need no frame run first
        Frontend.Env(RetroEnvironment.SetSerializationQuirks, &quirks);
        if (Built.Any(f => f.Systems.Contains(ConsoleSystem.SegaCd) || f.Systems.Contains(ConsoleSystem.PlayStation) || f.Systems.Contains(ConsoleSystem.Saturn)))
        {
            // retro_system_content_info_override[]: discs need their path (a cue sheet names its track files; a CHD is read in place); { NULL } ends it.
            // Kept for the life of the process, as the frontend may keep the pointer.
            var o = (byte*)NativeMemory.AllocZeroed(32);
            *(IntPtr*)o = Utf8(Built.Any(f => f.Id is "ps1" or "saturn") ? "cue|ccd|iso|chd|m3u" : "cue|ccd|iso|chd"); // a PlayStation or Saturn .m3u names its discs
            o[8] = 1; // need_fullpath
            Frontend.Env(RetroEnvironment.SetContentInfoOverride, o);
        }
    }

    /// <summary>A UTF-8 copy the frontend may keep a pointer to for the life of the process.</summary>
    static IntPtr Utf8(string s)
    {
        var p = Marshal.StringToCoTaskMemUTF8(s);
        lock (_strings) _strings.Add(p);
        return p;
    }

    /// <summary>retro_get_system_info.</summary>
    public static void SystemInfo(RetroSystemInfo* info)
    {
        string name = Built.Count == 1 ? Built[0].Name : "BeamRacer";
        string exts = string.Join('|', Built.SelectMany(f => f.Extensions).Distinct());
        info->LibraryName = Cached(name);
        info->LibraryVersion = Cached(Version);
        info->ValidExtensions = Cached(exts);
        info->NeedFullpath = 0;
        info->BlockExtract = 0;
    }

    static readonly Dictionary<string, IntPtr> _cached = [];
    static IntPtr Cached(string s)
    {
        lock (_cached)
        {
            if (!_cached.TryGetValue(s, out var p)) _cached[s] = p = Utf8(s);
            return p;
        }
    }

    /// <summary>The version reported to frontends.</summary>
    public static string Version => typeof(RetroCore).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    // ------------------------------------------------------------------ load / unload

    /// <summary>retro_load_game: the game's bytes from the frontend (or its file when it gave only a path).</summary>
    public static bool Load(RetroGameInfo* game)
    {
        Unload();
        if (game == null) return false;
        string? path = game->Path != 0 ? Marshal.PtrToStringUTF8(game->Path) : null;
        byte[] data;
        if (path != null && RomFiles.IsCdName(path)) data = []; // a disc is read from its files as it plays
        else if (game->Data != 0 && game->Size > 0)
        {
            if (game->Size > int.MaxValue) { Frontend.Log(3, "The game is too large"); return false; }
            data = new byte[(int)game->Size];
            Marshal.Copy(game->Data, data, 0, data.Length);
        }
        else if (path != null) data = File.ReadAllBytes(path);
        else return false;
        return Load(data, path != null ? Path.GetFileName(path) : "game." + Built[0].Extensions[0], path);
    }

    /// <summary>Loads a game from its bytes and file name (also used directly by NesTest).</summary>
    public static bool Load(byte[] data, string fileName, string? path = null)
    {
        Unload();
        Frontend.AttachLog();
        var family = Built.Count == 1 ? Built[0] : null;
        if (CoreFactory.SystemOf(data, fileName, family) is not { } system)
        {
            Frontend.Log(3, $"{fileName}: not a game this core runs");
            return false;
        }
        string? sysDir = Frontend.Directory(RetroEnvironment.GetSystemDirectory);
        var fam = CoreFactory.FamilyOf(system)!;
        string Option(string key) => Frontend.Variable(key) is { Length: > 0 } v ? v : fam.Options.FirstOrDefault(o => o.Key == key)?.Default ?? "";
        byte[]? Firmware(string name)
        {
            if (sysDir == null) return null;
            var p = Path.Combine(sysDir, name);
            try { return File.Exists(p) && new FileInfo(p).Length <= 16 << 20 ? File.ReadAllBytes(p) : null; }
            catch (IOException) { return null; } // an unreadable BIOS is like none: the built-in one runs
            catch (UnauthorizedAccessException) { return null; }
        }
        var fmt = (int)RetroPixelFormat.Xrgb8888;
        _format = Frontend.Env(RetroEnvironment.SetPixelFormat, &fmt) ? RetroPixelFormat.Xrgb8888 : RetroPixelFormat.Rgb565;
        if (_format == RetroPixelFormat.Rgb565) { fmt = (int)RetroPixelFormat.Rgb565; Frontend.Env(RetroEnvironment.SetPixelFormat, &fmt); }
        _bitmasks = Frontend.Env(RetroEnvironment.GetInputBitmasks, null);
        IConsoleCore core;
#pragma warning disable CA2000 // the core passes to RetroCore, which disposes it (or the catch below does)
        try { core = CoreFactory.Load(system, data, fileName, Option, Firmware, path); }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException or ArgumentException or IOException)
#pragma warning restore CA2000
        {
            Frontend.Log(3, $"{fileName}: {e.Message}");
            return false;
        }
        CoreFactory.ApplyEnhancements(core, fam.Id, Option);
        try { Current = new RetroCore(core); }
        catch { (core as IDisposable)?.Dispose(); throw; }
        Current.Describe();
        Current.DescribeControllers(); // RetroCore.Devices.cs
        return true;
    }

    /// <summary>Input descriptors and the memory map, for the frontend's remapping screen, achievements and cheats.</summary>
    void Describe()
    {
        var descs = new List<RetroInputDescriptor>();
        for (int p = 0; p < _pads.Length; p++)
            for (uint id = 0; id < 16; id++)
                if (_pads[p].Names[id].Length > 0)
                    descs.Add(new RetroInputDescriptor { Port = (uint)p, Device = RetroDevice.Joypad, Index = 0, Id = id, Description = Cached(_pads[p].Names[id]) });
        descs.Add(default);
        var arr = descs.ToArray();
        fixed (RetroInputDescriptor* d = arr) Frontend.Env(RetroEnvironment.SetInputDescriptors, d);

        var mem = new List<RetroMemoryDescriptor>();
        foreach (var m in _mirrors)
        {
            bool save = m == _save;
            int baseAddr = save ? _core.Memory.FirstOrDefault(s => s.Kind == MemoryKind.SaveRam)?.BaseAddress ?? 0 : _spaceOf.TryGetValue(m, out var s) ? s.BaseAddress : 0;
            if (m == _video) continue;
            mem.Add(new RetroMemoryDescriptor
            {
                Flags = save ? RetroMemory.DescSaveRam : RetroMemory.DescSystemRam,
                Ptr = m.Pointer, Start = (nuint)baseAddr, Len = (nuint)m.Size, AddrSpace = Cached(m.Name),
            });
        }
        var md = mem.ToArray();
        fixed (RetroMemoryDescriptor* d = md)
        {
            var map = new RetroMemoryMap { Descriptors = (IntPtr)d, NumDescriptors = (uint)md.Length };
            Frontend.Env(RetroEnvironment.SetMemoryMaps, &map);
        }
    }

    /// <summary>retro_unload_game.</summary>
    public static void Unload()
    {
        Current?.Dispose();
        Current = null;
    }

    public void Dispose()
    {
        foreach (var m in _mirrors) m.Dispose();
        _mirrors.Clear();
        FreeControllers();
        _save?.Dispose(); _system?.Dispose(); _video?.Dispose(); // also in _mirrors; Dispose is idempotent
        _raw.Dispose();
#if LR_MD
        if (_core is MdCore.Md md) md.CloseDiscs(); // a Sega CD game's track files
#endif
#if LR_SNES
        if (_core is SnesCore.Snes snes) snes.CloseMsu(); // a Super NES game's MSU-1 files (closed on unload, as the Sega CD tracks are)
#endif
        (_core as IDisposable)?.Dispose();
    }

    // ------------------------------------------------------------------ timing and geometry

    static bool Handheld(ConsoleSystem s) => s is ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor or ConsoleSystem.GameBoyAdvance
        or ConsoleSystem.GameGear or ConsoleSystem.PokemonMini or ConsoleSystem.GameAndWatch or ConsoleSystem.VirtualBoy
        || Platforms.Find(s)?.Id == "atari.lynx";

    /// <summary>The picture handed to the frontend: the core's high-resolution picture when it has one (the
    /// "beamracer_snes_mode7_hires" and "beamracer_gba_rotation_hires" options), else the console's.</summary>
    (uint[] Pixels, int W, int H) Shown() =>
        _core is IHiResPictureCore { HiResFrame: { } hi } hr ? (hi, hr.HiResWidth, hr.HiResHeight) : (_core.FrameBuffer, _core.FrameWidth, _core.FrameHeight);

    RetroGameGeometry Geometry()
    {
        var (_, sw, sh) = Shown();
        int w = Math.Max(1, sw), h = Math.Max(1, sh);
        // a core with a high-resolution picture can grow to 4 times its own (the Super NES's 1024 x 956, the GBA's 960 x 640); the
        // PlayStation's to its internal resolution times 512 x 480 (8x: 4096 x 3840)
        int maxW = 1024, maxH = _core is IHiResPictureCore ? 960 : 512;
        if (_core.System == ConsoleSystem.PlayStation && _core is IHiResPictureCore ps)
        {
            maxW = Math.Max(maxW, 512 * ps.HiResScale);
            maxH = Math.Max(maxH, 480 * ps.HiResScale);
        }
        // a widescreen picture (the PlayStation's) is shown 4/3 as wide: 16:9
        float widen = _core is IWidePictureCore wide ? (float)wide.PictureWiden : 1;
        return new RetroGameGeometry
        {
            BaseWidth = (uint)w, BaseHeight = (uint)h, MaxWidth = (uint)Math.Max(w, maxW), MaxHeight = (uint)Math.Max(h, maxH),
            AspectRatio = Handheld(_core.System) ? 0 : 4f / 3 * widen,
        };
    }

    /// <summary>retro_get_system_av_info.</summary>
    public void AvInfo(RetroSystemAvInfo* info)
    {
        info->Geometry = Geometry();
        info->Fps = _core.FrameRate;
        info->SampleRate = CoreFactory.SampleRate;
        (_, _lastW, _lastH) = Shown();
    }

    /// <summary>retro_get_region: 1 for a 50 Hz console.</summary>
    public uint Region => _core.RegionName.Contains("PAL", StringComparison.OrdinalIgnoreCase) || _core.FrameRate < 55 ? 1u : 0u;

    // ------------------------------------------------------------------ running

    /// <summary>retro_set_controller_port_device.</summary>
    public static void SetDevice(uint port, uint device)
    {
        if (port < _devices.Length) _devices[port] = device;
    }

    /// <summary>retro_reset.</summary>
    public void Reset() => _core.Reset();

    /// <summary>retro_run: one frame.</summary>
    public void Run()
    {
        bool saveLoaded = false;
        foreach (var m in _mirrors) if (m.Push() && m == _save) saveLoaded = true;
        if (saveLoaded && !_ranFrame) _core.PowerOn(); // a .srm loaded after retro_load_game: start as the console would with it
        _ranFrame = true;
        if (Frontend.InputPoll != null) Frontend.InputPoll();
        var frame = ReadInput();
        _core.ApplyInput(frame);
        _core.RunFrame();
        foreach (var m in _mirrors) m.Pull();
        Present();
        PlayAudio();
    }

    InputFrame ReadInput()
    {
        var frame = new InputFrame();
        var state = Frontend.InputState;
        if (state == null) return frame;
        var layout = _core.Input;
        for (int p = 0; p < _pads.Length; p++)
        {
            if ((_devices[p] & RetroDevice.Mask) == RetroDevice.None) continue;
            uint pad = 0;
            if (_bitmasks) pad = (ushort)state((uint)p, RetroDevice.Joypad, 0, RetroDevice.JoypadMask);
            else
                for (uint id = 0; id < 16; id++)
                    if (_pads[p].Buttons[id] != 0 && state((uint)p, RetroDevice.Joypad, 0, id) != 0) pad |= 1u << (int)id;
            uint mask = _pads[p].Translate(pad);
            var sticks = _pads[p].Sticks;
            if (sticks == null) mask |= Stick(state, p, RetroDevice.AnalogLeft, _pads[p].Dpad);
            mask |= Stick(state, p, RetroDevice.AnalogRight, _pads[p].RightStick); // the Virtual Boy's right d-pad, the Nintendo 64's C buttons
            layout.SetButtons(ref frame, p, mask);
            // a console with analog sticks (the PlayStation's DualShock): the RetroPad's sticks as they are (-128..127, up and left
            // negative, as both have them)
            if (sticks != null)
                for (int a = 0; a < sticks.Length; a++)
                {
                    int v = state((uint)p, RetroDevice.Analog, a < 2 ? RetroDevice.AnalogLeft : RetroDevice.AnalogRight,
                        (a & 1) == 0 ? RetroDevice.AnalogX : RetroDevice.AnalogY) >> 8;
                    if ((a & 1) != 0 && _pads[p].UpPositive) v = Math.Min(127, -v); // the Nintendo 64's stick: up positive
                    sticks[a]?.Write(ref frame, v);
                }
        }
        if (layout.Keyboard is { } kb)
            foreach (var key in kb.Keys)
                foreach (int hid in key.DefaultHosts)
                {
                    int rk = RetroKeys.ToRetro(hid);
                    if (rk != 0 && state(0, RetroDevice.Keyboard, 0, (uint)rk) != 0) { kb.Set(ref frame, key.Bit, true); break; }
                }
        if (layout.Plugs.Count > 0 || layout.Slots.Count > 0) ReadDevices(ref frame, state); // RetroCore.Devices.cs
        return frame;
    }

    /// <summary>An analog stick past half way as d-pad directions.</summary>
    static uint Stick(delegate* unmanaged<uint, uint, uint, uint, short> state, int port, uint index, uint[] dirs)
    {
        if ((dirs[0] | dirs[1] | dirs[2] | dirs[3]) == 0) return 0;
        int x = state((uint)port, RetroDevice.Analog, index, RetroDevice.AnalogX), y = state((uint)port, RetroDevice.Analog, index, RetroDevice.AnalogY);
        const int Half = 0x4000;
        return (y < -Half ? dirs[0] : 0) | (y > Half ? dirs[1] : 0) | (x < -Half ? dirs[2] : 0) | (x > Half ? dirs[3] : 0);
    }

    void Present()
    {
        var (fb, w, h) = Shown();
        if (w <= 0 || h <= 0 || Frontend.VideoRefresh == null) return;
        if (w != _lastW || h != _lastH)
        {
            _lastW = w; _lastH = h;
            var g = Geometry();
            Frontend.Env(RetroEnvironment.SetGeometry, &g);
        }
        if (_format == RetroPixelFormat.Xrgb8888)
        {
            fixed (uint* p = fb) Frontend.VideoRefresh(p, (uint)w, (uint)h, (nuint)(w * 4));
            return;
        }
        if (_rgb565.Length < w * h) _rgb565 = new ushort[w * h];
        for (int i = 0; i < w * h; i++)
        {
            uint c = fb[i];
            _rgb565[i] = (ushort)(((c >> 8) & 0xF800) | ((c >> 5) & 0x07E0) | ((c >> 3) & 0x001F));
        }
        fixed (ushort* p = _rgb565) Frontend.VideoRefresh(p, (uint)w, (uint)h, (nuint)(w * 2));
    }

    void PlayAudio()
    {
        int n;
        bool stereo = _core.AudioChannels == 2;
        while ((n = _core.ReadSamples(_samples)) > 0)
        {
            int frames = stereo ? n / 2 : n;
            for (int i = 0; i < frames; i++)
            {
                float l = stereo ? _samples[2 * i] : _samples[i], r = stereo ? _samples[2 * i + 1] : l;
                _pcm[2 * i] = Pcm(l); _pcm[2 * i + 1] = Pcm(r);
            }
            Send(frames);
        }
    }

    /// <summary>A float sample (about -1..1) as the 16-bit sample handed to the frontend.</summary>
    public static short Pcm(float s) => float.IsFinite(s) ? (short)Math.Clamp((int)MathF.Round(s * 32767f), short.MinValue, short.MaxValue) : (short)0;

    void Send(int frames)
    {
        fixed (short* p = _pcm)
        {
            if (Frontend.AudioSampleBatch != null)
            {
                int done = 0, stalls = 0;
                while (done < frames && stalls < 4)
                {
                    int k = (int)Frontend.AudioSampleBatch(p + 2 * done, (nuint)(frames - done));
                    if (k <= 0) stalls++;
                    done += Math.Max(0, k);
                }
            }
            else if (Frontend.AudioSample != null)
                for (int i = 0; i < frames; i++) Frontend.AudioSample(p[2 * i], p[2 * i + 1]);
        }
    }

    // ------------------------------------------------------------------ states

    int ComputeStateSize()
    {
        int portable = _core.SaveState().Length;
        _raw.SetLength(0);
        _core.SaveStateRaw(_raw);
        int raw = (int)_raw.Length;
        long need = StateHeader + Math.Max(portable, raw);
        // room for growth inside a session (a cartridge or medium that adds data later); 4 KB steps
        need += need / 4 + 65536;
        // the Saturn's memories are saved as their non-zero pages, nearly none at power on: room for all of them (4.6 MB)
        if (_core.System == ConsoleSystem.Saturn) need = Math.Max(need, StateHeader + portable + (5L << 20));
        return (int)((need + 4095) & ~4095L);
    }

    /// <summary>retro_serialize: the state in the fixed envelope, the fast flavour for run-ahead in this same instance.</summary>
    public bool Serialize(Span<byte> dest)
    {
        if (dest.Length < StateSize) return false;
        int ctx = 0;
        bool sameInstance = Frontend.Env(RetroEnvironment.GetSavestateContext, &ctx)
            && (RetroSavestateContext)ctx is RetroSavestateContext.RunaheadSameInstance;
        ReadOnlySpan<byte> body;
        if (sameInstance)
        {
            _raw.SetLength(0);
            _core.SaveStateRaw(_raw);
            body = _raw.GetBuffer().AsSpan(0, (int)_raw.Length);
        }
        else body = _core.SaveState();
        if (StateHeader + body.Length > StateSize) { Frontend.Log(3, "The state outgrew its size"); return false; }
        dest[..StateSize].Clear();
        StateMagic.CopyTo(dest);
        dest[4] = sameInstance ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt32LittleEndian(dest[8..], body.Length);
        body.CopyTo(dest[StateHeader..]);
        return true;
    }

    /// <summary>retro_unserialize: refuses anything that is not a whole state of this game (the game is then unchanged).</summary>
    public bool Unserialize(ReadOnlySpan<byte> src)
    {
        if (src.Length < StateHeader || !src[..4].SequenceEqual(StateMagic)) return false;
        int len = BinaryPrimitives.ReadInt32LittleEndian(src[8..]);
        if (len <= 0 || len > src.Length - StateHeader) return false;
        var body = src.Slice(StateHeader, len);
        try
        {
            if (src[4] == 1) _core.LoadStateRaw(body.ToArray());
            else if (src[4] == 0) _core.LoadState(body.ToArray());
            else return false;
        }
        catch (InvalidDataException e) { Frontend.Log(3, "State not loaded: " + e.Message); return false; }
        foreach (var m in _mirrors) m.Pull();
        return true;
    }

    // ------------------------------------------------------------------ memory

    /// <summary>retro_get_memory_data / size.</summary>
    public MemoryMirror? Memory(uint id) => (id & 0xFF) switch
    {
        RetroMemory.SaveRam => _save,
        RetroMemory.SystemRam => _system,
        RetroMemory.VideoRam => _video,
        _ => null,
    };

    /// <summary>retro_deinit: forgets the frontend and frees what the process kept for it.</summary>
    public static void Shutdown()
    {
        Unload();
        Frontend.Clear();
        lock (_cached) _cached.Clear();
        lock (_strings)
        {
            foreach (var p in _strings) Marshal.FreeCoTaskMem(p);
            _strings.Clear();
        }
        Array.Fill(_devices, RetroDevice.Joypad);
    }

    /// <summary>A summary for logs and tests.</summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.Append(CultureInvariant($"{ConsoleSystems.Name(_core.System)} {_core.FrameWidth}x{_core.FrameHeight} {_core.FrameRate:F3} fps, state {StateSize} bytes"));
        foreach (var m in _mirrors) sb.Append(CultureInvariant($", {m.Name} {m.Size}"));
        return sb.ToString();
    }

    static string CultureInvariant(FormattableString s) => FormattableString.Invariant(s);
}
