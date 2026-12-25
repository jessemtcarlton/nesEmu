using System.Runtime.InteropServices;
using System.Text;
using BeamRacer.Libretro;
using BeamRacer.Libretro.Abi;

/// <summary>
/// A minimal headless libretro frontend for tests and comparisons (written from the public libretro.h API): loads a core DLL
/// (or BeamRacer's own exports in-process), answers the environment calls a core needs to run without a GPU or a window (system
/// and save directories, pixel formats, input descriptors, legacy core options, memory maps, a log), feeds scripted RetroPad and
/// keyboard input and keeps each frame's picture (converted to 0xAARRGGBB), its 16-bit stereo sound and the core's memories.
/// libretro has one core per process image and C callbacks without a context, so one host is active per process (<see cref="_active"/>).
/// </summary>
sealed unsafe class LrHost : IDisposable
{
    static LrHost? _active;
    readonly IntPtr _lib;
    readonly LibretroApi _api;
    readonly List<IntPtr> _keep = [];
    readonly IntPtr _sysDirPtr, _saveDirPtr, _libPathPtr;
    bool _loaded, _inited;

    /// <summary>Option values to give instead of each option's default.</summary>
    public Dictionary<string, string> OptionOverrides { get; } = [];
    /// <summary>Options the core declared: key, label and values (first = default).</summary>
    public List<(string Key, string Label, string[] Values)> Options { get; } = [];
    /// <summary>Input descriptors: port, device, index, id, description.</summary>
    public List<(uint Port, uint Device, uint Index, uint Id, string Text)> Descriptors { get; } = [];
    /// <summary>The memory map the core declared (RETRO_ENVIRONMENT_SET_MEMORY_MAPS).</summary>
    public List<RetroMemoryDescriptor> MemoryMap { get; } = [];
    public List<string> Log { get; } = [];
    /// <summary>Environment commands the host did not answer (counts), for reports.</summary>
    public SortedDictionary<uint, int> Unhandled { get; } = [];
    public RetroPixelFormat PixelFormat { get; private set; } = RetroPixelFormat.Rgb1555;
    public RetroSystemAvInfo Av;
    public string Name { get; private set; } = "";
    public string Version { get; private set; } = "";
    public string Extensions { get; private set; } = "";
    public bool NeedFullpath { get; private set; }

    // the last frame and this frame's sound
    public uint[] Frame = new uint[256 * 240];
    public int Width, Height;
    public bool Duped;
    public readonly List<short> Audio = [];
    /// <summary>RetroPad bitmask per port for the next frame.</summary>
    public readonly uint[] Pads = new uint[8];
    /// <summary>RETROK_* keys held for the next frame.</summary>
    public readonly HashSet<int> Keys = [];
    public int InputPolls { get; private set; }
    delegate* unmanaged<long, void> _frameTime;
    long _frameTimeRef;
    // RETRO_ENVIRONMENT_SET_KEYBOARD_CALLBACK: retro_keyboard_event(down, keycode, character, modifiers); cores that take their
    // keys this way (VICE) do not poll the keyboard device
    delegate* unmanaged<byte, uint, uint, ushort, void> _keyboard;
    readonly HashSet<int> _keysDown = [];

    public LrHost(string? dllPath, string systemDir, string saveDir)
    {
        if (_active != null) throw new InvalidOperationException("One libretro host per process");
        Directory.CreateDirectory(systemDir);
        Directory.CreateDirectory(saveDir);
        if (dllPath == null) _api = LibretroApi.InProcess();
        else
        {
            _lib = NativeLibrary.Load(Path.GetFullPath(dllPath));
            _api = LibretroApi.FromLibrary(_lib, dllPath);
        }
        _sysDirPtr = Keep(Path.GetFullPath(systemDir));
        _saveDirPtr = Keep(Path.GetFullPath(saveDir));
        _libPathPtr = Keep(dllPath != null ? Path.GetFullPath(dllPath) : "in-process");
        _active = this;
        if (Trace) Console.Error.WriteLine("api version");
        if (_api.ApiVersion() != 1) throw new InvalidDataException($"{_api.Source}: libretro API version {_api.ApiVersion()}");
        _api.SetEnvironment(&EnvCb);
        if (Trace) Console.Error.WriteLine("init");
        _api.Init();
        // libretro.h guarantees only that retro_set_environment comes before retro_init and the other callbacks before the
        // first retro_run; some cores (Mesen) need retro_init first, so they are set after it
        _api.SetVideoRefresh(&VideoCb);
        _api.SetAudioSample(&AudioCb);
        _api.SetAudioSampleBatch(&AudioBatchCb);
        _api.SetInputPoll(&PollCb);
        _api.SetInputState(&StateCb);
        if (Trace) Console.Error.WriteLine("system info");
        _inited = true;
        RetroSystemInfo info;
        _api.GetSystemInfo(&info);
        Name = Str(info.LibraryName); Version = Str(info.LibraryVersion); Extensions = Str(info.ValidExtensions);
        NeedFullpath = info.NeedFullpath != 0;
    }

    public string Source => _api.Source;

    IntPtr Keep(string s)
    {
        var p = Marshal.StringToCoTaskMemUTF8(s);
        _keep.Add(p);
        return p;
    }

    static string Str(IntPtr p) => p == 0 ? "" : Marshal.PtrToStringUTF8(p) ?? "";

    /// <summary>Loads a game: by path and bytes (a core that wants the path reads the file itself).</summary>
    public bool LoadGame(string path, byte[] data)
    {
        var pp = Marshal.StringToCoTaskMemUTF8(Path.GetFullPath(path));
        var dp = Marshal.AllocHGlobal(Math.Max(1, data.Length));
        try
        {
            Marshal.Copy(data, 0, dp, data.Length);
            var gi = new RetroGameInfo { Path = pp, Data = NeedFullpath ? 0 : dp, Size = NeedFullpath ? 0 : (nuint)data.Length };
            _loaded = _api.LoadGame(&gi) != 0;
        }
        finally { Marshal.FreeCoTaskMem(pp); Marshal.FreeHGlobal(dp); }
        if (_loaded)
        {
            RetroSystemAvInfo av; _api.GetSystemAvInfo(&av); Av = av;
            // a pad in the first two ports: some cores (Mednafen PCE) read no pad until the frontend names the device
            for (uint p = 0; p < 2; p++) _api.SetControllerPortDevice(p, RetroDevice.Joypad);
        }
        return _loaded;
    }

    /// <summary>Runs one frame with <see cref="Pads"/> and <see cref="Keys"/>; the picture is in <see cref="Frame"/> (kept when the
    /// core repeats the last one) and the sound appended to <see cref="Audio"/>.</summary>
    public void RunFrame()
    {
        if (_keyboard != null)
        {
            foreach (int k in _keysDown.Where(k => !Keys.Contains(k)).ToList()) { _keysDown.Remove(k); _keyboard(0, (uint)k, 0, 0); }
            foreach (int k in Keys.Where(k => !_keysDown.Contains(k)).ToList()) { _keysDown.Add(k); _keyboard(1, (uint)k, k is >= 32 and < 127 or 13 ? (uint)k : 0, 0); }
        }
        Duped = true;
        if (_frameTime != null) _frameTime(_frameTimeRef);
        _api.Run();
    }

    public void Reset() => _api.Reset();
    public void SetPortDevice(uint port, uint device) => _api.SetControllerPortDevice(port, device);

    /// <summary>A memory of the core (RETRO_MEMORY_*), copied; empty when it has none.</summary>
    public byte[] Memory(uint id)
    {
        nuint n = _api.GetMemorySize(id);
        void* p = _api.GetMemoryData(id);
        if (p == null || n == 0 || n > 64u << 20) return [];
        return new ReadOnlySpan<byte>(p, (int)n).ToArray();
    }

    /// <summary>Copies a memory into <paramref name="dest"/> (as much as fits); returns its size.</summary>
    public int MemoryInto(uint id, Span<byte> dest)
    {
        nuint n = _api.GetMemorySize(id);
        void* p = _api.GetMemoryData(id);
        if (p == null || n == 0 || n > 64u << 20) return 0;
        new ReadOnlySpan<byte>(p, (int)Math.Min((long)n, dest.Length)).CopyTo(dest);
        return (int)n;
    }

    public int MemorySize(uint id) => (int)Math.Min((long)_api.GetMemorySize(id), int.MaxValue);

    /// <summary>Writes into a memory of the core through its pointer (as a frontend's cheat does).</summary>
    public bool PokeMemory(uint id, int offset, byte value)
    {
        nuint n = _api.GetMemorySize(id);
        byte* p = (byte*)_api.GetMemoryData(id);
        if (p == null || (nuint)offset >= n) return false;
        p[offset] = value;
        return true;
    }

    public byte[]? Serialize()
    {
        nuint n = _api.SerializeSize();
        if (n == 0 || n > 256u << 20) return null;
        var b = new byte[(int)n];
        fixed (byte* p = b) return _api.Serialize(p, n) != 0 ? b : null;
    }

    public bool Unserialize(byte[] state)
    {
        fixed (byte* p = state) return _api.Unserialize(p, (nuint)state.Length) != 0;
    }

    public long SerializeSize => (long)_api.SerializeSize();

    /// <summary>The bytes the core's memory map puts at an address of an address space, or -1 (the descriptor rules of libretro.h
    /// for descriptors without select bits: start..start+len).</summary>
    public int PeekMapped(ulong address)
    {
        foreach (var d in MemoryMap)
            if (d.Select == 0 && address >= d.Start && address < d.Start + d.Len && d.Ptr != 0)
                return ((byte*)d.Ptr)[(long)d.Offset + (long)(address - d.Start)];
        return -1;
    }

    public void Dispose()
    {
        if (_active != this) return;
        if (_loaded) _api.UnloadGame();
        if (_inited) _api.Deinit();
        _loaded = _inited = false;
        _active = null;
        if (_lib != 0) NativeLibrary.Free(_lib);
        foreach (var p in _keep) Marshal.FreeCoTaskMem(p);
        _keep.Clear();
    }

    // ------------------------------------------------------------------ callbacks

    /// <summary>LRHOST_TRACE=1 prints every environment call and the start-up steps to stderr (finding where a core stops).</summary>
    static readonly bool Trace = System.Environment.GetEnvironmentVariable("LRHOST_TRACE") == "1";

    [UnmanagedCallersOnly]
    static byte EnvCb(uint cmd, void* data)
    {
        var h = _active;
        if (h == null) return 0;
        if (Trace) Console.Error.WriteLine($"env {cmd & 0xFFFF}{((cmd & 0x10000) != 0 ? "x" : "")}");
        try { return h.Environment(cmd, data) ? (byte)1 : (byte)0; }
        catch (Exception e) { h.Log.Add($"environment {cmd}: {e.Message}"); return 0; } // never unwind into the core's C code
    }

    bool Environment(uint cmd, void* data)
    {
        switch (cmd)
        {
            case RetroEnvironment.GetSystemDirectory: *(IntPtr*)data = _sysDirPtr; return true;
            case RetroEnvironment.GetSaveDirectory: *(IntPtr*)data = _saveDirPtr; return true;
            case RetroEnvironment.GetCoreAssetsDirectory: *(IntPtr*)data = _sysDirPtr; return true;
            case RetroEnvironment.GetLibretroPath: *(IntPtr*)data = _libPathPtr; return true;
            case RetroEnvironment.SetPixelFormat:
                var f = (RetroPixelFormat)(*(int*)data);
                if (f is not (RetroPixelFormat.Rgb1555 or RetroPixelFormat.Xrgb8888 or RetroPixelFormat.Rgb565)) return false;
                PixelFormat = f; return true;
            case RetroEnvironment.GetCanDupe: *(byte*)data = 1; return true;
            case RetroEnvironment.GetOverscan: *(byte*)data = 1; return true;
            case RetroEnvironment.GetInputBitmasks: return true;
            case RetroEnvironment.GetLanguage: *(uint*)data = 0; return true;
            case RetroEnvironment.GetInputMaxUsers: *(uint*)data = 8; return true;
            case RetroEnvironment.GetAudioVideoEnable: *(int*)data = 3; return true;
            case RetroEnvironment.GetFastForwarding: *(byte*)data = 0; return true;
            case RetroEnvironment.GetTargetRefreshRate: *(float*)data = 60f; return true;
            case RetroEnvironment.GetInputDeviceCapabilities:
                *(ulong*)data = (1ul << (int)RetroDevice.Joypad) | (1ul << (int)RetroDevice.Analog) | (1ul << (int)RetroDevice.Keyboard); return true;
            case RetroEnvironment.GetLogInterface: *(IntPtr*)data = (IntPtr)(delegate* unmanaged<int, byte*, void>)&LogCb; return true;
            case RetroEnvironment.SetPerformanceLevel or RetroEnvironment.SetRotation or RetroEnvironment.SetSupportNoGame
                or RetroEnvironment.SetSupportAchievements or RetroEnvironment.SetSerializationQuirks or RetroEnvironment.SetControllerInfo
                or RetroEnvironment.SetSubsystemInfo or RetroEnvironment.SetMinimumAudioLatency
                or RetroEnvironment.SetDiskControlInterface or RetroEnvironment.SetDiskControlExtInterface
                or RetroEnvironment.SetCoreOptionsDisplay or RetroEnvironment.SetCoreOptionsUpdateDisplayCallback or RetroEnvironment.SetFastForwardingOverride:
                return true;
            case RetroEnvironment.SetKeyboardCallback:
                _keyboard = data == null ? null : *(delegate* unmanaged<byte, uint, uint, ushort, void>*)data;
                return true;
            case RetroEnvironment.SetContentInfoOverride:
                return false; // true would promise RETRO_ENVIRONMENT_GET_GAME_INFO_EXT, which this host does not offer
            case RetroEnvironment.SetMessage or RetroEnvironment.SetMessageExt:
                if (data != null) Log.Add("message: " + Str(*(IntPtr*)data));
                return true;
            case RetroEnvironment.SetInputDescriptors:
                Descriptors.Clear();
                for (var d = (RetroInputDescriptor*)data; d != null && d->Description != 0; d++)
                    Descriptors.Add((d->Port, d->Device, d->Index, d->Id, Str(d->Description)));
                return true;
            case RetroEnvironment.SetVariables:
                Options.Clear();
                for (var v = (RetroVariable*)data; v != null && v->Key != 0; v++)
                {
                    string decl = Str(v->Value);
                    int semi = decl.IndexOf(';', StringComparison.Ordinal);
                    string label = semi < 0 ? decl : decl[..semi];
                    string[] vals = semi < 0 ? [] : decl[(semi + 1)..].Trim().Split('|');
                    Options.Add((Str(v->Key), label, vals));
                }
                return true;
            case RetroEnvironment.GetVariable:
            {
                var v = (RetroVariable*)data;
                string key = Str(v->Key);
                string? val = OptionOverrides.TryGetValue(key, out var o) ? o : Options.FirstOrDefault(x => x.Key == key).Values?.FirstOrDefault();
                if (val == null) return false;
                v->Value = Keep(val);
                return true;
            }
            case RetroEnvironment.GetVariableUpdate: *(byte*)data = 0; return true;
            case RetroEnvironment.SetMemoryMaps:
            {
                MemoryMap.Clear();
                var m = (RetroMemoryMap*)data;
                for (uint i = 0; i < m->NumDescriptors; i++) MemoryMap.Add(((RetroMemoryDescriptor*)m->Descriptors)[i]);
                return true;
            }
            case RetroEnvironment.SetSystemAvInfo: Av = *(RetroSystemAvInfo*)data; return true;
            case RetroEnvironment.SetGeometry: Av.Geometry = *(RetroGameGeometry*)data; return true;
            case RetroEnvironment.SetFrameTimeCallback:
                _frameTime = *(delegate* unmanaged<long, void>*)data;
                _frameTimeRef = *(long*)((byte*)data + sizeof(IntPtr));
                return true;
            case RetroEnvironment.GetSavestateContext: *(int*)data = (int)RetroSavestateContext.Normal; return true;
            case RetroEnvironment.GetJitCapable: *(byte*)data = 1; return true;
            default:
                Unhandled[cmd] = Unhandled.GetValueOrDefault(cmd) + 1;
                return false;
        }
    }

    [UnmanagedCallersOnly]
    static void LogCb(int level, byte* fmt)
    {
        if (_active is { } h && fmt != null && h.Log.Count < 2000) h.Log.Add($"[{level}] " + (Marshal.PtrToStringUTF8((IntPtr)fmt) ?? "").TrimEnd());
    }

    [UnmanagedCallersOnly]
    static void VideoCb(void* data, uint w, uint h, nuint pitch)
    {
        var host = _active;
        if (host == null || data == null || w == 0 || h == 0 || w > 4096 || h > 4096) return;
        host.Duped = false;
        host.Width = (int)w; host.Height = (int)h;
        if (host.Frame.Length < (int)(w * h)) host.Frame = new uint[w * h];
        var dst = host.Frame;
        for (int y = 0; y < h; y++)
        {
            byte* row = (byte*)data + (long)y * (long)pitch;
            int o = y * (int)w;
            switch (host.PixelFormat)
            {
                case RetroPixelFormat.Xrgb8888:
                    for (int x = 0; x < w; x++) dst[o + x] = 0xFF000000 | ((uint*)row)[x];
                    break;
                case RetroPixelFormat.Rgb565:
                    for (int x = 0; x < w; x++)
                    {
                        uint c = ((ushort*)row)[x];
                        uint r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
                        dst[o + x] = 0xFF000000 | ((r << 3 | r >> 2) << 16) | ((g << 2 | g >> 4) << 8) | (b << 3 | b >> 2);
                    }
                    break;
                default:
                    for (int x = 0; x < w; x++)
                    {
                        uint c = ((ushort*)row)[x];
                        uint r = (c >> 10) & 31, g = (c >> 5) & 31, b = c & 31;
                        dst[o + x] = 0xFF000000 | ((r << 3 | r >> 2) << 16) | ((g << 3 | g >> 2) << 8) | (b << 3 | b >> 2);
                    }
                    break;
            }
        }
    }

    [UnmanagedCallersOnly]
    static void AudioCb(short l, short r)
    {
        if (_active is { } h) { h.Audio.Add(l); h.Audio.Add(r); }
    }

    [UnmanagedCallersOnly]
    static nuint AudioBatchCb(short* data, nuint frames)
    {
        if (_active is { } h && data != null && frames < 1u << 20)
            for (nuint i = 0; i < frames * 2; i++) h.Audio.Add(data[i]);
        return frames;
    }

    [UnmanagedCallersOnly]
    static void PollCb()
    {
        if (_active is { } h) h.InputPolls++;
    }

    [UnmanagedCallersOnly]
    static short StateCb(uint port, uint device, uint index, uint id)
    {
        var h = _active;
        if (h == null || port >= h.Pads.Length) return 0;
        switch (device & RetroDevice.Mask)
        {
            case RetroDevice.Joypad:
                if (id == RetroDevice.JoypadMask) return (short)(ushort)h.Pads[port];
                return id < 16 && (h.Pads[port] & (1u << (int)id)) != 0 ? (short)1 : (short)0;
            case RetroDevice.Keyboard:
                return port == 0 && h.Keys.Contains((int)id) ? (short)1 : (short)0;
            default:
                return 0;
        }
    }

    /// <summary>A description of what the core asked for, for reports.</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{Name} {Version} ({Source}), extensions {Extensions}, {(NeedFullpath ? "needs a path" : "takes data")}");
        sb.AppendLine(FormattableString.Invariant($"{Av.Geometry.BaseWidth}x{Av.Geometry.BaseHeight} (max {Av.Geometry.MaxWidth}x{Av.Geometry.MaxHeight}), {Av.Fps:F4} fps, {Av.SampleRate} Hz, {PixelFormat}"));
        return sb.ToString();
    }
}
