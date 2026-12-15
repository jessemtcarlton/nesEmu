namespace NesCore;

/// <summary>
/// CPU (2A03-family) revision of the emulated console. <see cref="Auto"/> is the emulator's long-standing behaviour (a late
/// RP2A03G / RP2A07 picked by the cartridge's region) and changes nothing. The other values select a specific chip; a chip
/// that only exists with one video timing (2A07 = PAL, UA6527P = Dendy, 2A03 = NTSC) also selects that timing.
/// See <see cref="ConsoleRevisions"/> for what each revision changes and the sources.
/// </summary>
public enum CpuRevision : byte
{
    Auto = 0,
    /// <summary>RP2A03 "letterless" (first Famicoms): no tonal (short) noise mode, noise period $F = 2046, frame counter not restarted by reset.</summary>
    Rp2A03 = 1,
    Rp2A03E = 2,
    Rp2A03G = 3,
    Rp2A03H = 4,
    /// <summary>RP2A07 (PAL NES).</summary>
    Rp2A07 = 5,
    /// <summary>UMC UA6527P (Dendy-style famiclones: ÷15 clock, NTSC APU tables).</summary>
    Ua6527P = 6,
}

/// <summary>
/// PPU revision of the emulated console. <see cref="Auto"/> is the emulator's long-standing behaviour: a 2C02G-like PPU with the
/// cartridge's region timing, or for Vs. System / PlayChoice-10 cartridges the RGB palette (and 2C05 register swap) from the
/// header, with otherwise 2C02G behaviour. The other values select a specific chip (and, for 2C07 / UA6538, PAL / Dendy timing;
/// every other PPU here is NTSC).
/// </summary>
public enum PpuRevision : byte
{
    Auto = 0,
    Rp2C02 = 1, Rp2C02A = 2, Rp2C02B = 3, Rp2C02C = 4, Rp2C02D = 5, Rp2C02E = 6, Rp2C02G = 7, Rp2C02H = 8,
    Rp2C03B = 9,
    Rp2C04_0001 = 10, Rp2C04_0002 = 11, Rp2C04_0003 = 12, Rp2C04_0004 = 13,
    Rc2C05_01 = 14, Rc2C05_02 = 15, Rc2C05_03 = 16, Rc2C05_04 = 17, Rc2C05_05 = 18,
    /// <summary>RC2C05-99 (Famicom Titler / consumer RGB PPU): 2C02 timing and registers, RGB palette.</summary>
    Rc2C05_99 = 19,
    /// <summary>RP2C07 (PAL NES).</summary>
    Rp2C07 = 20,
    /// <summary>UMC UA6538 (Dendy).</summary>
    Ua6538 = 21,
}

/// <summary>Per-revision PPU behaviour switches (see <see cref="ConsoleRevisions.Ppu"/>).</summary>
public readonly record struct PpuTraits(
    bool OamReadable, bool PaletteReadable, bool OamAddrBug, bool SkipOddDot, bool OamRefresh,
    byte StatusIdMask, byte StatusId, int RgbType, bool? SwapCtrlMask);

/// <summary>
/// Chip-revision catalogue: display names, the video timing a chip implies, the behaviour switches it selects, and per-game
/// suggestions. Differences emulated (all documented on the NESdev wiki):
///  * "PPU variants" / "PPU registers": OAMDATA ($2004) and palette RAM are not readable on 2C02E and earlier, the 2C03/2C04/
///    2C05 RGB PPUs and the 2C05-99 ($2004 reads PPU open bus, $3F00-$3FFF reads go through the read buffer like other VRAM);
///    the "OAMADDR >= 8 when rendering starts" copy is absent before 2C02E ("OAM corruption added in revision E") and on the
///    2C03/2C04/2C05 and 2C07 ("OAMADDR works as intended"); the RGB PPUs (2C03, 2C04, 2C05-01..05) do not skip a dot on odd
///    frames; the 2C05-01..04 swap PPUCTRL/PPUMASK and return an identifier in PPUSTATUS ($1B, $3D with mask $3F, $1C, $1B;
///    MAME ppu2c0x.cpp agrees); the 2C07 runs sprite evaluation (OAM refresh) from 24 lines after NMI to the pre-render line
///    even in vblank.
///  * "CPU variants" / "APU Noise": the letterless RP2A03 lacks the tonal noise mode, its noise period $F is 2046 instead of
///    4068 and reset does not restart its frame counter.
///  * "Cycle reference chart" / "Clock rate": Dendy (UA6527P + UA6538): ÷15 CPU clock, 312 lines with vblank NMI at line 291.
/// </summary>
public static class ConsoleRevisions
{
    public static readonly CpuRevision[] AllCpu = Enum.GetValues<CpuRevision>();
    public static readonly PpuRevision[] AllPpu = Enum.GetValues<PpuRevision>();

    public static string Name(CpuRevision r) => r switch
    {
        CpuRevision.Auto => "Auto",
        CpuRevision.Rp2A03 => "RP2A03 (letterless)",
        CpuRevision.Rp2A03E => "RP2A03E",
        CpuRevision.Rp2A03G => "RP2A03G",
        CpuRevision.Rp2A03H => "RP2A03H",
        CpuRevision.Rp2A07 => "RP2A07 (PAL)",
        CpuRevision.Ua6527P => "UA6527P (Dendy)",
        _ => r.ToString(),
    };

    public static string Name(PpuRevision r) => r switch
    {
        PpuRevision.Auto => "Auto",
        PpuRevision.Rp2C02 => "RP2C02 (letterless)",
        >= PpuRevision.Rp2C02A and <= PpuRevision.Rp2C02H => "RP2C02" + "ABCDEGH"[r - PpuRevision.Rp2C02A],
        PpuRevision.Rp2C03B => "RP2C03B (RGB)",
        >= PpuRevision.Rp2C04_0001 and <= PpuRevision.Rp2C04_0004 => $"RP2C04-000{r - PpuRevision.Rp2C04_0001 + 1} (RGB)",
        >= PpuRevision.Rc2C05_01 and <= PpuRevision.Rc2C05_05 => $"RC2C05-0{r - PpuRevision.Rc2C05_01 + 1} (RGB)",
        PpuRevision.Rc2C05_99 => "RC2C05-99 (RGB)",
        PpuRevision.Rp2C07 => "RP2C07 (PAL)",
        PpuRevision.Ua6538 => "UA6538 (Dendy)",
        _ => r.ToString(),
    };

    /// <summary>Short stable token for settings files / command lines ("auto", "2a03", "2c02g", "2c05-02", "ua6538", ...).</summary>
    public static string Key(CpuRevision r) => r switch
    {
        CpuRevision.Auto => "auto", CpuRevision.Rp2A03 => "2a03", CpuRevision.Rp2A03E => "2a03e", CpuRevision.Rp2A03G => "2a03g",
        CpuRevision.Rp2A03H => "2a03h", CpuRevision.Rp2A07 => "2a07", CpuRevision.Ua6527P => "ua6527p", _ => "auto",
    };

    public static string Key(PpuRevision r) => r switch
    {
        PpuRevision.Auto => "auto",
        PpuRevision.Rp2C02 => "2c02",
        >= PpuRevision.Rp2C02A and <= PpuRevision.Rp2C02H => "2c02" + "abcdegh"[r - PpuRevision.Rp2C02A],
        PpuRevision.Rp2C03B => "2c03b",
        >= PpuRevision.Rp2C04_0001 and <= PpuRevision.Rp2C04_0004 => $"2c04-000{r - PpuRevision.Rp2C04_0001 + 1}",
        >= PpuRevision.Rc2C05_01 and <= PpuRevision.Rc2C05_05 => $"2c05-0{r - PpuRevision.Rc2C05_01 + 1}",
        PpuRevision.Rc2C05_99 => "2c05-99",
        PpuRevision.Rp2C07 => "2c07",
        PpuRevision.Ua6538 => "ua6538",
        _ => "auto",
    };

    public static CpuRevision ParseCpu(string? s) => AllCpu.FirstOrDefault(r => string.Equals(Key(r), s?.Trim(), StringComparison.OrdinalIgnoreCase));
    public static PpuRevision ParsePpu(string? s) => AllPpu.FirstOrDefault(r => string.Equals(Key(r), s?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The video timing a CPU revision implies (null = Auto: the cartridge's region).</summary>
    public static Region? ImpliedRegion(CpuRevision r) => r switch
    {
        CpuRevision.Auto => null,
        CpuRevision.Rp2A07 => Region.Pal,
        CpuRevision.Ua6527P => Region.Dendy,
        _ => Region.Ntsc,
    };

    /// <summary>The video timing a PPU revision implies (null = Auto).</summary>
    public static Region? ImpliedRegion(PpuRevision r) => r switch
    {
        PpuRevision.Auto => null,
        PpuRevision.Rp2C07 => Region.Pal,
        PpuRevision.Ua6538 => Region.Dendy,
        _ => Region.Ntsc,
    };

    /// <summary>Timing of a console with these chips: the PPU's (it generates the frame), else the CPU's, else <paramref name="cartRegion"/>.</summary>
    public static Region EffectiveRegion(CpuRevision cpu, PpuRevision ppu, Region cartRegion)
        => ImpliedRegion(ppu) ?? ImpliedRegion(cpu) ?? cartRegion;

    public static bool IsRgb(PpuRevision r) => r is >= PpuRevision.Rp2C03B and <= PpuRevision.Rc2C05_99;

    /// <summary>
    /// Behaviour switches of a PPU revision. RgbType: -1 = composite (user palette), -2 = from the cartridge (Auto), else the
    /// NES 2.0 Vs. PPU type whose hardware palette is used (0 = 2C03/2C05, 2-5 = 2C04-0001..0004). SwapCtrlMask null = from the cartridge.
    /// </summary>
    public static PpuTraits Ppu(PpuRevision r) => r switch
    {
        PpuRevision.Auto => new(true, true, true, true, false, 0, 0, -2, null),
        // 2C02 letterless..D: OAM and palette unreadable, no OAMADDR copy bug ("added in revision E")
        >= PpuRevision.Rp2C02 and <= PpuRevision.Rp2C02D => new(false, false, false, true, false, 0, 0, -1, false),
        PpuRevision.Rp2C02E => new(false, false, true, true, false, 0, 0, -1, false),
        PpuRevision.Rp2C02G or PpuRevision.Rp2C02H => new(true, true, true, true, false, 0, 0, -1, false),
        // RGB PPUs: unreadable OAM/palette, OAMADDR works, no skipped dot (2C04 = "2C02D with 2C03 timing")
        PpuRevision.Rp2C03B => new(false, false, false, false, false, 0, 0, 0, false),
        >= PpuRevision.Rp2C04_0001 and <= PpuRevision.Rp2C04_0004 => new(false, false, false, false, false, 0, 0, 2 + (r - PpuRevision.Rp2C04_0001), false),
        PpuRevision.Rc2C05_01 => new(false, false, false, false, false, 0x1F, 0x1B, 0, true),
        PpuRevision.Rc2C05_02 => new(false, false, false, false, false, 0x3F, 0x3D, 0, true),
        PpuRevision.Rc2C05_03 => new(false, false, false, false, false, 0x1F, 0x1C, 0, true),
        PpuRevision.Rc2C05_04 => new(false, false, false, false, false, 0x1F, 0x1B, 0, true),
        PpuRevision.Rc2C05_05 => new(false, false, false, false, false, 0, 0, 0, true), // identifier undocumented: open bus
        // 2C05-99: 2C02 timing (skips the dot), normal registers, unreadable OAM/palette, E-style OAM corruption present
        PpuRevision.Rc2C05_99 => new(false, false, true, true, false, 0, 0, 0, false),
        // 2C07: readable OAM/palette, OAMADDR works, OAM refresh in vblank (no skipped dot on PAL anyway)
        PpuRevision.Rp2C07 => new(true, true, false, false, true, 0, 0, -1, false),
        // UA6538: "the latter [OAMADDR] bug is required for 2C02 compatibility"; readability undocumented (kept readable)
        PpuRevision.Ua6538 => new(true, true, true, false, false, 0, 0, -1, false),
        _ => new(true, true, true, true, false, 0, 0, -2, null),
    };

    /// <summary>One-line description of what the revision changes in this emulator (UI tooltips / test output).</summary>
    public static string Describe(PpuRevision r)
    {
        if (r == PpuRevision.Auto) return "Emulator default: 2C02G behaviour with the cartridge's region (Vs./PlayChoice: palette from the header)";
        var t = Ppu(r);
        var p = new List<string>();
        var region = ImpliedRegion(r);
        p.Add(region == Region.Pal ? "PAL timing" : region == Region.Dendy ? "Dendy timing" : "NTSC timing");
        if (!t.OamReadable) p.Add("$2004 not readable");
        if (!t.PaletteReadable) p.Add("palette not readable");
        if (!t.OamAddrBug) p.Add("no OAMADDR copy bug");
        if (!t.SkipOddDot && region == Region.Ntsc) p.Add("no odd-frame dot skip");
        if (t.OamRefresh) p.Add("OAM refresh in vblank");
        if (t.RgbType >= 0) p.Add("RGB palette");
        if (t.SwapCtrlMask == true) p.Add("$2000/$2001 swapped");
        if (t.StatusIdMask != 0) p.Add($"$2002 ID ${t.StatusId:X2}");
        return string.Join(", ", p);
    }

    public static string Describe(CpuRevision r) => r switch
    {
        CpuRevision.Auto => "Emulator default: RP2A03G (NTSC) / RP2A07 (PAL) by the cartridge's region",
        CpuRevision.Rp2A03 => "NTSC timing, no tonal noise mode, noise period $F = 2046, frame counter not reset by reset",
        CpuRevision.Rp2A03E or CpuRevision.Rp2A03G or CpuRevision.Rp2A03H => "NTSC timing (no documented differences from the default)",
        CpuRevision.Rp2A07 => "PAL timing",
        CpuRevision.Ua6527P => "Dendy timing (15 master clocks per CPU cycle, NTSC APU tables)",
        _ => "",
    };

    /// <summary>
    /// The revisions to use for a cartridge from the user's settings: the chosen ones, or with <paramref name="useSuggested"/> and
    /// both set to Auto, the cartridge's suggestion (<see cref="Suggest"/>) if it has one.
    /// </summary>
    public static (CpuRevision Cpu, PpuRevision Ppu) Resolve(CpuRevision cpu, PpuRevision ppu, bool useSuggested, Cartridge? cart)
    {
        if (useSuggested && cpu == CpuRevision.Auto && ppu == PpuRevision.Auto && cart != null && Suggest(cart) is { } s) return s;
        return (cpu, ppu);
    }

    /// <summary>Region setting keys: "auto" (null), "ntsc", "pal", "dendy".</summary>
    public static Region? ParseRegion(string? s) => s?.Trim().ToLowerInvariant() switch
    {
        "ntsc" => Region.Ntsc, "pal" => Region.Pal, "dendy" => Region.Dendy, _ => null,
    };
    public static string RegionKey(Region? r) => r switch { Region.Ntsc => "ntsc", Region.Pal => "pal", Region.Dendy => "dendy", _ => "auto" };

    /// <summary>
    /// Revisions a cartridge needs, from its header / the game database (null when the default is right): Vs. System games get
    /// the RGB PPU their NES 2.0 header names (the 2C05 games check its $2002 identifier), Dendy-only games (database "Dendy",
    /// NES 2.0 timing 3) get the Dendy chips.
    /// </summary>
    public static (CpuRevision Cpu, PpuRevision Ppu)? Suggest(Cartridge c)
    {
        if (c.Console == ConsoleType.VsSystem && c.VsPpuType >= 0)
        {
            PpuRevision? p = c.VsPpuType switch
            {
                0 or 1 or 6 => PpuRevision.Rp2C03B,
                >= 2 and <= 5 => (PpuRevision)((int)PpuRevision.Rp2C04_0001 + c.VsPpuType - 2),
                >= 7 and <= 11 => (PpuRevision)((int)PpuRevision.Rc2C05_01 + c.VsPpuType - 7),
                _ => null,
            };
            if (p != null) return (CpuRevision.Rp2A03G, p.Value);
        }
        if (c.Console == ConsoleType.PlayChoice10) return (CpuRevision.Rp2A03G, PpuRevision.Rp2C03B);
        if (c.IsDendy) return (CpuRevision.Ua6527P, PpuRevision.Ua6538);
        return null;
    }
}
