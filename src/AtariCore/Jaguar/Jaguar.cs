using BeamRacer.Sdk;
using M68kCore;
using NesCore;

namespace AtariCore;

/// <summary>
/// The Atari Jaguar (Technical Reference Manual and Software Reference Manual; docs/cleanroom/JAGUAR.md): a 68000 at half the
/// 26.59 MHz system clock, Tom (the GPU, the Object Processor, the blitter, the video time base), Jerry (the DSP, timers, sound,
/// the joysticks), 2 MB of DRAM and the cartridge. The machine runs a display line at a time: at the start of each line the
/// Object Processor builds it and it is shown; then the three processors share the line's clocks in short slices, with the
/// timers and interrupts looked at between slices.
/// </summary>
public sealed partial class Jaguar : IPlatformCore
{
    /// <summary>The 68000 interrupt level Tom drives (BeamRacer's reading of the games' handlers; docs/cleanroom/JAGUAR.md).</summary>
    public const int CpuIrqLevel = 2;
    /// <summary>The system clock, NTSC and PAL (the manual: 26.590906 MHz and 26.593900 MHz).</summary>
    public const double ClockNtsc = 26_590_906, ClockPal = 26_593_900;
    /// <summary>The clocks of one slice: how far a processor runs before the others catch up.</summary>
    const int Slice = 64;
    public const int MaxWidth = 720, MaxHeight = 288;
    public const int AudioRate = 48000;

    public readonly M68k Cpu;
    public readonly JaguarRisc Gpu, Dsp;
    public readonly Tom Tom;
    public readonly Jerry Jerry;
    public readonly Blitter Blitter;

    /// <summary>The system clock count now (the start of the slice being run).</summary>
    public long Clock;
    /// <summary>The 68000's clock count when <see cref="Clock"/> was 0 (its own count runs on through resets).</summary>
    public long CpuBase;
    /// <summary>The display line about to be run, and the field count.</summary>
    public int Line;
    public long Frame;
    public bool Pal;
    /// <summary>The joysticks: the buttons held on each port (JaguarPlatform's order).</summary>
    public readonly int[] Pad = new int[2];
    /// <summary>The game read the joysticks this frame.</summary>
    public bool InputRead;
    /// <summary>The next audio sample's clock, in system clocks times <see cref="AudioRate"/>.</summary>
    public long AudioNext;

    [NonState] byte[] _cart = [];
    [NonState] byte[] _bootRom = JaguarBoot.Placeholder;
    [NonState] bool _builtInBoot = true;
    [NonState] uint _entry = 0x802000;
    [NonState] readonly uint[] _video = new uint[MaxWidth * MaxHeight];
    [NonState] int _width = 320, _height = 240;
    [NonState] readonly float[] _audio = new float[8192];
    [NonState] int _audioCount;
    [NonState] bool _speculating;
    [NonState] float _volume = 1;
    [NonState] uint _stateSignature;
    [NonState] MemoryStream? _stateBuffer;
    [NonState] MemoryRegion[] _memory = [];
    [NonState] readonly uint[] _cry = JaguarColour.CryTable;

    public Jaguar()
    {
        Cpu = new M68k(this);
        Gpu = new JaguarRisc(this, false);
        Dsp = new JaguarRisc(this, true);
        Tom = new Tom(this);
        Jerry = new Jerry(this);
        Blitter = new Blitter(this);
    }

    // ---------------------------------------------------------------- loading

    public void Load(LoadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var image = JaguarCart.Parse(request.Image, request.FileName);
        _cart = image.Cart;
        _entry = image.Entry;
        Pal = request.Settings.Get(JaguarPlatform.KeyRegion) switch { "pal" => true, "ntsc" => false, _ => Atari2600Platform.NameSaysPal(request.FileName) };
        // the console's boot ROM checks the cartridge's signature: images without one (and programs) start through the built-in boot
        _builtInBoot = request.Bios is not { Length: 0x20000 } || !image.Signed || request.Settings.Get(JaguarPlatform.KeyBoot) == "builtin";
        _bootRom = _builtInBoot ? JaguarBoot.Placeholder : request.Bios!;
        if (image.Program is { } prog) _program = prog;
        SettingsChanged(request.Settings);
        PowerOn();
        _stateSignature = 0;
        _stateSignature = StateSnapshot.LayoutSignature(this, []);
        BuildMemory();
    }

    [NonState] JaguarCart.Program? _program;

    public void SettingsChanged(ISettingsView settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _volume = settings.GetInt(JaguarPlatform.KeyVolume) / 100f;
    }

    public void PowerOn()
    {
        Array.Clear(Dram);
        MemoryConfigured = false;
        Tom.PowerOn();
        Jerry.PowerOn();
        Blitter.PowerOn();
        Gpu.PowerOn();
        Dsp.PowerOn();
        Clock = 0;
        Line = 0;
        AudioNext = 0;
        _audioCount = 0;
        CpuBase = Cpu.Cycles;
        if (_builtInBoot) JaguarBoot.Start(this, _entry, _program);
        else Cpu.Reset();
    }

    /// <summary>The console has no reset button: the app's reset is a power cycle.</summary>
    public void Reset() => PowerOn();

    // ---------------------------------------------------------------- running

    public double FrameRate => (Pal ? ClockPal : ClockNtsc) / (2.0 * DefaultHalfLine) / LinesPerField;
    public string RegionName => Pal ? "PAL" : "NTSC";
    public int VideoWidth => _width;
    public int VideoHeight => _height;
    public uint[] VideoBuffer => _video;
    public int AudioSampleRate => AudioRate;
    public int AudioChannels => 2;

    int DefaultHalfLine => Pal ? 851 : 845;

    /// <summary>Display lines a field: (VP + 1) / 2, the console's count while VP is still 0.</summary>
    public int LinesPerField
    {
        get
        {
            int vp = Tom.Vp;
            if (vp < 400) return Pal ? 312 : 262;
            return Math.Min((vp + 1) / 2, 330);
        }
    }

    public bool LagFrame => !InputRead;

    public void RunFrame()
    {
        InputRead = false;
        int lines = LinesPerField;
        int outLine = 0;
        _frameWidth = PictureWidth();
        _shownWidth = ShownWidth(_frameWidth);
        if (_shownWidth != _frameWidth)
            for (int x = 0; x < _shownWidth; x++) _xMap[x] = (short)(x * _frameWidth / _shownWidth);
        for (Line = 0; Line < lines; Line++)
        {
            Tom.LineStart = Clock;
            Tom.Vc = Line * 2;
            int vi = Tom.Vi;
            if (vi >> 1 == Line)
            {
                Tom.Interrupt(0);
                Gpu.Raise(2);
            }
            if (ObjectLine(Tom.Vc))
            {
                Tom.RunObjectList();
                if (ShownLine(Tom.Vc) && outLine < MaxHeight) Present(outLine++);
                if ((Tom.Vmode & 0x80) != 0) ClearLineBuffer();
                Tom.WriteB = !Tom.WriteB;
            }
            RunLine(2L * Tom.HalfLine);
        }
        Frame++;
        _width = _shownWidth;
        if (outLine > 0) _height = outLine;
        else Array.Clear(_video, 0, _width * _height);
    }

    [NonState] int _frameWidth = 320, _shownWidth = 320;
    [NonState] readonly short[] _xMap = new short[512];
    [NonState] readonly uint[] _row = new uint[MaxWidth];

    /// <summary>The width the apps are given: the picture's own width (356 is usual), which the apps spread across the 4:3
    /// screen; the apps take at most 512 (PluginConsoleCore.SupportedSize), so a wider mode (PWIDTH 1 or 2) is resampled to 512.
    /// A picture exactly 512 wide is shown as the Super NES's hi-res (two pixels a screen column), which is right for it.</summary>
    static int ShownWidth(int width) => Math.Min(width, 512);

    /// <summary>The picture's width: the pixels from HDB1 to HDE at PWIDTH + 1 clocks each (half as many in RGB24 mode).</summary>
    int PictureWidth()
    {
        int vmode = Tom.Vmode;
        int pw = (vmode >> 9 & 7) + 1;
        int start = Tom.HClock(Tom.Hdb1), stop = Tom.HClock(Tom.Hde);
        if (stop <= start) stop = start + 1280;
        int width = Math.Clamp((stop - start) / pw, 1, MaxWidth);
        return (vmode >> 1 & 3) == 1 ? Math.Min(width, 360) : width;
    }

    /// <summary>The Object Processor runs on the lines from VDB to VDE (VDE FFFFh: to the end of the field, as the manual
    /// advises; games then place GPU objects in the vertical blank).</summary>
    bool ObjectLine(int vc)
    {
        if ((Tom.Vmode & 1) == 0) return false;
        int vde = Tom.Vde;
        return vc >= Tom.Vdb && (vde == 0xFFFF || vc < (vde & 0x7FF));
    }

    /// <summary>The line is shown: from VDB to the start of the vertical blank (VBB) or VDE, whichever comes first.</summary>
    bool ShownLine(int vc)
    {
        int vbb = Tom.Vbb == 0 ? LinesPerField * 2 : Tom.Vbb;
        int vde = Tom.Vde == 0xFFFF ? 0x7FF : Tom.Vde & 0x7FF;
        return vc >= Tom.Vdb && vc < Math.Min(vbb, vde);
    }

    void RunLine(long clocks)
    {
        long end = Clock + clocks;
        double rate = Pal ? ClockPal : ClockNtsc;
        while (Clock < end)
        {
            long until = Math.Min(Clock + Slice, end);
            Cpu.IrqLevel = Tom.IrqLevel;
            long cpuUntil = CpuBase + (until >> 1);
            while (Cpu.Cycles < cpuUntil) Cpu.Step();
            Gpu.Run(until);
            Dsp.Run(until);
            Clock = until;
            Tom.Tick(Clock);
            Jerry.Tick(Clock);
            // audio: zero-order hold of the DAC latches at 48 kHz
            while (AudioNext <= Clock * (long)AudioRate)
            {
                AudioNext += (long)rate;
                TakeSample();
            }
        }
    }

    void TakeSample()
    {
        if (_speculating || _audioCount + 2 > _audio.Length) return;
        float l = 0, r = 0;
        if (Jerry.AudioOn)
        {
            l = Jerry.Left / 32768f * _volume;
            r = Jerry.Right / 32768f * _volume;
        }
        _audio[_audioCount++] = l;
        _audio[_audioCount++] = r;
    }

    /// <summary>The GPU serves a GPU object: it is interrupted (source 3) and runs ahead of the other processors until it
    /// writes OBF, at most to the end of the line (the time it spends is the line's own: the slices then find it ahead).</summary>
    public void ServeGpuObject(int budget)
    {
        Tom.WaitingForGpu = true;
        Gpu.Raise(3);
        if (!Gpu.Running) { Tom.WaitingForGpu = false; return; }
        if (Gpu.Clock < Clock) Gpu.Clock = Clock;
        long until = Math.Min(Gpu.Clock + budget, Tom.LineStart + 2L * Tom.HalfLine);
        Gpu.StopOnObf = true;
        Gpu.Run(until);
        Gpu.StopOnObf = false;
        Tom.WaitingForGpu = false;
    }

    /// <summary>The GPU (CPUINT in G_CTRL) or the DSP interrupts the 68000: Tom's GPU source, or Jerry's DSP source.</summary>
    public void RiscInterruptsCpu(bool dsp)
    {
        if (dsp) Jerry.Interrupt(1);
        else Tom.Interrupt(1);
    }

    void ClearLineBuffer()
    {
        int b = Tom.WriteB ? 720 : 0;
        ushort bg = Tom.Bg;
        if ((Tom.Vmode >> 1 & 3) == 1) // RGB24: the background colour fills only the low word (BeamRacer's reading)
        {
            for (int i = 0; i < 720; i += 2) { Tom.LineBuffer[b + i] = 0; Tom.LineBuffer[b + i + 1] = bg; }
        }
        else Tom.LineBuffer.AsSpan(b, 720).Fill(bg);
    }

    /// <summary>Converts the line just built to a row of the picture.</summary>
    void Present(int y)
    {
        int vmode = Tom.Vmode;
        int width = _frameWidth;
        int mode = vmode >> 1 & 3;
        bool varmod = (vmode & 0x100) != 0;
        ushort[] lb = Tom.LineBuffer;
        int b = Tom.WriteB ? 720 : 0;
        int row = y * _shownWidth;
        uint[] dest = _video;
        if (width != _shownWidth) { dest = _row; row = 0; }
        if (mode == 1)
        {
            for (int x = 0; x < width; x++)
            {
                ushort lo = lb[b + 2 * x], hi = lb[b + 2 * x + 1];
                dest[row + x] = 0xFF000000 | (uint)(lo & 0xFF) << 16 | (uint)(lo & 0xFF00) | (uint)(hi & 0xFF);
            }
        }
        else
        {
            for (int x = 0; x < width; x++)
            {
                ushort p = lb[b + x];
                bool rgb = varmod ? (p & 1) != 0 : mode != 0;
                dest[row + x] = rgb ? JaguarColour.Rgb16(p) : _cry[p];
            }
        }
        if (dest == _row)
        {
            int at = y * _shownWidth;
            for (int x = 0; x < _shownWidth; x++) _video[at + x] = _row[_xMap[x]];
        }
    }

    public int ReadAudio(Span<float> dest)
    {
        int n = Math.Min(dest.Length, _audioCount) & ~1;
        _audio.AsSpan(0, n).CopyTo(dest);
        if (n < _audioCount) Array.Copy(_audio, n, _audio, 0, _audioCount - n);
        _audioCount -= n;
        return n;
    }

    public void BeginSpeculation() => _speculating = true;
    public void EndSpeculation() => _speculating = false;

    // ---------------------------------------------------------------- the joysticks

    /// <summary>The input frame: three bytes a port (JaguarPlatform.Layout).</summary>
    public void SetInput(ReadOnlySpan<byte> frame)
    {
        for (int p = 0; p < 2; p++) Pad[p] = frame[p * 3] | frame[p * 3 + 1] << 8 | frame[p * 3 + 2] << 16;
    }

    /// <summary>The pad's matrix: for each row, the button bit (JaguarPlatform's order) on the six data lines B0 (or B2), B1
    /// (or B3), J8-J11 (or J12-J15); -1 where nothing is wired (the manual's controller table).</summary>
    static readonly int[,] Matrix =
    {
        { JaguarPlatform.BitPause, JaguarPlatform.BitA, JaguarPlatform.BitUp, JaguarPlatform.BitDown, JaguarPlatform.BitLeft, JaguarPlatform.BitRight },
        { -1, JaguarPlatform.BitB, JaguarPlatform.BitStar, JaguarPlatform.Bit7, JaguarPlatform.Bit4, JaguarPlatform.Bit1 },
        { -1, JaguarPlatform.BitC, JaguarPlatform.Bit0, JaguarPlatform.Bit8, JaguarPlatform.Bit5, JaguarPlatform.Bit2 },
        { -1, JaguarPlatform.BitOption, JaguarPlatform.BitHash, JaguarPlatform.Bit9, JaguarPlatform.Bit6, JaguarPlatform.Bit3 },
    };

    /// <summary>The six data lines of a port (bit set = high = not pressed) for its row select code (J3-J0 order; 0 selects).</summary>
    int PortLines(int port, int select)
    {
        int lines = 0x3F;
        if ((Jerry.Joystick & 0x8000) == 0) return lines;
        int buttons = Pad[port];
        for (int r = 0; r < 4; r++)
        {
            if ((select >> r & 1) != 0) continue;
            for (int k = 0; k < 6; k++)
            {
                int bit = Matrix[r, k];
                if (bit >= 0 && (buttons & 1 << bit) != 0) lines &= ~(1 << k);
            }
        }
        return lines;
    }

    static int Mirror4(int v) => (v & 1) << 3 | (v & 2) << 1 | (v & 4) >> 1 | (v & 8) >> 3;

    /// <summary>JOYSTICK as read: J8-J11 port 1, J12-J15 port 2, bit 0 the EEPROM's data output.</summary>
    public ushort ReadJoystick()
    {
        InputRead = true;
        int j = Jerry.Joystick;
        int p1 = PortLines(0, j & 0xF), p2 = PortLines(1, Mirror4(j >> 4 & 0xF));
        return (ushort)((p1 >> 2 & 0xF) << 8 | (p2 >> 2 & 0xF) << 12 | (Jerry.Eeprom.Out ? 1 : 0));
    }

    /// <summary>JOYBUTS as read: B0-B1 port 1, B2-B3 port 2, bit 4 set on an NTSC console.</summary>
    public ushort ReadButtons()
    {
        InputRead = true;
        int j = Jerry.Joystick;
        int p1 = PortLines(0, j & 0xF), p2 = PortLines(1, Mirror4(j >> 4 & 0xF));
        return (ushort)((p1 & 3) | (p2 & 3) << 2 | (Pal ? 0 : 0x10) | 0xFFE0);
    }

    // ---------------------------------------------------------------- states, memory

    public int StateVersion => 1;

    public void SaveState(Stream output) => StateIo.Save(this, _stateSignature, output, ref _stateBuffer);

    public void LoadState(ReadOnlySpan<byte> data, int version)
    {
        if (version != StateVersion) throw new InvalidDataException($"Unknown Jaguar state version {version}.");
        StateIo.Load(this, _stateSignature, data, () => Line >= 0 && Line <= 400 && Gpu.Pc < 0x1000000 && Dsp.Pc < 0x1000000, "Jaguar");
        Gpu.AfterLoad();
        Dsp.AfterLoad();
    }

    public byte[]? SaveRam => Jerry.Eeprom.Data;

    public IReadOnlyList<MemoryRegion> Memory => _memory;

    void BuildMemory() => _memory =
    [
        new("bus", MemoryRegionKind.Bus, 0x1000000, a => Read8((uint)a), (a, v) => { if (a < 0x800000) Dram[a & 0x1FFFFF] = v; }),
        MemoryRegion.OfArray("dram", MemoryRegionKind.WorkRam, Dram, 0, searchable: true),
        MemoryRegion.OfArray("achievements", MemoryRegionKind.Achievements, Dram, 0),
    ];

    public void Dispose() { }
}
