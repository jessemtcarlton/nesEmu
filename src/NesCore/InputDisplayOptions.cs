using System.Globalization;
using System.Text;

namespace NesCore;

/// <summary>How the input display draws each player: a compact line of button names, or a small drawing of the controller.</summary>
public enum InputDisplayMode { Text = 0, Diagram = 1 }

/// <summary>The corner of the picture the input display sits in.</summary>
public enum InputDisplayCorner { TopLeft = 0, TopRight = 1, BottomLeft = 2, BottomRight = 3 }

/// <summary>Size of the input display relative to the game's pixels (<see cref="InputDisplayOptions.ScaleFor"/>).</summary>
public enum InputDisplaySize { Small = 0, Medium = 1, Large = 2 }

/// <summary>
/// The look of the input display (whether it is on is <see cref="OsdItems.InputDisplay"/>): mode, corner, size, opacity and the
/// players shown. Immutable; change it with <c>with</c>. Both apps keep it (desktop settings.json, Android preferences through
/// <see cref="Serialize"/>); scripts may override it while they run (<c>inputdisplay.set</c>). <see cref="X"/>, <see cref="Y"/>
/// and <see cref="Scale"/> are only set by scripts.
/// </summary>
public sealed record InputDisplayOptions
{
    public InputDisplayMode Mode { get; init; } = InputDisplayMode.Diagram;
    public InputDisplayCorner Corner { get; init; } = InputDisplayCorner.BottomLeft;
    public InputDisplaySize Size { get; init; } = InputDisplaySize.Medium;
    /// <summary>10-100 %: the whole display (the backdrop behind it is a little more see-through).</summary>
    public int Opacity { get; init; } = 100;
    /// <summary>Bit n = player n + 1 is shown (when that controller is plugged in; up to eight with multitaps). Devices (light gun, paddle, mat) are always
    /// shown while plugged in.</summary>
    public int Players { get; init; } = 0xFF;
    /// <summary>Scripts: the top-left corner in game pixels instead of <see cref="Corner"/> (NaN = use the corner).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public float X { get; init; } = float.NaN;
    [System.Text.Json.Serialization.JsonIgnore] public float Y { get; init; } = float.NaN;
    /// <summary>Scripts: size multiplier instead of <see cref="Size"/> (0 = use the size).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public float Scale { get; init; }

    /// <summary>The defaults: diagram, bottom left, medium, opaque, every player.</summary>
    public static readonly InputDisplayOptions Default = new();

    /// <summary>Game pixels per design unit: Small 0.75 (for large windows), Medium 1 (legible at 1x), Large 1.5.</summary>
    public float ScaleFor() => Scale > 0 ? Scale : Size switch { InputDisplaySize.Small => 0.75f, InputDisplaySize.Large => 1.5f, _ => 1f };

    /// <summary>Whether player <paramref name="port"/> + 1 is to be shown.</summary>
    public bool ShowsPlayer(int port) => port is >= 0 and < 31 && (Players & (1 << port)) != 0;

    /// <summary>The same options with values out of range brought back into it.</summary>
    public InputDisplayOptions Normalize()
    {
        var o = this;
        if (!Enum.IsDefined(o.Mode)) o = o with { Mode = Default.Mode };
        if (!Enum.IsDefined(o.Corner)) o = o with { Corner = Default.Corner };
        if (!Enum.IsDefined(o.Size)) o = o with { Size = Default.Size };
        if (o.Opacity is < 10 or > 100) o = o with { Opacity = Math.Clamp(o.Opacity, 10, 100) };
        if (!float.IsFinite(o.Scale) || o.Scale < 0) o = o with { Scale = 0 };
        else if (o.Scale > 8) o = o with { Scale = 8 };
        if (!float.IsFinite(o.X) || !float.IsFinite(o.Y)) o = o with { X = float.NaN, Y = float.NaN };
        return o;
    }

    /// <summary>"mode=diagram;corner=bottomleft;size=medium;opacity=100;players=15" (Android preferences; script-only values are left out).</summary>
    public string Serialize()
    {
        var sb = new StringBuilder();
        sb.Append("mode=").Append(Mode.ToString().ToLowerInvariant())
          .Append(";corner=").Append(Corner.ToString().ToLowerInvariant())
          .Append(";size=").Append(Size.ToString().ToLowerInvariant())
          .Append(";opacity=").Append(Opacity.ToString(CultureInfo.InvariantCulture))
          .Append(";players=").Append(Players.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    /// <summary>Reads <see cref="Serialize"/>'s text; unknown keys and bad values keep the defaults (a newer or damaged
    /// preference never stops the app).</summary>
    public static InputDisplayOptions Parse(string? s)
    {
        var o = Default;
        if (string.IsNullOrWhiteSpace(s)) return o;
        foreach (var part in s.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0) continue;
            string k = part[..eq].Trim().ToLowerInvariant(), v = part[(eq + 1)..].Trim();
            switch (k)
            {
                case "mode": if (Enum.TryParse(v, true, out InputDisplayMode m) && Enum.IsDefined(m)) o = o with { Mode = m }; break;
                case "corner": if (Enum.TryParse(v, true, out InputDisplayCorner c) && Enum.IsDefined(c)) o = o with { Corner = c }; break;
                case "size": if (Enum.TryParse(v, true, out InputDisplaySize z) && Enum.IsDefined(z)) o = o with { Size = z }; break;
                case "opacity": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int op)) o = o with { Opacity = op }; break;
                case "players": if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) && p > 0) o = o with { Players = p is 0xF or 0x1F ? 0xFF : p }; break; // 0xF / 0x1F: all players before the fifth / sixth existed
            }
        }
        return o.Normalize();
    }
}
