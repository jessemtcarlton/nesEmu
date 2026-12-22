namespace NesCore.Media;

/// <summary>One metadata entry of a CHD: its four-character tag (a CD's track entries are "CHT2"), flags (bit 0: the entry is part
/// of the CHD's overall SHA-1) and data.</summary>
public sealed record ChdMetadata(string Tag, byte Flags, byte[] Data)
{
    /// <summary>The data as text without its terminating zero (the CD track entries are text).</summary>
    public string Text => System.Text.Encoding.ASCII.GetString(Data).TrimEnd('\0');
}
