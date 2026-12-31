using BeamRacer.Sdk;

namespace AtariCore;

// The 5200's controllers. Input frame (Atari5200Platform.Layout): bytes 0-2 / 3-5 = controllers 1 / 2 (Up, Down, Left, Right,
// Bottom button, Top button, Start, Pause, Reset, then the keypad 1-9, *, 0, #), bytes 6-7 / 8-9 = controllers 3 / 4 (the
// same up to keypad 7: the input frame has twelve bytes for the ports). The directions push the analog stick to its edges.
// SDK 1.1's longer frame: bytes 12-13 say what each port holds (the controller or the Trak-Ball, CX-53), bytes 14-25 the
// Trak-Balls' movement. The Trak-Ball reads like the controller's stick, pushed in proportion to how fast the ball rolls (the
// keypad and buttons are the controller's, the port's pad bits): the pot moves from the centre by
// <see cref="BallCountsPerStep"/> per count a frame (the scale is unverified).
public sealed partial class Atari5200
{
    /// <summary>SDK 1.1 frame bytes: the plugs, the Trak-Balls, the frame's end.</summary>
    public const int PlugByte = 12, BallBytes = 14, TailEnd = 26;
    /// <summary>A port's choices.</summary>
    public const int PortController = 0, PortTrackball = 1;
    /// <summary>Pot counts per count of the ball's roll in a frame (unverified).</summary>
    public const int BallCountsPerStep = 12;
    public const int Ports = 4, FrameBytes = 12;
    const int BitUp = 1, BitDown = 2, BitLeft = 4, BitRight = 8, BitBottom = 16, BitTop = 32, BitStart = 64, BitPause = 128, BitReset = 256;
    /// <summary>The stick's position for a direction held (the pots run 0-228; a controller spans at least 160 counts).</summary>
    public const byte StickLow = 6, StickCentre = 114, StickHigh = 222;

    public readonly int[] Buttons = new int[Ports];
    public readonly byte[] StickX = new byte[Ports], StickY = new byte[Ports];
    /// <summary>The keypad code held on the selected controller (-1 none), and lines since it was last reported.</summary>
    public int HeldKey = -1, KeyLines;
    public bool TopHeld;

    /// <summary>KBCODE bits 1-4 by keypad key (1-9, *, 0, #) and for Start, Pause, Reset (the manual's table).</summary>
    static readonly byte[] KeyCodes = [0xF, 0xE, 0xD, 0xB, 0xA, 0x9, 0x7, 0x6, 0x5, 0x3, 0x2, 0x1];

    public void SetInput(ReadOnlySpan<byte> frame)
    {
        for (int p = 0; p < Ports; p++)
        {
            int b = p < 2 ? frame[p * 3] | frame[p * 3 + 1] << 8 | frame[p * 3 + 2] << 16 : frame[2 + p * 2] | frame[3 + p * 2] << 8;
            Buttons[p] = b;
            StickX[p] = (b & BitLeft) != 0 ? StickLow : (b & BitRight) != 0 ? StickHigh : StickCentre;
            StickY[p] = (b & BitUp) != 0 ? StickLow : (b & BitDown) != 0 ? StickHigh : StickCentre;
            int plug = frame.Length > PlugByte + 1 ? frame[PlugByte + p / 2] >> (p % 2 * 4) & 0xF : PortController;
            if (plug != PortTrackball || frame.Length < TailEnd) continue;
            int o = BallBytes + p * 3;
            StickX[p] = BallPot((sbyte)frame[o]);
            StickY[p] = BallPot((sbyte)frame[o + 1]);
            if ((frame[o + 2] & DeviceSpec.Left) != 0) Buttons[p] |= BitBottom;
            if ((frame[o + 2] & DeviceSpec.Right) != 0) Buttons[p] |= BitTop;
        }
    }

    /// <summary>A Trak-Ball axis's pot for a roll of <paramref name="counts"/> this frame.</summary>
    public static byte BallPot(int counts) => (byte)Math.Clamp(StickCentre + counts * BallCountsPerStep, StickLow, StickHigh);

    public bool LagFrame => !InputRead;

    void ResetInput()
    {
        Array.Clear(Buttons);
        Array.Fill(StickX, StickCentre);
        Array.Fill(StickY, StickCentre);
        HeldKey = -1;
        KeyLines = 0;
        TopHeld = false;
    }

    protected override void BeforeFrame()
    {
        for (int p = 0; p < Ports; p++) Gtia.Trigger[p] = (Buttons[p] & BitBottom) != 0;
        UpdatePots();
    }

    /// <summary>The pots follow the sticks while CONSOL bit 2 powers them; unpowered they read 228.</summary>
    void UpdatePots()
    {
        bool on = (Gtia.ConsolOut & 4) != 0;
        for (int p = 0; p < Ports; p++)
        {
            Pokey.Pot[p * 2] = on ? StickX[p] : (byte)228;
            Pokey.Pot[p * 2 + 1] = on ? StickY[p] : (byte)228;
        }
    }

    /// <summary>The keyboard scan, once a line: the selected controller's keypad and top button. With debounce off (the
    /// 5200's way) a held key is reported again every 32 lines, as the manual describes.</summary>
    protected override void OnLine()
    {
        if ((Pokey.Skctl & 2) == 0) { Pokey.KeyHeld = false; Pokey.ShiftHeld = false; HeldKey = -1; return; }
        int b = Buttons[Gtia.ConsolOut & 3];
        int code = -1;
        if ((b & BitStart) != 0) code = 0xC;
        else if ((b & BitPause) != 0) code = 0x8;
        else if ((b & BitReset) != 0) code = 0x4;
        else
            for (int k = 0; k < 12; k++)
                if ((b & 1 << (9 + k)) != 0) { code = KeyCodes[k]; break; }
        bool top = (b & BitTop) != 0;
        if (top && !TopHeld) Pokey.BreakKey();
        TopHeld = top;
        Pokey.ShiftHeld = top;
        if (code < 0) { Pokey.KeyHeld = false; HeldKey = -1; return; }
        bool again = (Pokey.Skctl & 1) == 0 && ++KeyLines >= 32;
        if (code != HeldKey || again)
        {
            KeyLines = 0;
            Pokey.KeyDown((byte)(code << 1 | (top ? 0xC0 : 0)));
        }
        HeldKey = code;
    }

    // ---------------------------------------------------------------- states, memory

    public int StateVersion => 1;

    public void SaveState(Stream output) => StateIo.Save(this, _stateSignature, output, ref _stateBuffer);

    public void LoadState(ReadOnlySpan<byte> data, int version)
    {
        if (version != StateVersion) throw new InvalidDataException($"Unknown 5200 state version {version}.");
        StateIo.Load(this, _stateSignature, data, () =>
            Line >= 0 && Line < Lines && Cycle >= 0 && Cycle < Antic.Cycles && WsyncLine >= 0 && WsyncLine < Lines && Cart.IsConsistent()
            && Antic.Row is >= 0 and < 16 && Antic.LastRow is >= 0 and < 16 && Gtia.RenderedClock is >= 0 and <= Antic.Clocks
            && Pokey.Counter.All(c => c >= 0 && c <= 0x10008) && Pokey.Base64 is >= 0 and < 28 && Pokey.Base15 is >= 0 and < 114, "5200");
    }

    public byte[]? SaveRam => null;

    public IReadOnlyList<MemoryRegion> Memory => _memory;

    void BuildMemory() => _memory =
    [
        new("bus", MemoryRegionKind.Bus, 0x10000, PeekBus, (a, v) => { if (a < 0x4000) Ram[a] = v; }),
        MemoryRegion.OfArray("ram", MemoryRegionKind.WorkRam, Ram, 0, searchable: true),
        // RetroAchievements' 5200 map: the 16 KB of RAM at 0000h
        MemoryRegion.OfArray("achievements", MemoryRegionKind.Achievements, Ram, 0),
    ];

    public void Dispose() { }
}
