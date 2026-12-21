namespace PmCore;

/// <summary>
/// BeamRacer's own Pokémon Mini BIOS: a 4 KiB image written from the public documentation, no code of the original. It has the
/// documented vector table (128 vectors at 0000h: reset, the hardware interrupts 03h-1Fh, the system calls 20h-4Ch); reset sets
/// the stack and the hardware up (in C#, <see cref="Pm"/>'s trap 0) and jumps to the cartridge's reset entry at 2102h; each
/// hardware interrupt jumps to the cartridge's 6-byte entry for it (2108h + 6 x its cartridge number, as the cartridge header
/// lists them); each system call runs a trap (the S1C88's undefined code FEh followed by the call number, then RETE) that the
/// console carries out (see Pm.Bios.cs). Vector 20h keeps its documented FFF1h.
/// </summary>
public static class PmBuiltInBios
{
    /// <summary>Where things are in the image.</summary>
    public const int ResetCode = 0x100, ReteStub = 0x180, IrqStubs = 0x200, CallStubs = 0x300, TrapOpcode = 0xFE;

    /// <summary>The image (do not modify).</summary>
    public static readonly byte[] Image = Build();

    /// <summary>The cartridge's entry number for a hardware interrupt (cartridge header: 2102h + 6 x n), or -1 for none.</summary>
    public static int CartridgeEntry(int irq) => irq switch
    {
        >= 0x03 and <= 0x10 => irq - 2,
        0x14 => 26,
        >= 0x15 and <= 0x1F => irq - 6,
        _ => -1,
    };

    static byte[] Build()
    {
        var b = new byte[PmBios.Size];
        Array.Fill(b, (byte)0xFF);
        void Vector(int n, int target) { b[n * 2] = (byte)target; b[n * 2 + 1] = (byte)(target >> 8); }
        void Jrl(int at, int target)
        {
            int d = target - (at + 2);
            b[at] = 0xF3;
            b[at + 1] = (byte)d;
            b[at + 2] = (byte)(d >> 8);
        }
        for (int n = 0; n < 128; n++) Vector(n, ReteStub);
        b[ReteStub] = 0xF9;

        // reset
        Vector(0, ResetCode);
        int p = ResetCode;
        void Emit(params byte[] code) { code.CopyTo(b, p); p += code.Length; }
        Emit(0xCF, 0x6E, 0x00, 0x20);   // LD SP, #2000h
        Emit(0xB4, 0x20);               // LD BR, #20h
        Emit(TrapOpcode, 0x00);         // trap 0: hardware set-up
        Emit(0x9F, 0xC0);               // LD SC, #C0h (interrupts masked)
        Emit(0xCE, 0xC4, 0x00);         // LD NB, #00h
        Jrl(p, 0x2102);                 // JRL 2102h: the cartridge

        // hardware interrupts: to the cartridge's entries
        for (int irq = 3; irq < 0x20; irq++)
        {
            int n = CartridgeEntry(irq);
            if (n < 0) continue;
            int at = IrqStubs + irq * 4;
            Jrl(at, 0x2102 + n * 6);
            Vector(irq, at);
        }

        // system calls
        Vector(0x20, 0xFFF1);
        for (int call = 0x21; call <= 0x4C; call++)
        {
            int at = CallStubs + (call - 0x20) * 4;
            b[at] = TrapOpcode;
            b[at + 1] = (byte)call;
            b[at + 2] = 0xF9; // RETE
            Vector(call, at);
        }
        "BeamRacer Pokemon Mini BIOS"u8.CopyTo(b.AsSpan(0xF00));
        return b;
    }
}
