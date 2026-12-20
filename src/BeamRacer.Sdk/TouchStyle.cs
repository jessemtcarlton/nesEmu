namespace BeamRacer.Sdk;

/// <summary>Face buttons of an on-screen touch controller.</summary>
public enum TouchStyle
{
    /// <summary>From the layout's roles: four in a diamond when X or Y is used, else two.</summary>
    Auto,
    /// <summary>B and A.</summary>
    TwoButtons,
    /// <summary>X, Y, A, B in a diamond.</summary>
    FourButtons,
}
