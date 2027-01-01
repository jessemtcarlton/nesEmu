; BeamRacer's PlayStation BIOS: shared definitions (included by rom.s, kernel.s and shell.s).
; Sources: psx-spx "Kernel (BIOS)" (the RAM map, the table of tables, the control blocks, the function lists), "Memory Map",
; "I/O Map", "Memory Control", "Interrupts". docs/cleanroom/PS1.md lists what each part follows.

; ---------------------------------------------------------------- I/O
IO              = 0x1F800000            ; lui base for the ports below (offsets from it)
MEM_EXP1_BASE   = 0x1000
MEM_EXP2_BASE   = 0x1004
MEM_EXP1_DELAY  = 0x1008
MEM_EXP3_DELAY  = 0x100C
MEM_BIOS_DELAY  = 0x1010
MEM_SPU_DELAY   = 0x1014
MEM_CD_DELAY    = 0x1018
MEM_EXP2_DELAY  = 0x101C
MEM_COM_DELAY   = 0x1020
SIO_DATA        = 0x1040
SIO_STAT        = 0x1044
SIO_MODE        = 0x1048
SIO_CTRL        = 0x104A
SIO_BAUD        = 0x104E
RAM_SIZE        = 0x1060
I_STAT          = 0x1070
I_MASK          = 0x1074
DMA_DPCR        = 0x10F0
DMA_DICR        = 0x10F4
TIMER0          = 0x1100                ; + 16 per timer: value, mode (+4), target (+8)
GPU_GP0         = 0x1810
GPU_GP1         = 0x1814
SPU_MAIN_VOL_L  = 0x1D80
SPU_MAIN_VOL_R  = 0x1D82
SPU_CTRL        = 0x1DAA
CACHE_CONTROL   = 0xFFFE0130

; ---------------------------------------------------------------- the ROM (psx-spx "BIOS ROM Map")
ROM             = 0xBFC00000
ROM_KERNEL      = 0xBFC10000            ; the kernel's RAM image, copied to 00000000h at reset
ROM_SHELL       = 0xBFC20000            ; the shell, copied to 80030000h
SHELL_RAM       = 0x80030000

K0              = 0x80000000            ; the kernel is assembled at its KSEG0 addresses

; ---------------------------------------------------------------- kernel RAM (psx-spx "BIOS RAM Map")
RAM_MB          = 0x0060                ; RAM size in megabytes
EXC_VECTOR      = 0x0080
TABLES          = 0x0100                ; the table of tables: base, size pairs
T_EXCB          = 0x0100
T_PCB           = 0x0108
T_TCB           = 0x0110
T_EVCB          = 0x0120
T_FCB           = 0x0140
T_DCB           = 0x0150
CMDLINE         = 0x0180                ; SYSTEM.CNF's BOOT argument, 80h bytes
A_TABLE         = 0x0200                ; A(00h..BFh)
KERNEL_ENTRY    = 0x0500
EXC_HANDLER     = 0x0C80                ; C(06h); the vector's two words name it (3C1A0000h 275A0C80h)
PATCH_AREA      = 0xDF80                ; left to games (psx-spx: used for BIOS patches)
INTRO_RESPONSE  = 0xDFFC
KMEM            = 0xA000E000            ; alloc_kernel_memory's 8 KB
KMEM_SIZE       = 0x2000

; control block sizes and fields (psx-spx "BIOS Control Blocks")
TCB_SIZE        = 0xC0
TCB_STATUS      = 0x00
TCB_REGS        = 0x08                  ; r0..r31, then:
TCB_EPC         = 0x88
TCB_HI          = 0x8C
TCB_LO          = 0x90
TCB_SR          = 0x94
TCB_CAUSE       = 0x98
TCB_FREE        = 0x1000
TCB_USED        = 0x4000
EVCB_SIZE       = 0x1C
EV_CLASS        = 0x00
EV_STATUS       = 0x04
EV_SPEC         = 0x08
EV_MODE         = 0x0C
EV_FUNC         = 0x10
EV_FREE         = 0
EV_DISABLED     = 0x1000
EV_BUSY         = 0x2000                ; enabled, not ready
EV_READY        = 0x4000
EV_MODE_CALL    = 0x1000
EV_MODE_FLAG    = 0x2000
FCB_SIZE        = 0x2C
FCB_COUNT       = 16
DCB_SIZE        = 0x50
DCB_COUNT       = 10

; the default SYSTEM.CNF values (psx-spx "CDROM File Playstation EXE and SYSTEM.CNF": TCB 4, EVENT 10h, STACK 801FFF00h)
DEF_TCB         = 4
DEF_EVENT       = 0x10
DEF_STACK       = 0x801FFF00

; ---------------------------------------------------------------- the functions answered in C# (Ps1Core Ps1Kernel*.cs)
; hle n is the reserved SPECIAL function 01h with n in bits 6-25; the C# side reads and writes the registers and RAM, and
; charges the cycles the work takes. The numbers are BeamRacer's own; Ps1Kernel.Hle lists the same.
H_UNKNOWN_A     = 0x01                  ; a function not written yet: logged (t1 = its number), returns 0
H_UNKNOWN_B     = 0x02
H_UNKNOWN_C     = 0x03
H_SYSERROR      = 0x04                  ; a SystemError function was called (the boot check reports it)
H_DISC          = 0x05                  ; v0: 0 no disc, 1 a PlayStation disc, 2 another disc
H_CNF           = 0x06                  ; SYSTEM.CNF: a0 EVENT, a1 TCB, a2 STACK; the boot name and argument to RAM
H_ENTER         = 0x07                  ; the boot executable is about to start
H_SHELL         = 0x08                  ; the no-disc screen (a0 the reason)
H_FLUSH         = 0x09                  ; FlushCache
H_SYSINFO       = 0x0A                  ; GetSystemInfo(index)
H_KROM          = 0x0B                  ; Krom2RawAdd(sjis)
H_KROM_OFFSET   = 0x0C                  ; Krom2Offset(sjis)
H_PUTCHAR       = 0x10                  ; putchar(c)
H_PUTS          = 0x11                  ; puts(text)
H_PRINTF        = 0x12                  ; printf(text, a1, a2, a3, [sp+10h]...)
H_DEVICES       = 0x13                  ; InstallDevices: the FCBs and DCBs
H_OPEN          = 0x20
H_LSEEK         = 0x21
H_READ_START    = 0x22                  ; read: the bytes, -1, or BUSY
H_READ_STEP     = 0x23
H_WRITE_START   = 0x24
H_WRITE_STEP    = 0x25
H_CLOSE         = 0x26
H_IOCTL         = 0x27
H_ISATTY        = 0x28
H_GETC          = 0x29
H_PUTC          = 0x2A
H_CD            = 0x2B
H_FORMAT        = 0x2C
H_FIRSTFILE     = 0x2D
H_NEXTFILE      = 0x2E
H_RENAME        = 0x2F
H_ERASE         = 0x30
H_UNDELETE      = 0x31
H_ERRNO         = 0x32
H_GET_ERROR     = 0x33
H_TESTDEVICE    = 0x34
H_LOAD_START    = 0x38                  ; Load / LoadTest (a2 1 / 0): 1 done, -1 error, or BUSY
H_LOAD_STEP     = 0x39
H_CD_INIT       = 0x40                  ; _96_init's drive part
H_CD_GETLBN     = 0x41
H_CD_READ_START = 0x42                  ; CdReadSector: the sectors, -1, or BUSY
H_CD_READ_STEP  = 0x43
H_CD_STATUS     = 0x44
H_CARD_TICK     = 0x50                  ; on each vertical blank: v0 / v1 an event to deliver, or v0 = 0
H_CARD_INIT2    = 0x51                  ; InitCARD2
H_CARD_INIT     = 0x52                  ; _bu_init
H_CARD_INFO     = 0x53
H_CARD_LOAD     = 0x54
H_CARD_AUTO     = 0x55
H_CARD_CLEAR    = 0x56                  ; card_write_test
H_CARD_WRITE    = 0x57
H_CARD_READ     = 0x58
H_CARD_NEW      = 0x59
H_CARD_CHAN     = 0x5A
H_CARD_STATUS   = 0x5B
H_CARD_INFO_SUB = 0x5C                  ; B(4Dh): _card_info without the SwCARD event
