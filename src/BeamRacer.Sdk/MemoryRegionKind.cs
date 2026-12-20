namespace BeamRacer.Sdk;

/// <summary>What a <see cref="MemoryRegion"/> is, so the app's tools find the one they need.</summary>
public enum MemoryRegionKind
{
    /// <summary>The main processor's address space as it sees it.</summary>
    Bus,
    /// <summary>Work RAM inside the console (RAM search looks here first).</summary>
    WorkRam,
    /// <summary>Cartridge RAM, battery backed or not.</summary>
    SaveRam,
    /// <summary>Video memory.</summary>
    VideoRam,
    /// <summary>Sprite attribute memory.</summary>
    Oam,
    /// <summary>Palette memory.</summary>
    Palette,
    /// <summary>The flat address space RetroAchievements sets use for this platform (rcheevos' memory map for its console id).</summary>
    Achievements,
    /// <summary>Anything else.</summary>
    Other,
}
