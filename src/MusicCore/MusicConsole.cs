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
        Player.Cancel(); // the list it replaces stops its seek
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
        Player.Cancel();
        Player = p;
        ContentCrc = Cartridge.Crc32Of(data);
        ClearAudio();
        _frames = 0;
    }

    /// <summary>Takes a player built elsewhere (the playlist editor's "new list").</summary>
    public void Use(MusicPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!ReferenceEquals(player, Player)) Player.Cancel();
        Player = player;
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
    public void Reset() => Player.StartOpen(Math.Max(0, Player.Index)); // a file that is not open is not read here: the reset waits for it
    public void PowerOn() => Reset();

    // ---------------------------------------------------------------- states: the position in the list
    static ReadOnlySpan<byte> Magic => "BRMU"u8;

    /// <summary>A state: 16 bytes (the entry's index, its track, the time in the track in ms) and, from this version, 20 bytes with the CRC of the
    /// entry's file path, so a state finds its file in a list that was built differently (after a restart, the indices of an expanded
    /// whole-file entry mean other tracks).</summary>
    public byte[] SaveState()
    {
        var b = new byte[20];
        Magic.CopyTo(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), Player.Index);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), Player.Current?.Track ?? -1);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), (int)Player.ElapsedMs);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), Player.Current is { } c ? KeyCrcOf(KeyOf(c.Path, KeyFolder())) : 0);
        return b;
    }

    /// <summary>The CRC of a file key, case-insensitively: the same file under another case still finds its state.</summary>
    static uint KeyCrcOf(string key) => Cartridge.Crc32Of(global::System.Text.Encoding.UTF8.GetBytes(key.ToUpperInvariant()));

    /// <summary>The folder the list's file keys are relative to, worked out once per lookup. Empty with no list: the keys are full paths.</summary>
    string KeyFolder() => Player.ListPath is { } listPath && Path.GetDirectoryName(Path.GetFullPath(listPath)) is { Length: > 0 } d
        ? d.TrimEnd('\\', '/') + Path.DirectorySeparatorChar : "";

    /// <summary>A file's key in a state: its path relative to the list's folder, so a list moved (or on a UNC share instead of a drive) keeps its
    /// states; its full path with no list, and when it lies outside the list's folder. A bare file name would let two same-named files in other
    /// folders (their slots are named by their file) share a state.</summary>
    static string KeyOf(string path, string folder)
    {
        string full = Path.GetFullPath(path);
        return folder.Length > 0 && full.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? full[folder.Length..] : full;
    }

    /// <summary>Whether an entry is the file a state names: its key, or (a state of the round-6 form) its full path.</summary>
    static bool IsStateFile(MusicEntry x, uint crc, string folder) => KeyCrcOf(KeyOf(x.Path, folder)) == crc || KeyCrcOf(Path.GetFullPath(x.Path)) == crc;

    /// <summary>Reads a state's header: the playlist entry, its track, the time in the track (ms) and the path CRC (null in the 16-byte form).
    /// False when it is not a music state.</summary>
    static bool ReadState(ReadOnlySpan<byte> data, out int index, out int track, out int ms, out uint? pathCrc)
    {
        index = track = ms = 0;
        pathCrc = null;
        if (data.Length is not (16 or 20) || !data[..4].SequenceEqual(Magic)) return false;
        index = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        track = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
        ms = BinaryPrimitives.ReadInt32LittleEndian(data[12..]);
        if (data.Length == 20) pathCrc = BinaryPrimitives.ReadUInt32LittleEndian(data[16..]);
        return true;
    }

    /// <summary>The file a music state needs open before it loads: the file of its entry, when that entry is not playing and its file is not
    /// open (nor handed over). Null when the state needs no file (its track plays already) or the state is not one this list holds
    /// (<see cref="LoadState"/> refuses it). A whole-file entry (a plain line, not played yet) needs its file the same way. It reads nothing
    /// and reads no file (its cost is the list's entries, O(entries)): the host calls it under its lock, then opens the file with <see cref="MusicPlayer.OpenAhead"/> outside the lock and loads
    /// the state again.</summary>
    public (MusicPlayer Player, string Path)? StateFileToOpen(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!ReadState(data, out int index, out int track, out int ms, out uint? crc) || EntryOf(index, track, ms, crc) is not { } at) return null;
        if (Player.Index == at) return null;
        return Player.PathToOpen(at) is { } path ? (Player, path) : null;
    }

    /// <summary>The entry a state names in this list, or null when the list does not hold it. With the path CRC: the entry at the state's index when
    /// it is that file (its track, or a whole file), else the entry of that file and track, else the whole-file entry of that file. Without it
    /// (the 16-byte form): the entry at the index, when its track is the state's or it is a whole file.</summary>
    int? EntryOf(int index, int track, int ms, uint? pathCrc)
    {
        if (track < 0 || ms < 0) return null;
        var list = Player.Entries;
        if (pathCrc is not { } crc)
            return index >= 0 && index < list.Count && (list[index].Track < 0 || list[index].Track == track) ? index : null;
        string folder = KeyFolder(); // once per lookup: the list's folder is not worked out per entry
        if (index >= 0 && index < list.Count && IsStateFile(list[index], crc, folder) && (list[index].Track < 0 || list[index].Track == track)) return index;
        int at = list.FindIndex(x => x.Track == track && IsStateFile(x, crc, folder));
        if (at < 0) at = list.FindIndex(x => x.Track < 0 && IsStateFile(x, crc, folder));
        return at >= 0 ? at : null;
    }

    /// <summary>Starts exactly this entry (no move to the next one) with no file read under the caller's lock: when the file is not open, the
    /// start stops with the file in <see cref="MusicPlayer.TakeDeferredPath"/> and the state is refused with its message (the host opens the
    /// file and loads again); a refusal by the file (its track count, the wanted track) is refused with the player as it was.</summary>
    void StartDeferred(int i, int wantTrack = -1)
    {
        Player.DeferOpens = true;
        bool started;
        try { started = Player.StartEntry(i, wantTrack); }
        finally { Player.DeferOpens = false; }
        if (Player.TakeDeferredPath() is { } need)
            throw new InvalidDataException($"The state's track is not open yet: {Path.GetFileName(need)} opens off the emulation lock. Open it first, then load the state.");
        if (!started) throw new InvalidDataException(Player.LastRefusal ?? "The state's track cannot be played.");
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!ReadState(data, out int index, out int track, out int ms, out uint? crc)) throw new InvalidDataException("Not a music player state.");
        if (EntryOf(index, track, ms, crc) is not { } found)
            throw new InvalidDataException(crc == null ? "The state is of another playlist." : Player.ListPath == null ? "The state is of another file." : "The state's file is not in this playlist.");
        // refused before the player is touched: a file that failed to open says why (the state's file, not the one playing)
        if (Player.FailureOf(found) is { } reason) throw new InvalidDataException(reason);
        var entry = Player.Entries[found];
        string path = entry.Path;
        bool whole = entry.Track < 0;
        int at = found;
        if (whole || Player.Index != found)
        {
            // a whole-file entry is checked for the state's track first (before it expands or the player moves), then expands into its tracks
            StartDeferred(found, track);
            if (whole)
            {
                at = Player.Entries.FindIndex(found, x => x.Track == track && string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
                if (at < 0) throw new InvalidDataException("The state's track cannot be played.");
            }
            if (Player.Index != at)
            {
                StartDeferred(at); // the file is open now: no read
                if (Player.Index != at) throw new InvalidDataException("The state's track cannot be played.");
            }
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
