using GbCore.Mbcs;
using NesCore;

namespace GbCore;

/// <summary>Which console to emulate. <see cref="Auto"/> picks CGB for cartridges that support it and DMG for the rest; CGB
/// with a DMG-only cartridge runs it in the CGB's compatibility mode (colourised with a compatibility palette).</summary>
public enum GbModel : byte { Auto, Dmg, Cgb }

/// <summary>
/// A Game Boy / Game Boy Color: SM83 CPU, PPU, APU, timer, serial, joypad, OAM DMA and CGB VRAM DMA, work RAM, and the
/// cartridge. The CPU drives time: every memory access or internal cycle of an instruction is one M-cycle (<see cref="Tick"/>),
/// in which the timer counts 4, OAM DMA copies one byte, and the PPU and APU run 4 dots (2 at CGB double speed, since they keep
/// their 4.194304 MHz clock).
/// Typical host use: <see cref="Load"/>, then per frame set <see cref="Buttons"/>, <see cref="RunFrame"/>, show
/// <see cref="FrameBuffer"/> and drain audio with <see cref="ReadSamples"/>.
/// </summary>
public sealed partial class GameBoy
{
    /// <summary>Base clock (dots) per frame, and frames per second (4194304 / 70224).</summary>
    public const int DotsPerFrame = 70224;
    public const double FrameRate = 4194304.0 / DotsPerFrame;
    public const int ScreenWidth = GbPpu.Width, ScreenHeight = GbPpu.Height;
    public const byte IntVBlank = 1, IntStat = 2, IntTimer = 4, IntSerial = 8, IntJoypad = 16;

    public readonly Sm83 Cpu;
    public readonly GbPpu Ppu;
    public readonly GbApu Apu;
    public readonly GbTimer Timer;
    public readonly GbSerial Serial;
    /// <summary>The cartridge (null until <see cref="Load"/>).</summary>
    public Mbc? Cart;
    [NonState] GbCartridgeHeader? _header;
    [NonState] uint _romCrc;

    /// <summary>Interrupt flag (IF, low 5 bits) and enable (IE) registers.</summary>
    public byte IF, IE;
    /// <summary>Work RAM: 8 banks of 4 KiB (DMG uses banks 0 and 1).</summary>
    readonly byte[] _wram = new byte[0x8000];
    readonly byte[] _hram = new byte[0x7F];
    byte _wramBank = 1;
    /// <summary>KEY1 bit 0 (speed switch armed) and the current speed.</summary>
    bool _speedArmed, _doubleSpeed;
    /// <summary>KEY0 / SYS: bit 2 set = DMG compatibility mode on CGB hardware (written by the CGB boot ROM; takes effect when the
    /// boot ROM unmaps itself, so the boot ROM can still write the compatibility palettes after setting it).</summary>
    byte _key0;
    /// <summary>CGB hardware in DMG compatibility mode.</summary>
    bool _dmgCompat;
    bool _bootMapped;
    [NonState] byte[]? _bootRom;
    /// <summary>Undocumented CGB registers 0xFF72-0xFF75 and the infrared port.</summary>
    byte _ff72, _ff73, _ff74, _ff75, _rp;

    /// <summary>The model chosen for the next <see cref="Load"/> (a host setting).</summary>
    [NonState] public GbModel RequestedModel = GbModel.Auto;
    /// <summary>The hardware being emulated: CGB (true) or DMG.</summary>
    bool _cgbHardware;

    /// <summary>Buttons held, 1 = pressed: A, B, Select, Start, Up, Down, Left, Right in bits 0-7 (the NES controller order).</summary>
    public byte Buttons;
    /// <summary>P1 bits 4-5 (0 selects that button group).</summary>
    byte _joypadSelect = 0x30;
    /// <summary>The low nibble P1 showed last (for the high-to-low edge that requests the joypad interrupt).</summary>
    byte _joypadLines = 0x0F;

    /// <summary>Dots since the last frame boundary (VBlank start, or every 70224 dots while the LCD is off).</summary>
    int _dotsSinceFrame;
    /// <summary>M-cycles since power on.</summary>
    public long CycleCount;
    /// <summary>Frames since power on.</summary>
    public long FrameCount;

    public GameBoy()
    {
        Cpu = new Sm83(this);
        Ppu = new GbPpu(this);
        Apu = new GbApu(this);
        Timer = new GbTimer(this);
        Serial = new GbSerial(this);
    }

    /// <summary>CGB hardware (in CGB mode or in DMG compatibility mode).</summary>
    public bool IsCgbHardware => _cgbHardware;
    /// <summary>CGB hardware running in CGB mode (colour registers, banks, double speed available).</summary>
    public bool CgbMode => _cgbHardware && !_dmgCompat;
    public bool DoubleSpeed => _doubleSpeed;
    /// <summary>Parsed header of the loaded cartridge.</summary>
    public GbCartridgeHeader? Header => _header;
    /// <summary>CRC32 of the ROM file (save-state and battery identity).</summary>
    public uint RomCrc => _romCrc;
    /// <summary>The picture, ARGB32 160x144 (the same pixel format as <c>NesCore.Ppu.FrameBuffer</c>).</summary>
    public uint[] FrameBuffer => Ppu.FrameBuffer;
    /// <summary>The four DMG shades (lightest first); <see cref="GbPpu.Greyscale"/> by default, <see cref="GbPpu.ClassicGreen"/> for the
    /// original screen's look. Only used on DMG hardware (CGB compatibility mode colours come from the CGB palettes).</summary>
    public uint[] DmgPalette { get => Ppu.DmgShades; set => Ppu.DmgShades = value.Length == 4 ? value : throw new ArgumentException("A DMG palette has 4 colours", nameof(value)); }

    /// <summary>
    /// Inserts a cartridge and powers on. <paramref name="bootRom"/>: a DMG (256 bytes) or CGB (2304 bytes) boot ROM to run, or null
    /// to start at 0x0100 in the state the boot ROM leaves (Pan Docs "Power-Up Sequence"). The model is <see cref="RequestedModel"/>,
    /// or the boot ROM's model when one is given. Throws <see cref="InvalidDataException"/> for an unusable ROM or boot ROM.
    /// </summary>
    public void Load(byte[] rom, byte[]? bootRom)
    {
        var header = GbCartridgeHeader.Parse(rom);
        if (bootRom != null && bootRom.Length != 0x100 && bootRom.Length != 0x900)
            throw new InvalidDataException("A boot ROM is 256 bytes (DMG) or 2304 bytes (CGB)");
        var cart = Mbc.Create(rom, header);
        _header = header;
        _romCrc = Crc32(rom);
        Cart = cart;
        if (cart is PocketCamera cam) cam.Source = _cameraSource;
        _bootRom = bootRom;
        _cgbHardware = bootRom != null ? bootRom.Length == 0x900 : RequestedModel switch
        {
            GbModel.Dmg => false,
            GbModel.Cgb => true,
            _ => header.SupportsCgb,
        };
        ApplyEnhancements(); // GameBoy.Enhance.cs
        PowerOn();
    }

    /// <summary>Power cycle: everything but the cartridge's battery RAM starts over (RAM contents are not kept).</summary>
    public void Reset() => PowerOn();

    void PowerOn()
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        Cart.PowerOn();
        Cpu.Reset();
        Ppu.Reset();
        Apu.Reset();
        Timer.Reset();
        Serial.Reset();
        Array.Clear(_wram); Array.Clear(_hram);
        IF = 0xE0; IE = 0;
        _wramBank = 1; _speedArmed = false; _doubleSpeed = false; _key0 = 0; _dmgCompat = false;
        _ff72 = _ff73 = _ff74 = _ff75 = _rp = 0;
        _joypadSelect = 0x30; _joypadLines = 0x0F;
        ResetDma();
        _dotsSinceFrame = 0; CycleCount = 0; FrameCount = 0;
        if (_bootRom != null) { _bootMapped = true; return; }
        _bootMapped = false;
        SetPostBootState();
    }

    /// <summary>Runs until the next frame boundary: the start of VBlank, or 70224 dots while the LCD is off.</summary>
    public void RunFrame()
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        Ppu.FrameReady = false;
        _joypadPolled = false;
        if (_enhancements.Overclock > 0 && !OverclockBlocked && FrameCount >= NesCore.Systems.Enhancements.SettleFrames) RunFrameWithExtraTime(); // GameBoy.Enhance.cs
        else
        {
            while (true)
            {
                Cpu.Step();
                if (Ppu.FrameReady) { _dotsSinceFrame = 0; break; }
                if (_dotsSinceFrame >= DotsPerFrame) { _dotsSinceFrame -= DotsPerFrame; break; }
            }
        }
        _lagFrame = !_joypadPolled;
        FrameCount++;
    }

    // ---------------------------------------------------------------- the M-cycle

    /// <summary>One M-cycle of everything but the CPU.</summary>
    void Tick()
    {
        if (_holdLeft > 0) { _holdLeft--; return; } // overclock: time stands still (GameBoy.Enhance.cs)
        CycleCount++;
        StepOamDma();
        Timer.Tick();
        int dots = _doubleSpeed ? 2 : 4;
        Ppu.Step(dots);
        Apu.Step(dots);
        if (Cart!.Clocked) Cart.MCycle(dots);
        _dotsSinceFrame += dots;
    }

    /// <summary>The system counter changed (timer tick or DIV write): the APU's frame sequencer and the serial clock count its edges.</summary>
    internal void CounterChanged(ushort old, ushort now)
    {
        int bit = _doubleSpeed ? 13 : 12; // DIV bit 4 (5 at double speed) falling edge: DIV-APU event (Pan Docs "Audio Details")
        if ((old >> bit & 1) != 0 && (now >> bit & 1) == 0) Apu.DivEvent();
        Serial.CounterChanged(old, now);
    }

    internal byte CpuRead(ushort addr)
    {
        Tick();
        if (addr == 0xFF00) _joypadPolled = true;
        byte v = Read(addr);
        if (Cpu.Debug is { WatchesAccess: true } d) d.Access(addr, v, false);
        return _script is { Access: true } ? HookRead(addr, v) : v; // Lua (GameBoy.Scripting.cs)
    }

    /// <summary>A read cycle whose address register is also incremented or decremented in the same cycle (DMG OAM bug).</summary>
    internal byte CpuReadIdu(ushort addr)
    {
        Tick();
        if (!_cgbHardware && addr >= 0xFE00 && addr < 0xFF00 && Ppu.OamBugRowActive) { Ppu.OamBugReadIncDec(); return 0xFF; }
        byte v = Read(addr);
        if (Cpu.Debug is { WatchesAccess: true } d) d.Access(addr, v, false); // LD A,(HL+) and the like: watchpoints and strict mode
        return _script is { Access: true } ? HookRead(addr, v) : v;
    }

    internal void CpuWrite(ushort addr, byte value)
    {
        if (GbPpu.IsRenderRegister(addr) && !(addr == 0xFF40 && ((value ^ Ppu.Lcdc) & 0x80) != 0))
        {
            // the PPU sees a write to a rendering register from the first dot of the write's M-cycle; the parts of the PPU that
            // see it later read the register's history (GbPpu.History.cs)
            if (Cpu.Debug is { WatchesAccess: true } dbg) dbg.Access(addr, value, true);
            Write(addr, value);
            Tick();
            if (_script is { Access: true }) HookWrite(addr, value);
            return;
        }
        Tick();
        if (Cpu.Debug is { WatchesAccess: true } d) d.Access(addr, value, true);
        Write(addr, value);
        if (_script is { Access: true }) HookWrite(addr, value);
    }

    internal void CpuIdle() => Tick();

    /// <summary>The 16-bit increment/decrement unit put <paramref name="value"/> on the address bus (DMG OAM bug: a glitched write).</summary>
    internal void OamBugIdu(ushort value)
    {
        if (!_cgbHardware && value >= 0xFE00 && value < 0xFF00 && Ppu.OamBugRowActive) Ppu.OamBugWrite();
    }

    // ---------------------------------------------------------------- STOP and speed switch

    /// <summary>STOP with a speed switch armed in CGB mode: switch, then the CPU pauses 2050 M-cycles in which DIV does not count
    /// (Pan Docs "FF4D — SPD"). Returns false when there is nothing to switch.</summary>
    internal bool SpeedSwitch()
    {
        if (!CgbMode || !_speedArmed) return false;
        _speedArmed = false;
        _doubleSpeed = !_doubleSpeed;
        Timer.ClearCounter();
        for (int i = 0; i < 2050; i++)
        {
            CycleCount++;
            StepOamDma();
            int dots = _doubleSpeed ? 2 : 4;
            Ppu.Step(dots);
            Apu.Step(dots);
            _dotsSinceFrame += dots;
        }
        return true;
    }

    /// <summary>STOP mode: the system counter is reset and the clocks stop until a selected joypad line goes low.</summary>
    internal void EnterStop()
    {
        Timer.ClearCounter();
        if ((JoypadLines() & 0x0F) != 0x0F) Cpu.Wake();
    }

    /// <summary>One M-cycle of STOP or lock-up: no clock runs (the frame timer keeps counting so the host's frames end).</summary>
    internal void StoppedCycle()
    {
        if (Cpu.Locked)
        {
            Tick(); // an undefined opcode locks the CPU only; video and sound keep running (TCAGBD 3.9)
            return;
        }
        CycleCount++;
        _dotsSinceFrame += 4;
        if ((JoypadLines() & 0x0F) != 0x0F) Cpu.Wake();
    }

    // ---------------------------------------------------------------- joypad

    /// <summary>P1's low nibble for the current selection and buttons (0 = pressed).</summary>
    byte JoypadLines()
    {
        int lines = 0x0F;
        if ((_joypadSelect & 0x10) == 0) lines &= ~DpadBits() & 0x0F;
        if ((_joypadSelect & 0x20) == 0) lines &= ~(Buttons & 0x0F) & 0x0F;
        return (byte)lines;
    }

    /// <summary>The d-pad in P1 order: Right, Left, Up, Down in bits 0-3.</summary>
    int DpadBits() => (Buttons >> 7 & 1) | (Buttons >> 5 & 2) | (Buttons >> 2 & 4) | (Buttons >> 2 & 8);

    /// <summary>Re-evaluates the joypad lines (after a P1 write or a button change): a line going low requests the joypad
    /// interrupt (Pan Docs "INT $60") and ends STOP.</summary>
    void UpdateJoypad()
    {
        byte lines = JoypadLines();
        if ((_joypadLines & ~lines & 0x0F) != 0)
        {
            IF |= IntJoypad;
            if (Cpu.Stopped) Cpu.Wake();
        }
        _joypadLines = lines;
    }

    /// <summary>Sets the held buttons (A, B, Select, Start, Up, Down, Left, Right in bits 0-7) and applies the joypad interrupt.</summary>
    public void SetButtons(byte buttons)
    {
        Buttons = buttons;
        UpdateJoypad();
    }

    // ---------------------------------------------------------------- audio (host side)

    /// <summary>Output sample rate in Hz (a host setting, like <c>NesCore.Apu.SampleRate</c>).</summary>
    public int SampleRate { get => Apu.SampleRate; set => Apu.SampleRate = value; }
    /// <summary>Copies up to dest.Length pending mono samples (the mix of left and right); returns the count.</summary>
    public int ReadSamples(float[] dest) => Apu.ReadSamples(dest);
    /// <summary>Copies up to dest.Length / 2 pending stereo frames, interleaved left, right; returns the number of frames.</summary>
    public int ReadSamplesStereo(float[] dest) => Apu.ReadSamplesStereo(dest);
    public int SamplesAvailable => Apu.SamplesAvailable;
    public void ClearAudioBuffer() => Apu.ClearAudioBuffer();

    static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }
}
