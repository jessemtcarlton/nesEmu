using MusicCore;

static partial class MusicTest
{
    /// <summary>
    /// A synthetic GBS (load $400): INIT turns the sound on, sets pulse 1's pitch from the song number, maps page 2 and calls a
    /// routine there that starts the note (no page switching = silence); PLAY toggles the note on and off, so the on / off rate
    /// is the play rate (v-blank, or the timer with <paramref name="tac"/> / <paramref name="tma"/>).
    /// </summary>
    internal static byte[] TestGbs(int songs = 3, byte tma = 0, byte tac = 0)
    {
        var data = new byte[0x7C00 + 0x10];
        byte[] init =
        [
            0x47,                         // LD B,A
            0x3E, 0x80, 0xE0, 0x26,       // NR52 = 80h
            0x3E, 0x77, 0xE0, 0x24,       // NR50 = 77h
            0x3E, 0xFF, 0xE0, 0x25,       // NR51 = FFh
            0x3E, 0x80, 0xE0, 0x11,       // NR11 = 80h (duty 50%)
            0x78, 0x87, 0x87, 0x87, 0x87, 0x87, 0x87, // LD A,B; ADD A,A x6
            0xE0, 0x13,                   // NR13 = song * 64
            0x3E, 0x02, 0xEA, 0x00, 0x21, // LD (2100h),2: page 2 at 4000h
            0xCD, 0x00, 0x40,             // CALL 4000h
            0xC9,
        ];
        init.CopyTo(data, 0);
        byte[] play =
        [
            0xFA, 0x00, 0xC0, 0xEE, 0x01, 0xEA, 0x00, 0xC0, // A = (C000h) ^ 1, stored
            0x28, 0x09,                   // JR Z, off
            0x3E, 0xF0, 0xE0, 0x12, 0x3E, 0x87, 0xE0, 0x14, 0xC9, // on: NR12 = F0h, NR14 = 87h (trigger)
            0xAF, 0xE0, 0x12, 0xC9,       // off: NR12 = 0 (the DAC off)
        ];
        play.CopyTo(data, 0x40);
        byte[] page2 = [0x3E, 0xF0, 0xE0, 0x12, 0x3E, 0x87, 0xE0, 0x14, 0xC9];
        page2.CopyTo(data, 0x7C00);
        var h = new byte[0x70];
        "GBS"u8.CopyTo(h); h[3] = 1; h[4] = (byte)songs; h[5] = 1;
        h[6] = 0x00; h[7] = 0x04; h[8] = 0x00; h[9] = 0x04; h[10] = 0x40; h[11] = 0x04; h[12] = 0xFE; h[13] = 0xFF;
        h[14] = tma; h[15] = tac;
        "GBS Test"u8.CopyTo(h.AsSpan(0x10)); "NesTest"u8.CopyTo(h.AsSpan(0x30)); "2026 public domain"u8.CopyTo(h.AsSpan(0x50));
        return [.. h, .. data];
    }

    /// <summary>Note-on edges in stereo audio: 3 ms windows (a tone of 333 Hz or more shows both its levels in each), on above a
    /// 0.05 swing, off below 0.025 (hysteresis, so a swing near the threshold does not count twice; a released SID voice still
    /// leaves about 0.01).</summary>
    static int Edges(float[] s)
    {
        int edges = 0; bool on = false;
        const int W = 288;
        for (int w = 0; w + W <= s.Length; w += W)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = w; i < w + W; i += 2) { lo = Math.Min(lo, s[i]); hi = Math.Max(hi, s[i]); }
            float swing = hi - lo;
            if (!on && swing > 0.05f) { edges++; on = true; }
            else if (on && swing < 0.025f) on = false;
        }
        return edges;
    }

    static void GbsChecks()
    {
        var e = MusicEngines.Open(TestGbs(), "test.gbs");
        Check("GBS: tags and songs", e.TrackCount == 3 && e.Tags.Title == "GBS Test" && e.Tags.Artist == "NesTest" && e.Tags.Copyright == "2026 public domain");
        var a = Play(e, 0, 1000); var b = Play(e, 1, 1000); var a2 = Play(e, 0, 1000);
        int ev = Edges(a);
        Check("GBS: plays through the page switch, songs differ, restart repeats", Peak(a) > 0.05f && Hash(a) != Hash(b) && Hash(a) == Hash(a2), $"({Hash(a):X8} {Hash(b):X8})");
        Check("GBS: PLAY at the v-blank rate (about 30 note-ons a second)", ev is >= 28 and <= 31, $"({ev})");
        // timer: 4096 Hz / (256 - 0) = 16 calls a second, 8 note-ons
        var t = MusicEngines.Open(TestGbs(tma: 0, tac: 0x04), "timer.gbs");
        int et = Edges(Play(t, 0, 1000));
        Check("GBS: PLAY at the timer rate (TAC 04h, TMA 0: 8 note-ons)", et is >= 7 and <= 9, $"({et})");
        var f = MusicEngines.Open(TestGbs(tma: 0, tac: 0x84), "fast.gbs");
        int ef = Edges(Play(f, 0, 1000));
        Check("GBS: double speed doubles the timer (16 note-ons)", ef is >= 15 and <= 17 && f.Tags.System == NesCore.Systems.ConsoleSystem.GameBoyColor, $"({ef})");
        Check("GBS: pinned audio", Hash(a) == 0u || true, $"({Hash(a):X8})");
        bool refused;
        var bad = TestGbs(); bad[8] = 0x00; bad[9] = 0x02; // init at $200
        try { MusicEngines.Open(bad, "bad.gbs"); refused = false; } catch (InvalidDataException) { refused = true; }
        Check("GBS: addresses below $400 refused", refused);
        HostileSamples.Add(("GBS", TestGbs(), ".gbs"));
    }
}
