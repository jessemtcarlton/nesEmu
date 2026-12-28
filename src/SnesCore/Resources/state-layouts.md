# Super NES save-state layouts of earlier builds

`state-layouts.txt.gz` holds the field layouts of the main builds that wrote version 1 (raw) Super NES states, made by
`scripts/snes-state-layouts.sh`: 59 commits from d6013bf to e96937b that changed src/SnesCore or src/NesCore, 11 distinct
layouts. Each B line is named by the newest commit with its layout and covers these commits (oldest first). A state of each
B line's build is a statecompat fixture (`tools/NesTest/fixtures/States/snes/v1/<commit>.ss`).

| B line | Commits it covers |
|---|---|
| e96937b | 1a4ccea f153ea8 cf98105 6267607 e96937b |
| ee3bc4e | 1db7a19 ee3bc4e |
| 2cf952e | 2cf952e |
| f719a27 | 93e3880 e1e06af d6d0e45 83884d5 7c8648a 18a68f8 e612a68 99eb838 1cfab8c 2067f3b b4ed2b7 09d63a1 f4cc05e f1f32b5 2740863 e8356bc ff23345 c30bed5 b105d53 a0f112a a3d0d66 b2476e8 fda03b3 e2792cc 58a80bc f719a27 |
| 066a426 | cf5eda7 066a426 |
| 8e7ecae | 8e7ecae |
| 5591ed9 | 5591ed9 |
| bb08e82 | bb08e82 |
| e8f1de0 | 17a2d2b ece9957 e8f1de0 |
| 40cb4d2 | b395959 bad562d 40cb4d2 |
| 91c3158 | bf94795 c13caa2 44390f2 224ce5f f220246 2ebf775 392735a cb5d01d 1faf3ec 9c1a92a 72c6583 cd91f14 5abdb9d 91c3158 |
