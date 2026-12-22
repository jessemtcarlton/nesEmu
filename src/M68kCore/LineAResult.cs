namespace M68kCore;

/// <summary>What <see cref="M68k.LineAHook"/> did with a line-A opcode.</summary>
public enum LineAResult
{
    /// <summary>Not handled: the line-A exception is taken.</summary>
    Exception,
    /// <summary>Handled: execution goes on after the opcode (4 clocks plus whatever the hook added to <see cref="M68k.Cycles"/>).</summary>
    Done,
    /// <summary>Handled, not finished: the same opcode runs again (a wait for the hardware; interrupts are taken in between).</summary>
    Repeat,
    /// <summary>Handled: the hook set <see cref="M68k.PC"/> and called <see cref="M68k.Refill"/>; execution goes on there.</summary>
    Jumped,
}
