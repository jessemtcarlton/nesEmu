using NesCore;

namespace GwCore;

/// <summary>
/// The Sharp SM510 / SM-5A 4-bit LCD microcontroller of a Game &amp; Watch unit: program counter with its polynomial step counter,
/// the 4-bit data memory and its BM / BL pointer, accumulator and carry, the subroutine stack, the 15-stage divider of the
/// 32.768 kHz crystal with the 1-second flag, the key inputs, the LCD latches and the buzzer outputs. One instruction cycle is
/// two crystal periods (61 us, the data books' instruction cycle). Instruction semantics follow Sharp's data books
/// (docs/cleanroom/GWCORE.md): the SM510 table for the SM510 (GwCpu.Sm510.cs), the SM500 table, the SM-5A's own sheet and
/// the games' code for the SM-5A (GwCpu.Sm5a.cs).
/// </summary>
public sealed partial class GwCpu
{
    /// <summary>Crystal frequency (Hz).</summary>
    public const int CrystalHz = 32768;
    /// <summary>Instruction cycles a second (crystal / 2).</summary>
    public const int CycleHz = CrystalHz / 2;

    /// <summary>Which chip this is (from the ROM size at load; not saved in states).</summary>
    [NonState] public GwChip Chip;
    [NonState] byte[] _rom = [];

    // ---------------------------------------------------------------- program counter
    /// <summary>Upper page bits: the SM510's Pu (0-3), the SM-5A's field bit CA (0-1).</summary>
    public int Pu;
    /// <summary>Lower page bits: the SM510's PM, the SM-5A's PU (0-15).</summary>
    public int Pm;
    /// <summary>Step within the page: the 6-bit polynomial counter PL (0-62; 63 is the counter's unused state).</summary>
    public int Pl;

    // ---------------------------------------------------------------- data side
    /// <summary>Accumulator (4 bits).</summary>
    public int Acc;
    /// <summary>Carry flip-flop.</summary>
    public bool Carry;
    /// <summary>RAM file pointer (3 bits; the SM-5A's LB and LBL load 2 and 3 of them).</summary>
    public int Bm;
    /// <summary>RAM word pointer (4 bits).</summary>
    public int Bl;
    /// <summary>Data memory, one nibble a byte, addressed BM * 16 + BL (the SM510's 8 x 16 words, 6 and 7 being the display
    /// RAM; the SM-5A uses files 0-4, words 0-12).</summary>
    public readonly byte[] Ram = new byte[128];

    // ---------------------------------------------------------------- sequencing
    /// <summary>The next instruction is skipped (a test or ADD11 / ADX carry set it).</summary>
    public bool Skip;
    /// <summary>The last instruction was LAX: a LAX right after it is skipped ("skip when in succession").</summary>
    public bool LaxPrevious;
    /// <summary>SBM was the last instruction: this step addresses RAM with BM's top bit set.</summary>
    public bool SbmStep;
    /// <summary>Clock stopped by CEND / GEND until the 1-second flag or a key input.</summary>
    public bool Halted;

    // ---------------------------------------------------------------- divider and I/O shared by both chips
    /// <summary>The 15-stage divider of the crystal (bit 14 is the 1-second square wave, "f1" in the SM500 / SM-5A books).</summary>
    public int Divider;
    /// <summary>The 1-second flag (gamma): set on the rising edge of the divider's last stage, cleared by the test.</summary>
    public bool Gamma;
    /// <summary>The R output latch (SM510: R1, R2 = bits 0, 1; SM-5A: R1-R4).</summary>
    public int ROut;
    /// <summary>The BP latch (SM510: the LCD's backplate on/off bit; SM-5A: 2 bits, bit 0 = display on).</summary>
    public int Bp;
    /// <summary>Instruction cycles since power on.</summary>
    public long Cycles;
    /// <summary>K lines that read 1 at the next KTA, whatever the keys; KTA clears it. Nothing sets it any more (it served a
    /// Parachute workaround that the SM-5A LB correction made unneeded, GWCORE.md); kept so saved states keep their layout.</summary>
    public int AclKeys;

    // ---------------------------------------------------------------- inputs (set by the console before each frame)
    /// <summary>The key matrix: bit S * 4 + K is a key closed between strobe S and input K1+K (0-3). The SM510's strobes are
    /// S1-S8 (S = 0-7, the W register); the SM-5A's are its R3 and R4 outputs (S = 0, 1), active while their latch bit is 0
    /// (the games read keys with R = 1011b or 0111b; the sheet names the pins R1-R4 with a bar).</summary>
    [NonState] public uint KeyMatrix;
    /// <summary>The BA (SM510) / alpha (SM-5A) input is pulled low by its key.</summary>
    [NonState] public bool KeyBa;
    /// <summary>The beta input is pulled low by its key.</summary>
    [NonState] public bool KeyBeta;
    /// <summary>A key input was read since the console last cleared it (lag-frame detection).</summary>
    [NonState] public bool InputRead;

    /// <summary>Called before every instruction when set (debugging tools).</summary>
    [NonState] public Action? StepHook;

    /// <summary>Attaches the program ROM (the dumped image: 64 bytes a page, indexed by PL; not copied).</summary>
    internal void Attach(byte[] rom, GwChip chip)
    {
        _rom = rom;
        Chip = chip;
    }

    /// <summary>The ROM byte at <paramref name="page"/>, <paramref name="step"/> (pages past the image wrap).</summary>
    public byte RomAt(int page, int step) => _rom.Length == 0 ? (byte)0 : _rom[((page * 64) + (step & 63)) % _rom.Length];

    /// <summary>Power on: the data memory and every register cleared (their power-on content is undefined), then ACL.</summary>
    public void PowerOn()
    {
        Array.Clear(Ram);
        Acc = Bm = Bl = 0;
        Carry = false;
        Cycles = 0;
        Reset();
    }

    /// <summary>The ACL (all clear) signal: the program starts at the chip's ACL address with the divider, the outputs and the
    /// stack registers cleared; the data memory keeps its content.</summary>
    public void Reset()
    {
        Divider = 0;
        Gamma = false;
        Skip = LaxPrevious = SbmStep = Halted = false;
        ROut = 0;
        Bp = 0;
        AclKeys = 0;
        ResetSm510();
        ResetSm5a();
        // SM510: BP comes out of ACL set (display on): three games' programs never write it (GWCORE.md)
        if (Chip == GwChip.Sm510) { Pu = 3; Pm = 7; Bp = 1; }   // SM510 data book: ACL starts at Pu = 3, PM = 7, PL = 0
        else { Pu = 0; Pm = 15; }                     // SM500 / SM-5A: CA = 0, PU = F, PL = 0
        Pl = 0;
    }

    /// <summary>The polynomial counter's next state: a 6-bit shift to the right with the complement of bit 0 XOR bit 1 shifted in
    /// at the top. 63 states from 0 (0, 20h, 30h, 38h, ...); 3Fh never comes. The data books give the counter's length (63
    /// steps, inhibit code 111111) but not its feedback; this one is the only short feedback under which every game's padding
    /// and two-byte instructions line up (see GWCORE.md).</summary>
    public static int NextStep(int pl) => (pl >> 1) | ((~(pl ^ (pl >> 1)) & 1) << 5);

    /// <summary>Reads the byte at the program counter and steps PL; one instruction cycle.</summary>
    byte Fetch()
    {
        byte b = RomAt((Pu << 4) | Pm, Pl);
        Pl = NextStep(Pl);
        Tick();
        return b;
    }

    /// <summary>One instruction cycle of the divider: two crystal periods.</summary>
    void Tick()
    {
        int old = Divider;
        Divider = (Divider + 2) & 0x7FFF;
        if ((old & 0x4000) == 0 && (Divider & 0x4000) != 0) Gamma = true;
        Cycles++;
    }

    /// <summary>The K1-K4 inputs as KTA reads them now.</summary>
    public int KInput()
    {
        int k = AclKeys;
        if (Chip == GwChip.Sm5a)
        {
            if ((ROut & 4) == 0) k |= (int)KeyMatrix & 15;
            if ((ROut & 8) == 0) k |= (int)(KeyMatrix >> 4) & 15;
            return k;
        }
        for (int s = 0; s < 8; s++)
            if (((W >> s) & 1) != 0) k |= (int)(KeyMatrix >> (s * 4)) & 15;
        return k;
    }

    /// <summary>The data memory word BM:BL addresses this step (SBM sets BM's top bit for one step).</summary>
    int RamIndex => (((SbmStep ? Bm | 4 : Bm) & 7) << 4) | (Bl & 15);

    /// <summary>Runs one instruction (or one cycle of the stopped clock); returns the instruction cycles it took.</summary>
    public int Step()
    {
        StepHook?.Invoke();
        if (Halted)
        {
            Tick();
            if (Gamma || KInput() != 0)
            {
                // the data books: the clock restarts on the 1-second signal or a key; SM510 at Pu 1, PM 0, PL 0, SM-5A at 0000
                Halted = false;
                Pu = Chip == GwChip.Sm510 ? 1 : 0;
                Pm = 0;
                Pl = 0;
            }
            return 1;
        }
        Debug?.Exec(DebugAddress); // the processor debugger (Gw.Debug.cs), in execution order
        Script?.Exec(ProgramOffset); // Lua exec hooks (NesCore.Scripting)
        return Chip == GwChip.Sm510 ? StepSm510() : StepSm5a();
    }

    /// <summary>The ROM offset of the instruction at the program counter (page * 64 + step).</summary>
    public int ProgramOffset => ((Pu << 4) | Pm) * 64 + (Pl & 63);

    /// <summary>The debugger's address of the instruction at the program counter: page * 64 + the step's place in the
    /// polynomial counter's sequence (NesCore.Inspect.Cpu.DisasmSm510), so the program reads in the order it runs.</summary>
    public long DebugAddress => NesCore.Inspect.Cpu.DisasmSm510.Address((Pu << 4) | Pm, Pl);

    /// <summary>The debugger's hook (NesCore.Inspect.Cpu, Gw.Debug.cs): instructions only, as for Lua.</summary>
    [NesCore.NonState] public NesCore.Inspect.Cpu.CpuDebugHook? Debug;

    /// <summary>The Lua hook (NesCore.Scripting): instructions only, the data memory is inside the chip.</summary>
    [NesCore.NonState] public NesCore.Scripting.ScriptCpuHook? Script;

    /// <summary>Values a state could carry that the core would index or shift with.</summary>
    internal bool IsConsistent() =>
        Pu is >= 0 and < 4 && Pm is >= 0 and < 16 && Pl is >= 0 and < 64 && Acc is >= 0 and < 16 && Bm is >= 0 and < 8
        && Bl is >= 0 and < 16 && Divider is >= 0 and < 0x8000 && AclKeys is >= 0 and < 16
        && Sm510IsConsistent() && Sm5aIsConsistent();

    /// <summary>Feeds the registers and memories into a hash (<see cref="Gw.StateHash"/>).</summary>
    internal void Hash(ref uint h)
    {
        static void B(ref uint x, int b) { x = (x ^ (byte)b) * 16777619; }
        B(ref h, Pu); B(ref h, Pm); B(ref h, Pl); B(ref h, Acc); B(ref h, Carry ? 1 : 0); B(ref h, Bm); B(ref h, Bl);
        B(ref h, Skip ? 1 : 0); B(ref h, LaxPrevious ? 1 : 0); B(ref h, SbmStep ? 1 : 0); B(ref h, Halted ? 1 : 0);
        B(ref h, Divider); B(ref h, Divider >> 8); B(ref h, Gamma ? 1 : 0); B(ref h, ROut); B(ref h, Bp); B(ref h, AclKeys);
        foreach (byte b in Ram) B(ref h, b);
        HashSm510(ref h);
        HashSm5a(ref h);
    }
}
