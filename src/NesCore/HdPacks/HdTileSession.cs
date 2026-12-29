using System.Diagnostics;
using NesCore.Systems;

namespace NesCore.HdPacks;

/// <summary>
/// An HD pack and / or a recording attached to a tile-based core (<see cref="IHdTileCore"/>): turns on the core's tile capture,
/// composes the HD picture after each frame and feeds the recorder. Hosts call <see cref="AfterFrame"/> on the emulation thread
/// after a frame and <see cref="Dispose"/> to detach (the core goes back to no capture, no cost).
/// </summary>
public sealed class HdTileSession : IDisposable
{
    public readonly IHdTileCore Core;
    public readonly HdTileCapture Capture = new();
    /// <summary>The pack shown (null: recording only).</summary>
    public readonly HdPack? Pack;
    readonly HdTileRenderer? _renderer;
    /// <summary>The recording in progress (null: none).</summary>
    public HdPackRecorder? Recorder { get; private set; }
    bool _disposed;

    /// <summary>Attaches <paramref name="pack"/> (may be null when only recording) to <paramref name="core"/>. Throws
    /// InvalidDataException for a pack of another system or with a scale above <see cref="HdTileRenderer.MaxScale"/>.</summary>
    public HdTileSession(IHdTileCore core, HdPack? pack)
    {
        ArgumentNullException.ThrowIfNull(core);
        Core = core; Pack = pack;
        if (pack != null)
        {
            if (!pack.SystemName.Equals(core.HdPackSystem, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"the pack is for {pack.SystemName}, not {core.HdPackSystem}");
            _renderer = new HdTileRenderer(pack);
        }
        core.HdTiles = Capture;
    }

    /// <summary>Scale of the composed picture (the pack's, else 1).</summary>
    public int Scale => _renderer?.Scale ?? 1;
    /// <summary>The pack replaces graphics.</summary>
    public bool HasGraphics => _renderer != null && Pack!.Tiles.Count > 0;
    /// <summary>Milliseconds the last <see cref="Render"/> took.</summary>
    public double LastRenderMs { get; private set; }

    /// <summary>Starts recording at <paramref name="scale"/> (a recording in progress is replaced).</summary>
    public void StartRecording(int scale) => Recorder = new HdPackRecorder(Core.HdPackSystem, scale);

    /// <summary>Carries on with a recording of another session of the same game (the pack was reloaded).</summary>
    public void ResumeRecording(HdPackRecorder recorder) => Recorder = recorder;

    /// <summary>Ends the recording and hands it back (null if none).</summary>
    public HdPackRecorder? StopRecording()
    {
        var r = Recorder;
        Recorder = null;
        return r;
    }

    /// <summary>Emulation thread, after a completed frame: feeds the recording.</summary>
    public void AfterFrame(ReadOnlySpan<uint> frame, int frameStride) => Recorder?.Feed(Capture, frame, frameStride);

    /// <summary>Composes the last captured frame into <paramref name="output"/> (rows of <paramref name="outStride"/>); false when there
    /// is nothing to compose (no pack, no complete frame, or a frame larger than the capture takes).</summary>
    public bool Render(ReadOnlySpan<uint> frame, int frameW, int frameH, Span<uint> output, int outStride)
    {
        if (_renderer == null || !HasGraphics || !Capture.Valid || frameW != Capture.W || frameH != Capture.H) return false;
        long t0 = Stopwatch.GetTimestamp();
        _renderer.Render(Capture, frame, frameW, output, outStride);
        LastRenderMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (Core.HdTiles == Capture) Core.HdTiles = null;
        Pack?.Dispose();
    }
}
