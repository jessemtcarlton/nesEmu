using System.Buffers.Binary;
using Sh2Core;

/// <summary>
/// Hand-written SH-2 programs (assembled with <see cref="AsmSh2"/>) for what the SH-4 single-step set does not cover: the
/// SH-2's exception model (TRAPA / RTE, illegal and slot-illegal instructions, address errors, their stack frames), interrupt
/// acceptance against the mask, SLEEP, delay slots, MAC with saturation, and the on-chip modules the 32X's games use (the
/// division unit, the DMA controller, the free-running timer, the cache's data array, the serial link between two CPUs). Each
/// expectation is the behaviour the SH-1/SH-2 programming manual and the SH7604 hardware manual describe.
/// </summary>
static class Sh2ExtraTests
{
    sealed class Ram : ISh2Bus
    {
        public readonly byte[] Mem = new byte[0x10000];
        public ushort Fetch16(uint a) => BinaryPrimitives.ReadUInt16BigEndian(Mem.AsSpan((int)(a & 0xFFFE)));
        public byte Read8(uint a) => Mem[a & 0xFFFF];
        public ushort Read16(uint a) => BinaryPrimitives.ReadUInt16BigEndian(Mem.AsSpan((int)(a & 0xFFFE)));
        public uint Read32(uint a) => BinaryPrimitives.ReadUInt32BigEndian(Mem.AsSpan((int)(a & 0xFFFC)));
        public void Write8(uint a, byte v) => Mem[a & 0xFFFF] = v;
        public void Write16(uint a, ushort v) => BinaryPrimitives.WriteUInt16BigEndian(Mem.AsSpan((int)(a & 0xFFFE)), v);
        public void Write32(uint a, uint v) => BinaryPrimitives.WriteUInt32BigEndian(Mem.AsSpan((int)(a & 0xFFFC)), v);
    }

    /// <summary>The common frame: reset vectors (PC = start, SP = 8000h), every other vector to "bad" (R14 = vector address
    /// marker), then the test's code from 400h; "done" is a self-loop the run stops at.</summary>
    const string Frame = """
        .org 0
        .long start, 0x8000, start, 0x8000
        .fill 252, bad
        .org 0x400
        bad:
                mov #-1,r14
        halt:
                bra halt
                nop
        start:
        """;

    static (Sh2 Cpu, Ram Bus, AsmSh2 Asm) Make(string code)
    {
        var bus = new Ram();
        var asm = new AsmSh2();
        var img = asm.AssembleText(Frame + "\n" + code, ".", "test", 0, 0x10000);
        img.CopyTo(bus.Mem, 0);
        var cpu = new Sh2(bus);
        cpu.Reset();
        return (cpu, bus, asm);
    }

    /// <summary>Runs until the CPU sits on "halt" (or 100000 clocks).</summary>
    static void RunToHalt(Sh2 cpu, AsmSh2 asm, long limit = 100000)
    {
        uint halt = (uint)asm.Symbols["halt"];
        long end = cpu.Cycles + limit;
        while (cpu.Cycles < end && cpu.PC != halt) cpu.Step();
    }

    static int _fails;

    static void Check(string name, bool ok, string detail)
    {
        if (ok) return;
        _fails++;
        Console.WriteLine($"   SH-2 {name}: FAIL {detail}");
    }

    public static int Run()
    {
        _fails = 0;
        Trapa();
        Illegal();
        SlotIllegal();
        AddressError();
        Interrupts();
        Sleep();
        DelaySlots();
        SlotPcRelative();
        MacSaturation();
        Divider();
        Dma();
        FreeRunningTimer();
        DataArray();
        SerialLink();
        UnlistedOnchip();
        return _fails;
    }

    // Byte and word reads of the unlisted on-chip offsets 0x6A-0x6F come back (they once recursed until the stack overflowed).
    static void UnlistedOnchip()
    {
        var (cpu, _, asm) = Make("""
                mov.l reg,r1
                mov.b @r1,r0
                mov.w @(2,r1),r0
                mov.b @(5,r1),r0
                mov #7,r6
                bra halt
                nop
                .align 4
        reg:    .long 0xFFFFFE6A
        """);
        RunToHalt(cpu, asm);
        Check("unlisted on-chip reads", cpu.R[6] == 7, $"R6={cpu.R[6]}");
    }

    // TRAPA #imm: SR then the address after TRAPA stacked, PC from VBR + imm x 4; RTE restores both (its slot runs first).
    static void Trapa()
    {
        var (cpu, _, asm) = Make("""
                mov #0x20,r0
                mov.l tvec,r1
                mov.l r1,@(0,r0)     ; not a vector write: just a marker at 20h
                mov.l vbr,r2
                ldc r2,vbr
                mov #0,r5
                trapa #0x21
                add #1,r5            ; after the return
                bra halt
                nop
        handler:
                mov.l @r15,r6        ; stacked PC
                mov.l @(4,r15),r7    ; stacked SR
                rte
                add #10,r5           ; RTE's slot
                .align 4
        tvec:   .long handler
        vbr:    .long 0x1000
                .org 0x1000 + 0x21 * 4
                .long handler
        """);
        RunToHalt(cpu, asm);
        uint after = (uint)asm.Symbols["start"] + 14;
        Check("TRAPA", cpu.R[5] == 11 && cpu.R[6] == after && cpu.R[15] == 0x8000 && cpu.R[14] == 0,
            $"R5={cpu.R[5]} stacked PC={cpu.R[6]:X} (want {after:X}) R15={cpu.R[15]:X} R14={cpu.R[14]:X}");
    }

    // An undefined code: vector 4, the stacked PC is the instruction's own address.
    static void Illegal()
    {
        var (cpu, _, asm) = Make("""
                mov.l vbr,r2
                ldc r2,vbr
        bad_op: .word 0xFFFF
                bra halt
                nop
        h4:     mov.l @r15,r6
                bra halt
                nop
                .align 4
        vbr:    .long 0x1000
                .org 0x1000 + 4 * 4
                .long h4
        """);
        RunToHalt(cpu, asm);
        Check("illegal instruction", cpu.R[6] == (uint)asm.Symbols["bad_op"], $"stacked PC={cpu.R[6]:X} want {asm.Symbols["bad_op"]:X}");
    }

    // A branch in a delay slot: vector 6, the stacked PC is the delayed branch's address.
    static void SlotIllegal()
    {
        var (cpu, _, asm) = Make("""
                mov.l vbr,r2
                ldc r2,vbr
        br:     bra far
                bra far
                nop
        far:    bra halt
                nop
        h6:     mov.l @r15,r6
                bra halt
                nop
                .align 4
        vbr:    .long 0x1000
                .org 0x1000 + 6 * 4
                .long h6
        """);
        RunToHalt(cpu, asm);
        Check("slot illegal", cpu.R[6] == (uint)asm.Symbols["br"], $"stacked PC={cpu.R[6]:X} want {asm.Symbols["br"]:X}");
    }

    // A long read from an odd address: the CPU address error (vector 9).
    static void AddressError()
    {
        var (cpu, _, asm) = Make("""
                mov.l vbr,r2
                ldc r2,vbr
                mov #0,r6
                mov #3,r1
                mov.l @r1,r0
                bra halt
                nop
        h9:     mov #9,r6
                bra halt
                nop
                .align 4
        vbr:    .long 0x1000
                .org 0x1000 + 9 * 4
                .long h9
        """);
        RunToHalt(cpu, asm);
        Check("address error", cpu.R[6] == 9, $"R6={cpu.R[6]}");
    }

    // IRL level 5: refused with the mask at 5, taken (vector 64 + 5 / 2 = 66) with the mask at 4; the handler runs with the mask
    // raised to 5.
    static void Interrupts()
    {
        var (cpu, _, asm) = Make("""
                mov.l vbr,r2
                ldc r2,vbr
                mov #0x50,r0
                ldc r0,sr            ; mask 5
                mov #0,r5
        spin1:  add #1,r5
                mov #10,r0
                cmp/hs r0,r5
                bf spin1
                mov #0x40,r0
                ldc r0,sr            ; mask 4: taken now
        spin2:  bra spin2
                nop
        h66:    stc sr,r7
                mov #1,r6
                bra halt
                nop
                .align 4
        vbr:    .long 0x1000
                .org 0x1000 + 66 * 4
                .long h66
        """);
        cpu.SetIrl(5);
        RunToHalt(cpu, asm);
        Check("interrupt", cpu.R[6] == 1 && cpu.R[5] == 10 && ((cpu.R[7] >> 4) & 15) == 5, $"R5={cpu.R[5]} R6={cpu.R[6]} SR in handler={cpu.R[7]:X}");
    }

    // SLEEP waits; an interrupt wakes it and RTE returns to the instruction after it.
    static void Sleep()
    {
        var (cpu, _, asm) = Make("""
                mov.l vbr,r2
                ldc r2,vbr
                mov #0,r0
                ldc r0,sr
                mov #0,r5
                sleep
                add #1,r5
                bra halt
                nop
        h66:    add #10,r5
                rte
                nop
                .align 4
        vbr:    .long 0x1000
                .org 0x1000 + 66 * 4
                .long h66
        """);
        for (int i = 0; i < 20; i++) cpu.Step();
        bool slept = cpu.Sleeping;
        cpu.SetIrl(5);
        cpu.Step(); // the interrupt is taken (the 32X clears its line in the handler; here the line drops at once)
        cpu.SetIrl(0);
        RunToHalt(cpu, asm);
        Check("SLEEP", slept && cpu.R[5] == 11, $"slept={slept} R5={cpu.R[5]}");
    }

    // Delay slots: BRA / BSR / JSR / RTS / BT/S / BF/S run their slot; BT / BF (no slot) do not.
    static void DelaySlots()
    {
        var (cpu, _, asm) = Make("""
                mov #0,r5
                bra l1
                add #1,r5            ; slot: +1
                add #100,r5
        l1:     bsr sub
                add #2,r5            ; slot: +2
                sett
                bt/s l2
                add #4,r5            ; slot: +4
                add #100,r5
        l2:     clrt
                bt l3                ; not taken
                add #8,r5
        l3:     bf/s l4
                add #16,r5           ; slot: +16
                add #100,r5
        l4:     mov.l subp,r1
                jsr @r1
                nop
                bra halt
                nop
        sub:    rts
                add #32,r5           ; slot of each RTS: +32 (twice)
                .align 4
        subp:   .long sub
        """);
        RunToHalt(cpu, asm);
        Check("delay slots", cpu.R[5] == 1 + 2 + 32 + 4 + 8 + 16 + 32, $"R5={cpu.R[5]} want {1 + 2 + 32 + 4 + 8 + 16 + 32}");
    }

    // MAC.W with S set saturates MACL to 32 bits and sets MACH bit 0; MAC.L with S set saturates to 48 bits.
    // A PC-relative load in a delay slot addresses from the branch destination (the 32X's games share one literal pool after
    // a common tail that their BRAs reach, and load from it in the slot).
    static void SlotPcRelative()
    {
        var (cpu, _, asm) = Make("""
                mov #0,r6
                bra tail
                .word 0x9601         ; slot: mov.w @(2,PC),r6: tail + 2 + 2 (from the slot's own address: 0BADh)
                .word 0x0BAD, 0x0BAD, 0x0BAD
        tail:   bra halt
                nop
                .word 0x0ABC
        """);
        RunToHalt(cpu, asm);
        Check("PC-relative load in a delay slot", cpu.R[6] == 0x0ABC, $"R6={cpu.R[6]:X}");
    }

    static void MacSaturation()
    {
        var (cpu, _, asm) = Make("""
                mov.l data,r1
                mov.l data,r2
                clrmac
                sets_s:
                mov #2,r0            ; S is SR bit 1
                ldc r0,sr
                mov.l big,r0
                lds r0,macl
                mac.w @r1+,@r2+
                sts macl,r6
                sts mach,r7
                mov.l data2,r1
                mov.l data2,r2
                clrmac
                mov #-1,r0
                lds r0,macl
                mov.l mh,r0
                lds r0,mach          ; 00007FFF:FFFFFFFF, the largest 48-bit value
                mac.l @r1+,@r2+
                sts macl,r8
                sts mach,r9
                bra halt
                nop
                .align 4
        data:   .long words
        data2:  .long longs
        big:    .long 0x7FFFFFF0
        mh:     .long 0x00007FFF
        words:  .word 0x0100, 0
        longs:  .long 0x00010000, 0
        """);
        RunToHalt(cpu, asm);
        Check("MAC.W saturation", cpu.R[6] == 0x7FFFFFFF && (cpu.R[7] & 1) == 1, $"MACL={cpu.R[6]:X8} MACH={cpu.R[7]:X8}");
        Check("MAC.L saturation", cpu.R[8] == 0xFFFFFFFF && cpu.R[9] == 0x00007FFF, $"MAC={cpu.R[9]:X8}:{cpu.R[8]:X8}");
    }

    // The division unit: 32 / 32 signed by writing DVDNT, 64 / 32 by writing DVDNTL; a quotient that does not fit sets OVF.
    static void Divider()
    {
        var (cpu, _, asm) = Make("""
                mov.l divu,r1
                mov #7,r0
                mov.l r0,@(0,r1)     ; DVSR = 7
                mov #-100,r0
                mov.l r0,@(4,r1)     ; DVDNT = -100
                mov.l @(0x14,r1),r6  ; quotient
                mov.l @(0x10,r1),r7  ; remainder
                mov #4,r0
                mov.l r0,@(0,r1)     ; DVSR = 4
                mov #1,r0
                mov.l r0,@(0x10,r1)  ; DVDNTH = 1
                mov #0,r0
                mov.l r0,@(0x14,r1)  ; DVDNTL = 0: 100000000h / 4
                mov.l @(0x14,r1),r8
                mov #1,r0
                mov.l r0,@(0,r1)     ; DVSR = 1
                mov.l r0,@(0x10,r1)  ; DVDNTH = 1
                mov #0,r0
                mov.l r0,@(0x14,r1)  ; 100000000h / 1: overflow
                mov.l @(8,r1),r9     ; DVCR
                bra halt
                nop
                .align 4
        divu:   .long 0xFFFFFF00
        """);
        RunToHalt(cpu, asm);
        Check("DIVU 32/32", (int)cpu.R[6] == -14 && (int)cpu.R[7] == -2, $"q={(int)cpu.R[6]} r={(int)cpu.R[7]}");
        Check("DIVU 64/32", cpu.R[8] == 0x40000000, $"q={cpu.R[8]:X8}");
        Check("DIVU overflow", (cpu.R[9] & 1) == 1, $"DVCR={cpu.R[9]:X}");
    }

    // DMA channel 0, auto request, 16 bytes of longs from 2000h to 3000h: TE set, the count at 0, the data copied.
    static void Dma()
    {
        var (cpu, bus, asm) = Make("""
                mov.l dmac,r1
                mov.l src,r0
                mov.l r0,@(0,r1)     ; SAR0
                mov.l dst,r0
                mov.l r0,@(4,r1)     ; DAR0
                mov #4,r0
                mov.l r0,@(8,r1)     ; TCR0 = 4 longs
                mov #1,r0
                mov.l r0,@(0x30,r1)  ; DMAOR: DME
                mov.l chcr,r0
                mov.l r0,@(0xC,r1)   ; CHCR0: increment both, long, auto request, enable
        wait:   mov.l @(0xC,r1),r0
                tst #2,r0
                bt wait
                mov.l @(8,r1),r6
                bra halt
                nop
                .align 4
        dmac:   .long 0xFFFFFF80
        src:    .long 0x2000
        dst:    .long 0x3000
        chcr:   .long 0x5A01         ; DM 01, SM 01, TS 10, AR 1, DE 1
                .org 0x2000
                .long 0x11111111, 0x22222222, 0x33333333, 0x44444444
        """);
        RunToHalt(cpu, asm);
        bool copied = bus.Mem.AsSpan(0x3000, 16).SequenceEqual(bus.Mem.AsSpan(0x2000, 16));
        Check("DMA", copied && cpu.R[6] == 0, $"copied={copied} TCR={cpu.R[6]}");
    }

    // The free-running timer: compare match A (OCRA = 100, clock / 8) with its interrupt on at IPRB level 6.
    static void FreeRunningTimer()
    {
        var (cpu, _, asm) = Make("""
                mov.l vbr,r2
                ldc r2,vbr
                mov.l intc,r1
                mov.w iprb,r0
                mov.w r0,@(0,r1)     ; IPRB: FRT level 6
                mov #80,r0
                mov.w r0,@(6,r1)     ; VCRC: OCI vector 80 (low byte)
                mov.l frt,r1
                mov #0,r0
                mov.b r0,@(7,r1)     ; TOCR: OCRA selected
                mov #0,r0
                mov.b r0,@(4,r1)     ; OCRA high
                mov #100,r0
                mov.b r0,@(5,r1)     ; OCRA low (written as a pair through TEMP)
                mov #0,r0
                mov.b r0,@(2,r1)
                mov.b r0,@(3,r1)     ; FRC = 0
                mov #9,r0
                mov.b r0,@(0,r1)     ; TIER: OCIAE
                mov #0,r0
                ldc r0,sr
        spin:   bra spin
                nop
        h80:    mov #80,r6
                bra halt
                nop
                .align 4
        vbr:    .long 0x1000
        intc:   .long 0xFFFFFE60
        frt:    .long 0xFFFFFE10
        iprb:   .word 0x0600
                .org 0x1000 + 80 * 4
                .long h80
        """);
        RunToHalt(cpu, asm, 20000);
        Check("FRT compare match", cpu.R[6] == 80, $"R6={cpu.R[6]} PC={cpu.PC:X}");
    }

    // The cache's data array is plain RAM at C0000000h.
    static void DataArray()
    {
        var (cpu, _, asm) = Make("""
                mov.l da,r1
                mov.l pat,r0
                mov.l r0,@(8,r1)
                mov #0x5A,r0
                mov.b r0,@(1,r1)
                mov.l @(8,r1),r6
                mov.b @(1,r1),r0
                mov r0,r7
                bra halt
                nop
                .align 4
        da:     .long 0xC0000100
        pat:    .long 0x12345678
        """);
        RunToHalt(cpu, asm);
        Check("data array", cpu.R[6] == 0x12345678 && cpu.R[7] == 0x5A, $"R6={cpu.R[6]:X8} R7={cpu.R[7]:X}");
    }

    // The serial port: a byte sent by one CPU arrives in the other's RDR with RDRF set.
    static void SerialLink()
    {
        var (a, _, asmA) = Make("""
                mov.l sci,r1
                mov #0x20,r0
                mov.b r0,@(2,r1)     ; SCR: TE
                mov #0x5A,r0
                mov.b r0,@(3,r1)     ; TDR
                mov.b @(4,r1),r0     ; SSR (TDRE read as 1)
                and #0x7F,r0
                mov.b r0,@(4,r1)     ; clear TDRE: send
                bra halt
                nop
                .align 4
        sci:    .long 0xFFFFFE00
        """);
        var (b, _, asmB) = Make("""
                mov.l sci,r1
                mov #0x10,r0
                mov.b r0,@(2,r1)     ; SCR: RE
        wait:   mov.b @(4,r1),r0
                tst #0x40,r0
                bt wait
                mov.b @(5,r1),r0
                extu.b r0,r6
                bra halt
                nop
                .align 4
        sci:    .long 0xFFFFFE00
        """);
        a.SciPeer = b;
        b.SciPeer = a;
        for (int i = 0; i < 40; i++) b.Step();
        RunToHalt(a, asmA);
        RunToHalt(b, asmB);
        Check("serial link", b.R[6] == 0x5A, $"R6={b.R[6]:X}");
    }
}
