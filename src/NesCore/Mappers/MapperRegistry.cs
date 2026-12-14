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
        11 or 144 => new Mapper011(nes, cart),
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
        76 or 88 or 95 or 154 or 206 => new Mapper206(nes, cart),
        15 or 41 or 46 or 58 or 61 or 200 or 201 or 202 or 203 or 204 or 212 or 213 or 225 or 226 or 227 or 228 or 229
            or 230 or 231 or 233 or 235 or 242 => new MapperMulti(nes, cart),
        33 or 48 => new MapperTc0190(nes, cart),
        64 => new Mapper064(nes, cart),
        70 or 72 or 78 or 86 or 89 or 92 or 93 or 94 or 97 or 152 or 185 => new MapperDiscrete(nes, cart),
        77 => new Mapper077(nes, cart),
        80 or 82 or 207 => new MapperTaitoX1(nes, cart),
        96 => new Mapper096(nes, cart),
        99 => new Mapper099(nes, cart),
        13 => new Mapper013(nes, cart),
        47 => new Mapper047(nes, cart),
        90 or 209 or 211 => new MapperJy(nes, cart),
        91 => new Mapper091(nes, cart),
        193 => new Mapper193(nes, cart),
        189 => new Mapper189(nes, cart),
        191 or 192 or 194 => new MapperMmc3ChrRam(nes, cart),
        205 => new Mapper205(nes, cart),
        210 => new Mapper210(nes, cart),
        243 => new Mapper243(nes, cart),
        246 => new Mapper246(nes, cart),
        250 => new Mapper250(nes, cart),
        _ => null,
    };
}
