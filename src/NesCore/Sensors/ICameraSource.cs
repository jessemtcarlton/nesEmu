namespace NesCore.Sensors;

/// <summary>
/// A picture for a console's camera (the Game Boy Camera's sensor): 8-bit luminance, 0 = black, 255 = white, row-major,
/// top row first, as the person holding the console sees the scene (a host's front camera is mirrored before it gets here,
/// like a mirror; the game itself may flip the picture as the real cartridge does).
/// Called on the emulation thread while the console lock is held, when the game starts a capture: it must return at once
/// (hand back the latest frame a capture thread already has, never wait for the device). The first call is also the sign that
/// a game wants pictures, so a webcam source opens its device then and not before.
/// </summary>
public interface ICameraSource
{
    /// <summary>Fills <paramref name="luminance"/> (<paramref name="width"/> x <paramref name="height"/> bytes) with the current
    /// picture. Returns false when there is none yet (device starting, access refused): the console then uses its test pattern.</summary>
    bool TryCapture(Span<byte> luminance, int width, int height);

    /// <summary>Why the source has no picture (no camera, access refused, the file could not be read), in words for the user;
    /// null while it works or is still starting.</summary>
    string? Problem => null;
}
