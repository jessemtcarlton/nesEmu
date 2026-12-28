using MsxCore;
using NesCore.Systems;

/// <summary>The overclock's start conditions and display gates, on synthetic machines (no ROM set: the default run has them).
///   The settle: no extra time in the first <see cref="Enhancements.SettleFrames"/> - 1 frames (3 s at 60 Hz), extra time a few frames later.
///   The display gate: a machine whose picture is off (display register, forced blank, LCD off) gives no extra time at all; the
///   Atari computers have no picture gate (their hold is the OS's wait, not the display's).
///   The Game Boy's OAM DMA: a spinner in HRAM that starts an OAM DMA gets less than the frame's full budget in that frame; the same
///   spinner without the DMA gets all of it.
///   The MSX: +100% gives time and changes the state, blocked equals off, and a state round trip agrees with the continuous run.
/// </summary>
static partial class EnhanceTest
{
    /// <summary>The extra time a core's overclock has given so far, whichever core it is (0 for a core without one).</summary>
    static long GivenBy(IConsoleCore core) => core switch
    {
        SmsCore.Sms s => s.OverclockCycles, MdCore.Md m => m.OverclockCycles, PceCore.Pce p => p.OverclockCycles,
        GbCore.GameBoy g => g.OverclockCycles, SnesCore.Snes s => s.OverclockClocks, GbaCore.Gba g => g.OverclockCycles,
        MsxCore.Msx m => m.OverclockCycles, AtariCore.Atari8 a => a.OverclockCycles, _ => 0,
    };

    /// <summary>A synthetic machine for the start checks: <paramref name="Make"/> gives one with its program spinning, and
    /// <paramref name="Display"/> turns its picture on or off (null: the core has no picture gate). <paramref name="Boot"/> frames
    /// run before the picture is switched (the MSX's BIOS starts its own screen first).</summary>
    sealed record Gate(string Name, Func<IConsoleCore> Make, Action<IConsoleCore, bool>? Display, int Boot = 0);

    /// <summary>The MSX's BIOS start: its screen is set up by then (the sprite scenes wait the same).</summary>
    const int MsxBootFrames = 120;

    static readonly Gate[] Gates =
    [
        new("Master System", SpinSms, (c, on) => SegaReg(((SmsCore.Sms)c).Vdp, 1, (byte)(on ? 0x40 : 0x00))),
        new("Mega Drive", MdMachine, (c, on) => MdWrite(((MdCore.Md)c).Vdp, (ushort)(on ? 0x8144 : 0x8104))),
        new("PC Engine", SpinPce, (c, on) => WritePce((PceCore.Pce)c, 5, (ushort)(on ? 0x0080 : 0x0000))),
        new("MSX2", () => MsxTest.Machine(MsxModel.Msx2, MsxSpinCartridge()), (c, on) => MsxDisplay((MsxCore.Msx)c, on), MsxBootFrames),
        new("Game Boy", SpinningGameBoy, (c, on) => ((GbCore.GameBoy)c).Ppu.WriteLcdc((byte)(on ? 0x91 : 0x11))),
        new("Game Boy Advance", SpinGba, (c, on) => ((GbaCore.Gba)c).Write16(0x04000000, (ushort)(on ? 0x0000 : 0x0080), false)),
        new("Super NES", () => SnesScene().Make(), (c, on) => ((SnesCore.Snes)c).Write(0x2100, (byte)(on ? 0x0F : 0x80))),
        new("Atari 800XL", SpinAtari, null),
    ];

    static void Frame(IConsoleCore core)
    {
        core.RunFrame();
        while (core.ReadSamples(Drain) > 0) { }
    }

    static IConsoleCore SpinSms()
    {
        var rom = new byte[0x8000];
        rom[0] = 0x18; rom[1] = 0xFE; // JR *
        var sms = new SmsCore.Sms { SampleRate = 48000 };
        sms.Load(rom, SmsTest.ModelOf(ConsoleSystem.MasterSystem), "spin.sms");
        return sms;
    }

    static IConsoleCore SpinPce()
    {
        var image = new byte[0x8000];
        image[0] = 0x80; image[1] = 0xFE; // BRA *
        var pce = new PceCore.Pce { SampleRate = 48000 };
        pce.Load(image, false, "spin");
        return pce;
    }

    static IConsoleCore SpinGba()
    {
        var g = new GbaCore.Gba { RtcStartTime = 0 };
        ((IConsoleCore)g).SampleRate = 48000;
        g.Load(GbaTest.SyntheticRom()); // B . at its entry: spins
        return g;
    }

    static IConsoleCore SpinAtari()
    {
        var a = new AtariCore.Atari8(AtariCore.Atari8Model.Xl) { SampleRate = 48000 };
        a.Load("hello8.xex", CoreTest.Hello8());
        return a;
    }

    /// <summary>An MSX cartridge whose INIT spins: DI, then INC (HL) on RAM 0xE000 in a loop. The overclock's held time ends when the
    /// Z80 halts, and the built-in test cartridge halts while it waits for the frame interrupt, so it would give no time at all. The
    /// count in RAM is what the held time changes (a loop that changed nothing would leave the state hash equal).</summary>
    static byte[] MsxSpinCartridge()
    {
        var r = new byte[0x4000];
        r[0] = (byte)'A'; r[1] = (byte)'B'; r[2] = 0x10; r[3] = 0x40; // the signature; INIT at 0x4010
        r[0x10] = 0xF3;                       // DI
        r[0x11] = 0x21; r[0x12] = 0x00; r[0x13] = 0xE0; // LD HL,0E000h
        r[0x14] = 0x34;                       // loop: INC (HL)
        r[0x15] = 0x18; r[0x16] = 0xFD;       // JR loop
        return r;
    }

    /// <summary>The MSX's screen: the display bit of register 1 (the BIOS sets it again after its own start, so a check turns it
    /// after the boot).</summary>
    static void MsxDisplay(MsxCore.Msx m, bool on)
    {
        var vdp = m.Vdp;
        vdp.WriteControl((byte)(on ? 0x40 : 0x00), 0); vdp.WriteControl(0x81, 0);
    }

    static void SettleCheck(Gate g)
    {
        var core = g.Make();
        ((IEnhancedCore)core).Enhancements = new Enhancements(false, 100, false);
        for (int f = 0; f < g.Boot; f++) Frame(core);
        g.Display?.Invoke(core, true);
        for (int f = g.Boot; f < Enhancements.SettleFrames; f++) Frame(core);
        long early = GivenBy(core);
        for (int f = 0; f < 5; f++) Frame(core);
        long later = GivenBy(core);
        Check(early == 0 && later > 0,
            $"  {g.Name}: no extra time in the first {Enhancements.SettleFrames} frames ({early} cycles), extra time 5 frames later ({later} cycles)");
    }

    /// <summary>A machine whose picture is off gives no extra time, however long it runs past the settle.</summary>
    static void GateCheck(Gate g)
    {
        var core = g.Make();
        ((IEnhancedCore)core).Enhancements = new Enhancements(false, 100, false);
        for (int f = 0; f < g.Boot; f++) Frame(core);
        g.Display!(core, false);
        for (int f = g.Boot; f < Enhancements.SettleFrames + 5; f++) Frame(core);
        long given = GivenBy(core);
        Check(given == 0, $"  {g.Name}: picture off ({Enhancements.SettleFrames + 5} frames past the settle): no extra time ({given} cycles)");
    }

    /// <summary>The Game Boy's OAM DMA in the hold: a spinner whose loop lives in HRAM and starts an OAM DMA each time round (its
    /// DMA ends the hold), against the same spinner without the DMA: the frame's full budget is the plain one's.</summary>
    static GbCore.GameBoy GbDmaSpinner()
    {
        var rom = new byte[0x8000];
        rom[0x100] = 0x00; rom[0x101] = 0xC3; rom[0x102] = 0x50; rom[0x103] = 0x01; // NOP; JP 0x0150
        // the loop, copied to HRAM at 0xFF80 (LD A,n; LD (0xFF80+i),A): LD A,0xC0; LDH (0x46),A (the OAM DMA from 0xC000); JR 0xFF80
        byte[] loop = [0x3E, 0xC0, 0xE0, 0x46, 0x18, 0xFA];
        int p = 0x150;
        for (int i = 0; i < loop.Length; i++) { rom[p++] = 0x3E; rom[p++] = loop[i]; rom[p++] = 0xEA; rom[p++] = (byte)(0x80 + i); rom[p++] = 0xFF; }
        rom[p++] = 0xC3; rom[p++] = 0x80; rom[p++] = 0xFF; // JP 0xFF80
        var gb = new GbCore.GameBoy { RequestedModel = GbCore.GbModel.Auto };
        gb.Load(rom, null);
        ((IConsoleCore)gb).SampleRate = 48000;
        return gb;
    }

    static void OamDmaHoldCheck()
    {
        var plain = SpinningGameBoy();
        var dma = GbDmaSpinner();
        ((IEnhancedCore)plain).Enhancements = new Enhancements(false, 100, false);
        ((IEnhancedCore)dma).Enhancements = new Enhancements(false, 100, false);
        for (int f = 0; f < Enhancements.SettleFrames + 5; f++) { Frame(plain); Frame(dma); }
        long a = GivenBy(plain);
        Frame(plain);
        long full = GivenBy(plain) - a;
        long b = GivenBy(dma);
        Frame(dma);
        long held = GivenBy(dma) - b;
        Check(full > 0 && held < full,
            $"  Game Boy: an OAM DMA started in the hold ends it: {held} cycles in that frame, the same spinner without the DMA {full} (the full budget)");
    }

    /// <summary>The MSX (no ROM set: the spinning cartridge from MsxSpinCartridge, since the built-in one halts): +100% gives time and changes the state,
    /// blocked equals off, and a state saved while the overclock runs loads into a new machine and agrees with the continuous run.</summary>
    static void MsxOverclock()
    {
        const int n = Enhancements.SettleFrames + 60, save = Enhancements.SettleFrames + 20;
        (uint[] Hashes, long Given, byte[] Snap) Run(int percent, bool blocked)
        {
            var m = MsxTest.Machine(MsxModel.Msx2, MsxSpinCartridge());
            m.Enhancements = new Enhancements(false, percent, false);
            m.OverclockBlocked = blocked;
            var hashes = new uint[n];
            byte[] snap = [];
            for (int f = 0; f < n; f++)
            {
                if (f == MsxBootFrames) MsxDisplay(m, true); // the picture on after the BIOS's start: the hold needs it
                Frame(m);
                hashes[f] = ((IConsoleCore)m).StateHash();
                if (f == save) { var ms = new MemoryStream(); ((IConsoleCore)m).SaveStateRaw(ms); snap = ms.ToArray(); }
            }
            return (hashes, m.OverclockCycles, snap);
        }
        var off = Run(0, false);
        var on = Run(100, false);
        var blockedRun = Run(100, true);
        int changed = FirstDiff(off.Hashes, on.Hashes);
        Check(on.Given > 0 && changed >= 0,
            $"  MSX2: +100% gives extra time ({on.Given} cycles) and changes the state (first different frame: {changed})");
        int same = FirstDiff(off.Hashes, blockedRun.Hashes);
        Check(blockedRun.Given == 0 && same < 0, $"  MSX2: overclock blocked (hardcore) equals off{(same >= 0 ? $" (differs from frame {same})" : "")}");
        var back = MsxTest.Machine(MsxModel.Msx2, MsxSpinCartridge());
        back.Enhancements = new Enhancements(false, 100, false);
        ((IConsoleCore)back).LoadStateRaw(on.Snap);
        int diff = -1;
        for (int f = save + 1; f < n && diff < 0; f++)
        {
            Frame(back);
            if (((IConsoleCore)back).StateHash() != on.Hashes[f]) diff = f;
        }
        Check(diff < 0, $"  MSX2: a state saved at frame {save} while the overclock runs loads and agrees with the continuous run{(diff >= 0 ? $" (differs from frame {diff})" : "")}");
    }

    static void OverclockStarts()
    {
        Console.WriteLine("enhancetest: overclock start conditions and display gates (synthetic machines)");
        foreach (var g in Gates) SettleCheck(g);
        foreach (var g in Gates)
        {
            if (g.Display == null) Console.WriteLine($"  {g.Name}: no picture gate (the hold is the OS's wait for a key, not the display's)");
            else GateCheck(g);
        }
        OamDmaHoldCheck();
    }
}
