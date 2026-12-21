namespace NesCore.Systems;

/// <summary>
/// The eyes of a game that drives shutter glasses (the Famicom 3D System, the Master System's 3-D glasses): the console sends one
/// picture at a time and the glasses open one lens for it, so each finished frame belongs to the eye the game selected for it.
/// The core calls <see cref="EndFrame"/> after every frame with the eye it selected; this keeps the last picture of each eye and
/// says whether the game drives the glasses at all (the selection changed within the last <see cref="ActiveFrames"/> frames: an
/// ordinary game never alternates it, and a 3-D game switched to its 2-D mode stops). Presentation only (not part of states).
/// </summary>
public sealed class ShutterGlasses
{
    /// <summary>Frames without an alternation after which the game counts as not driving the glasses (about half a second).</summary>
    public const int ActiveFrames = 30;

    uint[] _left = [], _right = [];
    int _width, _height;
    int _quiet = int.MaxValue;
    bool _lastRight;
    bool _seen;

    /// <summary>The glasses are being driven (see the class summary).</summary>
    public bool Active => _quiet < ActiveFrames;

    /// <summary>The eye of the last frame: <see cref="StereoEye.None"/> while <see cref="Active"/> is false.</summary>
    public StereoEye LastEye { get; private set; }

    /// <summary>Size of the eye pictures (the last frame's).</summary>
    public int Width => _width;
    public int Height => _height;

    /// <summary>The last picture of <paramref name="eye"/> (black until that eye had a frame).</summary>
    public ReadOnlySpan<uint> Eye(StereoEye eye) => eye == StereoEye.Right ? _right : _left;

    /// <summary>Forgets everything (a new game, a power cycle).</summary>
    public void Reset()
    {
        _quiet = int.MaxValue; _seen = false; LastEye = StereoEye.None;
        Array.Clear(_left); Array.Clear(_right);
    }

    /// <summary>
    /// After a frame: <paramref name="rightEye"/> is the eye the game had selected while the frame was drawn; the picture
    /// (<paramref name="width"/> x <paramref name="height"/>, rows of <paramref name="width"/>) is kept for that eye while the glasses
    /// are driven. Costs nothing for a game that never alternates the eyes.
    /// </summary>
    public void EndFrame(bool rightEye, uint[] frame, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (_seen && rightEye != _lastRight) _quiet = 0;
        else if (_quiet < int.MaxValue) _quiet++;
        _seen = true;
        _lastRight = rightEye;
        if (!Active) { LastEye = StereoEye.None; return; }
        LastEye = rightEye ? StereoEye.Right : StereoEye.Left;
        int n = width * height;
        if (width <= 0 || height <= 0 || frame.Length < n) return;
        if (width != _width || height != _height || _left.Length != n)
        {
            _left = new uint[n]; _right = new uint[n];
            _width = width; _height = height;
        }
        Array.Copy(frame, rightEye ? _right : _left, n);
    }
}
