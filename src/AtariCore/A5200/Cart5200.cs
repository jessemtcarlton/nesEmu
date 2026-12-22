namespace AtariCore;

/// <summary>How a 5200 cartridge's ROM fills the 32 KB window at 4000h-BFFFh.</summary>
public enum Layout5200
{
    /// <summary>The image repeated through the window (4, 8, 16 and 32 KB in one chip).</summary>
    Mirrored,
    /// <summary>16 KB in two 8 KB chips: the first at 4000h and 6000h, the second at 8000h and A000h (the code runs at
    /// 6000h-9FFFh).</summary>
    TwoChip,
    /// <summary>The 40 KB bank-switched board (Bounty Bob Strikes Back): the image's first 8 KB fixed at 8000h-BFFFh (twice),
    /// 4000h-4FFFh one of the four 4 KB banks that follow (chosen by an access to 4FF6h-4FF9h), 5000h-5FFFh one of the last four
    /// (5FF6h-5FF9h). Which 8 KB is the fixed one comes from where each part's code jumps; the bank registers are
    /// (unverified) the ones the 8-bit computers' version of the board uses.</summary>
    BountyBob,
}

/// <summary>A 5200 cartridge (the cartridge port as the Altirra Hardware Reference Manual's 5200 chapter describes it: a
/// dedicated 32 KB window, no control region). The layout comes from the size, and for 16 KB images from where the code's near
/// references fit (the two-chip boards' code runs at 6000h-9FFFh); the setting can override it.</summary>
public sealed class Cart5200
{
    [NesCore.NonState] public byte[] Rom = [];
    [NesCore.NonState] public Layout5200 Layout;
    public int Bank0, Bank1;

    public static Cart5200 Create(byte[] image, string layout = "auto")
    {
        if (image.Length == 0 || image.Length > 64 * 1024) throw new BeamRacer.Sdk.PlatformContentException("This is not a 5200 cartridge image (size).");
        var c = new Cart5200 { Rom = image };
        c.Layout = layout switch
        {
            "mirrored" => Layout5200.Mirrored,
            "twochip" when image.Length == 0x4000 => Layout5200.TwoChip,
            _ => image.Length == 40 * 1024 ? Layout5200.BountyBob : image.Length == 0x4000 && LooksTwoChip(image) ? Layout5200.TwoChip : Layout5200.Mirrored,
        };
        if (c.Layout == Layout5200.Mirrored && (image.Length & (image.Length - 1)) != 0)
            throw new BeamRacer.Sdk.PlatformContentException("This 5200 cartridge image has an unknown size.");
        return c;
    }

    /// <summary>Which layout the code was written for: the absolute JMP / JSR / LDA operands that point close to their own
    /// instruction (loops, nearby calls and tables) are counted under each layout; the two-chip boards' code runs at
    /// 6000h-9FFFh, so its near references only fit there.</summary>
    public static bool LooksTwoChip(byte[] rom)
    {
        int mirrored = 0, two = 0;
        for (int i = 0; i + 2 < rom.Length; i++)
        {
            if (rom[i] is not (0x4C or 0x20 or 0xAD or 0xBD or 0xB9)) continue;
            int t = rom[i + 1] | rom[i + 2] << 8;
            if (Near(t, 0x4000 + i) || Near(t, 0x8000 + i)) mirrored++;
            int a0 = i < 0x2000 ? 0x4000 + i : 0x6000 + i, a1 = a0 + 0x2000;
            if (Near(t, a0) || Near(t, a1)) two++;
        }
        return two * 2 > mirrored * 3;
    }

    static bool Near(int target, int at) => Math.Abs(target - at) <= 200;

    public void PowerOn() { Bank0 = 0; Bank1 = 0; }

    public byte Read(int a)
    {
        switch (Layout)
        {
            case Layout5200.TwoChip:
                return Rom[(a >= 0x8000 ? 0x2000 : 0) + (a & 0x1FFF)];
            case Layout5200.BountyBob:
                if (a < 0x5000)
                {
                    if (a is >= 0x4FF6 and <= 0x4FF9) Bank0 = a - 0x4FF6;
                    return Rom[0x2000 + Bank0 * 0x1000 + (a & 0xFFF)];
                }
                if (a < 0x6000)
                {
                    if (a is >= 0x5FF6 and <= 0x5FF9) Bank1 = a - 0x5FF6;
                    return Rom[0x6000 + Bank1 * 0x1000 + (a & 0xFFF)];
                }
                if (a < 0x8000) return 0xFF;
                return Rom[a & 0x1FFF];
            default:
                return Rom[(a - 0x4000) & (Rom.Length - 1)];
        }
    }

    public byte Peek(int a) => Layout switch
    {
        Layout5200.BountyBob => a < 0x5000 ? Rom[0x2000 + Bank0 * 0x1000 + (a & 0xFFF)] : a < 0x6000 ? Rom[0x6000 + Bank1 * 0x1000 + (a & 0xFFF)]
            : a < 0x8000 ? (byte)0xFF : Rom[a & 0x1FFF],
        Layout5200.TwoChip => Rom[(a >= 0x8000 ? 0x2000 : 0) + (a & 0x1FFF)],
        _ => Rom[(a - 0x4000) & (Rom.Length - 1)],
    };

    /// <summary>Writes reach the Bounty Bob board's bank registers too.</summary>
    public void Write(int a)
    {
        if (Layout != Layout5200.BountyBob) return;
        if (a is >= 0x4FF6 and <= 0x4FF9) Bank0 = a - 0x4FF6;
        else if (a is >= 0x5FF6 and <= 0x5FF9) Bank1 = a - 0x5FF6;
    }

    public bool IsConsistent() => Bank0 is >= 0 and < 4 && Bank1 is >= 0 and < 4;
}
