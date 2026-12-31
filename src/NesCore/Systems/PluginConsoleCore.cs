using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using BeamRacer.Sdk;

namespace NesCore.Systems;

/// <summary>
/// A plugin platform's core (<see cref="IPlatformCore"/>) as the app's services see a console (<see cref="IConsoleCore"/>):
/// the adapter between the public SDK contract and the app's internal one. It adds what the contract leaves to the app: the
/// reset / power flags of the input frame, the buttons per port for rewind, the frame counter, resampling to the host's rate,
/// dropping speculative sound, the save-state file header (platform id, plugin version, game, BIOS), the BIOS identity, and the
/// fault barrier: anything the plugin throws where it must not is turned into one <see cref="PluginFaultException"/>, after
/// which <see cref="IsLoaded"/> is false and the plugin is not called again for that game.
/// </summary>
public sealed class PluginConsoleCore : ICartridgeCore, IBiosCore, IDevicePlugCore, IDisposable
{
    readonly PlatformEntry _entry;
    IPlatformCore? _core;
    bool _loaded;
    uint _crc;
    byte[] _image = [];
    string _fileName = "";
    ISettingsView? _settings;
    uint? _biosId;
    InputFrame _input;
    long _frames;
    int _specDepth;
    MemorySpace[] _memory = [];
    readonly MemoryStream _hashBuf = new();
    // resampling: core rate -> host rate, linear, both channels at the same position
    float[] _in = new float[8192];
    int _inCount;
    double _pos;
    float _lastL, _lastR;

    public PluginConsoleCore(PlatformEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Platform == null) throw new ArgumentException("Not a plugin platform", nameof(entry));
        _entry = entry;
    }

    /// <summary>The platform.</summary>
    public PlatformEntry Platform => _entry;
    /// <summary>The plugin core's Lua services (processors, hooks, ROM, video state), when it offers them.</summary>
    public Scripting.IScriptCore? ScriptCore => _core as Scripting.IScriptCore;
    /// <summary>The plugin's core (tests), or null before the first load.</summary>
    public IPlatformCore? Inner => _core;
    /// <summary>The plugin threw: the game is stopped (<see cref="FaultMessage"/> says why).</summary>
    public bool Faulted { get; private set; }
    public string? FaultMessage { get; private set; }
    /// <summary>Finds the user's BIOS image with a CRC32 (a state made with it); set by the host at load.</summary>
    public Func<uint, byte[]?>? BiosLookup { get; set; }

    PluginFaultException Fault(Exception e, string what)
    {
        Faulted = true;
        FaultMessage = $"The {_entry.Name} plugin failed while {what}: {e.Message}";
        return new PluginFaultException(FaultMessage, e);
    }

    static bool Unexpected(Exception e) => e is not PluginFaultException;

    // a faulted core is never called again: every use repeats the fault (the host stops the game on it)
    IPlatformCore Core => Faulted ? throw new PluginFaultException(FaultMessage ?? "The plugin failed") : _core ?? throw new InvalidOperationException("No game loaded");

    // ---------------------------------------------------------------- loading

    /// <summary>Loads a game into the plugin's core. A game the plugin refuses (<see cref="PlatformContentException"/>) throws
    /// <see cref="InvalidDataException"/> with its message; any other exception is a fault. Either way the previously loaded game
    /// of this adapter is gone (the host switches cores only after this returns).</summary>
    public void Load(byte[] image, string fileName, ISettingsView settings, byte[]? bios, int hostSampleRate)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(settings);
        if (image.Length > _entry.Info!.MaxRomBytes) throw new InvalidDataException($"The game is larger than {_entry.Name} games can be ({_entry.Info.MaxRomBytes >> 10} KB).");
        _loaded = false;
        if (Faulted) // a core that failed starts over: a new instance, the old one may be half-changed
        {
            try { _core?.Dispose(); }
            catch (Exception e) when (e is not OutOfMemoryException) { } // it failed already: its own clean-up may fail too
            _core = null;
        }
        Faulted = false; FaultMessage = null;
        try { _core ??= _entry.Platform!.CreateCore(); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "creating its emulator"); }
        LoadInto(image, fileName, settings, bios);
        _image = image; _fileName = fileName; _settings = settings;
        _crc = RomPatcher.Crc32(image);
        SampleRate = hostSampleRate > 0 ? hostSampleRate : 48000;
        _biosId = _entry.Info.Bios.Count == 0 ? null : bios == null ? BiosIds.BuiltIn : RomPatcher.Crc32(bios);
        _input = default; _frames = 0; _specDepth = 0;
        _memory = BuildMemory();
        _loaded = true;
        ClearAudio();
    }

    void LoadInto(byte[] image, string fileName, ISettingsView settings, byte[]? bios)
    {
        try
        {
            _core!.Load(new LoadRequest { Image = image, FileName = Path.GetFileName(fileName), Bios = bios, Settings = settings, HostSampleRate = SampleRate });
        }
        catch (PlatformContentException e) { throw new InvalidDataException(e.Message, e); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "loading the game"); }
    }

    MemorySpace[] BuildMemory()
    {
        IReadOnlyList<MemoryRegion> regions;
        try { regions = _core!.Memory ?? []; }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "listing its memory"); }
        var list = new List<MemorySpace>();
        foreach (var r in regions)
        {
            if (r == null) continue;
            var reg = r;
            list.Add(new MemorySpace(reg.Name, (MemoryKind)(int)reg.Kind, reg.Size, a => Guarded(() => reg.Peek(a)),
                reg.CanWrite ? (a, v) => Guarded(() => { reg.Poke(a, v); return 0; }) : null,
                baseAddress: reg.BaseAddress, searchable: reg.Searchable));
        }
        return [.. list];
    }

    T Guarded<T>(Func<T> f)
    {
        try { return f(); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "accessing its memory"); }
    }

    /// <summary>The settings changed that apply at once (<see cref="SettingApply.Immediately"/>).</summary>
    public void SettingsChanged(ISettingsView settings)
    {
        if (!IsLoaded) return;
        _settings = settings;
        try { Core.SettingsChanged(settings); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "applying a setting"); }
    }

    /// <summary>Runs one of the platform's menu commands on the running game.</summary>
    public void Run(PlatformCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!IsLoaded) return;
        try { command.Execute(Core); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "running " + command.Label); }
    }

    // ---------------------------------------------------------------- identity, timing, video

    public ConsoleSystem System => _entry.System;
    public bool IsLoaded => _loaded && !Faulted;
    public uint ContentCrc => _crc;
    /// <summary>The loaded image (what achievements hash and netplay announces).</summary>
    public byte[] Image => _image;

    public double FrameRate
    {
        get
        {
            if (!IsLoaded) return _entry.Info!.NominalFrameRate;
            try { double r = Core.FrameRate; return r is > 1 and < 1000 ? r : _entry.Info!.NominalFrameRate; }
            catch (Exception e) when (Unexpected(e)) { throw Fault(e, "reporting its frame rate"); }
        }
    }

    public string RegionName
    {
        get
        {
            if (!IsLoaded) return "";
            try { return Core.RegionName ?? ""; }
            catch (Exception e) when (Unexpected(e)) { throw Fault(e, "reporting its region"); }
        }
    }

    int _w = 256, _h = 240;
    uint[] _fb = new uint[256 * 240];

    public int FrameWidth => _w;
    public int FrameHeight => _h;
    public uint[] FrameBuffer => _fb;

    /// <summary>A picture size the hosts can show (docs/PLUGINS.md, Video): 1 to 512 wide, 1 to 480 lines. A picture wider than 256
    /// fills the same 4:3 frame as a 256-wide one (as the Mega Drive's 320 and the Commodore machines' 403 do); 512 wide is taken
    /// as the Super NES's hi-res (two pixels a front pixel).</summary>
    public static bool SupportedSize(int w, int h) => h is >= 1 and <= 480 && w is >= 1 and <= 512;

    void TakePicture()
    {
        int w = _core!.VideoWidth, h = _core.VideoHeight;
        var fb = _core.VideoBuffer;
        if (!SupportedSize(w, h)) throw new PluginFaultException($"The {_entry.Name} plugin made a {w} x {h} picture, a size BeamRacer cannot show (up to 512 wide and 480 lines).");
        if (fb == null || fb.Length < w * h) throw new PluginFaultException($"The {_entry.Name} plugin's picture buffer is smaller than {w} x {h}.");
        // a copy: the plugin may draw into its buffer outside RunFrame (a LoadState that remakes its screen), and rewind shows the
        // re-rendered frame after restoring the state, as the built-in cores do
        if (_fb.Length < w * h) _fb = new uint[w * h];
        Array.Copy(fb, _fb, w * h);
        _w = w; _h = h;
    }

    // ---------------------------------------------------------------- audio

    /// <summary>The host's output rate.</summary>
    public int SampleRate { get; set; } = 48000;

    public int AudioChannels
    {
        get
        {
            if (!IsLoaded) return 1;
            try { return Core.AudioChannels == 2 ? 2 : 1; }
            catch (Exception e) when (Unexpected(e)) { throw Fault(e, "reporting its sound channels"); }
        }
    }

    /// <summary>Takes the samples the plugin made during the last frame (dropped while speculating).</summary>
    void Gather()
    {
        int ch = AudioChannels;
        while (true)
        {
            if (_in.Length - _inCount < 4096) Array.Resize(ref _in, Math.Max(_in.Length * 2, _inCount + 8192));
            int room = (_in.Length - _inCount) / ch * ch;
            int n;
            try { n = Core.ReadAudio(_in.AsSpan(_inCount, room)); }
            catch (Exception e) when (Unexpected(e)) { throw Fault(e, "giving its sound"); }
            if (n < 0 || n > room) throw Fault(new InvalidOperationException($"ReadAudio returned {n}"), "giving its sound");
            n = n / ch * ch;
            if (_specDepth > 0) n = 0; // speculative frames are never heard
            _inCount += n;
            if (n < room || _inCount > 1 << 20) break;
        }
        if (_inCount > 1 << 20) _inCount = 0; // nobody reads: don't grow without end
    }

    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        if (!IsLoaded) return 0;
        Gather();
        int ch = AudioChannels, rate;
        try { rate = Core.AudioSampleRate; }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "reporting its sample rate"); }
        if (rate is < 8000 or > 192000) throw Fault(new InvalidOperationException($"sample rate {rate} Hz"), "giving its sound");
        int frames = _inCount / ch, outFrames = dest.Length / ch;
        if (rate == SampleRate)
        {
            int n = Math.Min(frames, outFrames) * ch;
            Array.Copy(_in, dest, n);
            Consume(n / ch, ch);
            return n;
        }
        // linear resampling: output frame k is at input position _pos + k * step (the frame before 0 is the last one consumed)
        double step = (double)rate / SampleRate;
        int o = 0;
        while (o < outFrames)
        {
            int i = (int)_pos;
            if (i >= frames) break;
            float t = (float)(_pos - i);
            for (int c = 0; c < ch; c++)
            {
                float a = i == 0 ? (c == 0 ? _lastL : _lastR) : _in[(i - 1) * ch + c];
                float b = _in[i * ch + c];
                dest[o * ch + c] = a + (b - a) * t;
            }
            o++;
            _pos += step;
        }
        int used = Math.Min((int)_pos, frames);
        Consume(used, ch);
        _pos -= used;
        return o * ch;
    }

    void Consume(int frames, int ch)
    {
        if (frames <= 0) return;
        _lastL = _in[(frames - 1) * ch];
        _lastR = ch == 2 ? _in[(frames - 1) * ch + 1] : _lastL;
        _inCount -= frames * ch;
        if (_inCount > 0) Array.Copy(_in, frames * ch, _in, 0, _inCount);
    }

    public void ClearAudio()
    {
        if (_core == null || Faulted) { _inCount = 0; return; }
        int spec = _specDepth;
        _specDepth = 1; // drained, not kept
        try { if (_loaded) Gather(); }
        finally { _specDepth = spec; }
        _inCount = 0; _pos = 0; _lastL = _lastR = 0;
    }

    // ---------------------------------------------------------------- input and running

    public InputLayout Input => _entry.Layout!;

    public void ApplyInput(in InputFrame frame)
    {
        byte flags = frame[InputLayoutSpec.FlagsOffset];
        if ((flags & InputLayoutSpec.PowerFlag) != 0) PowerOn();
        else if ((flags & InputLayoutSpec.ResetFlag) != 0) Reset();
        _input = frame;
        _input[InputLayoutSpec.FlagsOffset] &= unchecked((byte)~(InputLayoutSpec.ResetFlag | InputLayoutSpec.PowerFlag));
        SendInput();
    }

    void SendInput()
    {
        Span<byte> b = stackalloc byte[InputFrame.Size];
        _input.WriteTo(b);
        try { Core.SetInput(b[..FrameBytes]); } // the SDK's 12-byte frame, or the platform's own size (SDK 1.1)
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "taking input"); }
    }

    int FrameBytes => _entry.Info?.Input is { } spec ? Math.Clamp(spec.Bytes, InputFrame.PadBytes, InputLayoutSpec.MaxFrameSize) : InputFrame.PadBytes;

    /// <summary>The plugin's devices for its game (SDK 1.1), or null.</summary>
    public IReadOnlyList<int>? SuggestedPlugs()
    {
        if (_core == null || Faulted || !_loaded) return null;
        try { return _core.SuggestedPlugs(); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "choosing its devices"); }
    }

    public uint GetPortButtons(int port) => port < Input.Ports.Count ? Input.GetButtons(_input, port) : 0;

    public void SetPortButtons(int port, uint buttons)
    {
        if (port >= Input.Ports.Count) return;
        Input.SetButtons(ref _input, port, buttons);
        SendInput();
    }

    public bool LagFrame
    {
        get
        {
            if (!IsLoaded) return false;
            try { return Core.LagFrame; }
            catch (Exception e) when (Unexpected(e)) { throw Fault(e, "reporting a lag frame"); }
        }
    }

    public bool RunFrame()
    {
        var core = Core;
        try { core.RunFrame(); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "running a frame"); }
        _frames++;
        try { TakePicture(); }
        catch (PluginFaultException e) { Faulted = true; FaultMessage = e.Message; throw; }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "giving its picture"); }
        if (_specDepth > 0) Gather(); // drop the speculative frame's sound now
        return true;
    }

    public void Reset()
    {
        try { Core.Reset(); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "resetting"); }
    }

    public void PowerOn()
    {
        try { Core.PowerOn(); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "powering on"); }
        _frames = 0;
    }

    public long FrameCount => _frames;

    // ---------------------------------------------------------------- speculation

    public bool CanRunAhead => IsLoaded;
    public bool Speculating => _specDepth > 0;

    public void BeginSpeculation()
    {
        if (_specDepth > 0 || !IsLoaded) { _specDepth++; return; }
        Gather(); // the real frame's sound stays (gathered before the depth goes up: speculative sound is dropped)
        _specDepth = 1;
        try { Core.BeginSpeculation(); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "starting run-ahead"); }
    }

    public void EndSpeculation()
    {
        if (_specDepth == 0 || --_specDepth > 0 || !IsLoaded) return;
        try { Core.EndSpeculation(); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "ending run-ahead"); }
    }

    // ---------------------------------------------------------------- states

    /// <summary>"BRPS": a plugin platform's save state file.</summary>
    const uint StateMagic = 0x53505242;
    const int StateFormat = 1;
    const int MaxStateBytes = 64 << 20;

    /// <summary>The raw state: frame counter, input frame, then the plugin's own state.</summary>
    public void SaveStateRaw(MemoryStream body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var core = Core;
        body.SetLength(0); // a reused stream (rewind, rollback): the snapshot replaces what it held
        Span<byte> head = stackalloc byte[8 + InputFrame.Size];
        BinaryPrimitives.WriteInt64LittleEndian(head, _frames);
        _input.WriteTo(head[8..]);
        body.Write(head[..(8 + InputFrame.PadBytes)]); // the SDK's 12-byte frame: plugin states keep their layout
        try { core.SaveState(body); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "saving its state"); }
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false) => LoadRaw(data.Span, Version(), keepAudio);

    int Version()
    {
        try { return Core.StateVersion; }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "reporting its state version"); }
    }

    void LoadRaw(ReadOnlySpan<byte> data, int version, bool keepAudio)
    {
        var core = Core;
        if (data.Length < 8 + InputFrame.PadBytes) throw new InvalidDataException("Save state too short");
        long frames = BinaryPrimitives.ReadInt64LittleEndian(data);
        if (frames < 0) throw new InvalidDataException("Bad save state");
        try { core.LoadState(data[(8 + InputFrame.PadBytes)..], version); }
        catch (InvalidDataException) { throw; }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "loading a state"); }
        _frames = frames;
        _input = InputFrame.ReadFrom(data.Slice(8, InputFrame.PadBytes));
        if (!keepAudio) ClearAudio();
    }

    /// <summary>A save-state file: "BRPS", format, platform id, plugin version, the plugin's state version, the game's CRC, the
    /// BIOS identity, the raw state's length and CRC, then the raw state compressed.</summary>
    public byte[] SaveState()
    {
        var raw = new MemoryStream();
        SaveStateRaw(raw);
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write(StateMagic);
            w.Write((ushort)StateFormat);
            w.Write(_entry.Id);
            w.Write(_entry.Plugin?.Version ?? "");
            w.Write(Version());
            w.Write(_crc);
            w.Write(_biosId.HasValue);
            w.Write(_biosId ?? 0);
            w.Write((int)raw.Length);
            w.Write(RomPatcher.Crc32(raw.GetBuffer().AsSpan(0, (int)raw.Length)));
        }
        using (var br = new BrotliStream(ms, CompressionLevel.Fastest, true)) br.Write(raw.GetBuffer(), 0, (int)raw.Length);
        return ms.ToArray();
    }

    /// <summary>Loads a <see cref="SaveState"/> file. Throws <see cref="InvalidDataException"/> (the game unchanged) for another
    /// platform or game, a newer state layout, a BIOS not found here, or damaged data.</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _ = Core;
        byte[] raw;
        int version;
        uint? bios;
        try
        {
            using var r = new BinaryReader(new MemoryStream(data, false), Encoding.UTF8);
            if (r.ReadUInt32() != StateMagic) throw new InvalidDataException($"Not a {_entry.Name} save state");
            if (r.ReadUInt16() != StateFormat) throw new InvalidDataException("Unsupported save state format");
            string id = r.ReadString();
            if (id != _entry.Id) throw new InvalidDataException($"This save state is for the platform \"{id}\", not {_entry.Name}");
            string pluginVersion = r.ReadString();
            version = r.ReadInt32();
            if (version > Version())
                throw new InvalidDataException($"This save state was made by a newer {_entry.Name} plugin ({pluginVersion}): update the plugin");
            if (r.ReadUInt32() != _crc) throw new InvalidDataException("Save state is for another game");
            bool hasBios = r.ReadBoolean();
            uint biosId = r.ReadUInt32();
            bios = hasBios ? biosId : null;
            int len = r.ReadInt32();
            uint crc = r.ReadUInt32();
            if (len < 0 || len > MaxStateBytes) throw new InvalidDataException("Save state too large");
            raw = new byte[len];
            using (var br = new BrotliStream(r.BaseStream, CompressionMode.Decompress, true)) br.ReadExactly(raw);
            if (RomPatcher.Crc32(raw) != crc) throw new InvalidDataException("Damaged save state");
        }
        catch (Exception e) when (e is EndOfStreamException or IOException or InvalidOperationException)
        {
            throw new InvalidDataException("Damaged save state", e);
        }
        if (bios is { } want && _biosId is { } have && want != have && !UseBios(want))
            throw new InvalidDataException(BiosIds.Missing(System, want, "save state"));
        LoadRaw(raw, version, false);
    }

    public uint StateHash()
    {
        uint? own;
        try { own = Core.StateHash(); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "hashing its state"); }
        if (own is { } h) return h;
        _hashBuf.SetLength(0);
        try { Core.SaveState(_hashBuf); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "saving its state"); }
        return RomPatcher.Crc32(_hashBuf.GetBuffer().AsSpan(0, (int)_hashBuf.Length));
    }

    // ---------------------------------------------------------------- battery

    byte[]? IConsoleCore.BatteryRam
    {
        get
        {
            if (!IsLoaded) return null;
            try { return Core.SaveRam; }
            catch (Exception e) when (Unexpected(e)) { throw Fault(e, "giving its save RAM"); }
        }
    }

    public bool HasBattery => ((IConsoleCore)this).BatteryRam != null;

    public byte[]? GetBatteryRam()
    {
        if (!IsLoaded) return null;
        try { return Core.ExportSave(); }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "writing its save file"); }
    }

    public void LoadBatteryRam(ReadOnlySpan<byte> data)
    {
        CheckSaveSize(data.Length);
        try { Core.ImportSave(data); }
        catch (InvalidDataException) { throw; }
        catch (Exception e) when (Unexpected(e)) { throw Fault(e, "reading its save file"); }
    }

    /// <summary>Throws <see cref="InvalidDataException"/> when a save file of this size cannot be the platform's.</summary>
    public void CheckSaveSize(int length)
    {
        var sizes = _entry.Info!.Saves.ValidSizes;
        if (sizes.Count > 0 ? !sizes.Contains(length) : length is < 1 or > 1 << 20)
            throw new InvalidDataException(sizes.Count > 0
                ? $"A {_entry.Name} save is {string.Join(", ", sizes)} bytes; this file has {length}."
                : $"A {_entry.Name} save is 1 byte to 1 MB; this file has {length} bytes.");
    }

    // ---------------------------------------------------------------- memory, BIOS

    public IReadOnlyList<MemorySpace> Memory => _memory;

    public uint? BiosId => _biosId;

    public bool UseBios(uint id)
    {
        if (_biosId == null) return false;
        if (_biosId == id) return true;
        byte[]? img = null;
        if (id != BiosIds.BuiltIn && (img = BiosLookup?.Invoke(id)) == null) return false;
        if (id == BiosIds.BuiltIn && !_entry.Info!.Bios[0].HasBuiltIn) return false;
        LoadInto(_image, _fileName, _settings!, img);
        _memory = BuildMemory();
        _biosId = id;
        return true;
    }

    public void Dispose()
    {
        _hashBuf.Dispose();
        try { _core?.Dispose(); }
        catch (Exception e) when (e is not OutOfMemoryException) { } // closing the app: a plugin that fails to clean up changes nothing
        _core = null;
        _loaded = false;
    }
}
