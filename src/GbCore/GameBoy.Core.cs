using GbCore.Mbcs;
using NesCore;
using NesCore.Sensors;
using NesCore.Systems;

namespace GbCore;

/// <summary>
/// The Game Boy's input frame: one 8-button port at byte 0 (A, B, Select, Start, Up, Down, Left, Right: the NES pad's bit order,
/// so the NES pad-1 bindings and <see cref="PortInput.Pad1"/> carry over) and the reset / power flags at byte 11 with the NES's
/// bit values. A NES <see cref="PortInput"/> serialised with <see cref="PortInput.ToFrame"/> is therefore a valid Game Boy frame
/// (its other bytes are ignored). One console, one player: in netplay only the host's buttons reach it (there is no link cable).
/// Bytes 1-4 carry a tilt cartridge's accelerometer input (<see cref="TiltReading"/>: X then Y, signed 16-bit little-endian
/// counts of 1/4096 g), zero (level) for every other game; the host's whole frame is what netplay sends, so the tilt travels too.
/// </summary>
public sealed class GbInputLayout : InputLayout
{
    /// <summary>Byte of the frame where the tilt (X, then Y) starts.</summary>
    public const int TiltOffset = 1;

    /// <summary>Puts a tilt into a frame.</summary>
    public static void SetTilt(ref InputFrame frame, TiltReading tilt)
    {
        short x = TiltReading.Encode(tilt.X), y = TiltReading.Encode(tilt.Y);
        frame[TiltOffset] = (byte)x; frame[TiltOffset + 1] = (byte)(x >> 8);
        frame[TiltOffset + 2] = (byte)y; frame[TiltOffset + 3] = (byte)(y >> 8);
    }

    /// <summary>The tilt a frame carries, in input counts (1/4096 g).</summary>
    public static (short X, short Y) TiltCounts(in InputFrame frame) =>
        ((short)(frame[TiltOffset] | frame[TiltOffset + 1] << 8), (short)(frame[TiltOffset + 2] | frame[TiltOffset + 3] << 8));

    /// <summary>The tilt a frame carries, in g.</summary>
    public static TiltReading GetTilt(in InputFrame frame)
    {
        var (x, y) = TiltCounts(frame);
        return new TiltReading(TiltReading.Decode(x), TiltReading.Decode(y));
    }

    static readonly string[] Buttons = ["A", "B", "Select", "Start", "Up", "Down", "Left", "Right"];

    /// <summary>The one instance.</summary>
    public static readonly GbInputLayout Instance = new();

    GbInputLayout() : base([new InputPort("Game Boy", Buttons, 0, 1)], 11, PortInput.FlagReset, PortInput.FlagPower,
        [
            // a tilt cartridge's accelerometer (input counts of 1/4096 g, shown to a full 1 g either way)
            new InputControl("Tilt", "X", InputControlKind.Axis, TiltOffset, Width: 2, Signed: true, Min: -4096, Max: 4096),
            new InputControl("Tilt", "Y", InputControlKind.Axis, TiltOffset + 2, Width: 2, Signed: true, Min: -4096, Max: 4096),
        ]) { }

    /// <summary>The tilt is shown only while a tilt cartridge (MBC7) runs.</summary>
    public override bool DeviceConnected(IConsoleCore core, string device) =>
        device != "Tilt" || core is GameBoy { HasTilt: true };
}

/// <summary>The Game Boy as an <see cref="IConsoleCore"/> (rewind, run-ahead, netplay, movies, pacing, RAM search, achievements).
/// Members that the core already had with another shape (the <see cref="FrameRate"/> constant, the void <see cref="RunFrame"/>,
/// the byte-array raw states) are implemented explicitly.</summary>
public sealed partial class GameBoy : ICartridgeCore
{
    /// <summary>The CPU read P1 (0xFF00) during the frame in progress / the last completed frame (lag frames for movies).</summary>
    bool _joypadPolled, _lagFrame;
    [NonState] int _specDepth;
    [NonState] bool _specDiscard;
    [NonState] MemorySpace[]? _memory;
    [NonState] Mbc? _memoryFor;
    [NonState] bool _memoryCgb;

    /// <summary><see cref="ConsoleSystem.GameBoyColor"/> on CGB hardware (a DMG-only game on it runs in compatibility mode but is
    /// still on the Color), <see cref="ConsoleSystem.GameBoy"/> on DMG hardware. Movies and netplay compare it.</summary>
    public ConsoleSystem RunningSystem => _cgbHardware ? ConsoleSystem.GameBoyColor : ConsoleSystem.GameBoy;
    ConsoleSystem IConsoleCore.System => RunningSystem;
    public bool IsLoaded => Cart != null;
    uint IConsoleCore.ContentCrc => _romCrc;
    long ICartridgeCore.FrameCount => FrameCount;

    double IConsoleCore.FrameRate => FrameRate;
    string IConsoleCore.RegionName => "";

    int IConsoleCore.FrameWidth => ScreenWidth;
    int IConsoleCore.FrameHeight => ScreenHeight;

    /// <summary>Stereo: the NR51 panning and NR50 volumes reach the hosts as left / right (<see cref="ReadSamplesStereo"/>).</summary>
    int IConsoleCore.AudioChannels => 2;
    /// <summary>Interleaved left/right floats; returns the number of floats written.</summary>
    int IConsoleCore.ReadSamples(float[] dest) => Apu.ReadSamplesStereo(dest) * 2;
    void IConsoleCore.ClearAudio() => Apu.ClearAudioBuffer();

    InputLayout IConsoleCore.Input => GbInputLayout.Instance;

    /// <summary>Applies one frame of input: a reset or power flag power-cycles first (the Game Boy has no reset button), then the
    /// buttons of byte 0 and, for a tilt cartridge, the accelerometer of bytes 1-4.</summary>
    public void ApplyInput(in InputFrame frame)
    {
        if ((frame[11] & (PortInput.FlagReset | PortInput.FlagPower)) != 0) PowerOn();
        SetButtons(frame[0]);
        if (Cart is Mbc7 tilt)
        {
            var (x, y) = GbInputLayout.TiltCounts(frame);
            tilt.SetTilt(x, y);
        }
    }

    /// <summary>The cartridge has a camera (the Game Boy Camera / Pocket Camera).</summary>
    public bool HasCamera => Cart is PocketCamera;
    /// <summary>The cartridge has an accelerometer (MBC7: Kirby Tilt 'n' Tumble, Command Master).</summary>
    public bool HasTilt => Cart is Mbc7;

    [NonState] ICameraSource? _cameraSource;

    /// <summary>Where a camera cartridge's pictures come from (null = the test pattern). Called on the emulation thread when the
    /// game starts a capture.</summary>
    public ICameraSource? CameraSource
    {
        get => _cameraSource;
        set { _cameraSource = value; if (Cart is PocketCamera cam) cam.Source = value; }
    }

    uint IConsoleCore.GetPortButtons(int port) => port == 0 ? Buttons : 0u;
    // as ApplyInput sets them (a joypad interrupt included), so a re-rendered frame is the frame that was played
    void IConsoleCore.SetPortButtons(int port, uint buttons) { if (port == 0) SetButtons((byte)buttons); }

    /// <summary>The last completed frame never read the joypad register.</summary>
    public bool LagFrame => _lagFrame;

    bool IConsoleCore.RunFrame()
    {
        RunFrame();
        return true;
    }

    void IConsoleCore.PowerOn() => PowerOn();

    public bool CanRunAhead => Cart != null;
    public bool Speculating => _specDepth > 0;

    /// <summary>Speculative frames (run-ahead, rollback): their audio is dropped at the source. Nests.</summary>
    public void BeginSpeculation()
    {
        if (_specDepth++ > 0) return;
        _specDiscard = Apu.DiscardOutput;
        Apu.DiscardOutput = true;
    }

    public void EndSpeculation()
    {
        if (_specDepth == 0 || --_specDepth > 0) return;
        Apu.DiscardOutput = _specDiscard;
    }

    /// <summary>Fast snapshot (this instance and build only) into a reused stream.</summary>
    public void SaveStateRaw(MemoryStream body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        StateSnapshot.Save(this, body, Excluded);
    }

    /// <summary>Restores a <see cref="SaveStateRaw(MemoryStream)"/> snapshot of this instance (rewind, run-ahead, rollback: trusted
    /// data made here, so no undo copy is kept; files go through <see cref="LoadState"/>).</summary>
    public void LoadStateRaw(ReadOnlyMemory<byte> data, bool keepAudio = false)
    {
        if (Cart == null) throw new InvalidOperationException("No cartridge loaded");
        StateSnapshot.Load(this, data, Excluded);
        Ppu.FrameReady = false;
        Ppu.FillHistory();
        if (!keepAudio) Apu.ClearAudioBuffer();
    }

    /// <summary>Hash of the emulated state for the netplay desync check: CPU, clocks, interrupt and timer registers, PPU position
    /// and palettes, every RAM. Leaves out the audio output filter, which runs at the host's sample rate.</summary>
    public uint StateHash()
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        void L(long v) { for (int i = 0; i < 8; i++) B((byte)(v >> (i * 8))); }
        void A(byte[] a) { foreach (var b in a) B(b); }
        var c = Cpu;
        B(c.A); B(c.F); B(c.B); B(c.C); B(c.D); B(c.E); B(c.H); B(c.L); L(c.PC); L(c.SP);
        L(CycleCount); B(IF); B(IE); B(Buttons); B(_wramBank);
        L(Timer.Counter); B(Timer.Tima); B(Timer.Tma); B(Timer.Tac);
        B(Ppu.Ly); B(Ppu.Lcdc); B(Ppu.Scx); B(Ppu.Scy); B(Ppu.Bgp);
        A(_wram); A(_hram); A(Ppu.Vram); A(Ppu.Oam); A(Ppu.BgPalette); A(Ppu.ObjPalette);
        if (Cart != null) A(Cart.Ram);
        return h;
    }

    /// <summary>The cartridge's RAM, live (battery saves are written with <see cref="GetBatteryRam"/>, which adds the MBC3
    /// clock), or null when it has no battery.</summary>
    byte[]? IConsoleCore.BatteryRam => HasBattery ? Cart!.Ram : null;

    /// <summary>Unix time written into the clock trailer of the last loaded battery file (0 = none or no clock): the host adds
    /// the time since then with <see cref="AdvanceRtc"/>.</summary>
    public long BatterySavedUnixTime => (Cart as Mbc3)?.SavedUnixTime ?? 0;

    /// <summary>Game Boy address spaces: "cpu" (the CPU's 64 KiB: peek and poke without blocking or side effects, write with the
    /// register effects), "wram" (banks 0-1 at 0xC000, searchable), "wram-banks" (the Color's banks 2-7), "hram" (0xFF80, searchable), "save"
    /// (cartridge RAM at 0xA000, searchable), "vram", "oam" and "achievements" (the RetroAchievements Game Boy map:
    /// 0x0000-0xFFFF as the CPU sees it, plus Color work RAM banks 2-7 at 0x10000-0x15FFF).</summary>
    public IReadOnlyList<MemorySpace> Memory
    {
        get
        {
            if (_memory != null && _memoryFor == Cart && _memoryCgb == CgbMode) return _memory;
            var list = new List<MemorySpace>
            {
                new("cpu", MemoryKind.Bus, 0x10000, a => RawPeek(a), (a, v) => RawPoke(a, v), write: (a, v) => Write((ushort)a, v)),
                // banks 0 and 1 as 0xC000-0xDFFF shows them (on the Color with bank 1 selected); RAM search addresses stay CPU addresses
                MemorySpace.OfArray("wram", MemoryKind.WorkRam, _wram, 0xC000, searchable: true, size: 0x2000),
                MemorySpace.OfArray("hram", MemoryKind.WorkRam, _hram, 0xFF80, searchable: true),
            };
            if (Cart is { Ram.Length: > 0 })
                list.Add(new MemorySpace("save", MemoryKind.SaveRam, Cart.Ram.Length, a => a < Cart.Ram.Length ? Cart.Ram[a] : (byte)0,
                    (a, v) => { if (a < Cart.Ram.Length) Cart.Ram[a] = v; }, baseAddress: 0xA000, searchable: true));
            if (CgbMode) list.Add(new MemorySpace("wram-banks", MemoryKind.WorkRam, 0x6000, a => _wram[0x2000 + a], (a, v) => _wram[0x2000 + a] = v));
            list.Add(MemorySpace.OfArray("vram", MemoryKind.VideoRam, Ppu.Vram, 0x8000, size: CgbMode ? 0x4000 : 0x2000));
            list.Add(MemorySpace.OfArray("oam", MemoryKind.Oam, Ppu.Oam, 0xFE00));
            list.Add(new MemorySpace("achievements", MemoryKind.Achievements, CgbMode ? 0x16000 : 0x10000, AchievementsPeek));
            _memoryFor = Cart; _memoryCgb = CgbMode;
            return _memory = list.ToArray();
        }
    }

    /// <summary>The CPU address space without timing effects: ROM and RAM as currently banked, VRAM, OAM and cartridge RAM even
    /// while the PPU or OAM DMA would block the CPU, and disabled cartridge RAM as it would read when enabled.</summary>
    byte RawPeek(int a)
    {
        if (Cart == null) return 0xFF;
        if (a < 0x8000) return Cart.ReadRom((ushort)a);
        if (a < 0xA000) return Ppu.Vram[VramBankOffset + (a - 0x8000)];
        if (a < 0xC000) return Cart.PeekRam((ushort)a);
        if (a < 0xFE00) return _wram[WramOffset(a)];
        if (a < 0xFEA0) return Ppu.Oam[a - 0xFE00];
        if (a < 0xFF00) return 0;
        if (a < 0xFF80) return ReadIo((ushort)a);
        if (a < 0xFFFF) return _hram[a - 0xFF80];
        return IE;
    }

    /// <summary>Changes RAM at a CPU address without side effects (ROM and registers are left alone).</summary>
    void RawPoke(int a, byte v)
    {
        if (Cart == null) return;
        if (a is >= 0x8000 and < 0xA000) Ppu.Vram[VramBankOffset + (a - 0x8000)] = v;
        else if (a is >= 0xA000 and < 0xC000) Cart.PokeRam((ushort)a, v);
        else if (a is >= 0xC000 and < 0xFE00) _wram[WramOffset(a)] = v;
        else if (a is >= 0xFE00 and < 0xFEA0) Ppu.Oam[a - 0xFE00] = v;
        else if (a is >= 0xFF80 and < 0xFFFF) _hram[a - 0xFF80] = v;
        else if (a == 0xFFFF) IE = v;
    }

    byte AchievementsPeek(int a) => a < 0x10000 ? RawPeek(a) : _wram[0x2000 + (a - 0x10000)];
}
