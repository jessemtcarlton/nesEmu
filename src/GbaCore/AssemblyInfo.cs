// The save-state walker in NesCore serializes this assembly's console objects like its own (StateSnapshot, Gba.SaveStateRaw).
[assembly: NesCore.StateAssembly]
// The music player's GSF engine starts multiboot rips in EWRAM (MusicCore.GsfEngine).
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MusicCore")]
