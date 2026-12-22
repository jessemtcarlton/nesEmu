using BeamRacer.Sdk;

namespace AtariCore;

// The 7800's joysticks and console switches. Input frame (Atari7800Platform.Layout): bytes 0-1 / 2-3 = the left / right
// joystick (Up, Down, Left, Right, Left button, Right button, Select, Reset, Pause: the console's switches pressed from
// either pad). A joystick in two-button mode (the game drives SWCHB bit 2 / 4 low) reads its buttons on INPT0 / INPT1 (left
// pad) and INPT2 / INPT3 (right pad), high while pressed; in one-button mode either button is the 2600 fire button on INPT4 / 5.
public sealed partial class Atari7800
{
    const int BitUp = 1, BitDown = 2, BitLeft = 4, BitRight = 8, BitB1 = 16, BitB2 = 32, BitSelect = 64, BitReset = 128, BitPause = 256;
    public int Buttons0, Buttons1;

    public void SetInput(ReadOnlySpan<byte> frame)
    {
        Buttons0 = frame[0] | frame[1] << 8;
        Buttons1 = frame[2] | frame[3] << 8;
    }

    public bool LagFrame => !InputRead;

    void ApplyInput()
    {
        int a = 0xFF;
        if ((Buttons0 & BitRight) != 0) a &= ~0x80;
        if ((Buttons0 & BitLeft) != 0) a &= ~0x40;
        if ((Buttons0 & BitDown) != 0) a &= ~0x20;
        if ((Buttons0 & BitUp) != 0) a &= ~0x10;
        if ((Buttons1 & BitRight) != 0) a &= ~0x08;
        if ((Buttons1 & BitLeft) != 0) a &= ~0x04;
        if ((Buttons1 & BitDown) != 0) a &= ~0x02;
        if ((Buttons1 & BitUp) != 0) a &= ~0x01;
        Riot.InputA = (byte)a;
        int both = Buttons0 | Buttons1;
        Riot.InputB = (byte)(((both & BitReset) != 0 ? 0 : 1) | ((both & BitSelect) != 0 ? 0 : 2) | ((both & BitPause) != 0 ? 0 : 8)
            | (LeftA ? 0x40 : 0) | (RightA ? 0x80 : 0) | 0x34);
        UpdateButtons();
    }

    /// <summary>The buttons as the TIA reads them, by each joystick's mode.</summary>
    void UpdateButtons()
    {
        bool twoLeft = (Riot.Ddrb & 0x04) != 0 && (Riot.Orb & 0x04) == 0;
        bool twoRight = (Riot.Ddrb & 0x10) != 0 && (Riot.Orb & 0x10) == 0;
        Tia.InptLow[0] = (Buttons0 & BitB2) == 0;
        Tia.InptLow[1] = (Buttons0 & BitB1) == 0;
        Tia.InptLow[2] = (Buttons1 & BitB2) == 0;
        Tia.InptLow[3] = (Buttons1 & BitB1) == 0;
        Tia.Fire0 = !twoLeft && (Buttons0 & (BitB1 | BitB2)) != 0;
        Tia.Fire1 = !twoRight && (Buttons1 & (BitB1 | BitB2)) != 0;
        Tia.UpdateLatches();
    }

    // ---------------------------------------------------------------- states, memory

    public int StateVersion => 1;

    public void SaveState(Stream output) => StateIo.Save(this, _stateSignature, output, ref _stateBuffer);

    public void LoadState(ReadOnlySpan<byte> data, int version)
    {
        if (version != StateVersion) throw new InvalidDataException($"Unknown 7800 state version {version}.");
        StateIo.Load(this, _stateSignature, data, () =>
            LineClock is >= 0 and < LineClocks + 512 && Line is >= 0 and < 320 && Cart.IsConsistent()
            && Riot.Interval is 1 or 8 or 64 or 1024 && Riot.Prescale >= 0 && Riot.Prescale < Riot.Interval
            && Maria.ZoneOffset is >= 0 and < 16 && Tia.Audio.Divider[0] < 64 && Tia.Audio.Divider[1] < 64
            && Tia.Audio.Div3[0] < 3 && Tia.Audio.Div3[1] < 3 && Tia.Audio.Div31[0] < 31 && Tia.Audio.Div31[1] < 31
            && Pokey.Counter.All(c => c >= 0 && c <= 0x10008) && Pokey.Base64 is >= 0 and < 28 && Pokey.Base15 is >= 0 and < 114, "7800");
    }

    public byte[]? SaveRam => null;

    public IReadOnlyList<MemoryRegion> Memory => _memory;

    void BuildMemory()
    {
        var list = new List<MemoryRegion>
        {
            new("bus", MemoryRegionKind.Bus, 0x10000, Peek, (a, v) => { if (a is >= 0x1800 and < 0x2800) Ram[a - 0x1800] = v; }),
            MemoryRegion.OfArray("ram", MemoryRegionKind.WorkRam, Ram, 0x1800, searchable: true),
            // RetroAchievements' 7800 map: 0000h-FFFFh as the CPU sees it; the RAM is where the game's variables are
            new("achievements", MemoryRegionKind.Achievements, 0x10000, Peek, (a, v) => { if (a is >= 0x1800 and < 0x2800) Ram[a - 0x1800] = v; }),
        };
        if (Cart.Ram.Length > 0) list.Add(MemoryRegion.OfArray("cartram", MemoryRegionKind.WorkRam, Cart.Ram, 0x4000, searchable: true));
        _memory = [.. list];
    }

    public void ToggleLeftDifficulty() => LeftA = !LeftA;
    public void ToggleRightDifficulty() => RightA = !RightA;
}
