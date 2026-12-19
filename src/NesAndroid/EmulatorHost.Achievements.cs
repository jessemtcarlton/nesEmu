using NesCore;
using NesCore.Achievements;

namespace NesAndroid;

// RetroAchievements: per-frame evaluation on real frames and hardcore enforcement (see NesCore/Achievements).
public sealed unsafe partial class EmulatorHost
{
    /// <summary>The RetroAchievements session (created by MainActivity).</summary>
    public AchievementSession? Achievements { get; private set; }

    public void InitAchievements(AchievementSession session)
    {
        Achievements = session;
        session.ResetRequired += () =>
        {
            // hardcore switched on mid-game: start over (and drop the rewind history / movie with it)
            lock (EmuLock)
            {
                if (!_core.IsLoaded) return;
                StopMovieLocked();
                Lua.Stop();
                _core.PowerOn();
                ResetRewind();
                session.Reset();
                _redraw = true;
            }
            Notice?.Invoke("Hardcore mode: the game was restarted");
        };
    }

    /// <summary>True while RetroAchievements hardcore rules apply.</summary>
    public bool Hardcore => Achievements?.HardcoreActive == true;

    /// <summary>Returns true (and tells the user) when <paramref name="feature"/> is blocked by hardcore mode.</summary>
    public bool HardcoreBlocks(string feature)
    {
        if (!Hardcore) return false;
        Notice?.Invoke(feature + " is disabled in RetroAchievements hardcore mode");
        return true;
    }

    /// <summary>Emulation thread, under EmuLock, after a real frame (never run-ahead's speculative frames or rewind steps).</summary>
    void AchievementsFrame()
    {
        var a = Achievements;
        if (a == null || Movies.Mode == MovieMode.Playing) return; // replayed input unlocks nothing
        a.DoFrame(_core);
    }

    void AchievementsRomLoaded(byte[]? image)
    {
        var a = Achievements;
        if (a == null) return;
        if (image == null) { a.UnloadGame(); return; }
        _ = a.LoadGameAsync(image, _core.System);
    }
}
