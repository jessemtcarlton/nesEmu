using NesCore;
using SmsCore;

namespace MsxCore;

/// <summary>What the MSX machine needs from its video chip (ports 98h-9Bh, the line clock, the interrupt line and the picture):
/// the MSX1's TMS9918A (<see cref="TmsVdp"/>, the Sega core's chip) or the MSX2's <see cref="V9938"/>.</summary>
public interface IMsxVdp
{
    /// <summary>Power on: registers and VRAM cleared.</summary>
    void PowerOn();
    /// <summary>The machine's /RESET.</summary>
    void Reset();
    /// <summary>Port 98h read at CPU cycle <paramref name="now"/>.</summary>
    byte ReadData(long now);
    /// <summary>Port 99h read.</summary>
    byte ReadStatus(long now);
    /// <summary>Port 98h write.</summary>
    void WriteData(byte v, long now);
    /// <summary>Port 99h write.</summary>
    void WriteControl(byte v, long now);
    /// <summary>Port 9Ah write (the MSX2 palette; nothing on the TMS9918A).</summary>
    void WritePalette(byte v, long now);
    /// <summary>Port 9Bh write (the MSX2 indirect register access).</summary>
    void WriteIndirect(byte v, long now);
    /// <summary>Line <paramref name="line"/> of the frame starts at CPU cycle <paramref name="lineStart"/>.</summary>
    void StartLine(int line, long lineStart);
    /// <summary>The /INT line at CPU cycle <paramref name="now"/>.</summary>
    bool Irq(long now);
    /// <summary>Lines of a frame (262 or 313).</summary>
    int TotalLines { get; }
    /// <summary>A PAL (50 Hz) chip.</summary>
    bool Pal { get; set; }
    /// <summary>The last finished picture and its size.</summary>
    uint[] Frame { get; }
    int FrameWidth { get; }
    int FrameHeight { get; }
    /// <summary>The frame just ended: the picture is complete.</summary>
    void EndFrame();
    /// <summary>The video memory.</summary>
    byte[] Vram { get; }
    /// <summary>A control register as last written (the BIOS's RDVDP, debuggers).</summary>
    byte Register(int r);
    /// <summary>Lines of the picture (192, or 212 in the MSX2's tall modes): the frame flag rises as the next one starts.</summary>
    int ActiveLines { get; }
    /// <summary>The display is on (register 1 bit 6).</summary>
    bool DisplayOn { get; }
    /// <summary>Enhancement: every sprite of a line is drawn (a host setting; the flags keep the chip's limit).</summary>
    bool NoSpriteLimit { get; set; }
}

/// <summary>The MSX1's TMS9918A (TMS9929A for 50 Hz): the Sega core's <see cref="SmsVdp"/> in its TMS9918A mode, 16 KB of VRAM,
/// the 256 x 192 picture.</summary>
public sealed class TmsVdp : IMsxVdp
{
    public readonly SmsVdp Chip = new(SmsVdp.Chip.Tms9918);
    [NonState] readonly uint[] _frame = new uint[256 * 192];

    public void PowerOn() => Chip.PowerOn();
    public void Reset() => Chip.Reset();
    public byte ReadData(long now) => Chip.ReadData();
    public byte ReadStatus(long now) => Chip.ReadStatus(now);
    public void WriteData(byte v, long now) => Chip.WriteData(v);
    public void WriteControl(byte v, long now) => Chip.WriteControl(v);
    public void WritePalette(byte v, long now) { }
    public void WriteIndirect(byte v, long now) { }
    public void StartLine(int line, long lineStart) => Chip.StartLine(line, lineStart);
    public bool Irq(long now) => Chip.IrqAt(now);
    public int TotalLines => Chip.TotalLines;
    public bool Pal { get => Chip.Pal; set => Chip.Pal = value; }
    public uint[] Frame => _frame;
    public int FrameWidth => 256;
    public int FrameHeight => 192;
    public void EndFrame() => Array.Copy(Chip.Screen, _frame, _frame.Length);
    public byte[] Vram => Chip.Vram;
    public byte Register(int r) => Chip.Regs[r & 7];
    public int ActiveLines => 192;
    public bool DisplayOn => Chip.DisplayOn;
    public bool NoSpriteLimit { get => Chip.NoSpriteLimit; set => Chip.NoSpriteLimit = value; }
}
