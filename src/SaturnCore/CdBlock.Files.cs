using NesCore.Media;

namespace SaturnCore;

/// <summary>
/// The CD block's file system commands (70h-75h): the block reads the disc's ISO 9660 directories itself and gives the host
/// file numbers, so a program can read a file by number without parsing the disc. What the commands do is from Sega's CD
/// Communication Interface manual (ST-162, chapters 6 and 8); which register holds which parameter is from public community
/// descriptions (unverified), as the BIOS's boot shows it uses them (docs/cleanroom/SATURN.md).
/// <list type="bullet">
/// <item>File numbers count the records of the current directory from 0 ("." the directory itself, 1 ".." its parent, then
/// the files in the order the directory holds them); FFFFFFh names the root.</item>
/// <item>Change directory (70h) and read directory (71h) take a filter in CR3's high byte and a file number in the rest of
/// CR3 and CR4; the held files (the scope) are up to 254 records from the number read directory gives, from 2 (the first
/// file) for change directory; self and parent are always held besides.</item>
/// <item>Get file system scope (72h) answers with the number of files held, self and parent not counted (CR2), the end of the
/// directory (CR3 bit 8) and the first file number held (CR3 low byte, CR4).</item>
/// <item>Get file information (73h) puts 12 bytes a file on the data port: the FAD and the size (long words), the unit and
/// gap sizes of an interleaved file, the file number and the attribute (ISO 9660's flags: 02h a directory); FFFFFFh gives
/// every file of the scope.</item>
/// <item>Read file (74h) plays the file from a sector offset (CR1 low byte, CR2) through the filter (CR3 high byte); EFLS
/// is set when its last sector is read. Abort (75h) stops it.</item>
/// </list>
/// The directory is read again from the disc when it is needed, so only its place is saved.
/// </summary>
public sealed partial class CdBlock
{
    /// <summary>The current directory's first FAD and its size in bytes (0: none read yet), and the first file of the scope.</summary>
    public int DirFad, DirBytes, ScopeFirst;
    /// <summary>A read file command is playing its file (EFLS comes at its end).</summary>
    public bool FileReading;

    const int ScopeFiles = 254, MaxDirFiles = 8192;

    // the current directory's records (rebuilt from DirFad / DirBytes)
    [NonState] readonly int[] _fileFad = new int[MaxDirFiles], _fileSize = new int[MaxDirFiles];
    [NonState] readonly byte[] _fileUnit = new byte[MaxDirFiles], _fileGap = new byte[MaxDirFiles], _fileNumber = new byte[MaxDirFiles],
        _fileAttr = new byte[MaxDirFiles];
    [NonState] int _files = -1, _filesFad = -1, _filesBytes = -1;
    [NonState] CdImage? _filesDisc;
    [NonState] int _rootFad, _rootBytes;

    void ResetFiles()
    {
        DirFad = DirBytes = ScopeFirst = 0;
        FileReading = false;
        _files = -1;
        _filesDisc = null;
    }

    /// <summary>The root directory from the primary volume descriptor (the data track's 16th sector); false without one.</summary>
    bool FindRoot()
    {
        if (Disc?.FirstDataTrack is not { } t) return false;
        Span<byte> pvd = stackalloc byte[2048];
        if (!Disc.ReadUser(t.Start + 16, pvd) || pvd[0] != 1 || !pvd[1..6].SequenceEqual("CD001"u8)) return false;
        var root = pvd.Slice(156, 34);
        _rootFad = (int)Le32(root[2..]) + 150;
        _rootBytes = (int)Math.Min(Le32(root[10..]), 1u << 24);
        return true;
    }

    static uint Le32(ReadOnlySpan<byte> b) => (uint)(b[0] | b[1] << 8 | b[2] << 16 | b[3] << 24);

    /// <summary>Reads the current directory's records into the cache (when the directory or the disc changed).</summary>
    void LoadDirectory()
    {
        if (_files >= 0 && _filesFad == DirFad && _filesBytes == DirBytes && ReferenceEquals(_filesDisc, Disc)) return;
        _files = 0;
        _filesFad = DirFad;
        _filesBytes = DirBytes;
        _filesDisc = Disc;
        if (Disc == null || DirBytes <= 0) return;
        Span<byte> sector = stackalloc byte[2048];
        int sectors = (DirBytes + 2047) / 2048;
        for (int s = 0; s < sectors && _files < MaxDirFiles; s++)
        {
            if (!Disc.ReadUser(DirFad - 150 + s, sector)) break;
            int pos = 0;
            while (pos < 2048 - 33 && _files < MaxDirFiles)
            {
                int len = sector[pos];
                if (len == 0) break; // the rest of this sector is empty; records go on in the next
                if (len < 34 || pos + len > 2048) break;
                var r = sector.Slice(pos, len);
                int n = _files++;
                _fileFad[n] = (int)Math.Min(Le32(r[2..]), 0x7FFFFFu - 150) + 150;
                _fileSize[n] = (int)Math.Min(Le32(r[10..]), int.MaxValue);
                _fileAttr[n] = (byte)(r[25] & 0x02);
                _fileUnit[n] = r[26];
                _fileGap[n] = r[27];
                _fileNumber[n] = 0;
                pos += len;
            }
        }
    }

    int FileId() => (Cr[2] & 0xFF) << 16 | Cr[3];

    void ChangeDirectory(bool readOnly)
    {
        int id = FileId();
        FileReading = false;
        if (Disc == null || (DirBytes == 0 && !FindRoot())) { RejectCommand(); return; }
        if (DirBytes == 0) { DirFad = _rootFad; DirBytes = _rootBytes; }
        if (readOnly)
        {
            ScopeFirst = id == 0xFFFFFF ? 2 : Math.Max(id, 2);
        }
        else
        {
            if (id == 0xFFFFFF)
            {
                FindRoot();
                DirFad = _rootFad;
                DirBytes = _rootBytes;
            }
            else
            {
                LoadDirectory();
                if (id >= _files || (_fileAttr[id] & 0x02) == 0) { RejectCommand(); return; }
                DirFad = _fileFad[id];
                DirBytes = _fileSize[id];
            }
            ScopeFirst = 2;
        }
        LoadDirectory();
        StandardReport();
        Flag(Efls);
    }

    void FileScope()
    {
        LoadDirectory();
        int n = Math.Clamp(_files - ScopeFirst, 0, ScopeFiles);
        bool end = ScopeFirst + n >= _files;
        Respond(Status << 8, n, (end ? 0x100 : 0) | (ScopeFirst >> 16 & 0xFF), ScopeFirst & 0xFFFF);
    }

    void FileInfo()
    {
        LoadDirectory();
        int id = FileId();
        int first = id, count = 1;
        if (id == 0xFFFFFF) { first = ScopeFirst; count = Math.Clamp(_files - ScopeFirst, 0, ScopeFiles); }
        else if (id >= _files) { RejectCommand(); return; }
        int w = 0;
        for (int i = first; i < first + count; i++)
        {
            _xfer[w++] = (ushort)(_fileFad[i] >> 16); _xfer[w++] = (ushort)_fileFad[i];
            _xfer[w++] = (ushort)(_fileSize[i] >> 16); _xfer[w++] = (ushort)_fileSize[i];
            _xfer[w++] = (ushort)(_fileUnit[i] << 8 | _fileGap[i]);
            _xfer[w++] = (ushort)(_fileNumber[i] << 8 | _fileAttr[i]);
        }
        XferLength = w;
        XferPos = 0;
        XferDeletePart = -1;
        Respond(Status << 8, w, 0, 0);
        // only DRDY: EFLS belongs to the file access (a read file in progress must not look ended: the BIOS's load of
        // a first file bigger than the buffer stopped at 200 sectors when it did)
        Flag(Drdy);
    }

    void ReadFile()
    {
        LoadDirectory();
        int id = FileId(), offset = (Cr[0] & 0xFF) << 16 | Cr[1], filter = Cr[2] >> 8;
        if (Disc == null || id >= _files || filter >= Filters) { RejectCommand(); return; }
        int sectors = (int)(((long)_fileSize[id] + 2047) / 2048);
        // the file system sets the filter up itself: the file's FAD range, its true output to the partition of the same
        // number (emptied first), its input to the drive (ST-162 6.2.3)
        Delete(filter, 0, PartCount[filter]);
        FilterFad[filter] = _fileFad[id];
        FilterRange[filter] = sectors;
        FilterMode[filter] = 0x40;
        FilterTrue[filter] = (byte)filter;
        FilterFalse[filter] = 0xFF;
        CdConnection = filter;
        PlayStart = _fileFad[id] + Math.Min(offset, sectors);
        PlayEnd = _fileFad[id] + sectors;
        Fad = PlayStart;
        RepeatMax = 0;
        Repeat = 0;
        FileReading = true;
        Playing = PlayStart < PlayEnd;
        Status = StatusSeek;
        _nextSector = _m.Now + _m.ClockHz / 100;
        Hirq &= unchecked((ushort)~Efls);
        StandardReport();
        if (!Playing) { FileReading = false; Status = StatusPause; Flag(Efls); }
    }
}
