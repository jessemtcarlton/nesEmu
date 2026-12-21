using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace NesCore.Vr;

/// <summary>
/// A Cardboard viewer's lens parameters: the viewer profile its QR code carries (the "CardboardDevice.DeviceParams" protocol
/// buffer of the public Cardboard SDK's cardboard_device.proto), decoded and encoded here without the SDK. Lengths in metres,
/// angles in degrees. Field numbers: 1 vendor, 2 model, 3 screen_to_lens_distance, 4 inter_lens_distance,
/// 5 left_eye_field_of_view_angles (packed floats: left, right, bottom, top), 6 tray_to_lens_distance, 7 distortion_coefficients
/// (packed floats k1, k2, ...), 11 vertical_alignment, 12 primary_button. Immutable.
/// </summary>
public sealed record CardboardParams
{
    /// <summary>Who made the viewer and its name ("" when the profile leaves them out).</summary>
    public string Vendor { get; init; } = "";
    public string Model { get; init; } = "";
    /// <summary>Distance from the screen to the lenses' optical centres.</summary>
    public double ScreenToLens { get; init; } = 0.039;
    /// <summary>Horizontal distance between the lenses' optical centres.</summary>
    public double InterLens { get; init; } = 0.064;
    /// <summary>Distance from the tray (or the top) to the lenses' centres, for <see cref="CardboardAlignment.Bottom"/> / Top.</summary>
    public double TrayToLens { get; init; } = 0.035;
    /// <summary>How far the left eye sees through its lens: left, right, bottom, top (the right eye is its mirror image).</summary>
    public double FovLeft { get; init; } = 60;
    public double FovRight { get; init; } = 60;
    public double FovBottom { get; init; } = 60;
    public double FovTop { get; init; } = 60;
    /// <summary>The lens's radial distortion: a point at tan-angle distance r from the lens centre on the screen is seen at
    /// r (1 + K1 r^2 + K2 r^4) (cardboard_device.proto, field 7).</summary>
    public double K1 { get; init; } = 0.34;
    public double K2 { get; init; } = 0.55;
    public CardboardAlignment Alignment { get; init; } = CardboardAlignment.Bottom;
    /// <summary>The viewer's button (field 12: 0 none, 1 magnet, 2 touch, 3 indirect touch); kept for a round trip.</summary>
    public int PrimaryButton { get; init; } = 1;

    /// <summary>A generic Cardboard v2-style viewer: the defaults above (unverified: the values most v2-style viewers publish;
    /// scan the viewer's QR code or adjust them by hand for yours).</summary>
    public static readonly CardboardParams Default = new() { Vendor = "Generic", Model = "Cardboard v2-style viewer" };

    /// <summary>The original 2014 Cardboard (the SDK's cardboard_v1.h values), which the plain "google.com/cardboard" QR code means.</summary>
    public static readonly CardboardParams CardboardV1 = new()
    {
        Vendor = "Google, Inc.", Model = "Cardboard v1", InterLens = 0.06, ScreenToLens = 0.042, TrayToLens = 0.035,
        FovLeft = 40, FovRight = 40, FovBottom = 40, FovTop = 40, K1 = 0.441, K2 = 0.156, Alignment = CardboardAlignment.Bottom,
    };

    /// <summary>Largest profile accepted (real ones are under 100 bytes).</summary>
    public const int MaxBytes = 4096;

    /// <summary>
    /// Decodes a serialized DeviceParams. Unknown fields are skipped (wire types 0, 1, 2 and 5); a value out of range (negative
    /// distances, angles outside 1-89 degrees, coefficients beyond +-10) or a field that runs past the end throws
    /// <see cref="InvalidDataException"/>. Fields the profile leaves out keep <see cref="Default"/>'s values.
    /// </summary>
    public static CardboardParams Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length > MaxBytes) throw new InvalidDataException("The viewer profile is too large.");
        var p = Default with { Vendor = "", Model = "" };
        int pos = 0;
        while (pos < data.Length)
        {
            ulong key = ReadVarint(data, ref pos);
            int field = (int)Math.Min(key >> 3, int.MaxValue), wire = (int)(key & 7);
            switch (wire)
            {
                case 0:
                {
                    ulong v = ReadVarint(data, ref pos);
                    if (field == 11) p = p with { Alignment = v <= 2 ? (CardboardAlignment)(int)v : throw Bad("vertical alignment") };
                    else if (field == 12) p = p with { PrimaryButton = v <= 3 ? (int)v : throw Bad("primary button") };
                    break;
                }
                case 1:
                    Need(data, pos, 8);
                    pos += 8;
                    break;
                case 5:
                {
                    Need(data, pos, 4);
                    float f = BinaryPrimitives.ReadSingleLittleEndian(data[pos..]);
                    pos += 4;
                    p = field switch
                    {
                        3 => p with { ScreenToLens = Length(f, "screen to lens distance") },
                        4 => p with { InterLens = Length(f, "inter-lens distance") },
                        6 => p with { TrayToLens = Length(f, "tray to lens distance") },
                        5 => p with { FovLeft = Angle(f) }, // an unpacked repeated float: the first one
                        7 => p with { K1 = Coefficient(f) },
                        _ => p,
                    };
                    break;
                }
                case 2:
                {
                    ulong len = ReadVarint(data, ref pos);
                    if (len > (ulong)(data.Length - pos)) throw Bad("field length");
                    var body = data.Slice(pos, (int)len);
                    pos += (int)len;
                    switch (field)
                    {
                        case 1: p = p with { Vendor = Text(body) }; break;
                        case 2: p = p with { Model = Text(body) }; break;
                        case 5:
                        {
                            if (body.Length % 4 != 0 || body.Length < 16) throw Bad("field of view");
                            p = p with
                            {
                                FovLeft = Angle(Float(body, 0)), FovRight = Angle(Float(body, 1)),
                                FovBottom = Angle(Float(body, 2)), FovTop = Angle(Float(body, 3)),
                            };
                            break;
                        }
                        case 7:
                        {
                            if (body.Length % 4 != 0) throw Bad("distortion coefficients");
                            int n = body.Length / 4;
                            p = p with { K1 = n > 0 ? Coefficient(Float(body, 0)) : 0, K2 = n > 1 ? Coefficient(Float(body, 1)) : 0 };
                            break;
                        }
                    }
                    break;
                }
                default:
                    throw Bad("wire type " + wire.ToString(CultureInfo.InvariantCulture));
            }
        }
        return p;
    }

    /// <summary>The profile as a serialized DeviceParams (what <see cref="Decode"/> reads back to the same values).</summary>
    public byte[] Encode()
    {
        var o = new List<byte>(96);
        void Key(int field, int wire) => Varint(o, (ulong)(field << 3 | wire));
        void Str(int field, string s)
        {
            if (s.Length == 0) return;
            byte[] b = Encoding.UTF8.GetBytes(s);
            Key(field, 2); Varint(o, (ulong)b.Length); o.AddRange(b);
        }
        void F32(int field, double v) { Key(field, 5); Put(o, (float)v); }
        void Packed(int field, params double[] v)
        {
            Key(field, 2); Varint(o, (ulong)(v.Length * 4));
            foreach (double d in v) Put(o, (float)d);
        }
        Str(1, Vendor);
        Str(2, Model);
        F32(3, ScreenToLens);
        F32(4, InterLens);
        Packed(5, FovLeft, FovRight, FovBottom, FovTop);
        F32(6, TrayToLens);
        Packed(7, K1, K2);
        if (Alignment != CardboardAlignment.Bottom) { Key(11, 0); Varint(o, (ulong)Alignment); }
        Key(12, 0); Varint(o, (ulong)PrimaryButton);
        return o.ToArray();
    }

    /// <summary>
    /// Reads a viewer QR code's text: "https://google.com/cardboard/cfg?p=..." carries the profile, base64url without padding
    /// (the Cardboard SDK's QR code readers); "google.com/cardboard" alone is the original viewer; any other http(s) URL may be a
    /// short link to one of those. <paramref name="result"/> is set for <see cref="CardboardUrlKind.Params"/> and
    /// <see cref="CardboardUrlKind.CardboardV1"/>. A malformed profile throws <see cref="InvalidDataException"/>.
    /// </summary>
    public static CardboardUrlKind FromUrl(string text, out CardboardParams? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(text)) return CardboardUrlKind.NotCardboard;
        string t = text.Trim();
        if (!t.Contains("://", StringComparison.Ordinal)) t = "https://" + t;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return CardboardUrlKind.NotCardboard;
        string host = uri.Host.ToLowerInvariant();
        if (t.Any(char.IsWhiteSpace) || uri.UserInfo.Length > 0 || !host.Contains('.', StringComparison.Ordinal)) return CardboardUrlKind.NotCardboard;
        bool google = host is "google.com" or "www.google.com";
        string path = uri.AbsolutePath.TrimEnd('/');
        if (QueryValue(uri.Query, "p") is { } p && (google || path.EndsWith("/cardboard/cfg", StringComparison.OrdinalIgnoreCase)))
        {
            result = Decode(FromBase64Url(p));
            return CardboardUrlKind.Params;
        }
        if (google && path.Equals("/cardboard", StringComparison.OrdinalIgnoreCase)) { result = CardboardV1; return CardboardUrlKind.CardboardV1; }
        return CardboardUrlKind.NeedsFetch;
    }

    /// <summary>The profile URL a viewer QR code of these parameters carries.</summary>
    public string ToUrl() => "https://google.com/cardboard/cfg?p=" + ToBase64Url(Encode());

    /// <summary>The profile as base64url without padding (the URL's p parameter; also how the apps store it).</summary>
    public string ToBase64Url() => ToBase64Url(Encode());

    /// <summary>Decodes base64url, with or without padding (FormatException turned into <see cref="InvalidDataException"/>).</summary>
    public static byte[] FromBase64Url(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.Length > MaxBytes * 2) throw new InvalidDataException("The viewer profile is too large.");
        var b = new StringBuilder(s.Length + 3);
        foreach (char c in s)
        {
            if (c is '-' ) b.Append('+');
            else if (c is '_') b.Append('/');
            else if (c is '=' or ' ' or '\r' or '\n') continue;
            else b.Append(c);
        }
        while (b.Length % 4 != 0) b.Append('=');
        try { return Convert.FromBase64String(b.ToString()); }
        catch (FormatException) { throw new InvalidDataException("The viewer profile in the QR code is not valid base64."); }
    }

    static string ToBase64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static string? QueryValue(string query, string name)
    {
        foreach (string part in query.TrimStart('?').Split('&'))
        {
            int eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0 && part[..eq] == name) return Uri.UnescapeDataString(part[(eq + 1)..]);
        }
        return null;
    }

    static ulong ReadVarint(ReadOnlySpan<byte> d, ref int pos)
    {
        ulong v = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            if (pos >= d.Length) throw Bad("truncated number");
            byte b = d[pos++];
            v |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return v;
        }
        throw Bad("number too long");
    }

    static void Varint(List<byte> o, ulong v)
    {
        while (v >= 0x80) { o.Add((byte)(v | 0x80)); v >>= 7; }
        o.Add((byte)v);
    }

    static void Put(List<byte> o, float f)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(b, f);
        foreach (byte x in b) o.Add(x);
    }

    static void Need(ReadOnlySpan<byte> d, int pos, int n) { if (d.Length - pos < n) throw Bad("truncated field"); }
    static float Float(ReadOnlySpan<byte> b, int i) => BinaryPrimitives.ReadSingleLittleEndian(b[(i * 4)..]);
    static string Text(ReadOnlySpan<byte> b) => b.Length <= 256 ? Encoding.UTF8.GetString(b) : throw Bad("name too long");

    static double Length(float f, string what) =>
        float.IsFinite(f) && f > 0 && f < 1 ? Math.Round(f, 5) : throw Bad(what);
    static double Angle(float f) => float.IsFinite(f) && f >= 1 && f <= 89 ? Math.Round(f, 3) : throw Bad("field of view");
    static double Coefficient(float f) => float.IsFinite(f) && Math.Abs(f) <= 10 ? Math.Round(f, 5) : throw Bad("distortion coefficient");

    static InvalidDataException Bad(string what) => new("The viewer profile is damaged (" + what + ").");
}
