namespace BeamRacer.Libretro.Abi;

/// <summary>Memory ids for retro_get_memory_data / size and the flags of a memory descriptor (libretro.h <c>RETRO_MEMORY_*</c>,
/// <c>RETRO_MEMDESC_*</c>).</summary>
public static class RetroMemory
{
    public const uint SaveRam = 0, Rtc = 1, SystemRam = 2, VideoRam = 3;
    public const ulong DescConst = 1, DescBigEndian = 2, DescSystemRam = 4, DescSaveRam = 8, DescVideoRam = 16;
}
