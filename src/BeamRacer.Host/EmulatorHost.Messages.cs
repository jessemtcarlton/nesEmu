using System.Diagnostics;

namespace NesEmu;

// Short messages in the picture's HUD (HudText): the cycle hotkeys' new choice ("Filter: Scanlines") and the volume ("Volume 70%"),
// shown for two seconds in both desktop apps. Not part of states, movies or recordings (the HUD is drawn over the picture only).
public sealed partial class EmulatorHost
{
    /// <summary>How long a message stays on screen.</summary>
    public const double MessageSeconds = 2;

    // written by the UI thread, read when the HUD is drawn (UI or render thread): the text first, then its end time
    volatile string? _hudMessage;
    long _hudMessageUntil;

    /// <summary>Shows <paramref name="text"/> in the HUD for <see cref="MessageSeconds"/> (a newer message replaces it).</summary>
    public void ShowMessage(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Interlocked.Exchange(ref _hudMessageUntil, Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * MessageSeconds));
        _hudMessage = text;
    }

    /// <summary>The message on screen now, or null once its time is up.</summary>
    public string? HudMessage => _hudMessage is { } m && Stopwatch.GetTimestamp() < Interlocked.Read(ref _hudMessageUntil) ? m : null;
}
