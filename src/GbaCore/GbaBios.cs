using System.Buffers.Binary;

namespace GbaCore;

/// <summary>
/// The built-in replacement for the GBA BIOS, written for this project (Nintendo's BIOS is not shipped and was never read).
/// It is a 16 KiB image of ARM code assembled here from the encodings in the ARM Architecture Reference Manual: the exception
/// vectors, an IRQ dispatcher that calls the handler the game stores at 0x03007FFC (GBATEK "BIOS Interrupt handling"), and an
/// SWI dispatcher that saves the caller's state and then executes an emulator trap (an opcode in the ARM "undefined instruction"
/// space, honoured only when it executes from this image) that does the requested function in C#, following the descriptions in
/// GBATEK "BIOS Functions". IntrWait and VBlankIntrWait wait in a small loop in system mode with interrupts enabled, so the
/// game's interrupt handler runs while they wait, as on the console; the copy, decompression and affine functions do their work
/// at once and then spend the time it takes in another such loop with the caller's interrupt setting, because the console's
/// BIOS takes interrupts while they run (seen by running the original BIOS: a timer interrupt every 1024 cycles is serviced
/// during them, not during Div, Sqrt or GetBiosChecksum).
/// </summary>
public static class GbaBios
{
    /// <summary>Size of a BIOS image.</summary>
    public const int Size = 0x4000;

    /// <summary>Addresses inside the built-in image.</summary>
    internal const uint IrqHandler = 0x100, SwiHandler = 0x140, SwiExit = 0x150, IntrWaitLoop = 0x180, BusyLoop = 0x1A0, ReturnStub = 0x1C0;

    /// <summary>The BIOS word a game reads after start-up (GBATEK: the opcode at 0DCh+8; value from jsmolka/gba-tests).</summary>
    internal const uint StartupLatch = 0xE129F000;

    /// <summary>The emulator trap: an ARM undefined instruction carrying the trap number in bits 8-19.</summary>
    internal const uint TrapBase = 0xE7F000F0;
    internal const int TrapSwi = 0, TrapIntrWait = 1, TrapReset = 2, TrapBusy = 3;

    /// <summary>The built-in BIOS image.</summary>
    public static readonly byte[] BuiltInImage = Build();

    static byte[] Build()
    {
        var img = new byte[Size];
        void W(uint at, uint op) => BinaryPrimitives.WriteUInt32LittleEndian(img.AsSpan((int)at), op);
        uint B(uint at, uint target) => 0xEA000000 | ((target - at - 8) >> 2 & 0xFFFFFF);
        uint Trap(int n) => TrapBase | (uint)n << 8;

        // exception vectors
        W(0x00, Trap(TrapReset));
        W(0x04, B(0x04, 0xE0));             // undefined instruction
        W(0x08, B(0x08, SwiHandler));
        W(0x0C, 0xE25EF004);                // prefetch abort: SUBS PC,LR,#4
        W(0x10, 0xE25EF008);                // data abort:     SUBS PC,LR,#8
        W(0x14, B(0x14, 0x14));             // reserved
        W(0x18, B(0x18, IrqHandler));
        W(0x1C, 0xE25EF004);                // FIQ: SUBS PC,LR,#4

        W(0xE0, 0xE1B0F00E);                // undefined: MOVS PC,LR (ignored)

        // IRQ: save the registers the C convention lets a handler destroy, call [03FFFFFCh], return
        W(IrqHandler + 0x00, 0xE92D500F);   // STMFD SP!,{R0-R3,R12,LR}
        W(IrqHandler + 0x04, 0xE3A00301);   // MOV   R0,#04000000h
        W(IrqHandler + 0x08, 0xE28FE000);   // ADD   LR,PC,#0       (returns to the LDMFD)
        W(IrqHandler + 0x0C, 0xE510F004);   // LDR   PC,[R0,#-4]
        W(IrqHandler + 0x10, 0xE8BD500F);   // LDMFD SP!,{R0-R3,R12,LR}
        W(IrqHandler + 0x14, 0xE25EF004);   // SUBS  PC,LR,#4

        // SWI: save R11, R12, LR and SPSR on the supervisor stack, run the function, restore and return
        W(SwiHandler + 0x00, 0xE92D5800);   // STMFD SP!,{R11,R12,LR}
        W(SwiHandler + 0x04, 0xE14FB000);   // MRS   R11,SPSR
        W(SwiHandler + 0x08, 0xE92D0800);   // STMFD SP!,{R11}
        W(SwiHandler + 0x0C, Trap(TrapSwi)); // the function (IntrWait leaves for the wait loop and comes back to SwiExit)
        W(SwiExit + 0x00, 0xE8BD0800);      // LDMFD SP!,{R11}
        W(SwiExit + 0x04, 0xE16FF00B);      // MSR   SPSR_fsxc,R11
        W(SwiExit + 0x08, 0xE8BD5800);      // LDMFD SP!,{R11,R12,LR}
        W(SwiExit + 0x0C, 0xE1B0F00E);      // MOVS  PC,LR

        // IntrWait: system mode, IRQs on; the trap halts until an IRQ, the handler runs, the loop checks again
        W(IntrWaitLoop + 0x00, Trap(TrapIntrWait));
        W(IntrWaitLoop + 0x04, B(IntrWaitLoop + 4, IntrWaitLoop));

        // the time a long function takes: system mode, the caller's IRQ setting; the trap spends cycles until it is used up
        W(BusyLoop + 0x00, Trap(TrapBusy));
        W(BusyLoop + 0x04, B(BusyLoop + 4, BusyLoop));

        // What a game reads from the BIOS area is the last word the CPU fetched there (GBATEK "BIOS Memory"). The words two
        // after each way out of the BIOS are what the console shows at those moments (values from the public jsmolka/gba-tests
        // bios test): during the IRQ handler call, after the IRQ return and after an SWI return. They are never executed.
        W(IrqHandler + 0x1C, 0xE55EC002);   // after SUBS PC,LR,#4 at +14h
        W(SwiExit + 0x14, 0xE3A02004);      // after MOVS PC,LR at SwiExit+0Ch
        // (during the IRQ handler call the word two after LDR PC at +0Ch is SUBS PC,LR,#4 = E25EF004, as on the console)

        // the target of SoundGetJumpList's pointers: BX LR
        W(ReturnStub, 0xE12FFF1E);

        "BeamRacer GBA BIOS replacement - original code, not Nintendo's"u8.CopyTo(img.AsSpan(0x3F00));
        return img;
    }
}
