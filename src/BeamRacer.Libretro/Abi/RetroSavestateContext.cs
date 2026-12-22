namespace BeamRacer.Libretro.Abi;

/// <summary>Why the frontend asks for a state (libretro.h <c>enum retro_savestate_context</c>).</summary>
public enum RetroSavestateContext
{
    Normal = 0,
    RunaheadSameInstance = 1,
    RunaheadSameBinary = 2,
    RollbackNetplay = 3,
    SameInstanceManaged = 4,
}
