using GbCore;
using GbaCore;
using MdCore;
using NesCore.Systems;
using PceCore;
using SmsCore;
using SnesCore;

/// <summary>
/// statewalk: the hostile state checks of coretest on their own, so that a core can be checked without the whole coretest run:
/// the lengths and nulls of a probe state, then <see cref="CoreTest.StateFileMutations"/> on the real cores, each built the way its
/// coretest section builds it.
/// </summary>
static partial class CoreTest
{
    public static int RunStateWalk(string[] args)
    {
        _fail = 0;
        var names = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Want(string n) => names.Count == 0 || names.Contains(n);
        if (names.Count == 0 || names.Contains("lengths")) StateLengths(); // the hostile lengths and nulls (CoreTest.StateHostile.cs)
        if (Want("gb") || Want("gbc")) GameBoyWalk();
        if (Want("snes")) SnesWalk();
        if (Want("gba")) GbaWalk();
        if (Want("pce")) PceWalk();
        if (Want("md")) MdWalk();
        if (Want("sms")) SmsWalk();
        Console.WriteLine(_fail == 0 ? "statewalk: all passed" : $"statewalk: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static void GameBoyWalk()
    {
        string b = Path.Combine("testroms", "gb", "blargg");
        foreach (var (rom, model) in new[]
        {
            (Path.Combine(b, "dmg_sound", "dmg_sound", "dmg_sound.gb"), GbModel.Dmg),
            (Path.Combine(b, "cgb_sound", "cgb_sound", "cgb_sound.gb"), GbModel.Cgb),
        })
        {
            Func<IConsoleCore?> make = () => GbBoot(rom, model);
            if (make() is not { } probe) continue;
            StateFileMutations(make, ConsoleSystems.Name(probe.System), 40);
        }
    }

    static void SnesWalk()
    {
        string music = Path.Combine("testroms", "snes", "peterlemon", "SPC700", "Twinkle", "Twinkle.sfc");
        string rom = File.Exists(music) ? music : Path.Combine("testroms", "snes", "gilyon", "spctest", "spctest.sfc");
        if (!File.Exists(rom)) { Check(false, $"super nes: missing {rom} (scripts/fetch-snes-testroms.sh)"); return; }
        byte[] data = File.ReadAllBytes(rom);
        Func<IConsoleCore?> make = () => { var s = new Snes { SampleRate = 48000 }; s.Load(data); return s; };
        StateFileMutations(make, ConsoleSystems.Name(make()!.System), 40);
    }

    static void GbaWalk()
    {
        string rom = Path.Combine("testroms", "gba", "jsmolka", "nes", "nes.gba");
        if (!File.Exists(rom)) { Check(false, $"game boy advance: missing {rom} (scripts/fetch-gba-testroms.sh)"); return; }
        byte[] data = File.ReadAllBytes(rom);
        Func<IConsoleCore?> make = () => { var g = new Gba { SampleRate = 48000, RtcStartTime = 1700000000 }; g.Load(data); return g; };
        StateFileMutations(make, ConsoleSystems.Name(make()!.System), 40);
    }

    static void PceWalk()
    {
        var card = PceTestCard.Build();
        Func<IConsoleCore?> make = () => { var p = new Pce { SampleRate = 48000, Multitap = true }; p.Load(card, false, "test card (Japan).pce"); p.Multitap = true; return p; };
        PceCutState((Pce)make()!, "PC Engine test card");
        StateFileMutations(make, "PC Engine test card", 40);
    }

    static void MdWalk()
    {
        string rom = Path.Combine("testroms", "md", "240p", "240pSuite-1.21.bin");
        if (!File.Exists(rom)) { Check(false, $"mega drive: missing {rom} (scripts/fetch-md-testroms.sh)"); return; }
        byte[] data = MdCartridge.Normalize(File.ReadAllBytes(rom));
        Func<IConsoleCore?> make = () => { var m = new Md { SampleRate = 48000, RegionOverride = MdRegion.Usa }; m.Load(data, "240pSuite.bin"); return m; };
        StateFileMutations(make, "Mega Drive 240p suite", 40);
    }

    static void SmsWalk()
    {
        string rom = Path.Combine("testroms", "sms", "vdptest", "VDPTEST.sms");
        if (!File.Exists(rom)) { Check(false, $"sega: missing {rom} (scripts/fetch-sms-testroms.sh)"); return; }
        byte[] data = File.ReadAllBytes(rom);
        Func<IConsoleCore?> make = () => { var s = new Sms { SampleRate = 48000 }; s.Load(data, SmsModel.MasterSystem, "VDPTEST.sms"); return s; };
        StateFileMutations(make, "Master System VDP test", 40);
    }
}
