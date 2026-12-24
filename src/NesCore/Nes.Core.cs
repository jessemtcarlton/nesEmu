using NesCore.Achievements;
using NesCore.Systems;

namespace NesCore;

// The NES as an IConsoleCore: what the system-neutral services (rewind, run-ahead, netplay, movies, pacing, RAM search,
// achievements) see of it. Members the NES already had with the same meaning (RunFrame, Reset, PowerOn, SaveState...) implement
// the interface directly; the rest are explicit so the NES's own API stays as it was.
public sealed partial class Nes : IConsoleCore, IBiosCore
{
    /// <summary>A Famicom Disk System game's BIOS (<see cref="IBiosCore"/>); null for a cartridge.</summary>
    public uint? BiosId => _mapper is Mappers.FdsMapper fds ? fds.BiosId : null;

    /// <summary>Runs a disk game on BIOS <paramref name="id"/> (<see cref="IBiosCore.UseBios"/>); false for a cartridge or a BIOS not found.</summary>
    public bool UseBios(uint id) => _mapper is Mappers.FdsMapper fds && fds.UseBios(id);

    /// <summary>Address spaces for <see cref="IConsoleCore.Memory"/>, built for the cartridge in <see cref="_memoryFor"/>.</summary>
    [NonState] MemorySpace[]? _memory;
    [NonState] Cartridge? _memoryFor;

    ConsoleSystem IConsoleCore.System => ConsoleSystem.Nes;
    uint IConsoleCore.ContentCrc => Cart?.Crc ?? 0;

    /// <summary>The console's frame rate (NTSC 60.0988 fps, PAL and Dendy 50.007): <see cref="Pacing.HostRate.ConsoleFps"/>.</summary>
    public double FrameRate => Pacing.HostRate.ConsoleFps(Region);
    string IConsoleCore.RegionName => Region switch { Region.Pal => "PAL", Region.Dendy => "Dendy", _ => "NTSC" };

    int IConsoleCore.FrameWidth => Ppu.Width;
    int IConsoleCore.FrameHeight => Ppu.Height;
    uint[] IConsoleCore.FrameBuffer => Ppu.FrameBuffer;

    int IConsoleCore.SampleRate { get => Apu.SampleRate; set => Apu.SampleRate = value; }
    int IConsoleCore.AudioChannels => 1;
    int IConsoleCore.ReadSamples(float[] dest) => Apu.ReadSamples(dest);
    void IConsoleCore.ClearAudio() => Apu.ClearAudioBuffer();

    InputLayout IConsoleCore.Input => NesInputLayout.Instance;
    void IConsoleCore.ApplyInput(in InputFrame frame) => ApplyInput(PortInput.FromFrame(frame));
    uint IConsoleCore.GetPortButtons(int port) => (uint)port < 4 ? Pads[port].Buttons : 0u;
    void IConsoleCore.SetPortButtons(int port, uint buttons) { if ((uint)port < 4) Pads[port].Buttons = (byte)buttons; }
    bool IConsoleCore.LagFrame => LagFrame;

    byte[]? IConsoleCore.BatteryRam => Cart is { HasBattery: true } c ? c.Mapper.SaveRam : null;

    /// <summary>NES address spaces: "cpu" (the CPU bus: peek without side effects, read/write with them, poke into RAM and
    /// cartridge RAM only), "ram" (2 KB work RAM, searchable), "save" (cartridge RAM at $6000, up to 8 KB searchable),
    /// "vram" (PPU $0000-$3FFF), "oam", "palette", and "achievements" (the RetroAchievements NES map, <see cref="RaNesMemory"/>).</summary>
    IReadOnlyList<MemorySpace> IConsoleCore.Memory
    {
        get
        {
            if (_memory != null && _memoryFor == Cart) return _memory;
            var list = new List<MemorySpace>
            {
                new("cpu", MemoryKind.Bus, 0x10000, a => Peek((ushort)a), (a, v) => Poke((ushort)a, v),
                    a => DebugReadWithSideEffects((ushort)a), (a, v) => DebugWriteWithSideEffects((ushort)a, v)),
                new("ram", MemoryKind.WorkRam, Ram.Length, a => Ram[a], (a, v) => Ram[a] = v, searchable: true),
            };
            // the arrays are looked up on every access: a state load may replace them
            int save = Cart != null ? Math.Min(Mapper.SaveRam.Length, 0x2000) : 0;
            if (save > 0)
                list.Add(new MemorySpace("save", MemoryKind.SaveRam, save, a => a < Mapper.SaveRam.Length ? Mapper.SaveRam[a] : (byte)0,
                    (a, v) => { if (a < Mapper.SaveRam.Length) Mapper.SaveRam[a] = v; }, baseAddress: 0x6000, searchable: true));
            list.Add(new MemorySpace("vram", MemoryKind.VideoRam, 0x4000, a => Ppu.PeekVram((ushort)a), (a, v) =>
            {
                // the PPU bus writes the viewers allow: palette RAM, and CHR where the cartridge's CHR is RAM
                if (a >= 0x3F00) Ppu.PaletteRam[Ppu.PaletteIndex((ushort)a)] = v;
                else if (a < 0x2000 && Cart is { ChrIsRam: true } c) c.Mapper.ChrWrite((ushort)a, v);
            }));
            list.Add(new MemorySpace("oam", MemoryKind.Oam, Ppu.Oam.Length, a => Ppu.Oam[a], (a, v) => Ppu.Oam[a] = v));
            list.Add(new MemorySpace("palette", MemoryKind.Palette, Ppu.PaletteRam.Length, a => Ppu.PaletteRam[a], (a, v) => Ppu.PaletteRam[a] = v));
            list.Add(new MemorySpace("achievements", MemoryKind.Achievements, (int)RaNesMemory.Size, a => RaNesMemory.Read(this, (uint)a)));
            // the cartridge's PRG and CHR, for the memory viewer (appended, so the earlier indexes stay as they were)
            if (Cart != null)
            {
                list.Add(new MemorySpace("prg", MemoryKind.Other, Cart.Prg.Length, a => Cart.Prg[a]));
                if (Cart.Chr.Length > 0)
                    list.Add(Cart.ChrIsRam
                        ? new MemorySpace("chr", MemoryKind.Other, Cart.Chr.Length, a => Cart.Chr[a], (a, v) => Cart.Chr[a] = v)
                        : new MemorySpace("chr", MemoryKind.Other, Cart.Chr.Length, a => Cart.Chr[a]));
            }
            _memoryFor = Cart;
            return _memory = list.ToArray();
        }
    }

    /// <summary>Run-ahead is possible unless a debugger is attached (or nothing is loaded).</summary>
    public bool CanRunAhead => _dbg == null && Cart != null;

    /// <summary>Hash of the emulation-relevant state (netplay desync check): CPU, clocks, PPU registers and memory, RAM, VRAM
    /// and cartridge RAM. Leaves out the audio output filters, which depend on the host's sample rate.</summary>
    public uint StateHash()
    {
        uint h = 2166136261;
        void B(byte b) { h = (h ^ b) * 16777619; }
        void L(long v) { for (int i = 0; i < 8; i++) B((byte)(v >> (i * 8))); }
        L(Cpu.PC); B(Cpu.A); B(Cpu.X); B(Cpu.Y); B(Cpu.SP); B(Cpu.P);
        L(CycleCount); L(MasterClock);
        var ppu = Ppu;
        L(ppu.FrameCount); L(ppu.Scanline); L(ppu.Dot); B(ppu.Ctrl); B(ppu.Mask); B(ppu.Status); L(ppu.V); L(ppu.T); B(ppu.FineX); B(ppu.OamAddr);
        foreach (var b in Ram) B(b);
        foreach (var b in ppu.Oam) B(b);
        foreach (var b in ppu.PaletteRam) B(b);
        for (int a = 0; a < 0x4000; a++) B(ppu.PeekVram((ushort)a));
        foreach (var b in Mapper.SaveRam) B(b);
        return h;
    }
}
