using System.Collections.Concurrent;
using System.Diagnostics;
using CommodoreCore;
using NesCore.Systems;

// The compat sweep's runner for the VIC-20 and the C64.
static partial class CompatTest
{
    /// <summary>A VIC-20 / C64 program, cartridge, tape or disk with BeamRacer's firmware (NES_CBM_ROMS: a folder holding the [BIOS]
    /// zips runs the originals instead), PAL by the file name; the script's pad on both joystick ports (A / B fire, Select =
    /// SPACE, Start = RETURN). The C64's port 1 shares CIA 1's lines with the keyboard, so the stick there types (right is "2", fire
    /// a shifted space) as on the original: READY. followed only by that still counts as READY. last.
    /// "basic-error" is BASIC's error message left on the screen (the program did not load or start). "basic-ready" is READY. as
    /// the last line on the screen: the program ended or never took over. READY. and errors count only as the video chip shows them
    /// (<see cref="Shown"/>). "loading" is READY. shown after the app's LOAD / RUN while a loader is at work (<see cref="LoaderAtWork"/>):
    /// no RUN is typed over it. For what the app starts by typing (programs, tapes,
    /// disks: LOAD and RUN) the harness types RUN once more and judges a second full run from there, as a user would; it never
    /// types for a cartridge, which the app starts by its own autostart alone. "utility" is READY. from a BASIC extension, freezer
    /// or other utility (a freezer / utility .crt type or a "(Program)" utility title) that shows it took over: its start screen
    /// differs from the bare machine's, or it moved a vector the firmware dispatches (on the built-in: 0314h-0319h) outside its ROMs (see TookOver). BASIC with broken pointers is a failure. A cartridge of a hardware
    /// type the core does not emulate (it runs as a plain ROM) is "unsupported", whatever it changed. "jam" is a CPU stopped on a jam opcode.</summary>
    static Result RunCbm(string rom, int frames, double seconds, string? shots, Stopwatch sw)
    {
        CbmMachine m;
        CbmContent content;
        CbmRoms? originals = null;
        string sysName = "CBM";
        try
        {
            var sys = RomFiles.Detect(rom);
            sysName = sys == ConsoleSystem.Vic20 ? "VIC20" : "C64";
            if (Environment.GetEnvironmentVariable("NES_CBM_ROMS") is { Length: > 0 } dir)
                originals = CbmRomFiles.Read(Path.Combine(dir, sys == ConsoleSystem.Vic20 ? @"Commodore - VIC-20\[BIOS] Commodore VIC-20 (USA).zip" : @"Commodore - 64\[BIOS] Commodore 64 (USA, Europe) (R3).zip"),
                    sys == ConsoleSystem.Vic20 ? CbmKind.Vic20 : CbmKind.C64, Path.Combine(dir, @"Commodore - 64\[BIOS] Commodore 1541 (World) (R2).zip"));
            m = CbmTest.Boot(rom, originals != null ? CbmFirmwareChoice.Original : CbmFirmwareChoice.BuiltIn, originals, out content);
        }
        catch (Exception ex) { return new Result(rom, sysName, "", 0, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }
        return JudgeCbm(m, rom, sysName, content, originals, frames, seconds, shots, sw);
    }

    /// <summary>The app's autostart types LOAD / RUN or SYS for this content (a program, a tape or a disk; not a cartridge).</summary>
    internal static bool TypedByApp(CbmContent content) =>
        content.Media is { Count: > 0 } || Path.GetExtension(content.FileName).ToLowerInvariant() is ".prg" or ".p00" or ".t64";

    /// <summary>Runs a machine loaded with <paramref name="content"/> for the sweep and classifies it (see <see cref="RunCbm"/>);
    /// <paramref name="originals"/>: the ROMs the machine runs, if not the built-in firmware.</summary>
    internal static Result JudgeCbm(CbmMachine m, string rom, string sysName, CbmContent content, CbmRoms? originals, int frames, double seconds, string? shots, Stopwatch sw)
    {
        bool typed = TypedByApp(content);
        string hw = m.RegionName;
        if (frames <= 0) frames = (int)Math.Round(seconds * m.FrameRate);
        var layers = LayerCheck.For(m);
        var p = new Probe();
        var watch = new CpuWatch();
        var hook = m.BeforeInstruction;
        watch.Attach(m);
        string status = "ok", detail = "";
        Run(m, p, layers, 0, frames, both: true, ref status, ref detail, "");
        // READY. and BASIC's errors count only as the video chip shows them: a loader's or title's picture over stale text in the
        // KERNAL's screen memory (0288h) is not READY.
        string screen = Shown(m).Text ?? "";
        bool atReady = status == "ok" && ReadyLast(screen) && !screen.Contains("  ERROR", StringComparison.Ordinal);
        var tk = atReady && IsUtility(rom, m) ? TookOver(m, content, originals, screen) : default;
        string? took = tk.Took;
        bool utility = took != null;
        // READY. shown, after the app's LOAD / RUN, while a loader is at work (the cassette line's interrupt, the 1541's motor, a
        // moved interrupt vector, code outside the ROMs): BASIC is not idle, so the harness does not type RUN (which would break
        // off a loader that runs on the interrupt). It is "loading" (flagged): the sweep cannot tell a load that goes on from one
        // that hangs. A cartridge is never typed for, so its READY. is judged as before
        string? busy = atReady && typed && !utility ? LoaderAtWork(m, BareRam(m, content, originals), watch) : null;
        if (busy != null)
        {
            atReady = false;
            status = "loading";
            detail = "READY. shown while " + busy;
        }
        // back at the power-on screen after a reset during the run (a loader's error exit): RUN would only run nothing again
        string? reset = watch.ResetAt >= 0 ? $"the machine was reset at frame {watch.ResetAt}" : null;
        if (atReady && typed && !utility && reset == null)
        {
            // READY. with no error after the app's LOAD / RUN: a program that waits for RUN, ended, or never took over. Clear what the
            // stick typed (CLR through the keyboard buffer, 0277h with its count in C6h on both machines), type RUN, and judge a second
            // run of the same length from there with its own picture history (the frozen check counts from the RUN), port 2 alone
            m.Ram[0x0277] = 0x93; m.Ram[0xC6] = 1;
            for (int f = 0; f < 5; f++) { m.ApplyInput(new NesCore.Systems.InputFrame()); m.RunFrame(); }
            m.AutoType("RUN\r");
            p = new Probe();
            Run(m, p, layers, frames, frames, both: false, ref status, ref detail, " (after RUN)");
            screen = Shown(m).Text ?? "";
            atReady = status == "ok" && ReadyLast(screen) && !screen.Contains("  ERROR", StringComparison.Ordinal);
            busy = atReady ? LoaderAtWork(m, BareRam(m, content, originals), watch) : null;
            if (busy != null) { atReady = false; status = "loading"; detail = "after RUN, READY. shown while " + busy; }
            else if (status == "ok" && !atReady) detail = "after RUN";
        }
        if (status == "ok" && screen.Contains("  ERROR", StringComparison.Ordinal) && screen.Contains("READY.", StringComparison.Ordinal))
        {
            status = "basic-error";
            detail = screen.Split('\n').FirstOrDefault(l => l.Contains("ERROR", StringComparison.Ordinal))?.Trim() ?? "";
        }
        else if (atReady && m is C64 { Cart: { } cart } && !C64Cartridge.Emulates(cart.Hardware))
        {
            // a freezer or utility type this core does not emulate runs as a plain ROM: it cannot have taken over, whatever it changed
            status = "unsupported";
            detail = $"cartridge type {cart.Hardware} runs as a plain ROM: the bare machine's READY.";
        }
        else if (atReady && tk.Broken != null)
        {
            // the pointers are broken before anything is judged: no line can be stored, so the READY. is not a utility at work
            status = "basic-error";
            detail = tk.Broken;
        }
        else if (atReady && tk.Unsupported != null)
        {
            status = "unsupported";
            detail = tk.Unsupported;
        }
        else if (atReady && utility && Finish(rom, sysName, hw, m.ContentCrc, 0, "ok", "", m.FrameBuffer, m.FrameWidth, m.FrameHeight, p, frames, null, sw).Status == "ok")
        {
            // the picture is judged first: a READY. over a blank or frozen picture stays "ok" here, and Finish gives it that status
            status = "utility";
            detail = "READY. from a BASIC extension or utility that took over: " + took;
        }
        else if (atReady && !utility)
        {
            // back at READY with nothing else on top: the program ended, broke off or never took over the machine
            status = "basic-ready";
            detail = reset ?? screen.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0 && l != "READY." && !Typed(l)) ?? "";
        }
        m.BeforeInstruction = hook;
        var res = Finish(rom, sysName, hw, m.ContentCrc, m is Vic20 v ? (int)v.Expansion : ((C64)m).Cart?.Hardware ?? -1, status, detail, m.FrameBuffer, m.FrameWidth, m.FrameHeight, p, frames, shots, sw, layers);
        // a still or one-colour picture while the tape still plays (its pulses moved on in the last second) or the 1541's motor
        // still turns: a load that may outlast the sweep, said in the reason
        string? still = watch.TapeMoved >= 0 && m.Frames - watch.TapeMoved <= (long)Math.Round(m.FrameRate) ? "the tape still playing at the end"
            : m is C64 { TrueDrive.MotorOn: true } ? "the 1541's motor still on at the end" : null;
        return still != null && res.Status is "frozen" or "blank-end" or "blank" ? res with { Detail = $"{res.Detail}; {still}".TrimStart(';', ' ') } : res;
    }

    // runs n frames of the script from frame `from` (both ports, or port 2 alone), feeding the probe; a jam or an exception ends it
    static void Run(CbmMachine m, Probe p, LayerCheck? layers, int from, int n, bool both, ref string status, ref string detail, string when)
    {
        try
        {
            for (int f = from; f < from + n; f++)
            {
                var input = new NesCore.Systems.InputFrame();
                byte b = DiffTest.DefaultInput(f);
                input[0] = b;
                if (both) input[1] = b;
                m.ApplyInput(input);
                layers?.Before();
                m.RunFrame();
                layers?.After();
                p.After(m.FrameBuffer, m.FrameWidth * m.FrameHeight, m.ReadSamples, true);
                if (m.Cpu.Jammed) { status = "jam"; detail = $"CPU jammed at frame {f} PC=${m.Cpu.PC:X4}{when}"; return; }
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
    }

    internal static bool ReadyLast(string screen)
    {
        // READY. on the last line, or followed only by what joystick 1 types on the C64
        var lines = screen.Split('\n').Select(l => l.Trim()).ToList();
        int i = lines.FindLastIndex(l => l == "READY.");
        return i >= 0 && lines.Skip(i + 1).All(Typed);
    }

    // a line of what joystick 1 types through CIA 1's keyboard lines: "2" (right), the shifted space of fire, which the screen
    // text shows as "#" (any screen code from 40h up), and the shifted "2" of right and fire together, a quote, which the original
    // KERNAL gives when both land in one scan; spaces between
    static bool Typed(string line) => line.All(c => c is '2' or ' ' or '#' or '"');

    /// <summary>A program whose READY. may be what it is meant to show: a C64 cartridge of a freezer / utility hardware type from the
    /// .crt type list (Action Replay 1, KCS Power Cartridge 2, Final Cartridge III 3, Atomic Power 9, Epyx FastLoad 10, Final
    /// Cartridge 13, Super Snapshot 5 20), or a "(Program)" title of a family that extends BASIC or the loader and comes up at READY
    /// (fast loaders, BASIC extensions, languages, monitors started from BASIC). It counts as a utility only when
    /// <see cref="TookOver"/> finds what it did.</summary>
    static bool IsUtility(string rom, CbmMachine m)
    {
        if (m is C64 { Cart.Hardware: 1 or 2 or 3 or 9 or 10 or 13 or 20 }) return true;
        string name = Path.GetFileName(rom);
        return name.Contains("(Program)", StringComparison.Ordinal) && UtilityFamilies.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase));
    }

    static readonly string[] UtilityFamilies =
    [
        "Final Cartridge", "Action Replay", "Super Snapshot", "Fast Load", "Quickload", "Speedsaver", "Warp Speed", "Disk Booster", "Hypra-Disk",
        "Simons' BASIC", "Super Expander", "ExBASIC", "BASIC V", "BASIC 4", "Combasic", "Magic Formel", "FORTH", "COMAL", "Toolkit",
        "Programmer's Aid", "64MON", "VicTool", "Cassette Turbo", "VC Extra",
    ];

    /// <summary>What <see cref="TookOver"/> found: a takeover (Took: a vector the firmware dispatches moved outside its ROMs, or the start
    /// screen has a line the bare machine's has not, and BASIC is sound), a change the built-in firmware cannot run (Unsupported: a hook of
    /// vectors the built-in does not call), or pointers that leave BASIC unable to store a line (Broken, a failure).</summary>
    internal readonly record struct Takeover(string? Took = null, string? Unsupported = null, string? Broken = null);

    /// <summary>Whether a utility took over, judged by what the firmware actually runs, in this order: BASIC's pointers must be sound (TXTTAB
    /// and MEMSIZ not 0000h, TXTTAB below MEMSIZ), or no line can be stored, which is a failure, never a utility. On the built-in, the
    /// built-in BASIC calls Chrout, LoadFile and SaveFile directly and runs none of the vectors at 0300h-030Bh or 031Ah-0333h, so a change
    /// there that points outside the firmware is unsupported (needs the original BASIC or KERNAL), before any other judgement. Then a readable
    /// line on the start screen the bare machine's has not. Then a vector the firmware dispatches through and that now points outside its
    /// ROMs: on the built-in the IRQ, BRK and NMI vectors (0314h-0319h); with the original ROMs 0300h-0333h except 030Ch-0313h, which neither
    /// dispatches through. MEMSIZ alone is not a takeover: nothing the firmware runs shows it.
    /// The bare machine is the same model, region, firmware and (VIC-20) memory expansion with nothing loaded; for a C64
    /// cartridge, with the same cartridge plugged in but its CBM80 signature cleared (<see cref="Inert"/>), so the KERNAL starts
    /// BASIC with the cartridge's ROM where it is (BASIC's free memory ends below it).</summary>
    internal static Takeover TookOver(CbmMachine m, CbmContent content, CbmRoms? originals, string screen)
    {
        var (banner, ram) = Bare(m, content, originals);
        int txt = m.Ram[0x2B] | m.Ram[0x2C] << 8, mem = m.Ram[0x37] | m.Ram[0x38] << 8;
        if (txt == 0 || mem == 0 || txt >= mem)
            return new(Broken: $"BASIC's pointers broken: no line can be stored (TXTTAB {txt:X4}h, MEMSIZ {mem:X4}h)");
        var now = Fingerprint(m);
        bool builtIn = originals == null;
        for (int a = 0x0300; a <= 0x0332; a += 2)
        {
            int off = 2 + a - 0x0300;
            if (now[off] == ram[off] && now[off + 1] == ram[off + 1]) continue;
            if (!builtIn || !OutsideFirmware(m, now[off] | now[off + 1] << 8)) continue;
            if (a < 0x030C) return new(Unsupported: "hooks BASIC's vectors (0300h-030Bh), which the built-in BASIC does not use (needs the original BASIC)");
            if (a >= 0x031A) return new(Unsupported: $"hooks KERNAL I/O vectors the built-in BASIC does not call ({a:X4}h; needs the original BASIC or KERNAL)");
        }
        if (Banner(screen).FirstOrDefault(l => !Typed(l) && Readable(l) && !banner.Contains(l)) is { } own)
            return new(Took: $"its start screen (\"{own}\")");
        for (int a = 0x0300; a <= 0x0332; a += 2)
        {
            bool dispatched = builtIn ? a is >= 0x0314 and <= 0x0318 : a < 0x030C || a >= 0x0314;
            int off = 2 + a - 0x0300;
            if (!dispatched || now[off] == ram[off] && now[off + 1] == ram[off + 1]) continue;
            if (OutsideFirmware(m, now[off] | now[off + 1] << 8)) return new(Took: $"the vector at {a:X4}h");
        }
        return default;
    }

    /// <summary>Whether a vector's new value points outside the firmware's ROMs, into RAM or a cartridge's window. C64: below A000h (RAM, and
    /// the cartridge's ROML at 8000h), C000h-CFFFh (RAM), DE00h-DFFFh (the cartridge's I/O, with a cartridge), and A000h-BFFFh only where the
    /// cartridge maps its ROMH (EXROM and GAME both active). VIC-20: below 8000h (RAM and the expansion and cartridge windows), and
    /// A000h-BFFFh (the cartridge). The BASIC and KERNAL ROMs and the character ROM are the firmware's.</summary>
    static bool OutsideFirmware(CbmMachine m, int v) => m is C64 c
        ? v < 0xA000 || v is >= 0xC000 and < 0xD000 || (v is >= 0xDE00 and < 0xE000 && c.Cart != null) || (v is >= 0xA000 and < 0xC000 && c.Cart is { Exrom: true, Game: true })
        : v < 0x8000 || v is >= 0xA000 and < 0xC000;

    // a line of the start screen counts only when it holds text a reader can read: three letters or digits (screen codes from 40h up
    // show as "#" in CbmTest.Screen, and a stray character is not a start screen)
    static bool Readable(string line) => line.Count(c => char.IsLetterOrDigit(c)) >= 3;

    // the bare machine's vectors for the loader check, or null when the bare machine cannot be made (a cartridge whose copy with
    // its signature cleared is not one the machine loads)
    static byte[]? BareRam(CbmMachine m, CbmContent content, CbmRoms? originals)
    {
        try { return Bare(m, content, originals).Ram; }
        catch (InvalidDataException) { return null; }
    }

    static readonly ConcurrentDictionary<string, (string[] Banner, byte[] Ram)> _bare = new();

    static (string[] Banner, byte[] Ram) Bare(CbmMachine m, CbmContent content, CbmRoms? originals)
    {
        var mem = m is Vic20 v ? v.Expansion : default;
        bool cart = m is C64 { Cart: not null };
        string key = $"{m.Kind} {m.Pal} {m.FirmwareChoice} {(int)mem} {originals?.Id} {(cart ? m.ContentCrc : 0)}";
        return _bare.GetOrAdd(key, _ =>
        {
            CbmMachine b = m.Kind == CbmKind.C64 ? new C64(m.Pal) : new Vic20(m.Pal) { MemoryOverride = mem };
            b.SampleRate = 44100;
            b.SetOriginals(originals);
            b.FirmwareChoice = m.FirmwareChoice;
            if (cart) b.Load(content.FileName, Inert(content.Data));
            else b.Load("bare.prg", [0x01, m.Kind == CbmKind.C64 ? (byte)0x08 : (byte)0x10, 0, 0]);
            var buf = new float[8192];
            for (int f = 0; f < 300; f++) { b.ApplyInput(default); b.RunFrame(); while (b.ReadSamples(buf) > 0) { } }
            return (Banner(CbmTest.Screen(b)), Fingerprint(b));
        });
    }

    /// <summary>A C64 cartridge image (.crt or raw) with the CBM80 signature at 8004h cleared in its bank-0 ROM at 8000h.</summary>
    internal static byte[] Inert(byte[] data)
    {
        var d = (byte[])data.Clone();
        if (CrtFile.IsCrt(d))
        {
            int head = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(0x10));
            if (head < 0x40 || head > d.Length) head = 0x40;
            for (int p = head; p + 16 <= d.Length && d.AsSpan(p, 4).SequenceEqual("CHIP"u8);)
            {
                int len = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(p + 4));
                int bank = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p + 10));
                int addr = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p + 12));
                if (bank == 0 && addr == 0x8000) Clear(d, p + 16);
                if (len < 16) break;
                p += len;
            }
        }
        else { Clear(d, 0); Clear(d, 2); } // a raw dump, with or without a $8000 load address in front
        return d;

        static void Clear(byte[] d, int at)
        {
            if (at + 9 <= d.Length && d.AsSpan(at + 4, 5).SequenceEqual((ReadOnlySpan<byte>)[0xC3, 0xC2, 0xCD, 0x38, 0x30])) d.AsSpan(at + 4, 5).Clear();
        }
    }

    static string[] Banner(string screen) => [.. screen.Split('\n').Select(l => l.Trim()).TakeWhile(l => l != "READY.")];

    static byte[] Fingerprint(CbmMachine m) => [m.Ram[0x37], m.Ram[0x38], .. m.Ram.AsSpan(0x0300, 0x34)];
}
