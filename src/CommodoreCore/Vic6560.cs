using NesCore;

namespace CommodoreCore;

/// <summary>
/// The MOS 6560 (NTSC) / 6561 (PAL) Video Interface Chip of the VIC-20, from the MOS 6560 / 6561 data sheet and the VIC-20
/// Programmer's Reference Guide: a character display of up to 127 columns by 63 rows (22 x 23 by default) of 8 x 8 or 8 x 16
/// characters inside a border, 16 colours, multicolour characters, a light pen latch, two paddle counters and the sound: three
/// square-wave voices an octave apart, a noise voice and a 4-bit volume. Sources: docs/cleanroom/COMMODORE-VIC.md.
/// <para>The VIC-20's CPU is never stopped: the VIC reads its memory in the Φ1 half of every cycle, when the 6502 is off the
/// bus. The machine calls <see cref="Tick"/> once per CPU cycle (the VIC's Φ1 fetch for that cycle, then 4 pixels), then lets the
/// CPU do its access; <see cref="Read"/> / <see cref="Write"/> are the CPU's accesses to 9000h-900Fh (the machine passes
/// <c>reg &amp; 15</c>).</para>
/// <para>The chip runs 4 pixels per cycle. A character column is 8 pixels, so 2 cycles: one fetch of the screen code with its
/// colour nibble (12 bits at once) and one of the character's pattern byte.</para>
/// </summary>
public sealed partial class Vic6560
{
    /// <summary>The model, fixed at construction.</summary>
    [NonState] public readonly VicModel Model;
    /// <summary>Cycles per raster line: 65 (6560) or 71 (6561), the data sheet's figures.</summary>
    [NonState] public readonly int CyclesPerLine;
    /// <summary>Lines per frame: 261 (6560, non-interlaced) or 312 (6561).</summary>
    [NonState] public readonly int LinesPerFrame;
    /// <summary>The CPU (Φ2) clock in Hz, rounded: 1022727 (14318181 / 14) or 1108405 (4433618.75 / 4).</summary>
    [NonState] public readonly int ClockHz;

    /// <summary>The 16 registers as written (9000h-900Fh). Registers 4 and 6-9 are read-only on the chip: their entries here are
    /// unused, <see cref="Read"/> returns the raster, light pen and paddle values instead.</summary>
    public readonly byte[] Regs = new byte[16];

    /// <summary>The raster line being drawn, 0 .. <see cref="LinesPerFrame"/> - 1 (register 4 holds bits 8-1, register 3 bit 7
    /// bit 0).</summary>
    public int Line;
    /// <summary>The cycle within the line, 0 .. <see cref="CyclesPerLine"/> - 1.</summary>
    public int Cycle;
    /// <summary>Paddle values the machine sets (the chip's POT X / POT Y counters, read in registers 8 and 9).</summary>
    public byte PotX = 0xFF, PotY = 0xFF;
    /// <summary>The light pen latch (registers 6 and 7).</summary>
    public byte LightPenX, LightPenY;
    bool _lightPen;

    /// <summary>Set when the last line of a frame has been drawn; the machine clears it.</summary>
    public bool FrameReady;
    /// <summary>When set, <see cref="Tick"/> runs the chip without writing pixels (run-ahead, fast forward). Sound still runs.</summary>
    [NonState] public bool DiscardOutput;
    /// <summary>The memory the chip reads (screen codes, colour nibbles, character patterns).</summary>
    [NonState] public IVicBus Bus = NullBus.Instance;

    public Vic6560(VicModel model)
    {
        Model = model;
        bool pal = model == VicModel.Pal6561;
        CyclesPerLine = pal ? 71 : 65;
        LinesPerFrame = pal ? 312 : 261;
        ClockHz = pal ? 1108405 : 1022727;
        FrameBuffer = new uint[CyclesPerLine * 4 * LinesPerFrame];
        SetWindow();
        Reset();
    }

    /// <summary>Power-on / reset: the data sheet leaves the registers undefined, the KERNAL writes all of them; BeamRacer starts
    /// them at zero (no columns, no rows, black, silent) and the raster at the top of the frame.</summary>
    public void Reset()
    {
        Array.Clear(Regs);
        Line = Cycle = 0;
        LightPenX = LightPenY = 0;
        _lightPen = false;
        FrameReady = false;
        ResetVideo();
        ResetAudio();
    }

    /// <summary>One CPU cycle: the VIC's Φ1 fetch and 4 pixels of the current line, the sound clock, then the beam moves on.</summary>
    public void Tick()
    {
        VideoCycle();
        AudioCycle();
        if (++Cycle == CyclesPerLine)
        {
            Cycle = 0;
            EndOfLine();
            if (++Line == LinesPerFrame)
            {
                Line = 0;
                FrameReady = true;
                StartOfFrame();
            }
            StartOfLine();
        }
    }

    /// <summary>The CPU reads register <paramref name="reg"/> (0-15). Register 3 bit 7 and register 4 are the raster line, 6 / 7
    /// the light pen latch, 8 / 9 the paddles; the others read back what was written. Reading has no side effects.</summary>
    public byte Read(int reg) => Peek(reg);

    /// <summary>Register <paramref name="reg"/> as <see cref="Read"/> returns it.</summary>
    public byte Peek(int reg) => (reg & 15) switch
    {
        3 => (byte)((Regs[3] & 0x7F) | (Line & 1) << 7),
        4 => (byte)(Line >> 1),
        6 => LightPenX,
        7 => LightPenY,
        8 => PotX,
        9 => PotY,
        int r => Regs[r],
    };

    /// <summary>The CPU writes register <paramref name="reg"/> (0-15). Writes to the read-only registers (4, 6-9) and to bit 7 of
    /// register 3 are ignored. The value is used from the next pixel the chip draws.</summary>
    public void Write(int reg, byte v)
    {
        reg &= 15;
        if (reg is 4 or >= 6 and <= 9) return;
        Regs[reg] = v;
    }

    /// <summary>The light pen input (pin 37). The chip latches the beam position when the pen sees the beam (the input becomes
    /// active, <paramref name="level"/> true): register 6 gets the horizontal position in 2-pixel units (cycle x 2), register 7
    /// the line / 2 like register 4. The VIC-20 also wires the joystick's fire button to this pin.</summary>
    public void SetLightPen(bool level)
    {
        if (level && !_lightPen)
        {
            LightPenX = (byte)(Cycle * 2);
            LightPenY = (byte)(Line >> 1);
        }
        _lightPen = level;
    }

    sealed class NullBus : IVicBus
    {
        public static readonly NullBus Instance = new();
        public byte VicRead(int address) => 0xFF;
        public byte ColorRead(int address) => 0x0F;
    }
}
