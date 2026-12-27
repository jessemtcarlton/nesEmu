// WIP (signal-stage): the signaltest command is being written; not yet registered in Program.cs.
// Planned checks: settings migration (settings.json Filter=4 and Android f=4 -> Signal=Composite + Filter=Nearest), flat
// colours through every signal (NTSC / PAL), carrier phase per system (Mega Drive static, Super NES 1/3 cycle per line, odd
// frames, merged fields, RF noise per frame), every Signal x Screen at every core size (1x1 .. 512x480 native), scanline
// phase (blocks of k rows per console line; turned pictures follow console columns, not the ~683 decoded columns), and
// hash-stable pictures (NES composite on the plain screen equal to the main build's filtershots nestest_Ntsc.png, kept in
// F:\beamracer_tmp\signal-stage\mainshots; RGB scanlines / CRT; a GBA and a Mega Drive composite).
