namespace NesCore.Sensors;

/// <summary>What a camera game sees (a host setting): the device's camera, a still picture from an image file, or the built-in
/// test pattern.</summary>
public enum CameraSourceKind : byte { Camera, ImageFile, TestPattern }
