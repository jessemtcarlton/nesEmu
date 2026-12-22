using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>No webcam yet: a Game Boy Camera game sees its test pattern (or the picture file chosen in the settings).</summary>
sealed class NoCamera : IHostCamera
{
    public string? DeviceId { get; set; }
    public bool Mirror { get; set; } = true;
    public bool Running => false;
    public string? Problem => "No webcam in the cross-platform app yet";
    public bool TryCapture(Span<byte> luminance, int width, int height) => false;
    public void Stop() { }
    public void Dispose() { }
}
