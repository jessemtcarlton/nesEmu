using System.Buffers.Binary;
using NesCore;
using NesCore.Music;
using NesCore.Systems;

namespace MusicCore;

/// <summary>
/// The music player as a console the apps run like any other (<see cref="ConsoleSystem.Music"/>): each frame renders a frame's
/// worth of the <see cref="MusicPlayer"/>'s stereo output. It has no picture (the apps show the player view), no buttons and no
/// battery; a "state" is the playlist position and the time in the track (restored by seeking), so the apps' state paths work
/// without special cases. Rewind, run-ahead, netplay and movies are turned off by the apps in music mode, as for the NSF player.
/// </summary>
public sealed class MusicConsole : ICartridgeCore
{
    static readonly InputLayout Layout = new([new InputPort("Player 1", ["A", "B", "Select", "Start", "Right", "Left", "Up", "Down"], 0, 1)], 11, 0x01, 0x02);
    const int RingFrames = 1 << 15;
    readonly float[] _ring = new float[RingFrames * 2];
    int _ringHead, _ringCount;
    readonly object _ringLock = new();
    readonly float[] _frame = new float[8192 * 2];
    readonly uint[] _fb = new uint[256 * 240];
    double _carry;
    int _specDepth;
    long _frames;

    /// <summary>The playlist and its clock.</summary>
    public MusicPlayer Player { get; private set; }

    public MusicConsole() => Player = new MusicPlayer(MusicEngines.Open);

    /// <summary>Opens a music file (all its tracks) or a music playlist (.m3u). Throws <see cref="InvalidDataException"/> when nothing
    /// in it can be played; the previous list is kept then.</summary>
    public void Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var p = new MusicPlayer(MusicEngines.Open) { SampleRate = SampleRate, Repeat = Player.Repeat };
        if (Path.GetExtension(path).Equals(".m3u", StringComparison.OrdinalIgnoreCase))
        {
            p.Entries.AddRange(MusicPlaylist.Load(path));
            p.ListPath = Path.GetFullPath(path);
            if (p.Entries.Count == 0) throw new InvalidDataException($"{Path.GetFileName(path)} lists no music.");
        }
        else p.Entries.Add(new MusicEntry { Path = Path.GetFullPath(path), Name = Path.GetFileName(path), Format = MusicFormats.CodeOfName(path) });
        if (!p.Start(0))
            throw new InvalidDataException(p.Entries.FirstOrDefault(e => e.Error != null)?.Error ?? $"Nothing in {Path.GetFileName(path)} can be played.");
        Player = p;
        ContentCrc = Cartridge.Crc32Of(global::System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(path)));
        ClearAudio();
        _frames = 0;
    }

    /// <summary>Opens a music file already in memory (Android's documents): all its tracks. Playlists need files on disk (their
    /// lines name files next to them) and are refused here. A GSF set (a file that names libraries) needs the desktop app: the
    /// document has no folder to read the libraries from, so the libraries are refused, not read from the process's folder.</summary>
    public void LoadData(byte[] data, string name)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(name);
        if (data.Length > MusicLimits.MaxFileBytes) throw new InvalidDataException($"{name} is too large.");
        var p = new MusicPlayer(_ => MusicEngines.Open(data, name, libraries: false)) { SampleRate = SampleRate, Repeat = Player.Repeat };
        p.Entries.Add(new MusicEntry { Path = name, Name = name, Format = MusicFormats.CodeOfName(name) });
        if (!p.Start(0)) throw new InvalidDataException(p.Entries[0].Error ?? $"{name} cannot be played.");
        Player = p;
        ContentCrc = Cartridge.Crc32Of(data);
        ClearAudio();
        _frames = 0;
    }

    /// <summary>Takes a player built elsewhere (the playlist editor's "new list").</summary>
    public void Use(MusicPlayer player)
    {
        Player = player ?? throw new ArgumentNullException(nameof(player));
        Player.SampleRate = SampleRate;
        ClearAudio();
    }

    // ---------------------------------------------------------------- IConsoleCore
    public ConsoleSystem System => ConsoleSystem.Music;
    public bool IsLoaded => Player.Entries.Count > 0;
    public uint ContentCrc { get; private set; }
    public double FrameRate => NesCore.Pacing.HostRate.NtscFps;
    public string RegionName => "";
    public int FrameWidth => 256;
    public int FrameHeight => 240;
    public uint[] FrameBuffer => _fb;
    int _sampleRate = 48000;
    public int SampleRate
    {
        get => _sampleRate;
        set { _sampleRate = value is >= 8000 and <= 192000 ? value : 48000; Player.SampleRate = _sampleRate; }
    }
    public int AudioChannels => 2;
    public InputLayout Input => Layout;
    public bool LagFrame => true;
    public long FrameCount => _frames;
    public bool HasBattery => false;
    byte[]? IConsoleCore.BatteryRam => null;
    public byte[]? GetBatteryRam() => null;
    public void LoadBatteryRam(ReadOnlySpan<byte> data) { }
    public IReadOnlyList<MemorySpace> Memory => [];
    public bool CanRunAhead => false;
    public bool Speculating => _specDepth > 0;
    public void BeginSpeculation() => _specDepth++;
    public void EndSpeculation() { if (_specDepth > 0) _specDepth--; }
    public void ApplyInput(in InputFrame frame) { }
    public uint GetPortButtons(int port) => 0;
    public void SetPortButtons(int port, uint buttons) { }

    public bool RunFrame()
    {
        _frames++;
        _carry += SampleRate / FrameRate;
        int n = Math.Min((int)_carry, _frame.Length / 2);
        _carry -= n;
        var span = _frame.AsSpan(0, n * 2);
        Player.Render(span);
        Player.PrefetchNext(); // the next file opens on a worker, not at the switch under the emulation lock
        if (_specDepth > 0) return true;
        lock (_ringLock)
        {
            for (int i = 0; i < n; i++)
            {
                int tail = (_ringHead + _ringCount) % RingFrames;
                _ring[tail * 2] = span[i * 2];
                _ring[tail * 2 + 1] = span[i * 2 + 1];
                if (_ringCount < RingFrames) _ringCount++;
                else _ringHead = (_ringHead + 1) % RingFrames;
            }
        }
        return true;
    }

    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        lock (_ringLock)
        {
            int n = Math.Min(dest.Length / 2, _ringCount);
            for (int i = 0; i < n; i++)
            {
                int k = (_ringHead + i) % RingFrames;
                dest[i * 2] = _ring[k * 2];
                dest[i * 2 + 1] = _ring[k * 2 + 1];
            }
            _ringHead = (_ringHead + n) % RingFrames;
            _ringCount -= n;
            return n * 2;
        }
    }

    public void ClearAudio() { lock (_ringLock) _ringHead = _ringCount = 0; }
    public void Reset() => Player.Start(Math.Max(0, Player.Index));
    public void PowerOn() => Reset();

    // ---------------------------------------------------------------- states: the position in the list
    static ReadOnlySpan<byte> Magic => "BRMU"u8;

    public byte[] SaveState()
    {
        var b = new byte[16];
        Magic.CopyTo(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), Player.Index);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), Player.Current?.Track ?? -1);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), (int)Player.ElapsedMs);
        return b;
    }

    /// <summary>Reads a state's header: the playlist entry, its track and the time in the track (ms). False when it is not a music state.</summary>
    static bool ReadState(ReadOnlySpan<byte> data, out int index, out int track, out int ms)
    {
        index = track = ms = 0;
        if (data.Length != 16 || !data[..4].SequenceEqual(Magic)) return false;
        index = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        track = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
        ms = BinaryPrimitives.ReadInt32LittleEndian(data[12..]);
        return true;
    }

    /// <summary>The file a music state needs open before it loads: the file of its entry, when that entry is not playing and its file is
    /// not open (nor handed over). Null when the state needs no file (the entry is playing already, or the state is not one of this list's
    /// entries: <see cref="LoadState"/> refuses it). It reads nothing and is O(1): the host calls it under its lock, then opens the file
    /// with <see cref="MusicPlayer.OpenAhead"/> outside the lock and loads the state again. Rewinds to the playing track need no file.</summary>
    public (MusicPlayer Player, string Path)? StateFileToOpen(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!ReadState(data, out int index, out int track, out int ms)) return null;
        if (index < 0 || index >= Player.Entries.Count || Player.Entries[index].Track != track || ms < 0) return null;
        if (Player.Index == index) return null;
        return Player.PathToOpen(index) is { } path ? (Player, path) : null;
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!ReadState(data, out int index, out int track, out int ms)) throw new InvalidDataException("Not a music player state.");
        if (index < 0 || index >= Player.Entries.Count || Player.Entries[index].Track != track || ms < 0)
            throw new InvalidDataException("The state is of another playlist.");
        if (Player.Index != index)
        {
            // no file is read under the emulation lock: a track whose file is not open yet is refused here (the host opens the file
            // off the lock first, with StateFileToOpen, and loads the state again)
            Player.DeferOpens = true;
            try { Player.Start(index); }
            finally { Player.DeferOpens = false; }
            if (Player.TakeDeferredPath() is { } need)
                throw new InvalidDataException($"The state's track is not open yet: {Path.GetFileName(need)} opens off the emulation lock. Open it first, then load the state.");
            if (Player.Index != index) throw new InvalidDataException("The state's track cannot be played.");
        }
        Player.Seek(ms); // planned here, run on a worker: the state's position is reached without holding the lock
        ClearAudio();
    }

    public void SaveStateRaw(MemoryStream body)
    {
        ArgumentNullException.ThrowIfNull(body);
        body.Write(SaveState());
    }

    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false) => LoadState(data.ToArray());
    public uint StateHash() => (uint)(Player.Index * 31 + (int)Player.ElapsedMs);
}
