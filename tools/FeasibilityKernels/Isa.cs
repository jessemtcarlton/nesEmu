namespace Feasibility;

/// <summary>
/// A guest instruction set: decodes the real encoding of one instruction into uops. Decoders put the control uop (BranchIf,
/// Jump, JumpReg) last, give every instruction at least one uop (a Nop for a no-op) and set <see cref="Uop.Cyc"/> on its first.
/// </summary>
public abstract class Isa
{
    /// <summary>Instructions the decoder did not know (each became a Nop); a correct program has none.</summary>
    public long Unknown;

    public abstract string Name { get; }
    public abstract bool BigEndian { get; }
    /// <summary>The R3000's load delay slot: a loaded register keeps its old value for one more instruction.</summary>
    public virtual bool LoadDelay => false;

    /// <summary>Decodes the instruction at <paramref name="pc"/> into <paramref name="buf"/> from <paramref name="at"/>.</summary>
    public abstract void Decode(GuestBus bus, uint pc, Uop[] buf, int at, out DecodedInstr ins);

    /// <summary>Helper for decoders: appends uops and finishes the instruction.</summary>
    protected ref struct Emitter
    {
        readonly Uop[] _buf;
        readonly int _start;
        int _n;

        public Emitter(Uop[] buf, int at)
        {
            _buf = buf;
            _start = at;
            _n = 0;
        }

        public readonly int Count => _n;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public void Add(Uop u) => _buf[_start + _n++] = u;

        /// <summary>The uop at position <paramref name="i"/> of this instruction (to patch a skip count).</summary>
        public readonly ref Uop At(int i) => ref _buf[_start + i];

        public void Finish(out DecodedInstr ins, int length, int cycles, bool endsBlock = false, bool delaySlot = false)
        {
            if (_n == 0) Add(Uop.Make(UopKind.Nop));
            _buf[_start].Cyc = (byte)cycles;
            ins = new DecodedInstr
            {
                First = _start, Count = _n, Length = length, Cycles = cycles, EndsBlock = endsBlock, DelaySlot = delaySlot,
            };
        }
    }
}
