using System.Diagnostics;
using System.Text;
using MusicCore;
using NesCore.Music;

/// <summary>
/// The music player's engines and playlists as fuzz targets (music-*): each format's synthetic rip and the playlists, mutated. An
/// engine that opens a mutated file is started and rendered (its default track, a fifth of a second); a VGM also has a timing
/// bound (a DAC stream sample at the top of its range renders that in under two seconds: a finding when it takes longer).
/// </summary>
static class MusicFuzz
{
    const int RenderMs = 200;
    const long VgmBoundMs = 2000;

    /// <summary>Opens and plays a music file's bytes. The GSF's libraries are off here (the fuzzer has no folder for them).</summary>
    static void Play(byte[] d, string name, bool timed)
    {
        var e = MusicEngines.Open(d, name, libraries: false);
        var buf = new float[48 * RenderMs * 2];
        var sw = Stopwatch.StartNew();
        e.Start(e.DefaultTrack, 48000);
        e.Render(buf);
        _ = e.Track(e.DefaultTrack);
        if (timed && sw.ElapsedMilliseconds > VgmBoundMs)
            throw new InvalidOperationException($"{RenderMs} ms of {name} took {sw.ElapsedMilliseconds} ms (a bound of {VgmBoundMs} ms)");
    }

    internal static List<byte[]> VgmCorpus() => [MusicTest.PsgVgm(100), MusicTest.DacStreamVgm()];
    internal static void Vgm(byte[] d) => Play(d, "fuzz.vgm", timed: true);

    internal static List<byte[]> GbsCorpus() => [MusicTest.TestGbs()];
    internal static void Gbs(byte[] d) => Play(d, "fuzz.gbs", timed: false);

    internal static List<byte[]> SpcCorpus() => [MusicTest.TestSpc()];
    internal static void Spc(byte[] d) => Play(d, "fuzz.spc", timed: false);

    internal static List<byte[]> GsfCorpus() => [MusicTest.TestPsf(0x08000000, MusicTest.TestGbaRom(1792), "title=x\nlength=1:00\n")];
    internal static void Gsf(byte[] d) => Play(d, "fuzz.gsf", timed: false);

    internal static List<byte[]> HesCorpus() => [MusicTest.TestHes()];
    internal static void Hes(byte[] d) => Play(d, "fuzz.hes", timed: false);

    internal static List<byte[]> KssCorpus() => [MusicTest.TestKss(), MusicTest.TestKss("bank")];
    internal static void Kss(byte[] d) => Play(d, "fuzz.kss", timed: false);

    internal static List<byte[]> SidCorpus() => [MusicTest.TestSid(), MusicTest.TestSid("rsid")];
    internal static void Sid(byte[] d) => Play(d, "fuzz.sid", timed: false);

    internal static List<byte[]> SapCorpus() => [MusicTest.TestSap()];
    internal static void Sap(byte[] d) => Play(d, "fuzz.sap", timed: false);

    /// <summary>Extended playlist lines (escapes, track fields, times, loop fields): the parser refuses or parses every mutation.</summary>
    internal static List<byte[]> PlaylistCorpus() => [Encoding.UTF8.GetBytes("a.nsf::NSF,3,Title\\, x,2:10,0:20-,5,2\nb.kss::KSS,$0c\nc.vgm\n")];
    internal static void Playlist(byte[] d) => MusicPlaylist.Parse(MusicPlaylist.Decode(d), null);
}
