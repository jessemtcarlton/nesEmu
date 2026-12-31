using NesCore;
using NesCore.Media;

namespace CommodoreCore;

/// <summary>
/// A disk drive on the serial bus (device 8-11) written in C#, without a drive ROM: it answers the documented IEC protocol at the
/// level of the ATN, CLK and DATA lines (VirtualDrive.Iec.cs), so the computer's original KERNAL, run as a black box, can LOAD,
/// SAVE, OPEN files, read the directory and the error channel. Behind the bus it is a CBM DOS (<see cref="CbmDisk"/>) with
/// channels 0 (load), 1 (save), 2-14 (data files) and 15 (commands and status). BeamRacer's own firmware skips the bus and calls
/// <see cref="LoadFile"/>, <see cref="SaveFile"/>, <see cref="DirectoryListing"/> and <see cref="Status"/> directly.
/// <para>Fast loaders and copy protection do not work with it: they upload their own code into the 1541 (M-W / M-E) and talk a
/// private protocol to it, or read the disk's GCR. Those need <see cref="Drive1541"/> and the user's drive ROM.</para>
/// <para>A G64 or NIB is decoded into sectors and served read only (as if write protected); a D64 is read and written through its
/// <see cref="MediaImage"/>, so writes land in the per-game overlay.</para>
/// </summary>
public sealed partial class VirtualDrive
{
    [NonState] MediaImage? _image;
    [NonState] CbmDisk? _disk;
    bool _writeProtected;

    int _statusCode = 73, _statusTrack, _statusSector;

    // channels: 0 closed, 1 read, 2 write, 3 direct-access buffer; data, length, position; write channels keep the file's name, type and "@" flag
    const byte Closed = 0, Reading = 1, Writing = 2, Buffer = 3;
    readonly byte[] _mode = new byte[16];
    [StateNullable, StateSized] readonly byte[]?[] _data = new byte[16][]; // an item is null while its channel is closed
    readonly int[] _length = new int[16], _position = new int[16];
    [StateNullable, StateSized] readonly byte[]?[] _fileName = new byte[16][];
    readonly byte[] _fileType = new byte[16];
    readonly bool[] _replace = new bool[16];

    /// <param name="deviceNumber">8 to 11 (the drive's address switches).</param>
    public VirtualDrive(int deviceNumber = 8)
    {
        if (deviceNumber is < 4 or > 30) throw new ArgumentOutOfRangeException(nameof(deviceNumber));
        DeviceNumber = deviceNumber;
    }

    /// <summary>The device number the drive answers to.</summary>
    public int DeviceNumber { get; }

    /// <summary>A disk is in the drive.</summary>
    public bool HasDisk => _disk != null;

    /// <summary>The DOS view of the inserted disk (null without one).</summary>
    public CbmDisk? Disk => _disk;

    /// <summary>The error channel's current message ("00, OK,00,00").</summary>
    public string Status => new CbmStatus(_statusCode, _statusTrack, _statusSector).ToString();

    /// <summary>The drive's activity light: lit while a file is open, as on the 1541 (and blinking on an error, shown lit).</summary>
    public bool LedOn
    {
        get
        {
            for (int c = 0; c < 15; c++) if (_mode[c] != Closed) return true;
            return !new CbmStatus(_statusCode).IsOk;
        }
    }

    void SetStatus(CbmStatus s) { _statusCode = s.Code; _statusTrack = s.Track; _statusSector = s.Sector; }

    /// <summary>Power on or the reset command (UI): channels closed, the bus released, status 73.</summary>
    public void Reset()
    {
        for (int c = 0; c < 16; c++) CloseChannel(c, false);
        SetStatus(CbmStatus.Version);
        ResetBus();
    }

    /// <summary>Puts a disk in (null = empty). A D64, D71 or D81 is used directly (the drive is then a 1541, 1571 or 1581 as far as
    /// its DOS goes); a G64 or NIB is decoded into sectors and is read only.
    /// Open files are closed (without writing them).</summary>
    public void Insert(MediaImage? image, bool writeProtected)
    {
        for (int c = 0; c < 16; c++) CloseChannel(c, false);
        Mount(image, writeProtected);
    }

    /// <summary>After a state load: the disk the bay has now (the drive's own channels and bus state came with the state).</summary>
    public void AfterStateLoad(MediaImage? image, bool writeProtected) => Mount(image, writeProtected);

    void Mount(MediaImage? image, bool writeProtected)
    {
        _image = image;
        _writeProtected = writeProtected;
        _disk = null;
        if (image == null) return;
        if (GcrDisk.IsG64(image.Data) || GcrDisk.IsNib(image.Data))
        {
            var gcr = GcrDisk.Load(image.Data);
            var d64 = gcr.ToD64(35, out _);
            _disk = new CbmDisk(new MediaImage(image.Name, Path.ChangeExtension(image.FileName, ".d64"), d64) { ReadOnly = true }) { WriteProtected = true };
            return;
        }
        if (CbmGeometry.Of(image.Length, out _) == null) return; // not a disk this drive can read: as if empty
        _disk = new CbmDisk(image) { WriteProtected = writeProtected || image.ReadOnly };
    }

    // ---------------------------------------------------------------- the firmware's direct entries

    /// <summary>LOAD without the bus: the file matching <paramref name="pattern"/> ("$" or "$:pattern" for the listing) without
    /// its two address bytes, which come out in <paramref name="loadAddress"/>; null when there is no such file (the status says
    /// why).</summary>
    public byte[]? LoadFile(string pattern, out ushort loadAddress)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        loadAddress = 0;
        var data = ReadForOpen(CbmDisk.Petscii(pattern), 0);
        if (data == null || data.Length < 2) return null;
        loadAddress = (ushort)(data[0] | data[1] << 8);
        return data[2..];
    }

    /// <summary>SAVE without the bus: writes a PRG file; <paramref name="data"/> starts with its two load address bytes, as the
    /// KERNAL sends them. "@0:name" replaces an existing file. False when it failed (the status says why).</summary>
    public bool SaveFile(string name, ReadOnlySpan<byte> data)
    {
        ArgumentNullException.ThrowIfNull(name);
        var n = CbmDisk.Petscii(name);
        bool replace = n.Length > 0 && n[0] == '@';
        var st = _disk == null ? new CbmStatus(74) : _disk.WriteFile(CbmDisk.StripDrive(replace ? n.AsSpan(1) : n), CbmFileType.Prg, data, replace);
        SetStatus(st);
        return st.IsOk;
    }

    /// <summary>The "$" listing as the drive sends it (a BASIC program with its load address 0401h first); an empty array without a
    /// disk.</summary>
    public byte[] DirectoryListing()
    {
        if (_disk == null) { SetStatus(new CbmStatus(74)); return []; }
        SetStatus(CbmStatus.Ok);
        return _disk.Listing();
    }

    /// <summary>The bytes a read channel gets for an OPEN of <paramref name="name"/>: the listing for "$", a file's bytes, or null
    /// with the status set (62, FILE NOT FOUND; 74, DRIVE NOT READY).</summary>
    byte[]? ReadForOpen(ReadOnlySpan<byte> name, int channel)
    {
        if (_disk == null) { SetStatus(new CbmStatus(74)); return null; }
        if (!name.IsEmpty && name[0] == '$')
        {
            var p = name[1..];
            int colon = p.IndexOf((byte)':');
            SetStatus(CbmStatus.Ok);
            return _disk.Listing(colon >= 0 ? p[(colon + 1)..] : default);
        }
        ParseName(name, out var file, out var type, out _, out _);
        if (file.IsEmpty) { SetStatus(new CbmStatus(34)); return null; }
        var e = _disk.Find(file, channel == 0 ? null : type);
        if (e == null) { SetStatus(new CbmStatus(62)); return null; }
        var data = _disk.ReadFile(e, out var st);
        SetStatus(st);
        return data;
    }

    /// <summary>Splits "@0:NAME,S,W" into the name, the type (P, S, U, L or none), the mode letter (R by default) and the replace
    /// flag.</summary>
    static void ParseName(ReadOnlySpan<byte> raw, out ReadOnlySpan<byte> name, out CbmFileType? type, out byte mode, out bool replace)
    {
        replace = !raw.IsEmpty && raw[0] == '@';
        if (replace) raw = raw[1..];
        raw = CbmDisk.StripDrive(raw);
        type = null; mode = (byte)'R';
        int comma = raw.IndexOf((byte)',');
        name = comma < 0 ? raw : raw[..comma];
        while (comma >= 0)
        {
            raw = raw[(comma + 1)..];
            comma = raw.IndexOf((byte)',');
            var part = comma < 0 ? raw : raw[..comma];
            if (part.IsEmpty) continue;
            switch (part[0])
            {
                case (byte)'P': type = CbmFileType.Prg; break;
                case (byte)'S': type = CbmFileType.Seq; break;
                case (byte)'U': type = CbmFileType.Usr; break;
                case (byte)'L': type = CbmFileType.Rel; break;
                case (byte)'R' or (byte)'W' or (byte)'A' or (byte)'M': mode = part[0]; break;
            }
        }
    }

    // ---------------------------------------------------------------- channels

    /// <summary>OPEN on a channel with a name (after the computer's UNLISTEN).</summary>
    void OpenChannel(int ch, ReadOnlySpan<byte> name)
    {
        if (ch == 15) { Command(name); return; }
        CloseChannel(ch, false);
        if (name.IsEmpty) { SetStatus(new CbmStatus(34)); return; }
        if (name[0] == '#')
        {
            // a direct-access buffer: block commands (U1 / U2 / B-P) fill and write it
            _mode[ch] = Buffer; _data[ch] = new byte[256]; _length[ch] = 256; _position[ch] = 0;
            SetStatus(CbmStatus.Ok);
            return;
        }
        ParseName(name, out var file, out var type, out byte mode, out bool replace);
        bool write = ch == 1 || mode == 'W';
        if (!write)
        {
            var data = ReadForOpen(name, ch);
            if (data == null) return;
            _mode[ch] = Reading; _data[ch] = data; _length[ch] = data.Length; _position[ch] = 0;
            return;
        }
        if (_disk == null) { SetStatus(new CbmStatus(74)); return; }
        if (_disk.WriteProtected) { SetStatus(new CbmStatus(26)); return; }
        if (file.IsEmpty) { SetStatus(new CbmStatus(34)); return; }
        if (!replace && _disk.Find(file) != null) { SetStatus(new CbmStatus(63)); return; }
        _mode[ch] = Writing; _data[ch] = new byte[1024]; _length[ch] = 0; _position[ch] = 0;
        _fileName[ch] = file.ToArray();
        _fileType[ch] = (byte)(type ?? (ch == 1 ? CbmFileType.Prg : CbmFileType.Seq));
        _replace[ch] = replace;
        SetStatus(CbmStatus.Ok);
    }

    /// <summary>CLOSE: a write channel's file is written (when <paramref name="commit"/>).</summary>
    void CloseChannel(int ch, bool commit)
    {
        if (ch == 15)
        {
            // closing the command channel closes every file, as on the 1541
            for (int c = 0; c < 15; c++) CloseChannel(c, commit);
            return;
        }
        if (commit && _mode[ch] == Writing && _disk != null && _fileName[ch] is { } name && _data[ch] is { } data)
            SetStatus(_disk.WriteFile(name, (CbmFileType)_fileType[ch], data.AsSpan(0, _length[ch]), _replace[ch]));
        _mode[ch] = Closed; _data[ch] = null; _length[ch] = 0; _position[ch] = 0; _fileName[ch] = null;
    }

    /// <summary>A data byte the computer sent to a channel.</summary>
    void WriteChannel(int ch, byte b)
    {
        if (_mode[ch] == Writing && _data[ch] is { } buf)
        {
            if (_length[ch] == buf.Length)
            {
                if (buf.Length >= 1 << 20) { SetStatus(new CbmStatus(72)); return; }
                Array.Resize(ref buf, buf.Length * 2);
                _data[ch] = buf;
            }
            buf[_length[ch]++] = b;
        }
        else if (_mode[ch] == Buffer && _data[ch] is { } block && _position[ch] < block.Length)
            block[_position[ch]++] = b; // a direct-access buffer
    }

    /// <summary>The next byte a channel sends; false when it has none. <paramref name="last"/> marks the final byte (sent with
    /// EOI). Channel 15 sends the status message, then starts again with "00, OK,00,00".</summary>
    bool PeekChannel(int ch, out byte b, out bool last)
    {
        if (ch == 15 && (_data[15] == null || _position[15] >= _length[15]))
        {
            var msg = new CbmStatus(_statusCode, _statusTrack, _statusSector).ToBytes();
            _data[15] = msg; _length[15] = msg.Length; _position[15] = 0;
            SetStatus(CbmStatus.Ok);
        }
        if ((_mode[ch] == Closed && ch != 15) || _data[ch] is not { } d || _position[ch] >= _length[ch]) { b = 0; last = false; return false; }
        b = d[_position[ch]];
        last = _position[ch] + 1 >= _length[ch];
        return true;
    }

    /// <summary>A command on channel 15 (by OPEN 15,8,15,"..." or PRINT#15): U (reset), the block commands on a direct-access
    /// buffer (U1 / B-R read a sector into it, U2 / B-W write it, B-P set its position), M-R (answers zeros: there is no drive
    /// memory), M-W / M-E (accepted and ignored: no drive code runs here); the disk commands go to <see cref="CbmDisk.Command"/>.</summary>
    void Command(ReadOnlySpan<byte> cmd)
    {
        while (!cmd.IsEmpty && cmd[^1] is 0x0D) cmd = cmd[..^1];
        if (cmd.IsEmpty) return;
        if (cmd[0] == 'U' && cmd.Length >= 2 && cmd[1] is (byte)'I' or (byte)'J' or (byte)':' or (byte)'9')
        {
            for (int c = 0; c < 15; c++) CloseChannel(c, false);
            SetStatus(CbmStatus.Version);
            return;
        }
        if (cmd.StartsWith("M-R"u8))
        {
            int n = cmd.Length >= 6 ? Math.Max((int)cmd[5], 1) : 1;
            var zeros = new byte[n];
            _data[15] = zeros; _length[15] = n; _position[15] = 0;
            return;
        }
        if (cmd.StartsWith("M-W"u8) || cmd.StartsWith("M-E"u8)) { SetStatus(CbmStatus.Ok); return; }
        if (cmd.Length >= 2 && ((cmd[0] == 'U' && cmd[1] is (byte)'1' or (byte)'2' or (byte)'A' or (byte)'B') || (cmd[0] == 'B' && cmd[1] == '-')))
        {
            Block(cmd);
            return;
        }
        if (_disk == null) { SetStatus(new CbmStatus(74)); return; }
        SetStatus(_disk.Command(cmd));
    }

    /// <summary>A command-channel command from the built-in firmware (no bus): the text is converted to PETSCII and run as if
    /// sent to channel 15; the result is in <see cref="Status"/>.</summary>
    public void Command(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        Command(CbmDisk.Petscii(command));
    }

    /// <summary>U1 / B-R ch drive track sector, U2 / B-W, B-P ch position.</summary>
    void Block(ReadOnlySpan<byte> cmd)
    {
        bool read = cmd[0] == 'U' ? cmd[1] is (byte)'1' or (byte)'A' : cmd.Length > 2 && cmd[2] == 'R';
        bool write = cmd[0] == 'U' ? cmd[1] is (byte)'2' or (byte)'B' : cmd.Length > 2 && cmd[2] == 'W';
        bool pointer = cmd[0] == 'B' && cmd.Length > 2 && cmd[2] == 'P';
        Span<int> n = stackalloc int[4];
        int count = 0, v = -1;
        for (int i = 2; i <= cmd.Length && count < 4; i++)
        {
            bool digit = i < cmd.Length && cmd[i] is >= (byte)'0' and <= (byte)'9';
            if (digit) v = (v < 0 ? 0 : v * 10) + (cmd[i] - '0');
            else if (v >= 0) { n[count++] = v; v = -1; }
        }
        int ch = count > 0 ? n[0] & 15 : -1;
        if (ch < 0 || _mode[ch] != Buffer || _data[ch] is not { } buf) { SetStatus(new CbmStatus(70)); return; }
        if (pointer) { _position[ch] = count > 1 ? n[1] & 255 : 0; SetStatus(CbmStatus.Ok); return; }
        if (count < 4) { SetStatus(new CbmStatus(30)); return; }
        if (_disk == null) { SetStatus(new CbmStatus(74)); return; }
        int t = n[2], s = n[3];
        if (_disk.Sector(t, s).IsEmpty) { SetStatus(new CbmStatus(66, t, s)); return; }
        if (read) { _disk.Sector(t, s).CopyTo(buf); _position[ch] = 0; SetStatus(CbmStatus.Ok); }
        else if (write)
        {
            if (_disk.WriteProtected) { SetStatus(new CbmStatus(26, t, s)); return; }
            int o = _disk.Offset(t, s);
            _disk.Image.Write(o, buf);
            SetStatus(CbmStatus.Ok);
        }
        else SetStatus(new CbmStatus(31));
    }
}
