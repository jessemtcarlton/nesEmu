// The save-state walker in NesCore serializes this assembly's console objects like its own (StateSnapshot, GameBoy.SaveStateRaw).
[assembly: NesCore.StateAssembly]
// The music player's VGM engine drives the APU's registers and frame sequencer directly (MusicCore.VgmEngine).
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MusicCore")]
