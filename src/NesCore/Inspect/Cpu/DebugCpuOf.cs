namespace NesCore.Inspect.Cpu;

/// <summary>A <see cref="DebugCpu"/> made of functions, so a core describes each of its processors in a few lines.</summary>
public sealed class DebugCpuOf : DebugCpu
{
    readonly Func<int, long> _register;
    readonly Func<long> _pc, _sp, _cycles;
    readonly Func<long, byte> _peek;
    readonly Action<CpuDebugHook?> _setHook;
    readonly Func<int>? _mode;
    readonly Func<string>? _flags;
    readonly int[]? _digits;
    readonly Func<int, long, bool>? _setRegister;
    readonly Func<long, DisasmLine, long>? _returnAddress;

    /// <param name="name">The processor's name in the console.</param>
    /// <param name="disassembler">Its instruction set.</param>
    /// <param name="addressBits">Width of its address space.</param>
    /// <param name="registers">The registers' names, in <paramref name="register"/>'s order.</param>
    /// <param name="register">Register value by index.</param>
    /// <param name="pc">The next instruction's address.</param>
    /// <param name="sp">The stack pointer.</param>
    /// <param name="cycles">The processor's cycle count.</param>
    /// <param name="peek">A side-effect-free read of its address space.</param>
    /// <param name="setHook">Gives the processor its hook (stores it in the processor's Debug field).</param>
    /// <param name="mode">The disassembler's mode bits now (null: 0).</param>
    /// <param name="flags">The flags as text (null: none).</param>
    /// <param name="digits">Hex digits per register (null: by the address width).</param>
    /// <param name="setRegister">Sets a register by index; false when that register cannot be set (null: none can).</param>
    /// <param name="linkRegister">Calls keep the return address in a register (<see cref="DebugCpu.LinkRegisterCalls"/>).</param>
    /// <param name="delaySlots">Instructions run after a jump before it lands (<see cref="DebugCpu.DelaySlots"/>).</param>
    /// <param name="returnAddress">Where a call comes back to (null: the next instruction; <see cref="DebugCpu.ReturnAddress"/>).</param>
    /// <param name="stepsOverDelaySlots">A step from a jump stops where it lands (<see cref="DebugCpu.StepsOverDelaySlots"/>).</param>
    public DebugCpuOf(string name, IDisassembler disassembler, int addressBits, string[] registers, Func<int, long> register,
        Func<long> pc, Func<long> sp, Func<long> cycles, Func<long, byte> peek, Action<CpuDebugHook?> setHook,
        Func<int>? mode = null, Func<string>? flags = null, int[]? digits = null, Func<int, long, bool>? setRegister = null,
        bool linkRegister = false, int delaySlots = 0, Func<long, DisasmLine, long>? returnAddress = null, bool stepsOverDelaySlots = false)
    {
        StepsOverDelaySlots = stepsOverDelaySlots;
        _setRegister = setRegister;
        LinkRegisterCalls = linkRegister;
        DelaySlots = delaySlots;
        _returnAddress = returnAddress;
        Name = name;
        Disassembler = disassembler;
        AddressBits = addressBits;
        RegisterNames = registers;
        _register = register;
        _pc = pc;
        _sp = sp;
        _cycles = cycles;
        _peek = peek;
        _setHook = setHook;
        _mode = mode;
        _flags = flags;
        _digits = digits;
    }

    public override string Name { get; }
    public override IDisassembler Disassembler { get; }
    public override int AddressBits { get; }
    public override IReadOnlyList<string> RegisterNames { get; }
    public override long GetRegister(int index) { InspectGuard.Index(index, RegisterNames.Count); return _register(index); }
    public override bool SetRegister(int index, long value) { InspectGuard.Index(index, RegisterNames.Count); return _setRegister != null && _setRegister(index, value); }
    public override int RegisterDigits(int index) => _digits != null && (uint)index < (uint)_digits.Length ? _digits[index] : base.RegisterDigits(index);
    public override long Pc => _pc();
    public override long StackPointer => _sp();
    public override long Cycles => _cycles();
    public override byte Peek(long address) => _peek(address);
    public override int DisasmMode => _mode?.Invoke() ?? 0;
    public override string FlagsText => _flags?.Invoke() ?? "";
    public override bool LinkRegisterCalls { get; }
    public override int DelaySlots { get; }
    public override bool StepsOverDelaySlots { get; }
    public override long ReturnAddress(long pc, DisasmLine line) => _returnAddress?.Invoke(pc, line) ?? base.ReturnAddress(pc, line);
    protected internal override void SetHook(CpuDebugHook? hook) => _setHook(hook);

    /// <summary>"nvmxdizc" style text: each letter in capitals where its bit (from the highest letter down) is set.</summary>
    public static string Flags(int value, string letters)
    {
        Span<char> s = stackalloc char[letters.Length];
        for (int i = 0; i < letters.Length; i++)
        {
            bool on = (value >> (letters.Length - 1 - i) & 1) != 0;
            s[i] = on ? char.ToUpperInvariant(letters[i]) : char.ToLowerInvariant(letters[i]);
        }
        return new string(s);
    }
}
