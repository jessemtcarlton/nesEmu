using NesCore.Systems;
using Ps1Core;

/// <summary>
/// coretest on the PlayStation (Ps1Core) with the user's BIOS (PS1_BIOS: the file, read in place; skipped without it), running the
/// BIOS with the drive empty from its memory card and CD player shell (700 frames in, past the intro, which reads no pad): determinism, rewind, run-ahead, rollback
/// netplay and movies with a power cycle, through <see cref="IConsoleCore"/> only.
/// </summary>
static partial class CoreTest
{
    static void Ps1CoreChecks()
    {
        Ps1BuiltInChecks();
        string? path = Environment.GetEnvironmentVariable("PS1_BIOS");
        if (path == null || !File.Exists(path))
        {
            Console.WriteLine("SKIP  PlayStation: no BIOS (PS1_BIOS)");
            return;
        }
        var bios = Ps1Bios.FromFile(path);
        Func<IConsoleCore?> make = () =>
        {
            var p = new Playstation { BiosFor = _ => bios };
            p.LoadBiosOnly();
            for (int i = 0; i < 700; i++) p.RunFrame(); // past the intro: the shell reads the pads
            return p;
        };
        var probe = make()!;
        string sys = ConsoleSystems.Name(probe.System);
        Check(probe.System == ConsoleSystem.PlayStation && probe.AudioChannels == 2 && probe.Input.Ports.Count == 8,
            $"{sys}: system, {probe.FrameRate:F2} fps, {probe.FrameWidth}x{probe.FrameHeight}, stereo, eight pads (two ports, each with a multitap)");
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
    }

    /// <summary>The same checks on BeamRacer's built-in BIOS (no file needed): a program that starts the pads through the BIOS
    /// (InitPAD2, StartPAD2) and adds pad 1's buttons into RAM every frame, so the input changes the state.</summary>
    static void Ps1BuiltInChecks()
    {
        var bios = Ps1BuiltInBios.For('U');
        var code = new AsmMips().AssembleText("""
                    .org 0x80010000
                    lui s0, 0x8008              ; buf1 at 80080000h, buf2 at 80080040h, the sum at 80080100h
                    move a0, s0
                    addiu a1, zero, 0x22
                    addiu a2, s0, 0x40
                    addiu a3, zero, 0x22
                    addiu t2, zero, 0xB0
                    jalr t2
                    addiu t1, zero, 0x12        ; InitPAD2
                    addiu t2, zero, 0xB0
                    jalr t2
                    addiu t1, zero, 0x13        ; StartPAD2
                    addiu a0, zero, 2
                    syscall                     ; ExitCriticalSection
            @loop:  lhu t0, 2(s0)
                    lw t1, 0x100(s0)
                    nop
                    addu t1, t1, t0
                    b @loop
                    sw t1, 0x100(s0)
            """, ".", "ps1pad.s", 0x80010000, 0x800);
        var exe = new byte[0x800 + 0x800];
        "PS-X EXE"u8.CopyTo(exe);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x10), 0x80010000);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x18), 0x80010000);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x1C), 0x800);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x30), 0x801FFF00);
        code.AsSpan(0, 0x800).CopyTo(exe.AsSpan(0x800));
        Func<IConsoleCore?> make = () =>
        {
            var p = new Playstation { BiosFor = _ => bios };
            p.LoadExe(exe);
            for (int i = 0; i < 60; i++) p.RunFrame();
            return p;
        };
        var probe = make()!;
        string sys = ConsoleSystems.Name(probe.System) + " (built-in BIOS)";
        Check(probe.System == ConsoleSystem.PlayStation && ((IBiosCore)probe).BiosId == 0, $"{sys}: the built-in BIOS, id 0");
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
    }
}
