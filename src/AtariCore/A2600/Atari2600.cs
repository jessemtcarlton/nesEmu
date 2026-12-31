using BeamRacer.Sdk;
using Mos6502Core;
using NesCore;

namespace AtariCore;

/// <summary>What is plugged into a 2600 controller port.</summary>
public enum Controller2600 { Joystick, Paddles, Driving, Keypad, Booster, TrackballJoystick, Trackball }

/// <summary>The 2600's video standard: the TIA's colours and the CPU clock follow it.</summary>
public enum Region2600 { Ntsc, Pal, Secam }

/// <summary>
/// The Atari 2600 (VCS): a 6507 (a 6502 with 13 address lines) at a third of the colour clock, the TIA and the RIOT, and the
/// cartridge. The bus runs the TIA's three colour clocks and the RIOT's cycle before each CPU access, so every read and write
/// happens at its exact colour clock; WSYNC holds the CPU through RDY until the line ends. A frame ends when VSYNC starts; the
/// picture is cut out of the lines VBLANK leaves visible, centred and kept still from frame to frame.
/// </summary>
public sealed partial class Atari2600 : IPlatformCore, IMos6502Bus
{
    public readonly Mos6502 Cpu;
    public readonly Tia Tia = new();
    public readonly Riot Riot = new();
    public Cart2600 Cart = Cart2600.Create(new byte[4096], Scheme2600.K4, false);

    /// <summary>The value left on the data bus by the last access (the TIA's undriven bits read it back).</summary>
    public byte DataBus;
    public long FrameCount;

    // chosen at load time, kept in states
    public Region2600 Region;
    public Controller2600 Left, Right;
    /// <summary>The console's switches: difficulty A (true) or B for each player, colour (true) or black and white.</summary>
    public bool LeftA, RightA, Colour = true;

    // input of the frame
    public byte Pad0, Pad1;
    public readonly byte[] Paddle = new byte[4];
    public readonly byte[] DrivingPhase = new byte[2];
    public ushort Keys0, Keys1;
    public bool InputRead;

    /// <summary>The first line of the frame shown at the top of the picture, and the candidate that must repeat before it moves.</summary>
    public int ShownTop = 34, TopCandidate = -1, TopVotes;
    /// <summary>Lines of the last frames, kept still for the frame rate.</summary>
    public int StableLines = 262, LinesCandidate = -1, LinesVotes;

    [NonState] uint[] _video = new uint[PictureWidth * 240];

    /// <summary>The picture's width: each of the TIA's 160 pixels is sent twice, so the app shows the line in the width of the
    /// NES's 256 pixels (a 2600 pixel is 1.5 NES pixels wide on the same TV; 1.6 shown).</summary>
    public const int PictureWidth = 320;
    [NonState] int _videoHeight = 228;
    [NonState] float _volume = 1f;
    [NonState] uint _stateSignature;
    [NonState] MemoryStream? _stateBuffer;
    [NonState] MemoryRegion[] _memory = [];
    [NonState] bool _speculating;

    public Atari2600()
    {
        Cpu = new Mos6502(this, Mos6502Variant.Nmos);
    }

    // ---------------------------------------------------------------- loading

    public void Load(LoadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        byte[] img = request.Image;
        if (!Detect2600.PlausibleSize(img.Length)) throw new PlatformContentException($"This is not a 2600 cartridge ({img.Length} bytes).");
        var settings = request.Settings;
        var (scheme, superChip) = Detect2600.Detect(img);
        scheme = Atari2600Platform.SchemeSetting(settings, scheme, ref superChip);
        byte[] rom = img;
        if (rom.Length < 2048)
        {
            // small images (512 bytes, 1 KB) repeat through the 2 KB window
            rom = new byte[2048];
            for (int i = 0; i < 2048; i++) rom[i] = img[i % img.Length];
        }
        int need = scheme switch
        {
            Scheme2600.Dpc => 0x2800, Scheme2600.E0 or Scheme2600.F8 or Scheme2600.FE or Scheme2600.UA or Scheme2600.E0840 => 0x2000,
            Scheme2600.E7 => 0x2000, Scheme2600.F6 => 0x4000, Scheme2600.AR => Cart2600.ArLoadSize, Scheme2600.FA => 0x3000, Scheme2600.F4 => 0x8000, _ => 0x800,
        };
        if (rom.Length < need) throw new PlatformContentException($"The cartridge type {scheme} needs at least {need / 1024} KB; this image has {rom.Length} bytes.");
        Cart = Cart2600.Create(rom, scheme, superChip);
        Cart.ArWantedLoad = () => Riot.Ram[0];

        Region = Atari2600Platform.RegionOf(settings, request.FileName);
        Left = Atari2600Platform.ControllerOf(settings, Atari2600Platform.KeyLeft, request.FileName, true);
        Right = Atari2600Platform.ControllerOf(settings, Atari2600Platform.KeyRight, request.FileName, false);
        LeftNow = Left; RightNow = Right;
        LeftA = settings.Get(Atari2600Platform.KeyLeftDifficulty) == "a";
        RightA = settings.Get(Atari2600Platform.KeyRightDifficulty) == "a";
        Colour = settings.Get(Atari2600Platform.KeyColour) != "bw";
        SettingsChanged(settings);
        PowerOn();
        _stateSignature = 0;
        _stateSignature = StateSnapshot.LayoutSignature(this, []);
        BuildMemory();
    }

    public void SettingsChanged(ISettingsView settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _volume = settings.GetInt(Atari2600Platform.KeyVolume) / 100f;
    }

    public void PowerOn()
    {
        Tia.PowerOn();
        Riot.PowerOn();
        Cart.PowerOn();
        DataBus = 0;
        FrameCount = 0;
        Pad0 = Pad1 = 0;
        Array.Fill(Paddle, (byte)128);
        Array.Clear(DrivingPhase);
        Keys0 = Keys1 = 0;
        Extra = 0;
        Array.Clear(PaddleGiven);
        Array.Clear(DrivingTurn); Array.Clear(BallX); Array.Clear(BallY); Array.Clear(BallDx); Array.Clear(BallDy);
        Array.Fill(BallRight, true); Array.Fill(BallDown, true);
        InputRead = false;
        ShownTop = Region == Region2600.Ntsc ? 34 : 40;
        TopCandidate = -1;
        TopVotes = 0;
        StableLines = Region == Region2600.Ntsc ? 262 : 312;
        LinesCandidate = -1;
        LinesVotes = 0;
        Cpu.PowerOn();
        ApplySwitches(false, false);
    }

    /// <summary>The 2600 has no reset line on its CPU: the Reset switch is read by the game. A "reset" from the app holds the
    /// switch down for the next frame; this is the power-on of the CPU alone, as the hardware's power button does with the
    /// console's RAM keeping its contents.</summary>
    public void Reset()
    {
        Cpu.Reset();
        Cart.PowerOn();
    }

    // ---------------------------------------------------------------- the bus

    void Cycle()
    {
        Tia.Clock(); Tia.Clock(); Tia.Clock();
        Riot.Tick();
        if (Cart.Scheme == Scheme2600.Dpc) Cart.TickDpc();
        Cpu.Rdy = !Tia.WsyncHold;
    }

    public byte Read(ushort address)
    {
        Cycle();
        int a = address & 0x1FFF;
        byte v;
        if ((a & 0x1000) != 0) v = Cart.Read(a, DataBus);
        else if ((a & 0x80) == 0) { v = Tia.Read(a, DataBus); InputRead |= (a & 0x0F) >= 8; }
        else if ((a & 0x200) == 0) v = Riot.Ram[a & 0x7F];
        else
        {
            if ((a & 0x207) == 0x200 && (LeftNow == Controller2600.Trackball || RightNow == Controller2600.Trackball)) TrackballLines(); // Atari2600.Input.cs
            v = Riot.Read(a);
            InputRead |= (a & 7) == 0;
        }
        DataBus = v;
        if (Cart.WatchesBus) Cart.Access(a, v, false);
        Trace?.Invoke(a, v, false);
        return v;
    }

    /// <summary>Every CPU access (address, value, write), for test tools.</summary>
    [NonState] public Action<int, byte, bool>? Trace;

    public void Write(ushort address, byte value)
    {
        Cycle();
        int a = address & 0x1FFF;
        DataBus = value;
        Trace?.Invoke(a, value, true);
        if ((a & 0x1000) != 0) Cart.Write(a, value);
        else if ((a & 0x80) == 0)
        {
            Tia.Write(a, value);
            if (Tia.WsyncHold) Cpu.Rdy = false;
        }
        else if ((a & 0x200) == 0) Riot.Ram[a & 0x7F] = value;
        else
        {
            Riot.Write(a, value);
            if ((a & 6) == 0) UpdateKeypads();
        }
        if (Cart.WatchesBus) Cart.Access(a, value, true);
    }

    /// <summary>Reads without side effects (memory viewer).</summary>
    public byte Peek(int address)
    {
        int a = address & 0x1FFF;
        if ((a & 0x1000) != 0) return Cart.Rom[Cart.Slice[(a & 0xFFF) >> 10] + (a & 0x3FF)];
        if ((a & 0x80) == 0) return 0;
        if ((a & 0x200) == 0) return Riot.Ram[a & 0x7F];
        return (a & 7) switch { 0 => Riot.PortA, 2 => Riot.PortB, 4 => Riot.Timer, _ => 0 };
    }

    // ---------------------------------------------------------------- frames

    public void RunFrame()
    {
        if (Tia.Audio.SampleCount > 2048) Tia.Audio.SampleCount = 0;
        InputRead = false;
        ApplyInput();
        Tia.FrameDone = false;
        // a frame is at most a few hundred lines; a CPU that never ends one is cut after 2 frames' worth of cycles
        long limit = Cpu.Cycles + 76 * 640;
        while (!Tia.FrameDone && Cpu.Cycles < limit) Cpu.Step();
        if (!Tia.FrameDone) Tia.Line = 0;
        FrameCount++;
        TrackFrameShape();
        if (!_speculating) MakePicture();
    }

    /// <summary>Follows the game's line count (for the frame rate) and the top of its visible area (for the picture), changing
    /// either only when the new value has held for a few frames so the picture does not jump.</summary>
    void TrackFrameShape()
    {
        int lines = Tia.LastFrameLines;
        if (lines is >= 200 and <= 400 && lines != StableLines)
        {
            // a new line count counts once it has held for 8 frames (one odd frame while a game loads does not change the rate)
            if (lines == LinesCandidate) { if (++LinesVotes >= 8) { StableLines = lines; LinesCandidate = -1; } }
            else { LinesCandidate = lines; LinesVotes = 1; }
        }
        else LinesCandidate = -1;
        int first = Tia.FirstVisible, last = Tia.LastVisible;
        int height = VideoHeightFor(StableLines);
        int top = ShownTop;
        if (first >= 0 && last >= first)
        {
            int shown = last - first + 1;
            top = shown >= height ? first : first - (height - shown) / 2;
            top = Math.Clamp(top, 0, Tia.MaxLines - height);
        }
        if (Math.Abs(top - ShownTop) <= 1) { TopCandidate = -1; TopVotes = 0; return; }
        if (top == TopCandidate)
        {
            if (++TopVotes >= 3) { ShownTop = top; TopCandidate = -1; TopVotes = 0; }
        }
        else { TopCandidate = top; TopVotes = 1; }
    }

    static int VideoHeightFor(int lines) => lines >= 290 ? 240 : 228;

    void MakePicture()
    {
        int h = VideoHeightFor(StableLines);
        _videoHeight = h;
        uint[] pal = Region switch { Region2600.Pal => AtariPalettes.Pal, Region2600.Secam => AtariPalettes.Secam, _ => AtariPalettes.Ntsc };
        bool mono = !Colour && Region != Region2600.Secam;
        var src = Tia.Finished;
        for (int y = 0; y < h; y++)
        {
            int line = ShownTop + y;
            int d = y * PictureWidth;
            if (line < 0 || line >= Tia.MaxLines) { Array.Clear(_video, d, PictureWidth); continue; }
            int s = line * Tia.Width;
            for (int x = 0; x < Tia.Width; x++)
            {
                byte c = src[s + x];
                _video[d + 2 * x] = _video[d + 2 * x + 1] = pal[mono ? c & 0x0F : c];
            }
        }
    }

    public double FrameRate => (Region == Region2600.Ntsc ? 3579545.0 / 228 : 3546894.0 / 228) / Math.Clamp(StableLines, 200, 400);
    public string RegionName => Region switch { Region2600.Pal => "PAL", Region2600.Secam => "SECAM", _ => "NTSC" };
    public int VideoWidth => PictureWidth;
    public int VideoHeight => _videoHeight;
    public uint[] VideoBuffer => _video;

    // ---------------------------------------------------------------- sound

    public int AudioSampleRate => Region == Region2600.Ntsc ? 31400 : 31100;
    public int AudioChannels => 1;

    public int ReadAudio(Span<float> dest)
    {
        var a = Tia.Audio;
        int n = Math.Min(dest.Length, a.SampleCount);
        float k = _volume / 36f;
        for (int i = 0; i < n; i++) dest[i] = a.Samples[i] * k;
        if (n < a.SampleCount) Buffer.BlockCopy(a.Samples, n, a.Samples, 0, a.SampleCount - n);
        a.SampleCount -= n;
        return n;
    }

    public void BeginSpeculation() => _speculating = true;
    public void EndSpeculation() => _speculating = false;

    public void Dispose() { }
}
