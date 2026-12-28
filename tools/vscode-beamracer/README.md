# BeamRacer Debug (VS Code)

Debug NES, Super NES, Game Boy, GBA, Mega Drive, Master System and PC Engine programs running in BeamRacer from VS Code:
breakpoints on your source lines (ca65 `.dbg`, ELF/DWARF, RGBDS, WLA-DX, asar, SDCC symbols), stepping, registers, memory,
disassembly, a guessed call stack, and strict-hardware warnings in the debug console.

The emulator speaks the Debug Adapter Protocol itself (Debug > IDE debug server, or `BeamRacer.exe --debug-server 4711`, on
127.0.0.1 only). This extension only connects VS Code to it and can start BeamRacer for a `launch` configuration. MIT licence, no
telemetry, no network access beyond 127.0.0.1.

## Build

Needs Node.js (not part of the BeamRacer build):

    npm install
    npm run compile
    npx @vscode/vsce package --no-dependencies

Install the `.vsix` (Extensions view > ... > Install from VSIX).

## Use

See `docs/site/tools/ide-debugging.md` in the BeamRacer repository for launch.json examples and what each feature does.
