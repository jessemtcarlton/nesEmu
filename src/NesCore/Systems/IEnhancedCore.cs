namespace NesCore.Systems;

/// <summary>
/// A core with optional enhancements (<see cref="Enhancements"/>). Both members are host settings, not console state: they are
/// not in save states, and a core keeps them across game loads. Setting them between frames is cheap when nothing changes (the
/// hosts set them before every pass of frames, <see cref="EnhancementGate"/>).
/// </summary>
public interface IEnhancedCore
{
    /// <summary>The enhancements this core has (some depend on the loaded game: colour correction only for a Game Boy Color game).</summary>
    EnhancementKinds Offered { get; }

    /// <summary>The enhancements asked for. A core applies what it offers; the sprite limit stays for a game on
    /// <see cref="SpriteLimitExceptions"/>, and the overclock is not given while <see cref="OverclockBlocked"/>.</summary>
    Enhancements Enhancements { get; set; }

    /// <summary>No overclock now (RetroAchievements hardcore mode in this session): set by the host before every pass of frames.</summary>
    bool OverclockBlocked { get; set; }
}
