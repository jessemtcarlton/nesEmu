using NesCore;
using NesCore.Systems;

namespace MdCore;

// The Mega Drive's side of the 32X: with a 32X cartridge the add-on is attached (Mars). Its windows on the 68000's bus, as the
// 32X Hardware Manual's memory map gives them: the 256-byte vector ROM at 000000h while the adapter is on and RV is 0 (the
// cartridge stays readable above it), the frame buffer at 840000h and its overwrite image at 860000h, the cartridge's first
// 512 KB at 880000h and the bank of A15104h at 900000h (both read like the cartridge, battery RAM included), the registers at
// A15100h-A153FFh and "MARS" at A130ECh (docs/cleanroom/32X.md).
public sealed partial class Md
{
    /// <summary>68000 master clocks between the SH-2s' catch-ups (a quarter of a line).</summary>
    const int MarsSlice = MdVdp.LineClocks / 4;

    /// <summary>The 32X, when the cartridge is a 32X game.</summary>
    public Mars? Mars { get; private set; }

    /// <summary>The 32X boot ROMs for the next 32X game (null = the built-in programs).</summary>
    [NonState] public MarsBios? MarsBiosOverride;

    [NonState] readonly bool[] _marsBackdrop = new bool[320];

    /// <summary>Diagnostics: called for each 68000 access to the 32X's registers (write?, address, value).</summary>
    [NonState] public Action<bool, uint, ushort>? MarsTrace;

    void SetupMars(bool is32x, string? romPath)
    {
        if (!is32x)
        {
            Mars = null;
            Vdp.Backdrop = null;
            LayerView = _view; // the layer switches without the 32X's (Md.View.cs)
            return;
        }
        Mars ??= new Mars(this);
        Mars.UseBios(MarsBiosOverride ?? MarsBiosFile.ForGame(romPath));
        Vdp.Backdrop = _marsBackdrop;
        LayerView = _view;
    }

    // ---------------------------------------------------------------- BIOS identity (IBiosCore)

    /// <summary>0 = the built-in 32X boot programs, else the CRC32 of the user's three files; null for a Mega Drive game.</summary>
    public uint? BiosId => Cart == null ? null : Mcd != null ? Mcd.Bios.Id : Mars == null ? null : Mars.Bios.Id;

    public bool UseBios(uint id)
    {
        if (Mcd != null)
        {
            if (Mcd.Bios.Id == id) return true;
            if (id == BiosIds.BuiltIn) { Mcd.UseBios(McdBios.BuiltIn); return true; }
            if (McdBiosFile.Find(null, Japanese ? MdRegion.Japan : Pal ? MdRegion.Europe : MdRegion.Usa) is { } c && c.Id == id) { Mcd.UseBios(c); return true; }
            return false;
        }
        if (Mars == null) return false;
        if (Mars.Bios.Id == id) return true;
        if (id == BiosIds.BuiltIn) { Mars.UseBios(MarsBios.BuiltIn); return true; }
        if (MarsBiosFile.Find(null) is { } b && b.Id == id) { Mars.UseBios(b); return true; }
        return false;
    }

    /// <summary>The cartridge image (the SH-2s read it at 02000000h).</summary>
    internal byte[] Rom => _rom;

    /// <summary>Master clock now (the 68000's time).</summary>
    internal long NowMaster => Now;

    bool MarsVectors => Mars != null && Mars.AdapterOn && !Mars.RomVisible;

    ushort MarsVector16(uint a)
    {
        if ((a & 0xFC) == 0x70) return Mars!.HintVector16(a);
        var v = Mars!.Bios.Vectors;
        int o = (int)(a & 0xFE);
        return (ushort)(v[o] << 8 | v[o + 1]);
    }

    /// <summary>A 68000 write below 100h while the vector ROM is mapped: only the H interrupt vector at 70h takes it.</summary>
    bool WriteMarsVector(uint a, ushort v, int byteMask)
    {
        if (a >= 0x100 || !MarsVectors) return false;
        if ((a & 0xFC) == 0x70) Mars!.WriteHintVector(a, v, byteMask);
        return true;
    }

    static bool IsMarsRegister(uint a) => a >= 0xA15100 || (a >= 0xA130EC && a < 0xA130F0);

    ushort ReadMarsRegister(uint a)
    {
        if (a < 0xA130F0) return (a & 2) == 0 ? (ushort)0x4D41 : (ushort)0x5253; // "MARS"
        ushort v = Mars!.Read68k(a, Now);
        MarsTrace?.Invoke(false, a, v);
        return v;
    }

    ushort ReadMarsWindow16(uint a)
    {
        if (a < 0x880000) return Mars!.ReadFb68k(a, Now);
        if (a < 0x900000) return ReadCart16(a - 0x880000);
        return ReadCart16((uint)(Mars!.Bank << 20) | (a & 0xFFFFE));
    }

    void WriteMarsWindow(uint a, ushort v, int byteMask)
    {
        if (a < 0x880000) { Mars!.WriteFb68k(a, v, byteMask, Now); return; }
        uint c = a < 0x900000 ? a - 0x880000 : (uint)(Mars!.Bank << 20) | (a & 0xFFFFF);
        if (byteMask == 3) WriteCart16(c, v);
        else WriteCart8(byteMask == 2 ? c : c | 1, byteMask == 2 ? (byte)(v >> 8) : (byte)v);
    }

    /// <summary>The 32X's VBLK and HBLK flags at master clock <paramref name="now"/>.</summary>
    internal void MarsBlanks(long now, out bool vblank, out bool hblank)
    {
        vblank = Vdp.InVblank;
        long h = now - _lineStart;
        hblank = h < MdVdp.ActiveStart || h >= MdVdp.ActiveStart + 2560;
    }
}
