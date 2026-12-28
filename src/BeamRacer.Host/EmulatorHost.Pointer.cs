namespace NesEmu;

public sealed partial class EmulatorHost
{
    PointerDevices? _pointer;

    /// <summary>The mouse over the game picture: light guns, the Arkanoid paddle, the scripts' mouse (<see cref="PointerDevices"/>).</summary>
    public PointerDevices Pointer => _pointer ??= new PointerDevices(this);
}
