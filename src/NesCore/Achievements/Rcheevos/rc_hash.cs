// C# port of the NES branch of rcheevos src/hash (rc_hash.c rc_hash_buffer, rc_hash_rom.c rc_hash_nes) and the NES
// memory map from src/runtime/rc_consoleinfo.c (MIT licence - see LICENSE-rcheevos.txt).
#nullable disable
#pragma warning disable CS8981 // lower-case type names mirror rcheevos
using System.Security.Cryptography;

namespace NesCore.Achievements.Rcheevos;

public static partial class rc
{
    public const uint RC_CONSOLE_NINTENDO = 7;
    const int MAX_BUFFER_SIZE = 64 * 1024 * 1024;

    /// <summary>rc_hash_generate_from_buffer for RC_CONSOLE_NINTENDO (NES and Famicom Disk System): MD5 of the image
    /// without its 16-byte iNES ("NES\x1A") or fwNES ("FDS\x1A") header. Returns the lowercase hex hash.</summary>
    public static string rc_hash_nes(ReadOnlySpan<byte> buffer)
    {
        /* if the file contains a header, ignore it */
        if (buffer.Length > 16 && buffer[0] == 'N' && buffer[1] == 'E' && buffer[2] == 'S' && buffer[3] == 0x1A)
            return rc_hash_buffer(buffer.Slice(16)); /* Ignoring NES header */

        if (buffer.Length > 16 && buffer[0] == 'F' && buffer[1] == 'D' && buffer[2] == 'S' && buffer[3] == 0x1A)
            return rc_hash_buffer(buffer.Slice(16)); /* Ignoring FDS header */

        return rc_hash_buffer(buffer);
    }

    public static string rc_hash_buffer(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length > MAX_BUFFER_SIZE)
            buffer = buffer.Slice(0, MAX_BUFFER_SIZE);

        return Convert.ToHexStringLower(MD5.HashData(buffer));
    }
}

/// <summary>A block of the RetroAchievements NES address space (rc_memory_region_t).</summary>
public readonly record struct rc_memory_region_t(uint start_address, uint end_address, uint real_address, string type, string description);

public static class rc_console_nes
{
    /* ===== Nintendo Entertainment System ===== */
    /* https://wiki.nesdev.com/w/index.php/CPU_memory_map */
    public static readonly rc_memory_region_t[] regions = {
        new(0x0000U, 0x07FFU, 0x0000U, "SYSTEM_RAM", "System RAM"),
        new(0x0800U, 0x0FFFU, 0x0000U, "VIRTUAL_RAM", "Mirror RAM"), /* duplicates memory from $0000-$07FF */
        new(0x1000U, 0x17FFU, 0x0000U, "VIRTUAL_RAM", "Mirror RAM"), /* duplicates memory from $0000-$07FF */
        new(0x1800U, 0x1FFFU, 0x0000U, "VIRTUAL_RAM", "Mirror RAM"), /* duplicates memory from $0000-$07FF */
        new(0x2000U, 0x2007U, 0x2000U, "HARDWARE_CONTROLLER", "PPU Register"),
        new(0x2008U, 0x3FFFU, 0x2008U, "VIRTUAL_RAM", "Mirrored PPU Register"), /* repeats every 8 bytes */
        new(0x4000U, 0x4017U, 0x4000U, "HARDWARE_CONTROLLER", "APU and I/O register"),
        new(0x4018U, 0x401FU, 0x4018U, "HARDWARE_CONTROLLER", "APU and I/O test register"),

        /* NOTE: these are for the original NES/Famicom */
        new(0x4020U, 0x5FFFU, 0x4020U, "READONLY", "Cartridge data"), /* varies by mapper */
        new(0x6000U, 0x7FFFU, 0x6000U, "SAVE_RAM", "Cartridge RAM"),
        new(0x8000U, 0xFFFFU, 0x8000U, "READONLY", "Cartridge ROM"),
    };

    /// <summary>rc_console_max_address(RC_CONSOLE_NINTENDO).</summary>
    public const uint max_address = 0xFFFF;
}
