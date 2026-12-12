namespace NesCore;

public enum MirrorMode { Horizontal, Vertical, SingleScreenA, SingleScreenB, FourScreen }

/// <summary>iNES / NES 2.0 cartridge image.</summary>
public sealed class Cartridge
{
    public byte[] Prg = Array.Empty<byte>();
    public byte[] Chr = Array.Empty<byte>();
    public bool ChrIsRam;
    public int MapperNumber;
    public int SubMapper;
    public MirrorMode Mirroring;
    public bool HasBattery;
    public int PrgRamSize = 0x2000;
    public bool IsNes20;
    public string Path = "";
    public Mapper Mapper { get; private set; } = null!;

    public static Cartridge Load(Nes nes, string path)
    {
        var c = FromBytes(nes, File.ReadAllBytes(path));
        c.Path = path;
        return c;
    }

    public static Cartridge FromBytes(Nes nes, byte[] data)
    {
        if (data.Length < 16 || data[0] != 'N' || data[1] != 'E' || data[2] != 'S' || data[3] != 0x1A)
            throw new InvalidDataException("Not an iNES file");

        var c = new Cartridge();
        byte f6 = data[6], f7 = data[7];
        c.IsNes20 = (f7 & 0x0C) == 0x08;

        int prgSize, chrSize;
        if (c.IsNes20)
        {
            int prgMsb = data[9] & 0x0F, chrMsb = data[9] >> 4;
            prgSize = prgMsb == 0x0F ? ExpSize(data[4]) : ((prgMsb << 8) | data[4]) * 0x4000;
            chrSize = chrMsb == 0x0F ? ExpSize(data[5]) : ((chrMsb << 8) | data[5]) * 0x2000;
            c.MapperNumber = (f6 >> 4) | (f7 & 0xF0) | ((data[8] & 0x0F) << 8);
            c.SubMapper = data[8] >> 4;
            int prgRamShift = data[10] & 0x0F, prgNvShift = data[10] >> 4;
            int ram = (prgRamShift > 0 ? 64 << prgRamShift : 0) + (prgNvShift > 0 ? 64 << prgNvShift : 0);
            c.PrgRamSize = Math.Max(ram, 0x2000);
        }
        else
        {
            prgSize = data[4] * 0x4000;
            chrSize = data[5] * 0x2000;
            // Old dumps sometimes have garbage ("DiskDude!") in bytes 7-15
            bool dirty = data[12] != 0 || data[13] != 0 || data[14] != 0 || data[15] != 0;
            c.MapperNumber = (f6 >> 4) | (dirty ? 0 : (f7 & 0xF0));
        }

        c.HasBattery = (f6 & 0x02) != 0;
        c.Mirroring = (f6 & 0x08) != 0 ? MirrorMode.FourScreen : (f6 & 0x01) != 0 ? MirrorMode.Vertical : MirrorMode.Horizontal;

        int offset = 16 + ((f6 & 0x04) != 0 ? 512 : 0);
        prgSize = Math.Min(prgSize, Math.Max(0, data.Length - offset));
        c.Prg = new byte[prgSize];
        Array.Copy(data, offset, c.Prg, 0, prgSize);
        offset += prgSize;

        if (chrSize == 0)
        {
            c.ChrIsRam = true;
            int chrRam = 0x2000;
            if (c.IsNes20)
            {
                int shift = data[11] & 0x0F;
                if (shift > 0) chrRam = 64 << shift;
            }
            c.Chr = new byte[chrRam];
        }
        else
        {
            c.Chr = new byte[chrSize];
            Array.Copy(data, offset, c.Chr, 0, Math.Min(chrSize, Math.Max(0, data.Length - offset)));
        }

        c.Mapper = Mapper.Create(nes, c);
        return c;
    }

    static int ExpSize(byte b) => (1 << (b >> 2)) * ((b & 3) * 2 + 1);
}
