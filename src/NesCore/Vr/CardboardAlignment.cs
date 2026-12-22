namespace NesCore.Vr;

/// <summary>Where a Cardboard viewer holds the phone's screen up or down (DeviceParams field 11).</summary>
public enum CardboardAlignment
{
    /// <summary>The phone rests on a tray at the bottom: the lenses' centre is <see cref="CardboardParams.TrayToLens"/> above the screen's bottom edge.</summary>
    Bottom = 0,
    /// <summary>The screen is centred on the lenses.</summary>
    Center = 1,
    /// <summary>The phone rests against the top: the lenses' centre is <see cref="CardboardParams.TrayToLens"/> below the top edge.</summary>
    Top = 2,
}
