using NesCore.Systems;

namespace NesCore.Sensors;

/// <summary>
/// The picture a camera game gets, by the rules every host shares (the console calls <see cref="TryCapture"/> when a capture
/// starts; the host sets the fields):
/// <list type="bullet">
/// <item>Netplay (<see cref="Netplay"/>): always the test pattern, so every player's console takes the same picture (a webcam
/// picture is not sent over the network).</item>
/// <item>Movie playback: the picture recorded for that frame (<see cref="Movie.Pictures"/>), the test pattern if none was.</item>
/// <item>Movie recording: whatever the chosen source gives, stored in the movie for the frame it was taken on.</item>
/// <item>Otherwise <see cref="Kind"/>: the device camera (<see cref="Device"/>), a still picture (<see cref="Still"/>) or the
/// test pattern. A camera that has no picture falls back to the still picture when there is one, else to the test pattern, and
/// <see cref="Notice"/> says why, once per problem.</item>
/// </list>
/// Speculative frames (run-ahead, rollback) take pictures but are never recorded. Call under the host's emulation lock.
/// </summary>
public sealed class CameraFeed : ICameraSource
{
    /// <summary>Chosen source (settings).</summary>
    public CameraSourceKind Kind = CameraSourceKind.Camera;
    /// <summary>The device camera (webcam, phone camera); null when the platform has none.</summary>
    public ICameraSource? Device;
    /// <summary>The still picture (from an image file), already the console's size; null = none chosen.</summary>
    public byte[]? Still;
    /// <summary>Size of <see cref="Still"/>.</summary>
    public int StillWidth, StillHeight;
    /// <summary>A netplay session is running.</summary>
    public bool Netplay;
    /// <summary>The host's movie session and the console it drives (for recording and playing pictures).</summary>
    public MovieSession? Movies;
    public IConsoleCore? Core;
    /// <summary>Raised (on the emulation thread) when the picture is not what the settings ask for, with the reason. Once per reason.</summary>
    public event Action<string>? Notice;
    /// <summary>Raised (on the emulation thread) each time a picture is taken; true when it came from the device camera.</summary>
    public event Action<bool>? Captured;

    string? _lastNotice;

    /// <summary>Forgets which notices were shown (a new game).</summary>
    public void ResetNotices() => _lastNotice = null;

    public bool TryCapture(Span<byte> luminance, int width, int height)
    {
        bool speculating = Core?.Speculating == true;
        var movie = Movies?.Movie;
        int frame = (Movies?.Frame ?? 0) - 1; // Process has already counted the frame being run
        if (Netplay)
        {
            Tell("Camera: netplay uses the test pattern, so that every player's game takes the same picture");
            return false;
        }
        if (Movies is { Mode: MovieMode.Playing } && movie != null)
        {
            if (frame >= 0 && movie.Pictures.TryGetValue(frame, out var pic) && pic.Length == width * height)
            {
                pic.CopyTo(luminance);
                return true;
            }
            return false; // a movie made without a picture here had the test pattern too
        }
        bool ok = TakeLive(luminance, width, height, out bool fromDevice);
        if (!speculating) Captured?.Invoke(fromDevice);
        if (Movies is { Mode: MovieMode.Recording } && movie != null && !speculating && frame >= 0)
        {
            if (!ok) CameraTestPattern.Fill(luminance, width, height);
            movie.Pictures[frame] = luminance[..(width * height)].ToArray();
            movie.PictureWidth = width; movie.PictureHeight = height;
            return true;
        }
        return ok;
    }

    bool TakeLive(Span<byte> luminance, int width, int height, out bool fromDevice)
    {
        fromDevice = false;
        if (Kind == CameraSourceKind.Camera)
        {
            if (Device == null) Tell("Camera: this device has no camera; showing the " + FallbackName);
            else if (Device.TryCapture(luminance, width, height)) { fromDevice = true; return true; }
            else if (Device.Problem is { } why) Tell("Camera: " + why + "; showing the " + FallbackName);
            else return Fallback(luminance, width, height, quiet: true); // still starting
            return Fallback(luminance, width, height, quiet: true);
        }
        if (Kind == CameraSourceKind.ImageFile) return Fallback(luminance, width, height, quiet: false);
        CameraTestPattern.Fill(luminance, width, height);
        return true;
    }

    string FallbackName => Still != null ? "chosen picture" : "test pattern";

    bool Fallback(Span<byte> luminance, int width, int height, bool quiet)
    {
        if (Still != null && StillWidth == width && StillHeight == height)
        {
            Still.CopyTo(luminance);
            return true;
        }
        if (!quiet) Tell("Camera: no picture file is chosen (or it could not be read); showing the test pattern");
        CameraTestPattern.Fill(luminance, width, height);
        return true;
    }

    void Tell(string message)
    {
        if (message == _lastNotice) return;
        _lastNotice = message;
        Notice?.Invoke(message);
    }
}
