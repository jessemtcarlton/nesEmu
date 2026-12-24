using MusicCore;

static partial class MusicTest
{
    /// <summary>
    /// Synthetic KSS rips loading at 4000h. "msx": INIT sets AY tone A (period 40h + 20h x song) through OUT A0h / A1h; PLAY (4040h)
    /// toggles channel A's volume through the BIOS's WRTPSG (CALL 0093h), so 30 note-ons a second at 60 Hz. "bank": the same, the
    /// period read from a 16 KB bank (number 10h, selected by OUT FEh). "sega": the SN76489 through port 7Eh, PLAY toggling its
    /// volume.
    /// </summary>
    internal static byte[] TestKss(string mode = "msx")
    {
        var code = new byte[0x80];
        byte[] init = mode switch
        {
            "sega" => [0x3E, 0x8E, 0xD3, 0x7E, 0x3E, 0x0F, 0xD3, 0x7E, 0x3E, 0x90, 0xD3, 0x7E, 0xC9],
            "bank" =>
            [
                0x3E, 0x07, 0xD3, 0xA0, 0x3E, 0x3E, 0xD3, 0xA1,
                0x3E, 0x01, 0xD3, 0xA0, 0xAF, 0xD3, 0xA1,
                0x3E, 0x10, 0xD3, 0xFE,
                0x3E, 0x00, 0xD3, 0xA0, 0x3A, 0x00, 0x80, 0xD3, 0xA1,
                0xC9,
            ],
            _ =>
            [
                0x47,
                0x3E, 0x07, 0xD3, 0xA0, 0x3E, 0x3E, 0xD3, 0xA1,
                0x3E, 0x01, 0xD3, 0xA0, 0xAF, 0xD3, 0xA1,
                0x3E, 0x00, 0xD3, 0xA0, 0x78, 0x87, 0x87, 0x87, 0x87, 0x87, 0xC6, 0x40, 0xD3, 0xA1,
                0xC9,
            ],
        };
        init.CopyTo(code, 0);
        byte[] play = mode == "sega"
            ? [0x3A, 0x00, 0xC0, 0xEE, 0x0F, 0x32, 0x00, 0xC0, 0xF6, 0x90, 0xD3, 0x7F, 0xC9]
            : [0x3A, 0x00, 0xC0, 0xEE, 0x0F, 0x32, 0x00, 0xC0, 0x5F, 0x3E, 0x08, 0xCD, 0x93, 0x00, 0xC9];
        play.CopyTo(code, 0x40);
        var h = new byte[0x10];
        "KSCC"u8.CopyTo(h);
        h[4] = 0x00; h[5] = 0x40; h[6] = (byte)code.Length; h[7] = 0;
        h[8] = 0x00; h[9] = 0x40; h[10] = 0x40; h[11] = 0x40;
        h[12] = 0x10; h[13] = (byte)(mode == "bank" ? 1 : 0);
        h[15] = (byte)(mode == "sega" ? 0x02 : 0x00);
        if (mode != "bank") return [.. h, .. code];
        var bank = new byte[0x4000];
        bank[0] = 0x40;
        return [.. h, .. code, .. bank];
    }

    static void KssChecks()
    {
        var e = MusicEngines.Open(TestKss(), "test.kss");
        Check("KSS: format, system, chips", e.Tags.Format == "KSS" && e.Tags.System == NesCore.Systems.ConsoleSystem.Msx
            && e.Tags.Chips.StartsWith("AY-3-8910", StringComparison.Ordinal), $"({e.Tags.Chips})");
        var a = Play(e, 0, 1000); var b = Play(e, 1, 1000);
        Check("KSS: plays, songs differ, restart repeats", Peak(a) > 0.05f && Hash(a) != Hash(b) && Hash(Play(e, 0, 1000)) == Hash(a), $"({Peak(a):F3})");
        int ev = Edges(a);
        Check("KSS: PLAY at 60 Hz through WRTPSG (30 note-ons)", ev is >= 28 and <= 31, $"({ev})");
        var k = MusicEngines.Open(TestKss("bank"), "bank.kss");
        int ra = Rising(a), rk = Rising(Play(k, 0, 1000));
        Check("KSS: 16 KB bank by port FEh (the bank's period: the same pitch)", Math.Abs(ra - rk) <= 4 && ra > 300, $"({ra} {rk})");
        var s = MusicEngines.Open(TestKss("sega"), "sega.kss");
        var sa = Play(s, 0, 1000);
        int es = Edges(sa);
        Check("KSS: Sega rip on the SN76489", s.Tags.System == NesCore.Systems.ConsoleSystem.MasterSystem && Peak(sa) > 0.05f && es is >= 28 and <= 31, $"({es})");
        HostileSamples.Add(("KSS", TestKss(), ".kss"));
        HostileSamples.Add(("KSS bank", TestKss("bank"), ".kss"));
    }
}
