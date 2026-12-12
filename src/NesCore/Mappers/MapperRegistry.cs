namespace NesCore;

/// <summary>Mapper number -> implementation. The mappers agent owns this file.</summary>
public static class MapperRegistry
{
    public static Mapper? Create(Nes nes, Cartridge cart) => cart.MapperNumber switch
    {
        _ => null,
    };
}
