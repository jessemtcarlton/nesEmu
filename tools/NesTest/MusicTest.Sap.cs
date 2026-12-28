using System.Text;
using MusicCore;

static partial class MusicTest
{
    /// <summary>A synthetic type B SAP rip at 2000h: INIT sets POKEY channel 1 (AUDF1 = 40h + 10h x song), PLAY (2040h) toggles its
    /// volume (AUDC1 AFh / 00h), so 25 note-ons a second at the PAL frame rate (FASTPLAY 312).</summary>
    internal static byte[] TestSap(string type = "B", string extra = "")
    {
        var code = new byte[0x50];
        byte[] init = [0xAA, 0xA9, 0x00, 0x8D, 0x08, 0xD2, 0x8A, 0x0A, 0x0A, 0x0A, 0x0A, 0x18, 0x69, 0x40, 0x8D, 0x00, 0xD2, 0xA9, 0x03, 0x8D, 0x0F, 0xD2, 0x60];
        byte[] play = [0xA5, 0x80, 0x49, 0xAF, 0x85, 0x80, 0x8D, 0x01, 0xD2, 0x60];
        init.CopyTo(code, 0); play.CopyTo(code, 0x40);
        string head = "SAP\r\nAUTHOR \"NesTest\"\r\nNAME \"SAP Test\"\r\nDATE \"2026\"\r\nSONGS 2\r\nDEFSONG 1\r\n"
            + $"TYPE {type}\r\nINIT 2000\r\nPLAYER 2040\r\nTIME 01:30.000\r\nTIME 00:45.500 LOOP\r\n" + extra;
        var bin = new List<byte> { 0xFF, 0xFF, 0x00, 0x20, (byte)(code.Length - 1), 0x20 };
        bin.AddRange(code);
        return [.. Encoding.Latin1.GetBytes(head), .. bin];
    }

    static void SapChecks()
    {
        var e = MusicEngines.Open(TestSap(), "test.sap");
        Check("SAP: tags, songs, times", e.Tags.Title == "SAP Test" && e.Tags.Artist == "NesTest" && e.TrackCount == 2 && e.DefaultTrack == 1
            && e.Track(0).LengthMs == 90000 && e.Track(1).LengthMs == 45500 && e.Track(1).FadeMs > 0 && e.Track(0).FadeMs == 0,
            $"({e.Track(0).LengthMs} {e.Track(1).LengthMs})");
        var a = Play(e, 0, 1000); var b = Play(e, 1, 1000);
        Check("SAP: plays, songs differ, restart repeats", Peak(a) > 0.05f && Hash(a) != Hash(b) && Hash(Play(e, 0, 1000)) == Hash(a), $"({Peak(a):F3})");
        int ev = Edges(a);
        Check("SAP: PLAY every 312 lines (25 note-ons)", ev is >= 23 and <= 26, $"({ev})");
        int ef = Edges(Play(MusicEngines.Open(TestSap("B", "FASTPLAY 156\r\n"), "fast.sap"), 0, 1000));
        Check("SAP: FASTPLAY 156 (50 note-ons)", ef is >= 47 and <= 51, $"({ef})");
        bool refused; try { MusicEngines.Open(TestSap("D"), "d.sap"); refused = false; } catch (InvalidDataException) { refused = true; }
        Check("SAP: type D refused with a message", refused);
        HostileSamples.Add(("SAP", TestSap(), ".sap"));
    }
}
