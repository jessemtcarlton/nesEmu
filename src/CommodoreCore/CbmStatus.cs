using System.Globalization;

namespace CommodoreCore;

/// <summary>
/// The drive's error channel (secondary address 15): a code, its text and the track and sector it concerns, read as
/// "62,FILE NOT FOUND,00,00". The codes and texts are the ones the 1541 user's manual lists; 73, the message after power on or
/// a reset, names the drive, and BeamRacer's virtual drive words it as its own.
/// </summary>
public readonly record struct CbmStatus(int Code, int Track = 0, int Sector = 0)
{
    public static readonly CbmStatus Ok = new(0);
    /// <summary>The power-on / reset message of the virtual drive.</summary>
    public static readonly CbmStatus Version = new(73);

    /// <summary>The power-on text of the virtual drive (code 73).</summary>
    public const string VersionText = "BEAMRACER VIRTUAL DOS";

    /// <summary>The text of an error code.</summary>
    public static string Text(int code) => code switch
    {
        0 => " OK",
        1 => " FILES SCRATCHED",
        20 or 21 or 22 or 23 or 24 or 27 => "READ ERROR",
        25 or 28 => "WRITE ERROR",
        26 => "WRITE PROTECT ON",
        29 => "DISK ID MISMATCH",
        30 or 31 or 32 or 33 or 34 => "SYNTAX ERROR",
        39 => "FILE NOT FOUND",
        50 => "RECORD NOT PRESENT",
        51 => "OVERFLOW IN RECORD",
        52 => "FILE TOO LARGE",
        60 => "WRITE FILE OPEN",
        61 => "FILE NOT OPEN",
        62 => "FILE NOT FOUND",
        63 => "FILE EXISTS",
        64 => "FILE TYPE MISMATCH",
        65 => "NO BLOCK",
        66 or 67 => "ILLEGAL TRACK AND SECTOR",
        70 => "NO CHANNEL",
        71 => "DIR ERROR",
        72 => "DISK FULL",
        73 => VersionText,
        74 => "DRIVE NOT READY",
        _ => "ERROR",
    };

    /// <summary>The message as the error channel sends it (without the closing carriage return).</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Code:D2},{Text(Code)},{Track:D2},{Sector:D2}");

    /// <summary>The message as PETSCII bytes ending with a carriage return, the way the drive sends it.</summary>
    public byte[] ToBytes()
    {
        string s = ToString();
        var b = new byte[s.Length + 1];
        for (int i = 0; i < s.Length; i++) b[i] = (byte)s[i];
        b[^1] = 0x0D;
        return b;
    }

    /// <summary>The code is not an error (00, 01 or 73).</summary>
    public bool IsOk => Code is 0 or 1 or 73;
}
