using MusicCore;

static partial class MusicTest
{
    /// <summary>
    /// A synthetic HES rip: MPR0 = FFh (I/O), MPR1 = F8h (RAM), MPR7 = 00h (the rip at E000h). INIT (E000h) fills PSG channel 0
    /// with a square wave, sets a pitch from the song (frequency 40h x (song + 1)), keys it on, and turns on the VDC's vertical
    /// blank interrupt (ST0 #5, ST1 #8); the IRQ1 handler (E100h) acknowledges the VDC and toggles the channel, so there are 30
    /// note-ons a second.
    /// </summary>
    internal static byte[] TestHes(int start = 0)
    {
        var prg = new byte[0x2000];
        byte[] init =
        [
            0xAA,                                     // TAX
            0xA9, 0x00, 0x8D, 0x00, 0x08,             // channel 0
            0xA9, 0xFF, 0x8D, 0x01, 0x08,             // main balance
            0xA9, 0x00, 0x8D, 0x04, 0x08,             // off, wave index reset
            0xA0, 0x20,                               // LDY #32
            0x98, 0x29, 0x10, 0xF0, 0x02, 0xA9, 0x1F, // L: TYA; AND #10h; BEQ +2; LDA #1Fh
            0x8D, 0x06, 0x08, 0x88, 0xD0, 0xF3,       // STA 0806h; DEY; BNE L
            0x8A, 0x0A, 0x0A, 0x0A, 0x0A, 0x0A, 0x0A, 0x18, 0x69, 0x40, 0x8D, 0x02, 0x08, // frequency 40h x (song + 1)
            0xA9, 0x00, 0x8D, 0x03, 0x08,
            0xA9, 0xFF, 0x8D, 0x05, 0x08,
            0xA9, 0x9F, 0x8D, 0x04, 0x08,             // on, volume 31
            0x03, 0x05, 0x13, 0x08, 0x23, 0x00,       // VDC CR = 0008h: vertical blank interrupt
            0x60,
        ];
        init.CopyTo(prg, 0);
        byte[] irq = [0xAD, 0x00, 0x00, 0xAD, 0x00, 0x20, 0x49, 0x80, 0x8D, 0x00, 0x20, 0x09, 0x1F, 0x8D, 0x04, 0x08, 0x40];
        irq.CopyTo(prg, 0x100);
        prg[0x1FF8] = 0x00; prg[0x1FF9] = 0xE1;
        prg[0x1FFA] = 0x00; prg[0x1FFB] = 0xE1;
        var h = new List<byte>("HESM"u8.ToArray()) { 0, (byte)start, 0x00, 0xE0, 0xFF, 0xF8, 0, 0, 0, 0, 0, 0 };
        h.AddRange("DATA"u8.ToArray());
        h.AddRange(BitConverter.GetBytes((uint)prg.Length));
        h.AddRange(BitConverter.GetBytes(0u));
        h.AddRange(new byte[4]);
        h.AddRange(prg);
        return [.. h];
    }

    static void HesChecks()
    {
        var e = MusicEngines.Open(TestHes(1), "test.hes");
        Check("HES: format, system, start song", e.Tags.Format == "HES" && e.Tags.System == NesCore.Systems.ConsoleSystem.PcEngine && e.DefaultTrack == 1);
        var a = Play(e, 0, 1000); var b = Play(e, 1, 1000);
        Check("HES: plays, songs differ, restart repeats", Peak(a) > 0.05f && Hash(a) != Hash(b) && Hash(Play(e, 0, 1000)) == Hash(a), $"({Peak(a):F3})");
        int ev = Edges(a);
        Check("HES: the vertical blank interrupt drives the driver (30 note-ons)", ev is >= 28 and <= 31, $"({ev})");
        var bad = TestHes(); bad[0x18] = 0xFF; bad[0x19] = 0xFF; bad[0x1A] = 0xFF; bad[0x1B] = 0x7F;
        bool refused; try { MusicEngines.Open(bad, "bad.hes"); refused = false; } catch (InvalidDataException) { refused = true; }
        Check("HES: a block loading outside the address space refused", refused);
        HostileSamples.Add(("HES", TestHes(), ".hes"));
    }
}
