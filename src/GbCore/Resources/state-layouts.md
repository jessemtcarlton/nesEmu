# GbCore save-state layouts of earlier builds

`state-layouts.txt.gz` holds the field layouts of the main builds that wrote version 1 (raw) GbCore states, made by
`scripts/state-layouts.sh`: 52 commits from 2fae4d55 to 6c36c253 that changed src/GbCore, src/NesCore/Systems (the input
layout classes the Game Boy's state holds) or NesCore's save-state files (SaveState.cs, StateSnapshot.cs, StateFormat.cs), 9
distinct layouts. The run used that narrower path list in place of the script's whole src/NesCore (the other NesCore commits
change no type the Game Boy saves). Each B line is named by the newest commit with its layout and covers these commits (oldest first).

| B line | Commits it covers |
|---|---|
| 6c36c253 | 6c36c253 |
| ba2a5494 | 482b5c73 810116ea 0c3051ce 0e53e777 ad60923a 2acc5131 1e23a101 34800442 77d4cc37 5d55d2ad 8813b287 56a125a1 095b7386 67de81ff ba2a5494 |
| 3f9139a6 | cf5eda7a 066a426a 93e38809 d6d0e450 7c8648a7 e612a689 99eb8389 1cfab8cc c30bed58 a3d0d660 b2476e83 fda03b31 e2792cc3 f719a270 1db7a197 619524a0 7a9a0591 197a76ec c0106cf8 41875451 9c83724c 3f9139a6 |
| 8e7ecaec | 8e7ecaec |
| e8f1de06 | b3959595 d246b438 bad562d3 17a2d2b7 ece99572 e8f1de06 |
| 91c3158f | 5abdb9d3 91c3158f |
| 9c1a92aa | cb5d01d6 9c1a92aa |
| 4e864ce2 | d4713547 4e864ce2 |
| 2fae4d55 | 2fae4d55 |
