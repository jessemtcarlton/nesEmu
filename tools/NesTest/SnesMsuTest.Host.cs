using NesCore;
using NesCore.NetplayContent;
using NesCore.Systems;
using NesEmu;
using SnesCore;

// The MSU-1 checks at the host: the netplay refusal, the movie render with the game's files (against live play), the movie flag,
// closing a game lets go of its files, and the sum of the chip and the S-DSP is held under full scale (part of msutest).
static partial class SnesMsuTest
{
    /// <summary>The soft limit: a sum over 0.9 bends under full scale instead of clipping at 1, and a sum well under 0.9 is left as it is
    /// (the chip's own sample is a few thousandths of full scale here).</summary>
    static void SoftLimit(SnesMsuMedia media)
    {
        var m = Chip(media);
        Select(m, 1);
        m.Write(6, 255);
        m.Write(7, 0x01);
        Run32k(m, 400); // the volume is reached
        float l = 0.99f, r = 0.99f;
        m.Mix(1.0, ref l, ref r);
        Check(l < 1f && l > 0.95f, $"soft limit: a sum over 0.9 bends under full scale, not clipped at 1 ({l:F4})");
        float z = 0, zr = 0;
        m.Mix(1.0, ref z, ref zr); // the chip's own sample at this moment (Mix does not move the position)
        float q = 0.25f, qr = 0.25f;
        m.Mix(1.0, ref q, ref qr);
        Check(Math.Abs(q - (0.25f + z)) < 1e-6f, $"soft limit: a quiet sum is left as it is, plus the chip's own sample ({q:F4} = 0.25 + {z:F4})");
        m.Dispose();
    }

    /// <summary>The probe ROM: $2002 read; it writes 1 to $0100 when it is the chip's 'S', else 2 (a branch on the chip's ID).</summary>
    static readonly byte[] BranchProgram =
    [
        0xAD, 0x02, 0x20, // LDA $2002
        0xC9, 0x53,       // CMP #'S'
        0xF0, 0x04,       // BEQ +4
        0xA9, 0x02,       // LDA #2
        0x80, 0x02,       // BRA +2
        0xA9, 0x01,       // LDA #1
        0x8D, 0x00, 0x01, // STA $0100
        0x80, 0xFE,       // BRA *
    ];

    static void HostChecks(string dir)
    {
        string folder = Path.Combine(dir, "host");
        Directory.CreateDirectory(folder);
        string game = Path.Combine(folder, "hostgame.sfc");
        File.WriteAllBytes(game, MakeRom(BranchProgram));
        File.WriteAllBytes(Path.Combine(folder, "hostgame.msu"), new byte[16]);
        File.WriteAllBytes(Path.Combine(folder, "hostgame-1.pcm"), PcmBytes(1000, 0, 9000, 50));
        var host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        host.LoadRom(game);
        Check(host.SnesActive && host.Snes.Msu != null, "host: the game's MSU-1 files beside it give the chip");

        // netplay: a host with such a game is refused, with a message that names the files
        string? refusal = null;
        try { host.CreateHostGame(false, null); }
        catch (NetplayException e) { refusal = e.Message; }
        Check(refusal != null && refusal.Contains("hostgame.msu", StringComparison.Ordinal) && refusal.Contains("hostgame-n.pcm", StringComparison.Ordinal),
            $"netplay: a host with MSU-1 files is refused with a message naming them (\"{refusal ?? "not refused"}\")");

        // the movie render: 120 frames on the render's own console, the same hash as the live game after the same frames, and the
        // probe branch went the chip's way ($0100 = 1) in both
        const int frames = 120;
        var renderCore = (SnesCore.Snes)host.MakeRenderCore(new Movie { System = ConsoleSystem.SuperNes, MsuChip = true });
        var live = host.Snes;
        for (int i = 0; i < frames; i++) { renderCore.RunFrame(); live.RunFrame(); }
        Check(renderCore.PeekBus(0x000100) == 1 && live.PeekBus(0x000100) == 1, "render: the probe branches on the chip's ID the same way in the render and in live play");
        Check(renderCore.StateHash() == live.StateHash(), "render: the render of the movie has the same state as live play after the same frames");
        renderCore.CloseMsu();

        // a movie recorded without the chip is refused for a game whose files are beside it (the render would not match it)
        string? mismatch = null;
        try { host.MakeRenderCore(new Movie { System = ConsoleSystem.SuperNes, MsuChip = false }); }
        catch (InvalidDataException e) { mismatch = e.Message; }
        Check(mismatch != null && mismatch.Contains("MSU-1", StringComparison.Ordinal), $"render: a movie recorded without the files is refused for a game that has them ({mismatch ?? "rendered"})");

        // the movie flag is in the file, and an old movie (no flag) reads without it
        var withChip = Movie.FromBytes(new Movie { System = ConsoleSystem.SuperNes, MsuChip = true }.ToBytes());
        var without = Movie.FromBytes(new Movie { System = ConsoleSystem.SuperNes }.ToBytes());
        Check(withChip.MsuChip && !without.MsuChip, "movie: the MSU-1 flag is stored and read back (a movie without it reads without it)");

        // a joiner whose copy has MSU-1 files runs the host's game without them (the host's copy has none): no chip, the same state
        string plainFolder = Path.Combine(dir, "plain");
        Directory.CreateDirectory(plainFolder);
        string plainGame = Path.Combine(plainFolder, "hostgame.sfc");
        File.WriteAllBytes(plainGame, MakeRom(BranchProgram));
        var hostPlain = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        hostPlain.LoadRom(plainGame);
        Check(hostPlain.SnesActive && hostPlain.Snes.Msu == null, "joiner: the host's copy of the game has no MSU-1 files");
        var offer = hostPlain.CreateHostGame(false, null);
        var joiner = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
        joiner.LoadRom(game);
        Check(joiner.SnesActive && joiner.Snes.Msu != null, "joiner: the joiner's own copy has its MSU-1 files");
        var load = new NetplayGameLoad
        {
            Offer = offer.Offer,
            Image = offer.Image,
            Base = new NetplayMatch
            {
                Candidate = new NetplayCandidate { Name = "hostgame.sfc", Key = game, Open = () => File.OpenRead(game) },
                Raw = MakeRom(BranchProgram),
                EntryName = "hostgame.sfc",
                Exact = true,
            },
        };
        var joined = (SnesCore.Snes)joiner.LoadNetplayGame(load, null);
        Check(joined.Msu == null, "joiner: the host's game runs without the joiner's MSU-1 files (no chip)");
        for (int i = 0; i < 60; i++) { joined.RunFrame(); hostPlain.Snes.RunFrame(); }
        Check(joined.StateHash() == hostPlain.Snes.StateHash(), "joiner: its state equals the host's after the same frames");

        // closing the game lets go of its files: the .msu can be deleted
        host.CloseGame();
        Check(host.Snes.Msu == null, "close: closing the game drops the MSU-1 chip");
        string msu = Path.Combine(folder, "hostgame.msu");
        string? deleteError = null;
        try { File.Delete(msu); }
        catch (IOException e) { deleteError = e.Message; }
        Check(deleteError == null && !File.Exists(msu), $"close: the .msu is free after the game is closed ({deleteError ?? "deleted"})");
    }
}
