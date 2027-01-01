namespace Ps1Core;

public sealed partial class Psx
{
    /// <summary>The C# half of BeamRacer's built-in BIOS: answers the kernel's reserved <c>hle</c> instructions. Its state
    /// (the open files, the card operations in progress) is part of the machine's state.</summary>
    public Ps1Kernel Kernel { get; }

    /// <summary>True while the built-in BIOS runs: the reserved SPECIAL function 01h is answered by <see cref="Kernel"/>; with
    /// the user's BIOS it is a reserved instruction, as on the hardware.</summary>
    [NonState] public bool HleEnabled;

    /// <summary>The CPU met <c>hle n</c> (SPECIAL function 01h). False when the built-in BIOS is not running (the CPU then
    /// raises the reserved instruction exception).</summary>
    internal bool Hle(uint code)
    {
        if (!HleEnabled) return false;
        Kernel.Call((int)code);
        return true;
    }
}
