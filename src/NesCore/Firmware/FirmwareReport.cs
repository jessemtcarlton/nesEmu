using NesCore.Systems;

namespace NesCore.Firmware;

/// <summary>A line of a platform's "BIOS / firmware" section in the library.</summary>
/// <param name="Heading">A platform's heading line (its name and whether its set is complete), else a role's line.</param>
public sealed record FirmwareLine(string Text, bool Heading, bool Ok);

/// <summary>
/// The library's "BIOS / firmware" section for a system (both apps): per firmware platform, each role with the variants found and
/// where, verified or not; a set platform says whether its set is complete and what is missing; a platform that runs only on
/// BeamRacer's own firmware (the PC Engine CD's System Card) says so. Empty (the section hidden) when nothing was found for the
/// system and it has no built-in-only firmware.
/// </summary>
public static class FirmwareReport
{
    /// <summary>The section's lines for <paramref name="system"/>; empty when the library holds none of its firmware.</summary>
    public static List<FirmwareLine> Lines(ConsoleSystem system, FirmwareIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        var lines = new List<FirmwareLine>();
        foreach (var p in FirmwareCatalog.ForSystem(system))
        {
            var roles = index.Roles(p);
            if (p.BuiltInOnly != null)
            {
                // the one choice there is: the built-in firmware; originals found are listed as not used
                lines.Add(new(p.Name + " - built-in", true, true));
                lines.Add(new("    \u2713 " + p.BuiltInOnly, false, true));
                foreach (var r in roles)
                    foreach (var f in r.Found.OrderBy(f => f.Variant, StringComparer.Ordinal))
                        lines.Add(new("    " + r.Role.Name + (f.Variant.Length > 0 ? " [" + f.Variant + "]" : "") + " - " + Where(f.Location) + " (not used: originals are not supported yet)", false, true));
                continue;
            }
            if (!roles.Exists(r => r.Present)) continue;
            var missing = index.Missing(p);
            string state = missing.Count == 0 ? "complete" : (p.Coupling == FirmwareCoupling.Set ? "incomplete set, not used" : "incomplete")
                + ": missing " + string.Join(", ", missing.Select(m => m.Name));
            lines.Add(new(p.Name + " - " + state, true, missing.Count == 0));
            foreach (var r in roles)
            {
                if (!r.Present) { lines.Add(new("    " + r.Role.Name + ": not found" + (r.Role.Required ? "" : " (optional)"), false, !r.Role.Required)); continue; }
                foreach (var f in r.Found.OrderBy(f => f.Variant, StringComparer.Ordinal))
                    lines.Add(new("    " + (f.Verified ? "\u2713 " : "? ") + r.Role.Name + (f.Variant.Length > 0 ? " [" + f.Variant + "]" : "") + " - "
                        + Where(f.Location) + (f.Verified ? "" : " (CRC matches, SHA-1 does not)"), false, f.Verified));
            }
        }
        return lines;
    }

    /// <summary>The Systems view's tile line ("BIOS \u2713", "BIOS: 2 of 3"), or null when none of the system's firmware was found.</summary>
    public static string? Summary(ConsoleSystem system, FirmwareIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        string? best = null;
        foreach (var p in FirmwareCatalog.ForSystem(system))
        {
            if (p.BuiltInOnly != null) return "BIOS: built-in";
            var roles = index.Roles(p);
            if (!roles.Exists(r => r.Present)) continue;
            var req = roles.Where(r => r.Role.Required).ToList();
            if (index.Missing(p).Count == 0) return "BIOS \u2713";
            best = $"BIOS: {req.Count(r => r.Present)} of {req.Count}";
        }
        return best;
    }

    /// <summary>A location for the user: the file name and its folder; "zip \u203a entry" for one inside a zip.</summary>
    public static string Where(string location)
    {
        ArgumentNullException.ThrowIfNull(location);
        int bar = location.IndexOf('|', StringComparison.Ordinal);
        string outer = bar < 0 ? location : location[..bar];
        if (outer.Contains("://", StringComparison.Ordinal)) // an Android document: its id ("primary:Roms/BIOS/bios_CD_U.bin")
            outer = Uri.UnescapeDataString(outer[(outer.LastIndexOf('/') + 1)..]);
        return bar < 0 ? outer : outer + " \u203a " + location[(bar + 1)..];
    }

    /// <summary>Whether the library holds a usable original for the platform (what "From library" needs: a complete set for a set
    /// platform, one role's image otherwise).</summary>
    public static bool HasUsable(string platform, FirmwareIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        var p = FirmwareCatalog.Platform(platform);
        if (p == null) return false;
        var roles = index.Roles(p);
        return p.Coupling == FirmwareCoupling.Set ? index.Missing(p).Count == 0 && roles.Exists(r => r.Present) : roles.Exists(r => r.Present);
    }
}
