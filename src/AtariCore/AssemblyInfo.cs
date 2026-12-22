// The save-state walker in NesCore serializes the Atari chips like the consoles' own objects (StateSnapshot); the app finds the
// platforms through the plugin attribute (built in from source, docs/PLUGINS.md).
[assembly: NesCore.StateAssembly]
[assembly: BeamRacer.Sdk.BeamRacerPlugin(typeof(AtariCore.AtariPlugin))]
