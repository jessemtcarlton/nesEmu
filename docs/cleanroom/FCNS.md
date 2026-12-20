# Famicom Network System: not emulated

The No-Intro set "Nintendo - Famicom Network System" holds four .fcn files (128 KB each): the program ROMs of the
communication cards ("tsuushin cards") that plug into the Famicom Network System modem adapter. BeamRacer does not run them.

## Why

The only public hardware description found is the NESdev wiki page "Famicom Network System"
(https://www.nesdev.org/wiki/Famicom_Network_System). It documents the memory map ($40A0-$40CF RF5C66 registers,
$40D0-$40DF the RF5A18 interface, the Kanji ROM window at $5000, 8 KB W-RAM, the card at $8000-$FFFF), many register bits and
the IRQ timer, but a boot to the programs' menus also needs:

- the RF5A18's internal 4 KB program ROM (the 65C02 "CPU2" that runs the modem and the command protocol the programs wait
  on), which is not documented beyond observed command traces;
- the adapter's 256 KB Kanji ROM (the programs draw their text from it): a copyrighted dump we cannot ship or replace;
- the key chip's behaviour (the programs wait for its signal at $40C0.7) and the card's own MMC1-style banking, which the
  page does not describe;
- a description of the .fcn file layout.

Writing replacements for the CPU2 program and the Kanji ROM from that information would be guesswork, and reading other
emulators' source is outside this project's clean-room rules. The network service itself ended in the 1990s, so even a
booting program could only show its offline menus.

## Status

Skipped. The library keeps the folder unlisted ("Nintendo - Famicom Network System" is not in RomIndex.SetSystems). If the
CPU2 program and Kanji ROM ever become documented (or a free replacement exists), the mapper registers above are the place to
start.
