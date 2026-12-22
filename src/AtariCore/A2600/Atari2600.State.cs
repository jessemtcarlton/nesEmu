using BeamRacer.Sdk;

namespace AtariCore;

// Save states (the whole object graph through NesCore's walker, behind the layout's signature), battery RAM (none on the 2600)
// and the memory spaces.
public sealed partial class Atari2600
{
    public int StateVersion => 1;

    public void SaveState(Stream output) => StateIo.Save(this, _stateSignature, output, ref _stateBuffer);

    public void LoadState(ReadOnlySpan<byte> data, int version)
    {
        if (version != StateVersion) throw new InvalidDataException($"Unknown 2600 state version {version}.");
        StateIo.Load(this, _stateSignature, data, StateIsConsistent, "2600");
    }

    bool StateIsConsistent() =>
        Tia.Hc is >= 0 and < Tia.LineClocks && Tia.Line is >= 0 and < Tia.MaxLines + 80
        && Tia.CntP0 is >= 0 and < 160 && Tia.CntP1 is >= 0 and < 160 && Tia.CntM0 is >= 0 and < 160
        && Tia.CntM1 is >= 0 and < 160 && Tia.CntBl is >= 0 and < 160
        && Riot.Interval is 1 or 8 or 64 or 1024 && Riot.Prescale >= 0 && Riot.Prescale < Riot.Interval
        && Cart.IsConsistent() && Enum.IsDefined(Region) && Enum.IsDefined(Left) && Enum.IsDefined(Right)
        && ShownTop is >= 0 and <= Tia.MaxLines && StableLines is >= 100 and <= 1000
        && Tia.Audio.Divider[0] < 64 && Tia.Audio.Divider[1] < 64 && Tia.Audio.Div3[0] < 3 && Tia.Audio.Div3[1] < 3
        && Tia.Audio.Div31[0] < 31 && Tia.Audio.Div31[1] < 31;

    public byte[]? SaveRam => null;

    public IReadOnlyList<MemoryRegion> Memory => _memory;

    void BuildMemory()
    {
        var list = new List<MemoryRegion>
        {
            new("bus", MemoryRegionKind.Bus, 0x2000, Peek, (a, v) => { if ((a & 0x1280) == 0x80) Riot.Ram[a & 0x7F] = v; }),
            MemoryRegion.OfArray("ram", MemoryRegionKind.WorkRam, Riot.Ram, 0x80, searchable: true),
            // RetroAchievements' 2600 map: the RIOT's 128 bytes at 0
            MemoryRegion.OfArray("achievements", MemoryRegionKind.Achievements, Riot.Ram),
        };
        if (Cart.Ram.Length > 0) list.Add(MemoryRegion.OfArray("cartram", MemoryRegionKind.WorkRam, Cart.Ram, 0x1000, searchable: true));
        _memory = [.. list];
    }

    // ---------------------------------------------------------------- console switches (commands)

    /// <summary>Flips the colour / black-and-white switch.</summary>
    public void ToggleColour() => Colour = !Colour;
    /// <summary>Flips the left (player 1) difficulty switch between A and B.</summary>
    public void ToggleLeftDifficulty() => LeftA = !LeftA;
    /// <summary>Flips the right (player 2) difficulty switch between A and B.</summary>
    public void ToggleRightDifficulty() => RightA = !RightA;
}
