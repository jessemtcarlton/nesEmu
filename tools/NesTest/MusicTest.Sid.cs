using MusicCore;

static partial class MusicTest
{
    /// <summary>
    /// A synthetic PSID / RSID loading at 1000h: INIT sets the volume, voice 1's envelope and a sawtooth whose pitch follows the song,
    /// and (by <paramref name="mode"/>) sets CIA 1 timer A to 4000h, or hooks the KERNAL interrupt at 0314h; PLAY (1100h) toggles
    /// the gate, so the note-on rate is the play rate. Modes: "vbi" (play address, frame rate), "cia" (play address, CIA speed bit),
    /// "irq" (no play address: the interrupt handler at 1200h calls PLAY and exits through EA31h), "rsid" (the same as an RSID).
    /// </summary>
    internal static byte[] TestSid(string mode = "vbi", int songs = 2)
    {
        var code = new List<byte>
        {
            0xAA, 0xA9, 0x0F, 0x8D, 0x18, 0xD4, 0xA9, 0x00, 0x8D, 0x05, 0xD4, 0xA9, 0xF0, 0x8D, 0x06, 0xD4,
            0x8A, 0x0A, 0x0A, 0x0A, 0x18, 0x69, 0x40, 0x8D, 0x01, 0xD4, 0xA9, 0x21, 0x8D, 0x04, 0xD4,
        };
        if (mode == "cia") code.AddRange([0xA9, 0x00, 0x8D, 0x04, 0xDC, 0xA9, 0x40, 0x8D, 0x05, 0xDC]);
        if (mode is "irq" or "rsid") code.AddRange([0x78, 0xA9, 0x00, 0x8D, 0x14, 0x03, 0xA9, 0x12, 0x8D, 0x15, 0x03, 0x58]);
        code.Add(0x60);
        var data = new byte[0x300];
        code.CopyTo(data);
        byte[] play = [0xA5, 0xFB, 0x49, 0x01, 0x85, 0xFB, 0x09, 0x20, 0x8D, 0x04, 0xD4, 0x60]; // toggles the gate (sawtooth)
        play.CopyTo(data, 0x100);
        byte[] irq = [0xA9, 0x01, 0x8D, 0x19, 0xD0, 0x20, 0x00, 0x11, 0x4C, 0x31, 0xEA]; // acknowledge the VIC; JSR PLAY; JMP EA31h
        irq.CopyTo(data, 0x200);
        var h = new byte[0x7C];
        (mode == "rsid" ? "RSID"u8 : "PSID"u8).CopyTo(h);
        h[5] = 2; h[7] = 0x7C; // version 2, data at 7Ch
        if (mode != "rsid") { h[8] = 0x10; h[9] = 0x00; } // load 1000h (an RSID gives it in the data's first two bytes)
        h[10] = 0x10; h[11] = 0x00; // init 1000h
        if (mode is "vbi" or "cia") { h[12] = 0x11; h[13] = 0x00; } // play 1100h
        h[15] = (byte)songs; h[17] = 1;
        if (mode == "cia") h[0x15] = 0xFF; // every song on the CIA timer
        "SID Test"u8.CopyTo(h.AsSpan(0x16)); "NesTest"u8.CopyTo(h.AsSpan(0x36)); "2026 public domain"u8.CopyTo(h.AsSpan(0x56));
        h[0x77] = 0x14; // PAL, 6581
        return mode == "rsid" ? [.. h, 0x00, 0x10, .. data] : [.. h, .. data];
    }

    static void SidChecks()
    {
        var e = MusicEngines.Open(TestSid(), "test.sid");
        Check("SID: tags", e.TrackCount == 2 && e.Tags.Title == "SID Test" && e.Tags.Artist == "NesTest" && e.Tags.Format == "PSID"
            && e.Tags.Chips.Contains("6581", StringComparison.Ordinal), $"({e.Tags.Chips})");
        var a = Play(e, 0, 1000); var b = Play(e, 1, 1000);
        int ev = Edges(a);
        Check("SID: plays, songs differ, restart repeats", Peak(a) > 0.05f && Hash(a) != Hash(b) && Hash(Play(e, 0, 1000)) == Hash(a), $"({Hash(a):X8} {Hash(b):X8})");
        Check("SID: PLAY at the PAL frame rate (25 note-ons)", ev is >= 23 and <= 26, $"({ev})");
        int ec = Edges(Play(MusicEngines.Open(TestSid("cia"), "cia.sid"), 0, 1000));
        Check("SID: CIA speed (timer 4000h: 30 note-ons)", ec is >= 29 and <= 32, $"({ec})");
        int ei = Edges(Play(MusicEngines.Open(TestSid("irq"), "irq.sid"), 0, 1000));
        Check("SID: interrupt-driven PSID on the VIC's raster interrupt through the KERNAL vector (25 note-ons)", ei is >= 23 and <= 26, $"({ei})");
        var r = MusicEngines.Open(TestSid("rsid"), "r.sid");
        int er = Edges(Play(r, 0, 1000));
        Check("SID: RSID on CIA 1's interrupt (30 note-ons)", r.Tags.Format == "RSID" && er is >= 28 and <= 31, $"({er})");
        var withLoad = TestSid("rsid"); withLoad[8] = 0x10;
        bool broke; try { MusicEngines.Open(withLoad, "rules.sid"); broke = false; } catch (InvalidDataException) { broke = true; }
        Check("SID: an RSID with a load address in its header refused (the format's rules)", broke);
        var basic = TestSid("rsid"); basic[0x77] |= 0x02;
        bool refused; try { MusicEngines.Open(basic, "basic.sid"); refused = false; } catch (InvalidDataException) { refused = true; }
        Check("SID: RSID BASIC tunes refused with a message", refused);
        var big = TestSid(); big[8] = 0xFF; big[9] = 0x00; // load FF00h: 300h bytes do not fit
        try { MusicEngines.Open(big, "big.sid"); refused = false; } catch (InvalidDataException) { refused = true; }
        Check("SID: data past 64 KB refused", refused);
        if (e is SidEngine se)
        {
            se.Model = CommodoreCore.SidModel.Mos8580;
            Check("SID: the 8580 sounds different", Hash(Play(se, 0, 1000)) != Hash(a));
        }
        HostileSamples.Add(("SID", TestSid(), ".sid"));
        HostileSamples.Add(("RSID", TestSid("rsid"), ".sid"));
    }
}
