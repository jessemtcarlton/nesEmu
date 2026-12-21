# Family BASIC keyboard and Data Recorder

`src/NesCore/FamilyKeyboard.cs` (the HVC-007 keyboard on the Famicom expansion port) and `src/NesCore/FamilyTape.cs` (the
Data Recorder behind it) were written from public descriptions only. No emulator's source code, and no page quoting one, was
read. Tests: `NesTest familybasictest` (`tools/NesTest/FamilyBasicTest.cs`).

## Sources

- NESdev wiki, "Family BASIC Keyboard" (https://www.nesdev.org/wiki/Family_BASIC_Keyboard): the $4016 write bits (bit 0
  return to the first row, bit 1 column select with the row advancing when it goes from 1 to 0, bit 2 matrix enable), the
  $4017 read bits 1-4 (0 = held), the scan sequence ($05, then $04 / read / $06 / read per row), the keyless tenth row and the
  wrap to the first row after it, a disabled matrix reading 0, and the 9 x 2 x 4 key table.
- NESdev wiki, "Family BASIC Data Recorder" (https://www.nesdev.org/wiki/Family_BASIC_Data_Recorder): $4016 write bit 0 is the
  1-bit signal to the recorder, bit 2 cleared forces the read-back to 0, $4016 read bit 1 is the squared-up signal from tape;
  "emulators play back the same bitstream that was emitted". The page says Family BASIC's own tape encoding is not documented.
- NESdev wiki, "NES 2.0" (https://www.nesdev.org/wiki/NES_2.0), default expansion device: $20 (Data Recorder with a silent
  keyboard) and $23 (Family BASIC keyboard plus Data Recorder) select the keyboard.
- Microsoft's RIFF/WAVE layout (RIFF header, `fmt ` chunk with format tag, channels, rate, block align and bits, the
  WAVE_FORMAT_EXTENSIBLE sub-format GUID, `data` chunk, chunks padded to even sizes), as publicly documented.

## Choices

- **Key codes.** code = row * 8 + column * 4 + (bit - 1) + 1, 1..72. Keys are named by their Latin key caps (the kana
  printed on the keys are not named). The tape is wired through the keyboard, so it reads only with the keyboard plugged in.
- **Matrix timing.** The wiki asks programs to wait about 12 and 50 cycles after a write before reading. The model answers at
  once (writes reach the port at the next APU put cycle, like the controller strobe); programs that wait are unaffected.
- **Keys in the 12-byte input frame.** Up to 7 key codes in ZapperX, ZapperY, Paddle, PowerPad (two bytes), Pad3, Pad4. These
  belong to devices the keyboard setup can't have (the Famicom 4-player adapter and the Famicom Arkanoid use the same
  expansion port; the light gun, NES paddle, mat and Four Score are NES-side accessories); the core ignores those bytes for
  those devices while the keyboard is plugged in. Pad3/Pad4 come last because netplay's merge writes players 3 and 4 there.
  More than 7 keys: modifiers (CTR, both SHIFTs, GRPH, KANA) first, then the lowest codes, whatever order the host gives.
- **Tape format.** No Family BASIC tape image format is publicly documented, so only WAV is read (8/16/24/32-bit integer PCM or
  32-bit float, any channels, any rate). It is decoded once to 1-bit levels at 32 kHz: channels mixed, DC removed (20 Hz
  one-pole), and a Schmitt trigger at 20% of the recent peak (minimum 1% of full scale) so hiss and silence don't toggle the
  level. Recordings are written as 32 kHz 8-bit mono WAV, high = $C0, low = $40, which decodes back to the same levels.
- **Saved state.** Playing, the position and the CRC of the tape it belongs to are saved; the levels are host data. A state
  with another tape's CRC (or none inserted) reads silence and `FamilyTape.Mismatch` is set, rather than refusing the state,
  so states, rewind and run-ahead never fail because of a tape. Inserting a tape or Rewind clears the mismatch.
- **Recording** is a host action, like a video recording: not part of states; it keeps going across a state load or power
  cycle (the clock moving backwards just continues the recording from where it was).
- **Which games get the keyboard.** With "auto-select devices" on (the default), `InputDb.Suggest` plugs the keyboard in for
  the three Family BASIC cartridges (PRG+CHR CRC32 F7606810 v2.0a, 895037BC v2.1a, B2530AFC v3.0) or a file named
  "...family basic...", and for NES 2.0 headers naming device $20 / $23. A user who turns auto-select off keeps their own choice.
- **Netplay** carries the typed keys (they are in the host's input frame) but not the tape: both apps refuse the deck while a
  netplay session runs.

## Black-box check

`NesTest familybasictest --part real` boots Family BASIC V3.0, types LOAD and RETURN through the key encoding, plays
"Shounen Media 2 - Lode Runner World (Tape 1, Green) (Side A)" (32 kHz 8-bit WAV, 290 s): BASIC prints SKIP for four data
files, then LOADING and OK about 50 s in; RUN starts the loaded program (a bingo game asking "go first? (Y/N)").
