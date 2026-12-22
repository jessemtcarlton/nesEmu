using BeamRacer.Sdk;
using NesCore;

namespace AtariCore;

/// <summary>
/// The Atari 5200 SuperSystem (the Altirra Hardware Reference Manual's chapter 13): 16 KB of RAM at 0000h, the cartridge at
/// 4000h-BFFFh, GTIA at C000h, ANTIC at D400h, POKEY at E800h, the 2 KB firmware at F800h. No PIA: the controllers' analog
/// sticks are POKEY's paddle inputs (even = horizontal, odd = vertical; CONSOL bit 2 powers them), the bottom buttons GTIA's
/// triggers, the keypads and the top buttons POKEY's keyboard scan, one controller at a time as CONSOL bits 0-1 select.
/// </summary>
public sealed partial class Atari5200 : AnticMachine, IPlatformCore
{
    public readonly byte[] Ram = new byte[0x4000];
    public Cart5200 Cart = Cart5200.Create(new byte[0x2000]);
    [NonState] byte[] _rom = Bios5200.Image;
    [NonState] bool _builtIn = true;
    [NonState] uint _stateSignature;
    [NonState] MemoryStream? _stateBuffer;
    [NonState] MemoryRegion[] _memory = [];

    public void Load(LoadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var s = request.Settings;
        Cart = Cart5200.Create(request.Image, s.Get(Atari5200Platform.KeyLayout));
        Pal = s.Get(Atari5200Platform.KeyRegion) switch { "pal" => true, "ntsc" => false, _ => Atari2600Platform.NameSaysPal(request.FileName) };
        _builtIn = request.Bios is not { Length: 0x800 };
        _rom = _builtIn ? Bios5200.Image : request.Bios!;
        SettingsChanged(s);
        PowerOn();
        _stateSignature = 0;
        _stateSignature = StateSnapshot.LayoutSignature(this, []);
        BuildMemory();
    }

    public void SettingsChanged(ISettingsView settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Volume = settings.GetInt(Atari5200Platform.KeyVolume) / 100f;
    }

    public void PowerOn()
    {
        Array.Clear(Ram);
        Cart.PowerOn();
        PowerOnChips();
        ResetInput();
        Cpu.PowerOn();
    }

    /// <summary>The console's Reset is a keypad key the game reads; the app's reset restarts the CPU (RAM kept, as the
    /// 5200's reset line does).</summary>
    public void Reset()
    {
        Antic.Reset();
        Cart.PowerOn();
        Cpu.Reset();
    }

    // ---------------------------------------------------------------- the bus

    protected override byte ReadBus(int a)
    {
        if (a < 0x4000) return Ram[a];
        if (a < 0xC000) return Cart.Read(a);
        if (a < 0xD000)
        {
            int r = a & 0x1F;
            if (r is >= 0x10 and < 0x14) InputRead = true;
            return Gtia.Read(r);
        }
        if (a is >= 0xD400 and < 0xD500) return ReadAntic(a);
        if (a is >= 0xE800 and < 0xF000)
        {
            int r = a & 0x0F;
            if (r is < 9 or 0x0F) InputRead = true;
            return Pokey.Read(r);
        }
        if (a >= 0xF800) return _rom[a - 0xF800];
        return DataBus;
    }

    public override byte PeekBus(int a)
    {
        if (a < 0x4000) return Ram[a];
        if (a < 0xC000) return Cart.Peek(a);
        if (a >= 0xF800) return _rom[a - 0xF800];
        return 0xFF;
    }

    protected override void WriteBus(int a, byte v)
    {
        if (a < 0x4000) { Ram[a] = v; return; }
        if (a < 0xC000) { Cart.Write(a); return; }
        if (a < 0xD000) { WriteGtia(a, v); if ((a & 0x1F) == 0x1F) UpdatePots(); return; }
        if (a is >= 0xD400 and < 0xD500) { WriteAntic(a, v); return; }
        if (a is >= 0xE800 and < 0xF000) Pokey.Write(a & 0x0F, v);
    }

    // ---------------------------------------------------------------- the built-in firmware

    protected override bool Trap()
    {
        if (!_builtIn || Cpu.PC < 0xFC00) return false;
        switch (Cpu.PC)
        {
            case Bios5200.ColdStart: ColdStart(); return true;
            case Bios5200.IrqDispatch: DispatchIrq(); return true;
            case Bios5200.Keypad: KeypadIrq(); return true;
            case Bios5200.SystemVbi: VerticalBlank(true); return true;
            case Bios5200.SystemVbiPushed: VerticalBlank(false); return true;
            default: return false;
        }
    }

    void Spend(int cycles)
    {
        for (int i = 0; i < cycles; i++) Tick();
    }

    void ColdStart()
    {
        Cpu.S = 0xFF;
        Cpu.P = Mos6502Core.Mos6502.FlagU | Mos6502Core.Mos6502.FlagI;
        if (Cart.Peek(0xBFFD) == 0xFF) { Cpu.Jump(Word(0xBFFE)); return; }
        Array.Clear(Ram);
        for (int r = 0; r < 0x20; r++) Gtia.Write(r, 0);
        for (int r = 0; r < 0x10; r++) if (r != 0x0A) Antic.Write(r, 0);
        for (int r = 0; r < 0x10; r++) Pokey.Write(r, 0);
        for (int i = 0; i < 12; i++) Ram[0x200 + i] = _rom[Bios5200.VectorTable - 0xF800 + i];
        for (int i = 12; i < 0x1C; i += 2) { Ram[0x200 + i] = Bios5200.Exit & 0xFF; Ram[0x201 + i] = Bios5200.Exit >> 8; }
        // page zero as the original leaves it after its title screen (observed)
        Ram[0x02] = 0xFF;
        Ram[0x06] = 0x20; // SDLSTL / SDLSTH = 2000h
        Ram[0x07] = 0x22; // SDMCTL
        Ram[0x08] = 0x1D; // PCOLR0
        Ram[0x0D] = 0x0F; // COLOR1
        for (int i = 0x11; i <= 0x18; i++) Ram[i] = 0xE4; // PADDL0-7: the sticks unpowered
        Antic.Write(2, 0x00);
        Antic.Write(3, 0x20);
        Antic.Write(0, 0x22);
        Antic.Write(9, 0xF8); // CHBASE at the firmware's font, as the title screen leaves it (unverified: not read back)
        Pokey.Write(0x0F, 0x02); // keyboard scan on, debounce off
        UpdatePots();
        Antic.Write(0x0E, 0xC0); // VBI and DLIs
        Spend(2000);
        Cpu.Jump(Word(0xBFFE));
    }

    void DispatchIrq()
    {
        Push(Cpu.A);
        int pending = ~Pokey.Irqst & Pokey.Irqen & 0xFF;
        Spend(12);
        if ((pending & 0x80) != 0)
        {
            AnswerIrq(0x80);
            Cpu.Jump(Word(0x20C));
            return;
        }
        Push(Cpu.X);
        Push(Cpu.Y);
        ReadOnlySpan<(int bit, int vector)> order =
            [(0x40, 0x208), (0x20, 0x210), (0x10, 0x212), (0x08, 0x214), (0x01, 0x216), (0x02, 0x218), (0x04, 0x21A)];
        Spend(12);
        foreach (var (bit, vector) in order)
        {
            if ((pending & bit) == 0) continue;
            AnswerIrq(bit);
            Cpu.Jump(Word(vector));
            return;
        }
        // nothing from POKEY: a BRK (the B flag of the pushed status), else back
        if ((PeekBus(0x100 | (byte)(Cpu.S + 4)) & Mos6502Core.Mos6502.FlagB) != 0) { Cpu.Jump(Word(0x20E)); return; }
        Cpu.Jump(Bios5200.Exit);
    }

    void AnswerIrq(int bit)
    {
        Pokey.Write(0x0E, (byte)~bit);
        Pokey.Write(0x0E, Ram[0x00]);
    }

    /// <summary>The key numbers games' VKEYPD routines get, by KBCODE bits 1-4.</summary>
    static readonly byte[] KeyNumbers = [0xFF, 0x0B, 0x00, 0x0A, 0x0E, 0x09, 0x08, 0x07, 0x0D, 0x06, 0x05, 0x04, 0x0C, 0x03, 0x02, 0x01];

    void KeypadIrq()
    {
        Cpu.A = KeyNumbers[Pokey.Kbcode >> 1 & 0x0F];
        Spend(10);
        Cpu.Jump(Word(0x20A));
    }

    void VerticalBlank(bool push)
    {
        if (push)
        {
            Push(Cpu.A);
            Push(Cpu.X);
            Push(Cpu.Y);
        }
        if (++Ram[0x02] == 0)
        {
            Ram[0x01]++;
            if (Ram[0x04] < 0xFE) Ram[0x04]++;
        }
        if (Ram[0x03] == 0)
        {
            Antic.Write(3, Ram[0x06]);
            Antic.Write(2, Ram[0x05]);
            Antic.Write(0, Ram[0x07]);
            for (int i = 8; i >= 0; i--) Gtia.Write(0x12 + i, Ram[0x08 + i]);
            for (int i = 7; i >= 0; i--) Ram[0x11 + i] = Pokey.Read(i);
            Pokey.Write(0x0B, 0);
        }
        Spend(80);
        Cpu.Jump(Word(0x204));
    }
}
