using SDL;

namespace BeamRacer.CrossPlatform;

/// <summary>SDL 3 (zlib licence) started once per subsystem, for sound and controllers. The app has no SDL window: controllers
/// are read in the background too (the host decides whether to use them while another program is in front).</summary>
static class SdlRuntime
{
    static readonly object _lock = new();
    static SDL_InitFlags _started;

    /// <summary>Starts <paramref name="flags"/> if they are not running yet; throws with SDL's reason when it cannot.</summary>
    public static void Start(SDL_InitFlags flags)
    {
        lock (_lock)
        {
            if ((_started & flags) == flags) return;
            // SDL reads its hints from environment variables of the same name
            Environment.SetEnvironmentVariable("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            if (!SDL3.SDL_Init(flags)) throw new InvalidOperationException("SDL: " + SDL3.SDL_GetError());
            _started |= flags;
        }
    }
}
