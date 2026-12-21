namespace CommodoreCore;

// The command channel's disk commands (scratch, rename, copy, new, validate, initialize) and the "$" listing.
public sealed partial class CbmDisk
{
    /// <summary>Runs a command-channel command that works on the disk: I (initialize), V (validate), S0:names (scratch),
    /// R0:new=old (rename), C0:new=old (copy one file), N0:name,id (format; without the ID only the directory and BAM are
    /// cleared). Anything else is 31, SYNTAX ERROR (the drive itself handles U and M commands).</summary>
    public CbmStatus Command(ReadOnlySpan<byte> command)
    {
        while (!command.IsEmpty && command[^1] is 0x0D or 0x20) command = command[..^1];
        if (command.IsEmpty) return CbmStatus.Ok;
        int colon = command.IndexOf((byte)':');
        var arg = colon >= 0 ? command[(colon + 1)..] : default;
        switch (command[0])
        {
            case (byte)'I': return CbmStatus.Ok;
            case (byte)'V': return Validate();
            case (byte)'S':
            {
                if (colon < 0) return new CbmStatus(34);
                int total = 0;
                foreach (var range in arg.Split((byte)','))
                {
                    var st = Scratch(StripDrive(arg[range]), out int n);
                    if (!st.IsOk) return st;
                    total += n;
                }
                return new CbmStatus(1, total);
            }
            case (byte)'R' or (byte)'C':
            {
                int eq = arg.IndexOf((byte)'=');
                if (colon < 0 || eq < 0) return new CbmStatus(34);
                var to = arg[..eq];
                var from = StripDrive(arg[(eq + 1)..]);
                return command[0] == 'R' ? Rename(to, from) : Copy(to, from);
            }
            case (byte)'N':
            {
                if (colon < 0) return new CbmStatus(34);
                int comma = arg.IndexOf((byte)',');
                return comma < 0 ? Format(arg, default, false) : Format(arg[..comma], arg[(comma + 1)..], true);
            }
            default: return new CbmStatus(31);
        }
    }

    /// <summary>Scratches the closed, unlocked files matching <paramref name="pattern"/>: their blocks go back to the BAM and
    /// their entries' type bytes become 0.</summary>
    public CbmStatus Scratch(ReadOnlySpan<byte> pattern, out int count)
    {
        count = 0;
        if (WriteProtected) return new CbmStatus(26);
        pattern = StripDrive(pattern);
        var bam = Sector(DirTrack, 0).ToArray();
        foreach (var e in Directory())
        {
            if (e.Locked || !Match(e.Name, pattern)) continue;
            if (e.Closed) foreach (var (t, s) in Chain(e.Track, e.Sector)) BamSet(bam, t, s, true);
            var dir = Sector(e.DirTrack, e.DirSector).ToArray();
            dir[e.Slot * 32 + 2] = 0;
            Put(e.DirTrack, e.DirSector, dir);
            count++;
        }
        Put(DirTrack, 0, bam);
        return CbmStatus.Ok;
    }

    /// <summary>Renames a file (63 when the new name exists, 62 when the old one does not).</summary>
    public CbmStatus Rename(ReadOnlySpan<byte> newName, ReadOnlySpan<byte> oldName)
    {
        newName = StripDrive(newName);
        if (newName.IsEmpty || newName.Length > 16) return new CbmStatus(33);
        if (WriteProtected) return new CbmStatus(26);
        if (Find(newName) is not null) return new CbmStatus(63);
        if (Find(oldName) is not { } e) return new CbmStatus(62);
        var dir = Sector(e.DirTrack, e.DirSector).ToArray();
        var n = dir.AsSpan(e.Slot * 32 + 5, 16);
        n.Fill(0xA0);
        newName.CopyTo(n);
        Put(e.DirTrack, e.DirSector, dir);
        return CbmStatus.Ok;
    }

    CbmStatus Copy(ReadOnlySpan<byte> newName, ReadOnlySpan<byte> oldName)
    {
        if (Find(oldName) is not { } e) return new CbmStatus(62);
        var data = ReadFile(e, out var st);
        return data == null ? st : WriteFile(newName, e.Type, data);
    }

    /// <summary>Formats the disk: a new BAM (every block free but the BAM and the first directory sector), an empty directory,
    /// the name and ID. A full format (<paramref name="full"/>, "N0:name,id") also clears every sector; a short one ("N0:name")
    /// keeps the old ID and the data.</summary>
    public CbmStatus Format(ReadOnlySpan<byte> name, ReadOnlySpan<byte> id, bool full)
    {
        if (WriteProtected) return new CbmStatus(26);
        if (name.Length > 16) name = name[..16];
        Span<byte> oldId = stackalloc byte[2];
        DiskId.CopyTo(oldId);
        if (full)
        {
            var zero = new byte[256];
            for (int t = 1; t <= Tracks; t++)
                for (int s = 0; s < D64Format.SectorsPerTrack(t); s++) Put(t, s, zero);
        }
        Put(DirTrack, 0, NewBam(name, full ? id : oldId));
        var dir = new byte[256];
        dir[1] = 0xFF;
        Put(DirTrack, 1, dir);
        return CbmStatus.Ok;
    }

    static byte[] NewBam(ReadOnlySpan<byte> name, ReadOnlySpan<byte> id)
    {
        var bam = new byte[256];
        bam[0] = DirTrack; bam[1] = 1; bam[2] = 0x41;
        for (int t = 1; t <= BamTracks; t++)
            for (int s = 0; s < D64Format.SectorsPerTrack(t); s++) BamSet(bam, t, s, true);
        BamSet(bam, DirTrack, 0, false);
        BamSet(bam, DirTrack, 1, false);
        bam.AsSpan(0x90, 0x1B).Fill(0xA0);
        name[..Math.Min(16, name.Length)].CopyTo(bam.AsSpan(0x90));
        bam[0xA2] = id.Length > 0 ? id[0] : (byte)0x20;
        bam[0xA3] = id.Length > 1 ? id[1] : (byte)0x20;
        bam[0xA5] = (byte)'2'; bam[0xA6] = (byte)'A';
        return bam;
    }

    /// <summary>A freshly formatted D64 image (for new disks and tests).</summary>
    public static byte[] Blank(string name, string id, int tracks = 35)
    {
        if (tracks is not (35 or 40 or 42)) throw new ArgumentOutOfRangeException(nameof(tracks));
        var d64 = new byte[D64Format.SectorCount(tracks) * D64Format.SectorSize];
        NewBam(Petscii(name), Petscii(id)).CopyTo(d64, D64Format.Offset(DirTrack, 0));
        d64[D64Format.Offset(DirTrack, 1) + 1] = 0xFF;
        return d64;
    }

    /// <summary>Validate ("V"): rebuilds the BAM from the directory and the chains of the closed files; unclosed files are
    /// removed from the directory, as the DOS does.</summary>
    public CbmStatus Validate()
    {
        if (WriteProtected) return new CbmStatus(26);
        var old = Sector(DirTrack, 0);
        var bam = NewBam(old.Slice(0x90, 16), old.Slice(0xA2, 2));
        old.Slice(0x90, 0x1B).CopyTo(bam.AsSpan(0x90));
        foreach (var (t, s) in DirSectors()) BamSet(bam, t, s, false);
        foreach (var e in Directory())
        {
            if (!e.Closed)
            {
                var dir = Sector(e.DirTrack, e.DirSector).ToArray();
                dir[e.Slot * 32 + 2] = 0;
                Put(e.DirTrack, e.DirSector, dir);
                continue;
            }
            foreach (var (t, s) in Chain(e.Track, e.Sector)) BamSet(bam, t, s, false);
        }
        Put(DirTrack, 0, bam);
        return CbmStatus.Ok;
    }

    // ---------------------------------------------------------------- listing

    /// <summary>
    /// The directory as the drive sends it for LOAD"$",8: a BASIC program loaded at 0401h (the two address bytes first). The
    /// first line is the header (line number 0, reverse on, the quoted disk name, the ID and DOS type); then a line per file
    /// whose line number is its size in blocks, with the quoted name, "*" for an unclosed file, the type and "&lt;" when locked;
    /// the last line is the free block count and "BLOCKS FREE.". Lines are padded to 32 bytes like the drive's; the line links
    /// are real addresses from 0401h.
    /// </summary>
    public byte[] Listing(ReadOnlySpan<byte> pattern = default)
    {
        if (pattern.IsEmpty) pattern = "*"u8;
        var o = new List<byte> { 0x01, 0x04 };
        var line = new List<byte>(32);
        var bam = Sector(DirTrack, 0);
        line.Add(0x12); line.Add((byte)'"');
        for (int i = 0; i < 16; i++) line.Add(Shown(bam[0x90 + i]));
        line.Add((byte)'"'); line.Add((byte)' ');
        for (int i = 0; i < 5; i++) line.Add(Shown(bam[0xA2 + i]));
        AddLine(o, 0, line);
        foreach (var e in Directory())
        {
            if (!Match(e.Name, pattern)) continue;
            line.Clear();
            int pad = e.Blocks < 10 ? 3 : e.Blocks < 100 ? 2 : 1;
            for (int i = 0; i < pad; i++) line.Add((byte)' ');
            var n = e.TrimmedName;
            line.Add((byte)'"');
            foreach (byte b in n) line.Add(b);
            line.Add((byte)'"');
            for (int i = n.Length; i < 16; i++) line.Add((byte)' ');
            line.Add(e.Closed ? (byte)' ' : (byte)'*');
            foreach (char c in TypeName(e.Type)) line.Add((byte)c);
            line.Add(e.Locked ? (byte)'<' : (byte)' ');
            while (line.Count < 27) line.Add((byte)' ');
            AddLine(o, e.Blocks, line);
        }
        line.Clear();
        foreach (char c in "BLOCKS FREE.") line.Add((byte)c);
        while (line.Count < 25) line.Add((byte)' ');
        AddLine(o, BlocksFree, line);
        o.Add(0); o.Add(0);
        return [.. o];
    }

    static byte Shown(byte b) => b == 0xA0 ? (byte)0x20 : b;

    static void AddLine(List<byte> o, int number, List<byte> text)
    {
        // o[0..1] is the load address; a line at offset k (from the address bytes) is at 0401h + k - 2
        int next = 0x0401 + (o.Count - 2) + 4 + text.Count + 1;
        o.Add((byte)next); o.Add((byte)(next >> 8));
        o.Add((byte)number); o.Add((byte)(number >> 8));
        o.AddRange(text);
        o.Add(0);
    }

    /// <summary>The listing's three-letter type.</summary>
    public static string TypeName(CbmFileType type) => type switch
    {
        CbmFileType.Del => "DEL",
        CbmFileType.Seq => "SEQ",
        CbmFileType.Prg => "PRG",
        CbmFileType.Usr => "USR",
        CbmFileType.Rel => "REL",
        _ => "???",
    };
}
