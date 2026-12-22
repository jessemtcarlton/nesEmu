namespace NesEmu;

/// <summary>Camera and tilt settings for Game Boy cartridges with sensors (part of settings.json; Emulation &gt; Game Boy).</summary>
public sealed class GbSensorSettings
{
    /// <summary>What a camera game sees: "camera" (the webcam), "image" (<see cref="CameraImage"/>) or "pattern" (the test pattern).</summary>
    public string CameraSource { get; set; } = "camera";
    /// <summary>Symbolic link of the webcam to use; "" = the first one Windows lists.</summary>
    public string CameraDevice { get; set; } = "";
    /// <summary>Picture file for the "image" source (and the fallback when the webcam is unavailable).</summary>
    public string CameraImage { get; set; } = "";
    /// <summary>Show the webcam mirrored (a selfie view).</summary>
    public bool CameraMirror { get; set; } = true;
    /// <summary>Close the webcam while the window is minimised.</summary>
    public bool ReleaseCameraWhenMinimised { get; set; } = true;

    /// <summary>Keys (settings form of <see cref="Bind"/>) that tilt the cartridge up, down, left and right.</summary>
    public string TiltUp { get; set; } = "I";
    public string TiltDown { get; set; } = "K";
    public string TiltLeft { get; set; } = "J";
    public string TiltRight { get; set; } = "L";
    /// <summary>Controller stick that tilts: "right", "left" or "none".</summary>
    public string TiltStick { get; set; } = "right";
    /// <summary>Key or mouse button that, held, lets mouse movement tilt the cartridge; "" = off.</summary>
    public string TiltMouseHold { get; set; } = "";
    /// <summary>Tilt at full key press or stick travel, in g (0.1-2).</summary>
    public double TiltMaxG { get; set; } = 1.0;
    /// <summary>Player 1's controller motion sensor tilts the cartridge (PlayStation pads).</summary>
    public bool TiltControllerMotion { get; set; } = true;
    /// <summary>Mouse travel in pixels for a full tilt.</summary>
    public int TiltMousePixels { get; set; } = 200;
}
