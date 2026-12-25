using NesCore;
using NesCore.GameAndWatch;
using NesCore.Systems;

namespace GwCore;

/// <summary>
/// A Nintendo Game &amp; Watch unit: one Sharp SM510 or SM-5A microcontroller (chosen by the program ROM's size), its segment
/// LCD, the key matrix and the piezo buzzer. A frame is one LCD frame of the data books' 1/4 (SM510) or 1/2 (SM-5A) duty drive,
/// 64 a second: 256 instruction cycles of 61 us. The picture is the unit's artwork from the user's .mgw package where this
/// project has a map for the game, else a generic grid of every common x segment output (Gw.Display.cs). Sources: Sharp's data books (docs/cleanroom/GWCORE.md).
/// </summary>
public sealed partial class Gw
{
    /// <summary>LCD frames a second (the SM510 data book's frame frequency, 64 Hz).</summary>
    public const double DisplayRate = 64.0;
    /// <summary>Instruction cycles of one frame.</summary>
    public const int CyclesPerFrame = GwCpu.CycleHz / 64;
    /// <summary>The SM-5A's program ROM as dumped: 29 pages of 64 bytes (63 steps each, 1,827 bytes of program).</summary>
    public const int Sm5aRomSize = 29 * 64;
    /// <summary>The SM510's program ROM as dumped: 4 x 16 pages of 64 bytes (44 of them used, 2,772 bytes of program).</summary>
    public const int Sm510RomSize = 4096;

    /// <summary>The microcontroller.</summary>
    public readonly GwCpu Cpu = new();

    [NonState] byte[] _rom = [];
    [NonState] uint _romCrc;
    [NonState] byte[] _keyLines = [];
    [NonState] readonly GwBuzzer _buzzer = new();

    /// <summary>Frames completed since power on.</summary>
    public long FrameCount;
    /// <summary>Instruction cycles the last frame ran past its end (the next frame is that much shorter).</summary>
    int _overrun;
    uint _buttons;
    [NonState] bool _polled;

    /// <summary>A game is loaded.</summary>
    public bool IsLoaded => _rom.Length != 0;

    /// <summary>The loaded ROM (not a copy).</summary>
    public ReadOnlySpan<byte> Rom => _rom;

    /// <summary>The chip of the loaded game.</summary>
    public GwChip Chip => Cpu.Chip;

    /// <summary>A program ROM dump this core runs, by its size and page layout (<see cref="RomFiles.IsGameAndWatchProgram"/>: the
    /// apps recognise a .bin with it).</summary>
    public static bool LooksLikeProgram(ReadOnlySpan<byte> rom) => RomFiles.IsGameAndWatchProgram(rom, rom.Length);

    /// <summary>Loads a program ROM dump (1,856 bytes: SM-5A; 4,096 bytes: SM510) and powers on. Throws
    /// <see cref="InvalidDataException"/> for any other size. <paramref name="artwork"/>: the unit's artwork to show
    /// (<see cref="GwArtwork.Find"/>; used only when its map is for this ROM), or null for the segment grid.</summary>
    public void Load(byte[] rom, GwArtwork? artwork = null)
    {
        ArgumentNullException.ThrowIfNull(rom);
        GwChip chip = rom.Length switch
        {
            Sm5aRomSize => GwChip.Sm5a,
            Sm510RomSize => GwChip.Sm510,
            _ => throw new InvalidDataException(
                $"Not a Game & Watch program ROM: {rom.Length} bytes (an SM-5A dump is {Sm5aRomSize} bytes, an SM510 dump {Sm510RomSize})."),
        };
        _rom = rom.ToArray();
        _romCrc = Cartridge.Crc32Of(_rom);
        _keyLines = GwKeyMap.For(chip, _romCrc).ToArray();
        Cpu.Attach(_rom, chip);
        UseArtwork(artwork != null && artwork.Map.Roms.Contains(_romCrc) ? artwork : null);
        Array.Clear(FrameBuffer);
        PowerOn();
    }

    /// <summary>Power on (batteries in): memory and registers cleared, then ACL.</summary>
    public void PowerOn()
    {
        Cpu.PowerOn();
        Cpu.AclKeys = GwKeyMap.AclKeys(_romCrc);
        FrameCount = 0;
        _overrun = 0;
        Array.Clear(_segmentLevel);
    }

    /// <summary>The ACL button: the program restarts; the data memory keeps its content.</summary>
    public void Reset()
    {
        Cpu.Reset();
        Cpu.AclKeys = GwKeyMap.AclKeys(_romCrc);
        _overrun = 0;
    }

    /// <summary>The unit's buttons in <see cref="GwInputLayout"/> bit order.</summary>
    public uint Buttons
    {
        get => _buttons;
        set
        {
            _buttons = value & 0x1FF;
            GwKeyMap.Apply(Cpu, _keyLines, _buttons);
        }
    }

    /// <summary>The last frame never read a key input.</summary>
    public bool LagFrame => !_polled;

    /// <summary>Runs one LCD frame; the picture is in <see cref="FrameBuffer"/> afterwards.</summary>
    public void RunFrame()
    {
        if (!IsLoaded) return;
        GwKeyMap.Apply(Cpu, _keyLines, _buttons);
        Cpu.InputRead = false;
        Array.Clear(_segmentLevel);
        int cycle = _overrun;
        int nextSample = 0;
        while (cycle < CyclesPerFrame)
        {
            while (cycle >= nextSample && nextSample < CyclesPerFrame)
            {
                SampleLcd();
                nextSample += CyclesPerFrame / LcdSamples;
            }
            int n = Cpu.Step();
            _buzzer.Add(BuzzerLevel(), n);
            cycle += n;
        }
        while (nextSample < CyclesPerFrame)
        {
            SampleLcd();
            nextSample += CyclesPerFrame / LcdSamples;
        }
        _overrun = cycle - CyclesPerFrame;
        _polled = Cpu.InputRead;
        Draw();
        FrameCount++;
    }

    /// <summary>The buzzer outputs' level (0..1): the SM510's R1 and R2 drive the piezo together (its data book's volume
    /// circuit: both = full, one = half), the SM-5A's R1 alone.</summary>
    float BuzzerLevel() => Cpu.Chip == GwChip.Sm510
        ? ((Cpu.ROut & 1) + ((Cpu.ROut >> 1) & 1)) * 0.5f
        : Cpu.ROut & 1;
}
