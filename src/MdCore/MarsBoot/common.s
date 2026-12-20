; BeamRacer's 32X boot programs: shared definitions.
; Written from the 32X Hardware Manual's description of the boot ROM's role (chapter 5.1: the user header at cartridge
; 3C0h-3EFh, the initial data load; the flow charts of figures 5.2 and 5.3: the checksum in comm 8, "M_OK" / "S_OK" in
; the communication ports, then the application) and the SH7604 manual (the cache control register). Not derived from Sega's boot ROMs (docs/cleanroom/32X.md).

CART      = 0x22000000        ; the cartridge, cache-through
SDRAM     = 0x26000000        ; SDRAM, cache-through
SYS       = 0x20004000        ; system registers, cache-through
COMM0     = 0x20              ; communication word 0 (master's "M_OK")
COMM4     = 0x24              ; communication words 2-3 (slave's "S_OK")
COMM8     = 0x28              ; communication word 4 (the master's cartridge checksum)
HDR       = CART + 0x3C0      ; the user header
HDR_SRC   = 0x14              ; source (ROM offset)
HDR_DST   = 0x18              ; destination (SDRAM offset)
HDR_SIZE  = 0x1C              ; size in bytes
HDR_MPC   = 0x20              ; master start address
HDR_SPC   = 0x24              ; slave start address
HDR_MVBR  = 0x28              ; master vector base
HDR_SVBR  = 0x2C              ; slave vector base
CCR       = 0xFFFFFE92        ; cache control register
CCR_ON    = 0x11              ; CP (purge every line) and CE (cache on), four-way
M_OK      = 0x4D5F4F4B        ; "M_OK"
S_OK      = 0x535F4F4B        ; "S_OK"
