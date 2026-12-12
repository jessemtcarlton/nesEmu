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
        7 => new Mapper007(nes, cart),
        9 => new Mapper009(nes, cart, false),
        10 => new Mapper009(nes, cart, true),
        28 => new Mapper028(nes, cart),
        11 => new Mapper011(nes, cart),
        34 => new Mapper034(nes, cart),
        66 => new Mapper066(nes, cart),
        71 => new Mapper071(nes, cart),
        206 => new Mapper206(nes, cart),
        _ => null,
    };
}
