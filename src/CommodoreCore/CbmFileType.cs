namespace CommodoreCore;

/// <summary>The file types of CBM DOS (the low 3 bits of a directory entry's type byte).</summary>
public enum CbmFileType : byte
{
    /// <summary>Deleted (or a scratched entry when the type byte is 0).</summary>
    Del = 0,
    /// <summary>Sequential data file.</summary>
    Seq = 1,
    /// <summary>Program: its first two bytes are the load address.</summary>
    Prg = 2,
    /// <summary>User file (sequential, the program's own meaning).</summary>
    Usr = 3,
    /// <summary>Relative (record) file.</summary>
    Rel = 4,
}
