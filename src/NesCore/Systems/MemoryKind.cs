namespace NesCore.Systems;

/// <summary>What a <see cref="MemorySpace"/> is, so a service can find the one it needs without knowing the system.</summary>
public enum MemoryKind
{
    /// <summary>The main CPU's address space as the CPU sees it (registers and banking included).</summary>
    Bus,
    /// <summary>Work RAM inside the console.</summary>
    WorkRam,
    /// <summary>Cartridge RAM (battery backed or not).</summary>
    SaveRam,
    /// <summary>Video memory.</summary>
    VideoRam,
    /// <summary>Sprite attribute memory.</summary>
    Oam,
    /// <summary>Palette memory.</summary>
    Palette,
    /// <summary>The flat address space RetroAchievements sets address for this system (rcheevos' console memory map).</summary>
    Achievements,
    Other,
}
