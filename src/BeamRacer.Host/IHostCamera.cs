using NesCore.Sensors;

namespace NesEmu;

/// <summary>A webcam for the Game Boy Camera (Windows: Media Foundation, src/NesEmu/Video/MfCamera.cs). It opens on the first
/// capture and closes on <see cref="Stop"/>.</summary>
public interface IHostCamera : ICameraSource, IDisposable
{
    /// <summary>The device to open (null = the first one); takes effect at the next open.</summary>
    string? DeviceId { get; set; }
    /// <summary>Mirror the picture left to right (a selfie view).</summary>
    bool Mirror { get; set; }
    /// <summary>The device is open.</summary>
    bool Running { get; }
    /// <summary>Closes the device (its light goes off).</summary>
    void Stop();
}
