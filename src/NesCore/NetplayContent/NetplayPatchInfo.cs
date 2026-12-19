namespace NesCore.NetplayContent;

/// <summary>The patch a netplay host plays with (part of <see cref="NetplayGameOffer"/>): name, format, size and SHA-256.</summary>
public sealed class NetplayPatchInfo
{
    /// <summary>File name, no folders (<see cref="NetplayGameOffer.SafeFileName"/>).</summary>
    public string Name = "";
    /// <summary>"IPS", "UPS" or "BPS".</summary>
    public string Format = "";
    public int Size;
    public byte[] Sha256 = new byte[32];

    /// <summary>The patch format from its first bytes ("PATCH", "UPS1", "BPS1"), or "" when it is none of them.</summary>
    public static string FormatOf(ReadOnlySpan<byte> patch) =>
        patch.StartsWith("PATCH"u8) ? "IPS" : patch.StartsWith("UPS1"u8) ? "UPS" : patch.StartsWith("BPS1"u8) ? "BPS" : "";

    /// <summary>The extension that goes with <see cref="Format"/> (".ips" when unknown).</summary>
    public string Extension => Format switch { "UPS" => ".ups", "BPS" => ".bps", _ => ".ips" };
}
