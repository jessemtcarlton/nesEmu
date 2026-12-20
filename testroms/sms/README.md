# Z80, Master System and Game Gear test data

`scripts/fetch-sms-testroms.sh` downloads these into this folder; `NesTest z80test` and `NesTest smstest` run them (headless,
inside Z80Core / SmsCore only; the single-step files are read by the test runner). Only this README is committed: the programs and
test data stay with their authors. Nothing downloaded is executed on the host: the programs only run inside the emulated Z80.

| Folder | What | Source | Licence |
|---|---|---|---|
| `singlestep/z80/` | SingleStepTests Z80: 1000 single-instruction tests per opcode (registers incl. WZ, Q and the EI / LD A,I flags, memory, T-states, I/O) | `https://github.com/SingleStepTests/z80` (`v1/*.json`, stored gzipped) | MIT (`singlestep/z80/LICENSE`) |
| `zex/` | ZEXDOC and ZEXALL by Frank D. Cringle (the instruction exerciser, CP/M build) | `https://github.com/agn453/ZEXALL` | GPL-2.0 (`zex/LICENSE`; run as data, nothing linked) |
| `vdptest/` | SMS VDP Test 1.31 by FluBBa: VDP ports, counters, interrupts, sprite collision and overflow, shown on screen | `https://www.smspower.org/Homebrew/SMSVDPTest-SMS` | none stated: not redistributed |

How each is judged: the single-step tests compare every register, memory, the T-state count and the port accesses after one
instruction; ZEXDOC / ZEXALL print "OK" or "ERROR" per instruction group through the CP/M BDOS shim in `Z80Test.cs`; the VDP test's
result screens are recorded by picture hash.
