namespace NesEmu.Vr;

/// <summary>An OpenXR call failed: <see cref="Result"/> is its XrResult.</summary>
sealed class XrException(string message, int result) : Exception(message)
{
    public int Result { get; } = result;
}
