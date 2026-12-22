using BeamRacer.Sdk;

namespace AtariCore;

// The Lynx's buttons. Input frame (LynxPlatform.Layout): bytes 0-1 = Up, Down, Left, Right, A (outside), B (inside), Option 1,
// Option 2, Pause. The joystick register reads them active high (Suzy JOYSTICK: up 7, down 6, left 5, right 4, option 1 3,
// option 2 2, inside 1, outside 0; SWITCHES bit 0 = Pause).
public sealed partial class Lynx
{
    const int BitUp = 1, BitDown = 2, BitLeft = 4, BitRight = 8, BitA = 16, BitB = 32, BitOpt1 = 64, BitOpt2 = 128, BitPause = 256;

    public void SetInput(ReadOnlySpan<byte> frame) => Buttons = frame[0] | frame[1] << 8;

    public bool LagFrame => !InputRead;

    void ApplyInput()
    {
        int b = Buttons;
        // a rotated game is held on its side: the pad turns with it
        if (Cart.Rotation == 1) b = Turn(b, BitLeft, BitRight, BitDown, BitUp);
        else if (Cart.Rotation == 2) b = Turn(b, BitRight, BitLeft, BitUp, BitDown);
        int j = 0;
        if ((b & BitUp) != 0) j |= 0x80;
        if ((b & BitDown) != 0) j |= 0x40;
        if ((b & BitLeft) != 0) j |= 0x20;
        if ((b & BitRight) != 0) j |= 0x10;
        if ((b & BitOpt1) != 0) j |= 0x08;
        if ((b & BitOpt2) != 0) j |= 0x04;
        if ((b & BitB) != 0) j |= 0x02;
        if ((b & BitA) != 0) j |= 0x01;
        Suzy.Joystick = (byte)j;
        Suzy.Switches = (byte)((b & BitPause) != 0 ? 1 : 0);
    }

    /// <summary>The directions as the game sees them on a Lynx held turned: the screen's up is <paramref name="up"/>.</summary>
    static int Turn(int b, int up, int down, int left, int right)
    {
        int r = b & ~(BitUp | BitDown | BitLeft | BitRight);
        if ((b & BitUp) != 0) r |= up;
        if ((b & BitDown) != 0) r |= down;
        if ((b & BitLeft) != 0) r |= left;
        if ((b & BitRight) != 0) r |= right;
        return r;
    }

    // ---------------------------------------------------------------- states, saves, memory

    public int StateVersion => 1;

    public void SaveState(Stream output) => StateIo.Save(this, _stateSignature, output, ref _stateBuffer);

    public void LoadState(ReadOnlySpan<byte> data, int version)
    {
        if (version != StateVersion) throw new InvalidDataException($"Unknown Lynx state version {version}.");
        StateIo.Load(this, _stateSignature, data, () =>
            TickRemainder is >= 0 and < 16 && AudioPhase is >= 0 and < 32 && DisplayLine >= 0 && Cart.IsConsistent() && Mikey.IsConsistent()
            && Suzy.IsConsistent(), "Lynx");
    }

    public byte[]? SaveRam => Eeprom.Data.Length > 0 ? Eeprom.Data : null;

    public IReadOnlyList<MemoryRegion> Memory => _memory;

    void BuildMemory()
    {
        _memory =
        [
            new MemoryRegion("bus", MemoryRegionKind.Bus, 0x10000, Peek, (a, v) => Ram[a & 0xFFFF] = v),
            MemoryRegion.OfArray("ram", MemoryRegionKind.WorkRam, Ram, 0, searchable: true),
            // RetroAchievements' Lynx map: the 64 KB of RAM
            MemoryRegion.OfArray("achievements", MemoryRegionKind.Achievements, Ram),
        ];
    }
}
