# Game Boy Camera and MBC7 provenance

`src/GbCore/Mbcs/PocketCamera.cs`, `GbCameraSensor.cs` and `Mbc7.cs` (the Game Boy Camera / Pocket Camera cartridge, type 0xFC,
and the MBC7 tilt cartridge, type 0x22) were written from public hardware documentation and data sheets, the same rules as the
rest of `src/GbCore` (see [GBCORE.md](GBCORE.md)). No emulator source code was used.

## Sources

- **Pan Docs, "Game Boy Camera"** (gbdev.io/pandocs, `src/Gameboy_Camera.md`): the MAC-GBD register map, RAM enable and bank
  select, register A000's trigger and busy bit, pause and resume, RAM reading 0x00 during a capture, the capture length formula,
  the sensor register summary.
- **A. Niño Díaz, "Game Boy Camera" hardware write-up v1.1.1** (`doc/gb_camera_doc_v1_1_1.pdf` in the gbcam-rev-engineer
  repository), sections 1-3: the register tables, the matrix layout (A006-A035, cell (x mod 4, y mod 4)) and the comparison it
  makes, the converter's 0.8 V / 4.1 V end points, the sensor's 0.9-4.0 V output range, the capture timing breakdown, the 8 dropped
  rows at each end of the 128 x 128 sensor, register 1 (N, VH, gain), registers 2-3 (exposure), the 1-D filter's P/M/X masks and
  the three settings A000 bits 1-2 select, register 7 (edge ratio table, invert, Vref), register 0, the order of processing
  (invert before edge control, 3x3 kernel before the 1-D filter) and Table 1 with the kernel formulas. The suggested RGB to grey
  weighting V = (2R + 5G + B) / 8 is used for colour cameras and images.
- **Pan Docs, "MBC7"** (`src/MBC7.md`): both RAM enables, the register map by address bits 4-7, the latch sequence (0x55 then
  0xAA, no second latch without an erase), 0x8000 before the first latch, centre 0x81D0, about 0x70 per g and the direction of
  each axis, the EEPROM pin bits, the 10-bit command set (READ, EWEN, EWDS, WRITE, ERASE, ERAL, WRAL) and that a 16-bit address
  unit means address 1 is bytes 2-3.
- **Microchip 93LC46/56/66 data sheet** (DS21712C): the start condition, data clocked in on CLK rising edges, the dummy zero
  before read data, sequential reads while CS stays high, programming started by CS falling after a complete instruction, the
  Ready/Busy status on DO, power-up in the write-disabled state, WRAL's built-in erase.

Both Pan Docs' camera page and the write-up end with a block of sample C code taken from an emulator (GiiBiiAdvance). That code
was not used: the implementation follows the prose and tables above, its structure and names are this project's, and where the
prose leaves something open the choice is listed below (the sample code was not consulted for those choices either).

## Choices where the documents are silent

| Question | Choice | Why |
|---|---|---|
| How light and exposure make the sensor's level | level = scene x exposure / 0x1000, clipped | Charge grows with light and time; 0x1000 is the exposure the camera program starts with (write-up 3.1.2), so a source that sets its own brightness passes through unchanged there. The camera program's own exposure control does the rest. |
| Gain, offset, zero calibration, Vref | Stored, no effect on the picture | Write-up 3.2: only edge control is needed for an emulated camera, the gain/level stages are guesswork and modelling them breaks the picture. |
| Signal scale and the converter | the processed signal (-128..127) spans the sensor's 0.9-4.0 V output; code = (V - 0.8 V) x 255 / 3.3 V | The write-up's measured output range and converter end points. |
| Kernel for undefined N/VH/E3 combinations | VH alone picks the kernel (01 horizontal, 10 vertical, 11 both, 00 none), E3 extraction, the 1-D filter runs when N = 0 | Gives exactly Table 1 for every defined row and something sensible for the rest. |
| Which line bit 1 of the 1-D masks selects | the next line down | The write-up's figure is not in text form; "next line" is the natural reading of a line-delay filter. Its documented effects hold either way: P 1, M 0 positive, P 0, M 1 negative, P 1, M 2 an edge extraction that is flat on vertical edges. |
| Rounding of the edge ratio | ratio in quarters, then an arithmetic shift (rounds down) | Integer arithmetic so pictures are equal on every machine (movies, netplay). |
| Pixels outside the picture | the edge pixel repeats | The sensor's extra rows are not modelled. |
| Where the picture goes | RAM bank 0 at 0x0100-0x0EFF, 16 x 14 tiles, row-major tiles, normal Game Boy 2 bits per pixel, black = 3 | The tile size and order follow from the 128 x 112 picture and the Game Boy tile format (Pan Docs "Tile Data"); the address (stated in the public docs only inside their sample code, which was not used) was confirmed by running the Pocket Camera: its viewfinder shows the test pattern or a chosen picture written there, and a photo taken from it is stored in its album (the shots-left counter goes down). |
| The picture is written | all at once when the capture ends | A pause keeps the old picture until the capture finishes. The real controller writes pixels as they are read out (a capture cut off by a power cycle leaves half a picture); no game depends on that. |
| MBC7 ROM bank 0 | maps bank 0 | Pan Docs: "same as for MBC5" (bank 0 mapping unconfirmed). |
| MBC7 Ax8x read bits other than DO | the CS, CLK and DI bits as written, others 0 | Not documented. Games test bit 0. |
| EEPROM DO when high-impedance | reads 1 | Not documented (a pull-up). |
| EEPROM programming time | none: ready as soon as CS rises again | The data sheet gives 4-16 ms; no game needs the wait to happen, and an instant ready is deterministic. |
| EEPROM byte order in the save | word n: byte 2n = bits 15-8, byte 2n+1 = bits 7-0 | Pan Docs' "address 1 corresponds to bits 16-31, thus bytes 2-3" with data shifted most significant bit first. |

## Errata

Where games showed a public document wrong or incomplete, the finding, its evidence and the proposed correction are in
`docs/site/errata.md` ("Game Boy Camera: where the picture is written"). Nothing was sent to the documents' maintainers.
