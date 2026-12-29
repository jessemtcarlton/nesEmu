using BeamRacer.Sdk;
using Mos6502Core;
using NesCore;

namespace AtariCore;

/// <summary>
/// The Atari Lynx (Epyx "Handy" hardware notes): a 65SC02 at 4 MHz with 64 KB of RAM, Suzy at FC00h, Mikey at FD00h, the boot
/// ROM at FE00h and MAPCTL at FFF9h choosing what of those the CPU sees. Time runs in the 16 MHz system clock (4 ticks a CPU
/// cycle); Mikey's timers count microseconds, its display DMA draws a line on timer 0's borrow and ends the frame on timer 2's.
/// Writing SPRGO and then CPUSLEEP runs the sprite engine while the CPU sleeps.
/// <para>Boot: with the original boot ROM (selectable) the console starts at its reset vector as the hardware does. Without it
/// <see cref="LynxBoot"/> puts the console in the state the boot ROM leaves it in and loads the cartridge's first program
/// itself (docs/cleanroom/ATARI.md, "Lynx boot").</para>
/// </summary>
public sealed partial class Lynx : IPlatformCore, IMos6502Bus
{
    public const int Width = 160, Height = 102;

    public readonly Mos6502 Cpu;
    public readonly Mikey Mikey = new();
    public readonly Suzy Suzy = new();
    public LynxCart Cart = LynxCart.Create(new byte[0x40000], "");
    public readonly byte[] Ram = new byte[0x10000];
    public readonly LynxEeprom Eeprom = new();
    [NonState] byte[]? _bootRom;

    public byte MapCtl;
    /// <summary>16 MHz ticks not yet turned into microseconds; the display line being drawn; the frame's end.</summary>
    public int TickRemainder, DisplayLine, AudioPhase;
    public int DisplayBase;
    public bool FrameDone, Sleeping;
    public long FrameCount;
    public int Buttons;
    public bool InputRead;

    [NonState] readonly uint[] _video = new uint[Width * Height];
    [NonState] readonly uint[] _screen = new uint[Width * Height];
    [NonState] float _volume = 1f;
    [NonState] uint _stateSignature;
    [NonState] MemoryStream? _stateBuffer;
    [NonState] MemoryRegion[] _memory = [];
    [NonState] bool _speculating;
    [NonState] readonly float[] _audio = new float[16384];
    [NonState] int _audioCount;

    public Lynx()
    {
        Cpu = new Mos6502(this, Mos6502Variant.Cmos65SC02);
        Suzy.Attach(a => Ram[a & 0xFFFF], (a, v) => Ram[a & 0xFFFF] = v);
    }

    // ---------------------------------------------------------------- loading

    public void Load(LoadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Cart = LynxCart.Create(request.Image, request.FileName);
        _bootRom = request.Bios is { Length: 512 } b ? b : null;
        Eeprom.Configure(Cart.EepromType);
        SettingsChanged(request.Settings);
        PowerOn();
        _stateSignature = 0;
        _stateSignature = StateSnapshot.LayoutSignature(this, []);
        BuildMemory();
    }

    public void SettingsChanged(ISettingsView settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _volume = settings.GetInt(LynxPlatform.KeyVolume) / 100f;
    }

    public void PowerOn()
    {
        Mikey.PowerOn();
        Suzy.PowerOn();
        Cart.PowerOn();
        Eeprom.PowerOn();
        Array.Clear(Ram);
        MapCtl = 0;
        TickRemainder = 0; DisplayLine = 0; AudioPhase = 0; DisplayBase = 0;
        FrameDone = Sleeping = false;
        FrameCount = 0;
        Buttons = 0;
        InputRead = false;
        _audioCount = 0;
        Cpu.PowerOn();
        if (_bootRom == null) LynxBoot.Run(this);
    }

    /// <summary>The Lynx has no reset button: Pause and Option 1 together are read by the games. This restarts the console
    /// (RAM kept) through the boot.</summary>
    public void Reset()
    {
        Cpu.Reset();
        MapCtl = 0;
        Cart.PowerOn();
        if (_bootRom == null) LynxBoot.Run(this);
    }

    // ---------------------------------------------------------------- the bus

    /// <summary>One CPU cycle: 4 ticks of the 16 MHz clock, the microsecond timers, the display and the sound.</summary>
    void Cycle() => Advance(4);

    void Advance(int ticks)
    {
        TickRemainder += ticks;
        while (TickRemainder >= 16)
        {
            TickRemainder -= 16;
            Mikey.Microsecond();
            if (Mikey.LineEvent) { Mikey.LineEvent = false; DisplayLineDma(); }
            if (Mikey.FrameEvent) { Mikey.FrameEvent = false; NewFrame(); }
            if (++AudioPhase >= 32) { AudioPhase = 0; TakeAudio(); } // 31250 samples a second
        }
        Cpu.IrqLine = Mikey.Irq;
    }

    /// <summary>Every CPU access (address, value, write), for test tools.</summary>
    [NonState] public Action<int, byte, bool>? Trace;

    public byte Read(ushort address)
    {
        Cycle();
        byte v = ReadBus(address);
        Trace?.Invoke(address, v, false);
        return v;
    }

    public void Write(ushort address, byte value)
    {
        Cycle();
        Trace?.Invoke(address, value, true);
        WriteBus(address, value);
    }

    byte ReadBus(int a)
    {
        if (a >= 0xFC00)
        {
            if (a == 0xFFF9) return MapCtl;
            if (a < 0xFD00) { if ((MapCtl & 1) == 0) { if (a is 0xFCB0 or 0xFCB1) InputRead = true; return Suzy.Read(a, Cart.Read); } }
            else if (a < 0xFE00) { if ((MapCtl & 2) == 0) return Mikey.Read(a); }
            else if (a < 0xFFFA) { if ((MapCtl & 4) == 0 && _bootRom != null) return _bootRom[a - 0xFE00]; }
            else if ((MapCtl & 8) == 0 && _bootRom != null) return _bootRom[a - 0xFE00];
        }
        return Ram[a];
    }

    void WriteBus(int a, byte v)
    {
        if (a >= 0xFC00)
        {
            if (a == 0xFFF9) { MapCtl = v; return; }
            if (a < 0xFD00)
            {
                if ((MapCtl & 1) == 0)
                {
                    Suzy.Write(a, v);
                    return;
                }
            }
            else if (a < 0xFE00)
            {
                if ((MapCtl & 2) == 0)
                {
                    int r = a & 0xFF;
                    if (Mikey.Write(a, v, Cart)) Sleep();
                    if (r is 0x8A or 0x8B or 0x87) Eeprom.Pins(Mikey);
                    return;
                }
            }
        }
        Ram[a] = v;
    }

    /// <summary>CPUSLEEP: with the sprite engine started the CPU sleeps while it draws; otherwise until an interrupt.</summary>
    void Sleep()
    {
        if (Suzy.Go)
        {
            int ticks = Suzy.RunSprites();
            Advance(Math.Min(ticks, 16 * 20000));
            return;
        }
        Sleeping = true;
    }

    public byte Peek(int a)
    {
        a &= 0xFFFF;
        if (a >= 0xFE00 && a != 0xFFF9 && _bootRom != null && ((a < 0xFFFA ? MapCtl & 4 : MapCtl & 8) == 0)) return _bootRom[a - 0xFE00];
        return a == 0xFFF9 ? MapCtl : Ram[a];
    }

    // ---------------------------------------------------------------- display

    void NewFrame()
    {
        DisplayLine = 0;
        DisplayBase = Mikey.DispAdr;
        FrameDone = true;
    }

    void DisplayLineDma()
    {
        if (DisplayLine >= Height) { DisplayLine++; return; }
        int y = DisplayLine++;
        if (_speculating) return;
        if ((Mikey.DispCtl & 1) == 0) { Array.Fill(_video, 0xFF000000, y * Width, Width); return; }
        bool flip = (Mikey.DispCtl & 2) != 0;
        int src = (DisplayBase + y * 80) & 0xFFFF;
        int dy = flip ? Height - 1 - y : y;
        for (int i = 0; i < 80; i++)
        {
            byte b = Ram[(src + i) & 0xFFFF];
            int x = i * 2;
            if (flip)
            {
                _video[dy * Width + Width - 1 - x] = Mikey.Colour(b >> 4);
                _video[dy * Width + Width - 2 - x] = Mikey.Colour(b & 15);
            }
            else
            {
                _video[dy * Width + x] = Mikey.Colour(b >> 4);
                _video[dy * Width + x + 1] = Mikey.Colour(b & 15);
            }
        }
    }

    // ---------------------------------------------------------------- frames

    public void RunFrame()
    {
        InputRead = false;
        ApplyInput();
        FrameDone = false;
        if (_audioCount > 8192) _audioCount = 0;
        // a frame is about 16.7 ms (66,000 CPU cycles); a console whose display timers are off ends one after 20 ms
        long limit = Cpu.Cycles + 80000;
        while (!FrameDone && Cpu.Cycles < limit)
        {
            if (Sleeping)
            {
                if (Mikey.Irq) Sleeping = false;
                else { Cpu.Cycles++; Cycle(); continue; }
            }
            Cpu.Step();
        }
        if (Suzy.Layers != null) Suzy.LayerFrame();
        Suzy.EndLogFrame();
        FrameCount++;
        if (!_speculating) Present();
    }

    /// <summary>The finished picture, turned for a game played with the Lynx on its side (the .lnx header's rotation).</summary>
    void Present()
    {
        switch (Cart.Rotation)
        {
            case 1: // held turned left: the picture's left edge is the top
                for (int y = 0; y < Height; y++)
                    for (int x = 0; x < Width; x++) _screen[x * Height + (Height - 1 - y)] = _video[y * Width + x];
                break;
            case 2: // held turned right: the picture's right edge is the top
                for (int y = 0; y < Height; y++)
                    for (int x = 0; x < Width; x++) _screen[(Width - 1 - x) * Height + y] = _video[y * Width + x];
                break;
            default:
                Array.Copy(_video, _screen, _video.Length);
                break;
        }
    }

    public double FrameRate => Mikey.FrameRate;
    public string RegionName => "";
    public int VideoWidth => Cart.Rotation is 1 or 2 ? Height : Width;
    public int VideoHeight => Cart.Rotation is 1 or 2 ? Width : Height;
    public uint[] VideoBuffer => _screen;

    // ---------------------------------------------------------------- sound

    public int AudioSampleRate => 31250;
    public int AudioChannels => 2;

    void TakeAudio()
    {
        int l = 0, r = 0;
        for (int c = 0; c < 4; c++)
        {
            if ((Mikey.MuteMask >> c & 1) != 0) continue; // debug mutes (Lynx.Inspect.cs)
            int o = Mikey.AOutput[c];
            if ((Mikey.Stereo & (0x10 << c)) == 0) l += o;
            if ((Mikey.Stereo & (1 << c)) == 0) r += o;
        }
        if (_audioCount + 2 > _audio.Length) return;
        _audio[_audioCount++] = l / 512f * _volume;
        _audio[_audioCount++] = r / 512f * _volume;
        if (_soundHistory is { On: true } h && !_speculating) RecordSoundHistory(h, l, r); // the audio viewer (Lynx.Inspect.cs)
    }

    public int ReadAudio(Span<float> dest)
    {
        int n = Math.Min(dest.Length & ~1, _audioCount);
        _audio.AsSpan(0, n).CopyTo(dest);
        if (n < _audioCount) Array.Copy(_audio, n, _audio, 0, _audioCount - n);
        _audioCount -= n;
        return n;
    }

    public void BeginSpeculation() => _speculating = true;
    public void EndSpeculation() => _speculating = false;
    public void Dispose() { }
}
