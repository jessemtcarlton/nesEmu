namespace N64Core;

/// <summary>The save chip a cartridge has.</summary>
public enum N64SaveType
{
    /// <summary>Not known yet: found from the game list, else from the game's first access.</summary>
    Auto,
    /// <summary>No save chip.</summary>
    None,
    /// <summary>4 Kbit EEPROM (512 bytes) on the joybus.</summary>
    Eeprom4K,
    /// <summary>16 Kbit EEPROM (2 KB) on the joybus.</summary>
    Eeprom16K,
    /// <summary>32 KB battery-backed SRAM at 08000000h.</summary>
    Sram,
    /// <summary>128 KB FlashRAM, its command register at 08010000h.</summary>
    FlashRam,
}
