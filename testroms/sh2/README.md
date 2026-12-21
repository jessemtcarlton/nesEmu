# SH-2 test data

Fetched by `scripts/fetch-sh2-tests.sh` into this folder; nothing here is committed except this file.

| Folder | What | Source | Licence | Used by |
|---|---|---|---|---|
| `sh4` | SingleStepTests sh4: 500 single-instruction tests per encoding (registers before and after, bus cycles), binary; only the encodings with SZ = PR = 0 and without the floating-point ones are fetched (the SH-2 runs the instructions it shares with the SH-4) | https://github.com/SingleStepTests/sh4 | none stated in the repository: fetched for local testing, never redistributed | `NesTest sh2test` |

`sh2test` refuses the SH-4-only encodings as illegal instructions (the SH-2's behaviour) and skips four with SH-4 semantics
(see `tools/NesTest/Sh2Test.cs`). The 32X itself is tested with BeamRacer's own test program (`tools/NesTest/MarsDemo/demo.s`),
which is assembled by NesTest and needs nothing here.
