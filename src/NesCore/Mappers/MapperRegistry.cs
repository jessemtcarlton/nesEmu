namespace NesCore;

using NesCore.Mappers;

/// <summary>Mapper number -> implementation. The mappers agent owns this file.</summary>
public static class MapperRegistry
{
    public static Mapper? Create(Nes nes, Cartridge cart) => cart.MapperNumber switch
    {
        1 => new Mapper001(nes, cart),
        2 => new Mapper002(nes, cart),
        3 => new Mapper003(nes, cart),
        4 => new Mapper004(nes, cart),
        5 => new Mapper005(nes, cart),
        7 => new Mapper007(nes, cart),
        9 => new Mapper009(nes, cart, false),
        10 => new Mapper009(nes, cart, true),
        28 => new Mapper028(nes, cart),
        11 => new Mapper011(nes, cart),
        34 => new Mapper034(nes, cart),
        66 => new Mapper066(nes, cart),
        71 => new Mapper071(nes, cart),
        16 or 159 => new Mapper016(nes, cart),
        19 => new Mapper019(nes, cart),
        21 or 22 or 23 or 25 => new MapperVrc24(nes, cart),
        24 or 26 => new MapperVrc6(nes, cart),
        65 => new Mapper065(nes, cart),
        68 => new Mapper068(nes, cart),
        69 => new Mapper069(nes, cart),
        73 => new MapperVrc3(nes, cart),
        75 => new MapperVrc1(nes, cart),
        79 or 113 => new Mapper079(nes, cart),
        85 => new MapperVrc7(nes, cart),
        87 or 140 or 184 => new MapperLow6000(nes, cart),
        118 => new Mapper118(nes, cart),
        119 => new Mapper119(nes, cart),
        180 => new Mapper180(nes, cart),
        232 => new Mapper232(nes, cart),
        240 => new Mapper240(nes, cart),
        206 => new Mapper206(nes, cart),
        _ => null,
    };
}
