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
        "cd_subrd", "cd_pcmrd", "ad_cplay", "ex_joyrep", "psg_bios", "grp_bios", "psg_driver", "ad_stream_start",
        "ad_stream_poll",
    };

    /// <summary>The entry address of a routine.</summary>
    public static int EntryOf(string name) => 0xE000 + 3 * Array.IndexOf(Routines, name);

    static byte[]? _image, _override;

    /// <summary>The card's 8 KB (bank 0, at E000h when the console starts).</summary>
    public static byte[] Image() => _override ?? (_image ??= Embedded());

    /// <summary>The card as the console sees it: 32 KB, bank 0 the BIOS, banks 1-3 RTS instructions. A real card has more of
    /// its code in those banks, and some games call into it directly (Mugen Senshi Valis, C950h in bank 1); here such a call
    /// returns at once (unverified: what the original does there).</summary>
    public static byte[] Card()
    {
        var bios = Image();
        var card = new byte[0x8000];
        Array.Fill(card, (byte)0x60, 0x2000, 0x6000);
        bios.AsSpan(0, Math.Min(bios.Length, 0x2000)).CopyTo(card);
        return card;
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
