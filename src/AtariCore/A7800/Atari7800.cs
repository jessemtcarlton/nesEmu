using BeamRacer.Sdk;
using Mos6502Core;
using NesCore;

namespace AtariCore;

/// <summary>
/// The Atari 7800 ProSystem in its 7800 mode (memory map, timing and boot from the 7800 Software Guide): a 6502C ("SALLY") at
/// 1.79 MHz that slows to 1.19 MHz for the TIA and RIOT, halted while MARIA's DMA reads the display lists; 4 KB of RAM with the
/// zero page and stack mirrors; the TIA for sound and the joystick buttons, the RIOT for the joysticks and the console switches,
/// a POKEY in the cartridges that have one. Time is counted in the 7.16 MHz master clock: 454 a line, 263 lines (NTSC) or 313
/// (PAL) a frame.
/// <para>Boot: without the original BIOS the console is put in the state the BIOS leaves it in for a 7800 cartridge (INPTCTRL
/// locked in 7800 mode with the BIOS switched out, MARIA's DMA off) and the CPU starts at the cartridge's reset vector; the
/// BIOS's cartridge signature check is not done. With the original BIOS (selectable), it runs from its own reset vector.</para>
/// </summary>
public sealed partial class Atari7800 : IPlatformCore, IMos6502Bus
{
    public const int LineClocks = 454;

    public readonly Mos6502 Cpu;
    public readonly Maria Maria = new();
    public readonly Tia Tia = new();
    public readonly Riot Riot = new();
    public readonly Pokey Pokey = new();
    public Cart7800 Cart = Cart7800.Create(new byte[0x4000]);
    public readonly byte[] Ram = new byte[0x1000];
    [NonState] byte[]? _bios;

    public bool Pal;
    public byte Inptctrl;
    public byte DataBus;
    /// <summary>Master clocks into the current line, and the line (0 = the first of the vertical blank's end).</summary>
    public int LineClock, Line;
    public bool WsyncPending, FrameDone;
    public long FrameCount;
    public bool LeftA, RightA;
    public byte Pad0, Pad1, Console;
    public bool InputRead, TwoButtonLeft = true;

    [NonState] readonly uint[] _video = new uint[Maria.Width * 272];
    [NonState] float _volume = 1f;
    [NonState] uint _stateSignature;
    [NonState] MemoryStream? _stateBuffer;
    [NonState] MemoryRegion[] _memory = [];
    [NonState] bool _speculating;
    [NonState] readonly float[] _audio = new float[8192];
    [NonState] int _audioCount;
    public int AudioPhase;

    public Atari7800()
    {
        Cpu = new Mos6502(this, Mos6502Variant.Nmos);
        Maria.Attach(DmaRead);
    }

    int Lines => Pal ? 313 : 263;
    /// <summary>The lines MARIA draws: 16 to 258 (NTSC) or 308 (PAL).</summary>
    int LastDmaLine => Pal ? 308 : 258;
    const int FirstDmaLine = 16;
    int ShownTop => Pal ? 24 : 16;
    public int VideoHeight => Pal ? 272 : 240;

    // ---------------------------------------------------------------- loading

    public void Load(LoadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Cart = Cart7800.Create(request.Image);
        var s = request.Settings;
        Pal = s.Get(Atari7800Platform.KeyRegion) switch { "ntsc" => false, "pal" => true, _ => Cart.Pal || Atari2600Platform.NameSaysPal(request.FileName) };
        LeftA = s.Get(Atari7800Platform.KeyLeftDifficulty) == "a";
        RightA = s.Get(Atari7800Platform.KeyRightDifficulty) == "a";
        _bios = request.Bios;
        SettingsChanged(s);
        PowerOn();
        _stateSignature = 0;
        _stateSignature = StateSnapshot.LayoutSignature(this, []);
        BuildMemory();
    }

    public void SettingsChanged(ISettingsView settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _volume = settings.GetInt(Atari7800Platform.KeyVolume) / 100f;
    }

    public void PowerOn()
    {
        Maria.PowerOn();
        Tia.PowerOn();
        Riot.PowerOn();
        Pokey.PowerOn();
        Cart.PowerOn();
        Array.Clear(Ram);
        DataBus = 0;
        LineClock = 0;
        Line = 0;
        WsyncPending = FrameDone = false;
        FrameCount = 0;
        Pad0 = Pad1 = Console = 0;
        InputRead = false;
        AudioPhase = 0;
        _audioCount = 0;
        Cpu.PowerOn();
        Boot();
        ApplyInput();
    }

    /// <summary>The state after the BIOS for a 7800 cartridge, or the original BIOS's own start.</summary>
    void Boot()
    {
        if (_bios != null)
        {
            Inptctrl = 0; // the BIOS is visible until it switches itself out
            return;
        }
        Inptctrl = 0x07;          // locked, MARIA on, BIOS out
        Maria.Ctrl = 0x7F;        // DMA off, as the BIOS leaves it
        Cpu.S = 0xFF;
        Cpu.P = Mos6502.FlagU | Mos6502.FlagI;
        Cpu.Jump((ushort)(Peek(0xFFFC) | Peek(0xFFFD) << 8));
    }

    /// <summary>The 7800's Reset button is read by the game (a console switch): the app's reset holds it for a frame. This is
    /// the CPU's own reset as a power cycle does it, RAM kept.</summary>
    public void Reset()
    {
        Cpu.Reset();
        Cart.PowerOn();
        Boot();
    }

    // ---------------------------------------------------------------- the bus

    /// <summary>Advances the master clock by one CPU cycle (4 clocks, 6 for the TIA and RIOT) and runs what happens in it.</summary>
    void Cycle(int address)
    {
        int clocks = IsSlow(address) ? 6 : 4;
        Advance(clocks);
        Riot.Tick();
        Pokey.Tick();
        if (WsyncPending)
        {
            WsyncPending = false;
            Advance(LineClocks - LineClock); // the rest of the line
        }
    }

    static bool IsSlow(int a) => a < 0x400 && ((a & 0xFC00) == 0 && (a < 0x20 || a is >= 0x100 and < 0x120 || a is >= 0x280 and < 0x300));

    void Advance(int clocks)
    {
        LineClock += clocks;
        while (LineClock >= LineClocks)
        {
            LineClock -= LineClocks;
            EndLine();
        }
    }

    /// <summary>The end of a line: its picture, two audio samples, then the next line's DMA (the CPU halted for it).</summary>
    void EndLine()
    {
        if (Line >= FirstDmaLine && Line <= LastDmaLine)
        {
            if (_lineRegs != null) NoteLineColours(Line);
            DrawLine(Line);
        }
        TakeAudio(); TakeAudio();
        Line++;
        if (Line >= Lines) { Line = 0; FrameDone = true; }
        if (Line == FirstDmaLine - 1 && Maria.DmaOn)
        {
            Maria.StartFrame();
            if (Maria.Nmi) { Maria.Nmi = false; Cpu.NmiPending = true; }
        }
        if (Line >= FirstDmaLine && Line <= LastDmaLine && Maria.DmaOn)
        {
            if (_lineRegs != null) NoteLineDma(Line);
            LineClock += Maria.RunLine(); // the CPU is halted while MARIA reads
            // a display list interrupt: the NMI edge as the DMA ends
            if (Maria.Nmi) { Maria.Nmi = false; Cpu.NmiPending = true; }
        }
        else if (Line >= FirstDmaLine && Line <= LastDmaLine) Maria.ClearLine();
    }

    void TakeAudio()
    {
        Tia.Audio.Clock();
        float tia = Tia.Audio.SampleCount > 0 ? Tia.Audio.Samples[--Tia.Audio.SampleCount] : 0;
        float pokey = Cart.PokeyAt4000 || Cart.PokeyAt450 ? Pokey.TakeSample() : 0;
        float v = tia / 30f * 0.5f + pokey / 60f * 0.5f;
        if (_audioCount < _audio.Length) _audio[_audioCount++] = v * _volume;
        if (_soundHistory is { On: true } h && !_speculating) RecordSoundHistory(h, v); // the audio viewer (Atari7800.Inspect.cs)
    }

    byte DmaRead(int a) => PeekBus(a & 0xFFFF);

    public byte Read(ushort address)
    {
        Cycle(address);
        byte v = ReadBus(address);
        DataBus = v;
        if (Cart.Scheme == Scheme7800.Activision) Cart.Access(address);
        return v;
    }

    public void Write(ushort address, byte value)
    {
        Cycle(address);
        DataBus = value;
        WriteBus(address, value);
    }

    byte ReadBus(int a)
    {
        if (a < 0x400)
        {
            if ((a & 0x3E0) == 0 || (a & 0x3E0) == 0x100) // TIA
            {
                InputRead |= (a & 0x0F) >= 8;
                return Tia.Read(a & 0x0F, DataBus);
            }
            if ((a & 0x3E0) == 0x20 || (a & 0x3E0) == 0x120) // MARIA
            {
                int r = a & 0x1F;
                if (r == 0x08) return (byte)(InVblank ? 0x80 : 0);
                return DataBus;
            }
            if (a is >= 0x280 and < 0x300) { InputRead |= (a & 7) == 0; return Riot.Read(a); }
            if (Cart.PokeyAt450 && a is >= 0x450 and < 0x460) return Pokey.Read(a);
            if (a is >= 0x40 and < 0x100) return Ram[0x840 + (a - 0x40)];
            if (a is >= 0x140 and < 0x200) return Ram[0x940 + (a - 0x140)];
            return DataBus;
        }
        if (Cart.PokeyAt450 && a is >= 0x450 and < 0x460) return Pokey.Read(a);
        if (a is >= 0x1800 and < 0x2800) return Ram[a - 0x1800];
        if (a is >= 0x2800 and < 0x4000) return Ram[0x800 + (a & 0x7FF)];
        if (a < 0x1800) return DataBus;
        if (_bios != null && (Inptctrl & 4) == 0 && a >= 0x10000 - _bios.Length) return _bios[a - (0x10000 - _bios.Length)];
        if (Cart.PokeyAt4000 && a is >= 0x4000 and < 0x8000) return Pokey.Read(a);
        return Cart.Read(a, DataBus);
    }

    /// <summary>What MARIA and the memory viewer read: memory without side effects.</summary>
    public byte PeekBus(int a)
    {
        if (a < 0x400)
        {
            if (a is >= 0x40 and < 0x100) return Ram[0x840 + (a - 0x40)];
            if (a is >= 0x140 and < 0x200) return Ram[0x940 + (a - 0x140)];
            return 0;
        }
        if (a is >= 0x1800 and < 0x2800) return Ram[a - 0x1800];
        if (a is >= 0x2800 and < 0x4000) return Ram[0x800 + (a & 0x7FF)];
        if (a < 0x1800) return 0;
        if (_bios != null && (Inptctrl & 4) == 0 && a >= 0x10000 - _bios.Length) return _bios[a - (0x10000 - _bios.Length)];
        if (Cart.PokeyAt4000 && a is >= 0x4000 and < 0x8000) return 0;
        return Cart.Read(a, 0);
    }

    public byte Peek(int a) => PeekBus(a & 0xFFFF);

    void WriteBus(int a, byte v)
    {
        if (a < 0x400)
        {
            if ((a & 0x3E0) == 0 || (a & 0x3E0) == 0x100)
            {
                // INPTCTRL shares 00h-1Fh with the TIA until it is locked
                if ((a & 0x1F) < 0x20 && (Inptctrl & 1) == 0 && (a & 0x1F) <= 1) Inptctrl = v;
                int r = a & 0x3F;
                if (r is 0x01 or (>= 0x15 and <= 0x1A)) Tia.Write(r, v); // VBLANK (paddle dump, button latches) and the sound
                return;
            }
            if ((a & 0x3E0) == 0x20 || (a & 0x3E0) == 0x120)
            {
                int r = a & 0x1F;
                if (r == 0x04) WsyncPending = true;
                else Maria.Write(r, v);
                return;
            }
            if (a is >= 0x280 and < 0x300) { Riot.Write(a, v); UpdateButtons(); return; }
            if (Cart.PokeyAt450 && a is >= 0x450 and < 0x460) { Pokey.Write(a, v); return; }
            if (a is >= 0x40 and < 0x100) { Ram[0x840 + (a - 0x40)] = v; return; }
            if (a is >= 0x140 and < 0x200) { Ram[0x940 + (a - 0x140)] = v; return; }
            return;
        }
        if (Cart.PokeyAt450 && a is >= 0x450 and < 0x460) { Pokey.Write(a, v); return; }
        if (a is >= 0x1800 and < 0x2800) { Ram[a - 0x1800] = v; return; }
        if (a is >= 0x2800 and < 0x4000) { Ram[0x800 + (a & 0x7FF)] = v; return; }
        if (a < 0x4000) return;
        if (Cart.PokeyAt4000 && a is >= 0x4000 and < 0x8000) { Pokey.Write(a, v); return; }
        Cart.Write(a, v);
    }

    bool InVblank => Line < FirstDmaLine || Line > LastDmaLine;

    // ---------------------------------------------------------------- frames

    public void RunFrame()
    {
        InputRead = false;
        ApplyInput();
        FrameDone = false;
        if (_audioCount > 4096) _audioCount = 0; // nobody took the sound
        long limit = Cpu.Cycles + 40000;
        while (!FrameDone && Cpu.Cycles < limit)
        {
            if (Cpu.Jammed) { Advance(LineClocks); continue; }
            Cpu.Step();
        }
        FrameCount++;
    }

    void DrawLine(int line)
    {
        if (_speculating) return;
        int y = line - ShownTop;
        if (y < 0 || y >= VideoHeight) return;
        uint[] pal = Pal ? AtariPalettes.Pal16 : AtariPalettes.Ntsc16;
        bool kill = Maria.ColourKill;
        int d = y * Maria.Width;
        var buf = Maria.ShownBuffer; // the line buffer, or the layer switches' copy of it (Maria.View.cs)
        if (!Maria.DmaOn)
        {
            uint bg = pal[kill ? Maria.Backgrnd & 0x0F : Maria.Backgrnd];
            Array.Fill(_video, bg, d, Maria.Width);
            return;
        }
        for (int x = 0; x < Maria.Width; x++)
        {
            byte c = Maria.ColourOf(buf[x]);
            _video[d + x] = pal[kill ? c & 0x0F : c];
        }
    }

    public double FrameRate => Pal ? 7093790.0 / LineClocks / 313 : 7159090.0 / LineClocks / 263;
    public string RegionName => Pal ? "PAL" : "NTSC";
    public int VideoWidth => Maria.Width;
    public uint[] VideoBuffer => _video;

    // ---------------------------------------------------------------- sound

    public int AudioSampleRate => (int)Math.Round((Pal ? 7093790.0 : 7159090.0) / LineClocks * 2);
    public int AudioChannels => 1;

    public int ReadAudio(Span<float> dest)
    {
        int n = Math.Min(dest.Length, _audioCount);
        _audio.AsSpan(0, n).CopyTo(dest);
        if (n < _audioCount) Array.Copy(_audio, n, _audio, 0, _audioCount - n);
        _audioCount -= n;
        return n;
    }

    public void BeginSpeculation() => _speculating = true;
    public void EndSpeculation() => _speculating = false;
    public void Dispose() { }
}
