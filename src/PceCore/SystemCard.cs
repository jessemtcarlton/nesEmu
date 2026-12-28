namespace PceCore;

/// <summary>
/// BeamRacer's own System Card (MIT, clean room: docs/cleanroom/PCECD.md): HuC6280 assembly in src/PceCore/SystemCard/*.s,
/// assembled by <c>NesTest pcecdtest build</c> into the embedded Resources/syscard.bin. It boots a disc from its IPL header and
/// answers the BIOS's entry points at E000h (<see cref="Routines"/>, in table order). Each entry names itself to the core on the
/// way in (a write to 18F0h), so the core can count the calls and log those this card does not implement.
/// </summary>
public static class SystemCard
{
    /// <summary>The routines of the entry table, from E000h in steps of 3.</summary>
    public static readonly string[] Routines =
    [
        "cd_boot", "cd_reset", "cd_base", "cd_read", "cd_seek", "cd_exec", "cd_play", "cd_search", "cd_pause", "cd_stat", "cd_subq",
        "cd_dinfo", "cd_contnts", "cd_subrd", "cd_pcmrd", "cd_fade", "ad_reset", "ad_trans", "ad_read", "ad_write", "ad_play", "ad_cplay",
        "ad_stop", "ad_stat", "bm_format", "bm_free", "bm_read", "bm_write", "bm_delete", "bm_files", "ex_getver", "ex_setvec",
        "ex_getfnt", "ex_joysns", "ex_joyrep", "ex_scrsiz", "ex_dotmod", "ex_scrmod", "ex_imode", "ex_vmode", "ex_hmode", "ex_vsync",
        "ex_rcron", "ex_rcroff", "ex_irqon", "ex_irqoff", "ex_bgon", "ex_bgoff", "ex_spron", "ex_sproff", "ex_dspon", "ex_dspoff",
        "ex_dmamod", "ex_sprdma", "ex_satclr", "ex_sprput", "ex_setrcr", "ex_setred", "ex_setwrt", "ex_setdma", "ex_binbcd", "ex_bcdbin",
        "ex_rnd", "ma_mul8u", "ma_mul8s", "ma_mul16u", "ma_div16s", "ma_div16u", "ma_sqrt", "ma_sin", "ma_cos", "ma_atni", "psg_bios",
        "grp_bios", "ex_memopen", "psg_driver", "ex_colorcmd", "ad_stream_start", "ad_stream_poll", "ma_mul16s", "ma_div8u",
    ];

    /// <summary>The routines that only return (A = 0) in this card: a game that calls one is logged.</summary>
    public static readonly HashSet<string> NotImplemented = new(StringComparer.Ordinal)
    {
        "ex_joyrep", "grp_bios", "ad_stream_start",
        "ad_stream_poll",
    };

    /// <summary>The entry address of a routine.</summary>
    public static int EntryOf(string name) => 0xE000 + 3 * Array.IndexOf(Routines, name);

    static byte[]? _image, _override;

    /// <summary>The card's image: 32 KB, bank 0 the BIOS (at E000h when the console starts), bank 2 the PSG driver (mapped at
    /// C000h while it runs, as the BIOS manual's memory map has it), banks 1 and 3 RTS instructions.</summary>
    public static byte[] Image() => _override ?? (_image ??= Embedded());

    /// <summary>The card as the console sees it: 256 KB, the 32 KB of <see cref="Image"/> (banks 0-3), then the kanji font EX_GETFNT
    /// reads (<see cref="Kanji16Bank"/>, <see cref="Kanji12Bank"/>; BeamRacer's layout, from the public-domain Shinonome fonts). A
    /// real card keeps more code in its other banks, and some games call into it directly (Mugen Senshi Valis, C950h in bank 1);
    /// here such a call returns at once (unverified: what the original does there).</summary>
    public static byte[] Card()
    {
        var image = Image();
        var card = new byte[0x40000];
        Array.Fill(card, (byte)0x60, 0, 0x8000);
        image.AsSpan(0, Math.Min(image.Length, 0x8000)).CopyTo(card);
        var font = Kanji();
        font.AsSpan(0, KanjiCount * 32).CopyTo(card.AsSpan(Kanji16Bank * 0x2000));
        font.AsSpan(KanjiCount * 32, KanjiCount * 24).CopyTo(card.AsSpan(Kanji12Bank * 0x2000));
        return card;
    }

    /// <summary>The kanji font's characters: JIS X 0208 rows 1-8 and 16-47 (JIS level 1, as the BIOS manual's EX_GETFNT has it), 94
    /// each.</summary>
    public const int KanjiCount = 40 * 94;
    /// <summary>The card bank of the 16 x 16 characters (32 bytes each, from its first byte) and of the 12 x 12 ones (24 bytes).</summary>
    public const int Kanji16Bank = 0x04, Kanji12Bank = 0x13;

    /// <summary>The JIS code of the font's character <paramref name="i"/>.</summary>
    public static int KanjiJis(int i)
    {
        int r = i / 94, row = r < 8 ? r + 1 : r + 8;
        return (row + 0x20) << 8 | (i % 94 + 1 + 0x20);
    }

    static byte[]? _kanji;

    /// <summary>The font (built by <c>NesTest pcecdtest font</c> from the Shinonome 16 and 12 dot fonts): the 16 x 16 characters, then
    /// the 12 x 12 ones.</summary>
    public static byte[] Kanji()
    {
        if (_kanji != null) return _kanji;
        using var s = typeof(SystemCard).Assembly.GetManifestResourceStream("PceCore.kanji.bin")
            ?? throw new InvalidOperationException("The System Card's kanji font is missing from the build.");
        var data = new byte[s.Length];
        s.ReadExactly(data);
        return _kanji = data;
    }

    /// <summary>The card built into the core (a fresh copy).</summary>
    public static byte[] Embedded()
    {
        using var s = typeof(SystemCard).Assembly.GetManifestResourceStream("PceCore.syscard.bin")
            ?? throw new InvalidOperationException("The built-in System Card is missing from the build.");
        var data = new byte[s.Length];
        s.ReadExactly(data);
        return data;
    }

    /// <summary>Uses <paramref name="image"/> instead of the embedded card (the test tool's rebuilt card).</summary>
    public static void Override(byte[]? image) => _override = image;
}
