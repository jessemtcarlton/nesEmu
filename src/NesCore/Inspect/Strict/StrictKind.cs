namespace NesCore.Inspect.Strict;

/// <summary>What a strict-hardware warning is about: something real hardware punishes (or does not do as the program expects)
/// that an emulator may let pass.</summary>
public enum StrictKind
{
    /// <summary>A read of RAM that nothing has written since power on (its contents are whatever the chips powered up with).</summary>
    UninitialisedRead,
    /// <summary>A write to video, sprite or palette memory while the video chip is drawing (lost, or corrupting, on hardware).</summary>
    VideoWriteWhileDrawing,
    /// <summary>A read of an address nothing answers, or of a write-only register: the value is whatever was last on the bus.</summary>
    OpenBusRead,
    /// <summary>The program touches something a running DMA also uses (the result depends on timing a game should not rely on).</summary>
    DmaRace,
    /// <summary>More sprites on one line than the video chip can draw: the extra ones vanish or flicker.</summary>
    SpriteLimit,
    /// <summary>A write to ROM where the board has nothing to receive it.</summary>
    RomWrite,
    /// <summary>A cartridge or console register used in a way the board does not support (a bank switch on a board without one,
    /// cartridge RAM while it is disabled, another processor's memory without its bus).</summary>
    MapperMisuse,
    /// <summary>A 16- or 32-bit access at an address that is not a multiple of its size, or an 8-bit write the memory does not take.</summary>
    Misaligned,
    /// <summary>An undefined or unofficial opcode.</summary>
    IllegalOpcode,
}

/// <summary>One warning: the kind, the processor and the instruction (its PC) that caused it, the address, the frame and the text.
/// <see cref="Count"/> is how many times the same kind, instruction and address have been met (only the first is reported).
/// <see cref="Info"/> marks what the hardware does but games commonly get away with (sprites over the line limit, a write the board
/// ignores): worth knowing, not a bug by itself.</summary>
public sealed record StrictWarning(long Sequence, StrictKind Kind, string Cpu, long Pc, long Address, long Frame, string Text)
{
    /// <summary>Information rather than a warning (see the record's summary).</summary>
    public bool Info { get; init; }

    /// <summary>Times met (written under the log's lock).</summary>
    public int Count { get; internal set; } = 1;

    public override string ToString() =>
        $"[strict{(Info ? " info" : "")}] {Kind}: {Text} ({(Pc >= 0 ? $"{Cpu} at PC ${Pc:X}, address ${Address:X}, " : "")}frame {Frame}){(Count > 1 ? $" x{Count}" : "")}";
}
