using System.Runtime.InteropServices;

namespace NesCore;

/// <summary>Device plugged into a controller port ($4016 = port 1, $4017 = port 2).</summary>
public enum PortDevice : byte { Controller, Zapper, Arkanoid, PowerPadA, PowerPadB }

/// <summary>Famicom 15-pin expansion port device (reads on D1.. of $4016/$4017). The microphone is always available.
/// Stored in settings, movies and netplay: append new values only.</summary>
public enum ExpansionDevice : byte
{
    None, Famicom4Player, ArkanoidFamicom,
    /// <summary>Family BASIC keyboard with its Data Recorder (<see cref="NesCore.FamilyKeyboard"/>, <see cref="NesCore.FamilyTape"/>).
    /// Its held keys travel in the <see cref="PortInput"/> bytes listed at <see cref="NesCore.FamilyKeyboard.SetKeys"/>.</summary>
    FamilyBasicKeyboard,
    /// <summary>Bandai Hyper Shot (NESdev wiki "Bandai Hyper Shot"): a light gun read like a Zapper on $4017 (D3 light, D4 trigger;
    /// pair it with <see cref="PortDevice.Zapper"/> in port 2) with a controller built in, read on $4016 D1. The built-in
    /// controller's buttons are player 1's; its A never registers (the wiki).</summary>
    HyperShot,
    /// <summary>The Jissen Mahjong controller (<see cref="NesCore.JissenMahjong"/>): 21 buttons read on $4017 D1. Its buttons
    /// travel in the <see cref="PortInput"/> bytes listed at <see cref="NesCore.JissenMahjong.FromInput"/>.</summary>
    JissenMahjong,
    /// <summary>The Family Trainer mat (<see cref="NesCore.FamilyTrainer"/>): the Power Pad's buttons 1-12 from the frame's mat bytes.</summary>
    FamilyTrainer,
    /// <summary>The Oeka Kids tablet (<see cref="NesCore.OekaKids"/>): the pen from the frame's light gun bytes (the aim; the
    /// paddle button = the pen held down, the trigger = the click).</summary>
    OekaKids,
    /// <summary>The Konami Hyper Shot (<see cref="NesCore.KonamiHyperShot"/>): players 1 and 2's B (Run) and A (Jump).</summary>
    KonamiHyperShot,
    /// <summary>The Exciting Boxing punching bag (<see cref="NesCore.ExcitingBoxing"/>): its eight sensors from mat buttons 1-8.</summary>
    ExcitingBoxing,
    /// <summary>The Yonezawa Party Tap (<see cref="NesCore.PartyTap"/>): six buttons from mat buttons 1-6.</summary>
    PartyTap,
    /// <summary>The Coconuts Pachinko controller (<see cref="NesCore.Pachinko"/>): player 1's buttons and the lever from the paddle byte.</summary>
    Pachinko,
}

/// <summary>Which devices are plugged in. A user setting (not part of save states / recordings).</summary>
public struct InputConfig : IEquatable<InputConfig>
{
    public PortDevice Port1, Port2;
    public ExpansionDevice Expansion;
    /// <summary>NES Four Score on both ports (overrides Port1/Port2): P1+P3 on $4016, P2+P4 on $4017.</summary>
    public bool FourScore;

    public readonly bool Equals(InputConfig o) => Port1 == o.Port1 && Port2 == o.Port2 && Expansion == o.Expansion && FourScore == o.FourScore;
    public override readonly bool Equals(object? o) => o is InputConfig c && Equals(c);
    public override readonly int GetHashCode() => HashCode.Combine(Port1, Port2, Expansion, FourScore);
    public static bool operator ==(InputConfig a, InputConfig b) => a.Equals(b);
    public static bool operator !=(InputConfig a, InputConfig b) => !a.Equals(b);
    public override readonly string ToString() => FourScore ? $"FourScore exp={Expansion}" : $"P1={Port1} P2={Port2} exp={Expansion}";

    /// <summary>Number of standard pads that can be driven (2 or 4).</summary>
    public readonly int PlayerCount => FourScore || Expansion == ExpansionDevice.Famicom4Player ? 4 : 2;

    /// <summary>Config suggested by NES 2.0 header byte 15 (default expansion device), or null if unspecified / unsupported.</summary>
    public static InputConfig? FromHeader(byte dev) => dev switch
    {
        0x01 => new InputConfig(),
        0x02 => new InputConfig { FourScore = true },
        0x03 => new InputConfig { Expansion = ExpansionDevice.Famicom4Player },
        0x07 or 0x08 or 0x09 => new InputConfig { Port2 = PortDevice.Zapper },
        0x0B => new InputConfig { Port2 = PortDevice.PowerPadA },
        0x0C => new InputConfig { Port2 = PortDevice.PowerPadB },
        0x0D or 0x0E => new InputConfig { Expansion = ExpansionDevice.FamilyTrainer }, // Family Trainer side A / B
        0x12 => new InputConfig { Expansion = ExpansionDevice.KonamiHyperShot },
        0x13 => new InputConfig { Expansion = ExpansionDevice.Pachinko },
        0x14 => new InputConfig { Expansion = ExpansionDevice.ExcitingBoxing },
        0x16 => new InputConfig { Expansion = ExpansionDevice.PartyTap },
        0x17 => new InputConfig { Expansion = ExpansionDevice.OekaKids },
        0x0A => new InputConfig { Port2 = PortDevice.Zapper, Expansion = ExpansionDevice.HyperShot },
        0x0F => new InputConfig { Port2 = PortDevice.Arkanoid },
        0x10 => new InputConfig { Expansion = ExpansionDevice.ArkanoidFamicom },
        0x15 => new InputConfig { Expansion = ExpansionDevice.JissenMahjong },
        0x20 or 0x23 => new InputConfig { Expansion = ExpansionDevice.FamilyBasicKeyboard }, // Data Recorder alone / keyboard + recorder
        _ => null,
    };
}

/// <summary>
/// Everything the host supplies for ONE emulated frame, for every input device. A plain 12-byte block
/// (<see cref="Size"/>, <see cref="WriteTo"/>/<see cref="ReadFrom"/>) so it can be recorded and replayed (movies / netplay):
/// feed the same sequence to <see cref="Nes.ApplyInput"/> before each <see cref="Nes.RunFrame"/> and emulation is exact.
/// Turbo is expressed as held flags and expanded inside the core from the frame counter, so replays stay deterministic.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct PortInput : IEquatable<PortInput>
{
    public const int Size = 12;
    public const byte FlagTrigger = 1, FlagPaddleButton = 2, FlagMic = 4, FlagZapperAim = 8;
    /// <summary>Soft reset / power cycle before this frame (only set by movie playback; host samplers never set them).</summary>
    public const byte FlagReset = 0x10, FlagPower = 0x20;
    public const byte TurboA = 1, TurboB = 2;

    /// <summary>Raw button bits (Controller.A, B, Select, Start, Up, Down, Left, Right) of players 1-4.</summary>
    public byte Pad1, Pad2, Pad3, Pad4;
    /// <summary>Held turbo buttons, 2 bits per player (bit 2n = Turbo A, bit 2n+1 = Turbo B of player n+1).</summary>
    public byte Turbo;
    /// <summary>Frames per turbo cycle (2 = 30 Hz, 3 = 20 Hz, 4 = 15 Hz, 6 = 10 Hz); 0 = default (4). The first half of each cycle is "pressed".</summary>
    public byte TurboPeriod;
    /// <summary>Zapper aim in NES pixels (x 0-255, y 0-239); only valid when <see cref="FlagZapperAim"/> is set. Trigger = <see cref="FlagTrigger"/>.</summary>
    public byte ZapperX, ZapperY;
    /// <summary>Arkanoid paddle position, 0 = far left .. 255 = far right. Button = <see cref="FlagPaddleButton"/>.</summary>
    public byte Paddle;
    /// <summary>Power Pad: bit n = mat button n+1 (printed numbers 1-12, row-major in a 4-wide, 3-high grid).</summary>
    public ushort PowerPad;
    /// <summary>FlagTrigger | FlagPaddleButton | FlagMic (Famicom player 2 microphone) | FlagZapperAim.</summary>
    public byte Flags;
    /// <summary>The frame's bytes after the first 12 (keyboards; <see cref="InputTail"/>). Not part of <see cref="WriteTo"/>.</summary>
    public InputTail Tail;

    /// <summary>Nothing is set in <see cref="Tail"/>.</summary>
    public readonly bool TailEmpty => ((ReadOnlySpan<byte>)Tail).IndexOfAnyExcept((byte)0) < 0;

    public byte this[int pad]
    {
        readonly get => pad switch { 0 => Pad1, 1 => Pad2, 2 => Pad3, _ => Pad4 };
        set { switch (pad) { case 0: Pad1 = value; break; case 1: Pad2 = value; break; case 2: Pad3 = value; break; default: Pad4 = value; break; } }
    }

    public readonly bool Has(byte flag) => (Flags & flag) != 0;
    public void Set(byte flag, bool on) { if (on) Flags |= flag; else Flags &= (byte)~flag; }

    public void SetZapper(int x, int y)
    {
        if (x < 0 || y < 0 || x > 255 || y > 239) { ZapperX = ZapperY = 0; Flags &= unchecked((byte)~FlagZapperAim); }
        else { ZapperX = (byte)x; ZapperY = (byte)y; Flags |= FlagZapperAim; }
    }

    /// <summary>Serializes to exactly <see cref="Size"/> bytes.</summary>
    public readonly void WriteTo(Span<byte> d)
    {
        d[0] = Pad1; d[1] = Pad2; d[2] = Pad3; d[3] = Pad4; d[4] = Turbo; d[5] = TurboPeriod;
        d[6] = ZapperX; d[7] = ZapperY; d[8] = Paddle; d[9] = (byte)PowerPad; d[10] = (byte)(PowerPad >> 8); d[11] = Flags;
    }

    public static PortInput ReadFrom(ReadOnlySpan<byte> d) => new()
    {
        Pad1 = d[0], Pad2 = d[1], Pad3 = d[2], Pad4 = d[3], Turbo = d[4], TurboPeriod = d[5],
        ZapperX = d[6], ZapperY = d[7], Paddle = d[8], PowerPad = (ushort)(d[9] | d[10] << 8), Flags = d[11],
    };

    /// <summary>True when held turbo buttons are "pressed" on the frame with this PPU frame count (same rule as <see cref="Nes.ApplyInput"/>).</summary>
    public readonly bool TurboOn(long frameCount)
    {
        int period = TurboPeriod == 0 ? 4 : TurboPeriod;
        return (int)(frameCount % period) < (period + 1) / 2;
    }

    /// <summary>Expands held turbo buttons into plain A/B presses for the frame with this PPU frame count and clears the turbo
    /// fields (TAS editor recording: every press becomes visible and editable). Emulates identically.</summary>
    public void BakeTurbo(long frameCount)
    {
        if (Turbo != 0 && TurboOn(frameCount))
            for (int i = 0; i < 4; i++)
            {
                int t = Turbo >> (i * 2);
                if ((t & TurboA) != 0) this[i] |= Controller.A;
                if ((t & TurboB) != 0) this[i] |= Controller.B;
            }
        Turbo = 0; TurboPeriod = 0;
    }

    public readonly byte[] ToBytes() { var b = new byte[Size]; WriteTo(b); return b; }

    /// <summary>The system-neutral frame these bytes make (<see cref="NesInputLayout"/>), with the <see cref="Tail"/>; lossless both ways.</summary>
    public readonly Systems.InputFrame ToFrame()
    {
        Span<byte> b = stackalloc byte[Systems.InputFrame.Size];
        WriteTo(b);
        ((ReadOnlySpan<byte>)Tail).CopyTo(b[Size..]);
        return Systems.InputFrame.ReadFrom(b);
    }

    /// <summary>The NES input a system-neutral frame holds, with its tail (see <see cref="ToFrame"/>).</summary>
    public static PortInput FromFrame(in Systems.InputFrame frame)
    {
        Span<byte> b = stackalloc byte[Systems.InputFrame.Size];
        frame.WriteTo(b);
        var p = ReadFrom(b);
        b[Size..].CopyTo(p.Tail);
        return p;
    }
    public readonly bool Equals(PortInput o) => Pad1 == o.Pad1 && Pad2 == o.Pad2 && Pad3 == o.Pad3 && Pad4 == o.Pad4 && Turbo == o.Turbo
        && TurboPeriod == o.TurboPeriod && ZapperX == o.ZapperX && ZapperY == o.ZapperY && Paddle == o.Paddle && PowerPad == o.PowerPad && Flags == o.Flags
        && ((ReadOnlySpan<byte>)Tail).SequenceEqual(o.Tail);
    public override readonly bool Equals(object? o) => o is PortInput p && Equals(p);
    public override readonly int GetHashCode() => HashCode.Combine(Pad1, Pad2, Pad3, Pad4, Turbo, Paddle, PowerPad, Tail[0] ^ Tail[1] << 8 ^ Tail[2] << 16 ^ Tail[3] << 24);
    public static bool operator ==(PortInput a, PortInput b) => a.Equals(b);
    public static bool operator !=(PortInput a, PortInput b) => !a.Equals(b);
}

/// <summary>Anything that sits on the $4016/$4017 serial lines.</summary>
public interface IInputDevice
{
    /// <summary>$4016 bit 0 written (latch line).</summary>
    void Strobe(bool level);
    /// <summary>Read data bits (positioned as on the bus, D0-D4); advances the shift register.</summary>
    byte Read();
    byte Peek();
}

/// <summary>
/// Thread-safe collector for a frontend: UI/input threads set fields at any time, the emulation thread calls
/// <see cref="Sample"/> once per frame and hands the result to <see cref="Nes.ApplyInput"/>. Single place to hook a recorder.
/// </summary>
public sealed class InputSampler
{
    public volatile int Pad1, Pad2, Pad3, Pad4;
    public volatile int Turbo;
    public volatile int TurboPeriod = 4;
    /// <summary>Zapper aim in NES pixels, -1 = off screen.</summary>
    public volatile int AimX = -1, AimY = -1;
    public volatile int Paddle = 128;
    public volatile bool PaddleButton, Mic;
    public volatile int PowerPad;
    /// <summary>Pad1-Pad4 hold 16-bit pads of a console with wide pads (the PC Engine's five-pad frame): <see cref="Sample"/>
    /// returns them as frame bytes 0-1, 2-3, 4-5 and 6-7 and nothing else but the flags the host adds.</summary>
    public volatile bool WidePads;
    /// <summary>Pad1-Pad4 hold the PlayStation's pads (Ps1Core.Playstation.Layout): Pad1 / Pad2 pads 1 / 2 (the 16 buttons, the
    /// Analog button in bit 16), Pad3 pad 1's sticks (left X, Y, right X, Y: one signed byte each, from bit 0), Pad4 pad 2's
    /// (the same); <see cref="Sample"/> returns them as the PlayStation's frame bytes 0-10 (pad 2's right stick in bytes
    /// <see cref="Ps1Pad2RightStickByte"/> and the next) and nothing else but the flags the host adds.</summary>
    public volatile bool Ps1Pads;
    /// <summary>The PlayStation frame's byte of pad 2's right stick X (Y follows): after the neGcons, before the media command.</summary>
    public const int Ps1Pad2RightStickByte = 51;
    /// <summary>The bits of a PlayStation pad of players 3-8 (on a multitap): its 16 buttons; the Analog button (bit 16) is pads 1
    /// and 2's only.</summary>
    public const uint Ps1MultitapMask = 0xFFFF;
    /// <summary>The Jissen Mahjong controller's held buttons (bit n = <see cref="JissenMahjong.Names"/>[n]); with
    /// <see cref="MahjongPlugged"/> <see cref="Sample"/> puts them in the bytes <see cref="JissenMahjong.FromInput"/> reads.</summary>
    public volatile int Mahjong;
    /// <summary>The Jissen Mahjong controller is plugged in (players 3 / 4 and the paddle bytes carry its buttons).</summary>
    public volatile bool MahjongPlugged;
    /// <summary>The Family BASIC keyboard is plugged in: <see cref="Sample"/> fills the key bytes (<see cref="FamilyKeyboard.SetKeys"/>)
    /// from <see cref="SetFamilyKeys"/> instead of players 3/4, light gun, paddle and mat.</summary>
    public volatile bool FamilyKeyboard;
    /// <summary>The arcade panel's switches (coins, Service, Test, Tilt); with <see cref="PanelPlugged"/> <see cref="Sample"/> puts
    /// them in frame byte 12 (<see cref="NesInputLayout.PanelByte"/>).</summary>
    public readonly Arcade.ArcadePanel.Switches Panel = new();
    /// <summary>The running game has a coin door (a Vs. System game).</summary>
    public volatile bool PanelPlugged;
    long _familyKeys; // the 7 key bytes, packed (Interlocked: written by the UI / input thread, read by the emulation thread)
    int _fire;

    /// <summary>The Family BASIC keys held now (key codes; see <see cref="NesCore.FamilyKeyboard"/>). Any thread.</summary>
    public void SetFamilyKeys(ReadOnlySpan<int> codes)
    {
        var p = new PortInput();
        NesCore.FamilyKeyboard.SetKeys(ref p, codes);
        long v = p.ZapperX | (long)p.ZapperY << 8 | (long)p.Paddle << 16 | (long)p.PowerPad << 24 | (long)p.Pad3 << 40 | (long)p.Pad4 << 48;
        Interlocked.Exchange(ref _familyKeys, v);
    }

    /// <summary>Pull the Zapper trigger for the given number of frames.</summary>
    public void Fire(int frames = 4) => Interlocked.Exchange(ref _fire, Math.Max(1, frames));
    public void ReleaseAll() { Pad1 = Pad2 = Pad3 = Pad4 = 0; Turbo = 0; PowerPad = 0; Mahjong = 0; PaddleButton = Mic = false; Interlocked.Exchange(ref _familyKeys, 0); Panel.Clear(); }

    public PortInput Sample()
    {
        if (Ps1Pads)
        {
            int a = Pad1, b = Pad2, c = Pad3, d = Pad4;
            var q = new PortInput
            {
                Pad1 = (byte)a, Pad2 = (byte)(a >> 8), Pad3 = (byte)b, Pad4 = (byte)(b >> 8), Turbo = (byte)((a >> 16 & 1) | (b >> 16 & 1) << 1),
                TurboPeriod = (byte)c, ZapperX = (byte)(c >> 8), ZapperY = (byte)(c >> 16), Paddle = (byte)(c >> 24), PowerPad = (ushort)d,
            };
            q.Tail[Ps1Pad2RightStickByte - PortInput.Size] = (byte)(d >> 16);
            q.Tail[Ps1Pad2RightStickByte + 1 - PortInput.Size] = (byte)(d >> 24);
            return q;
        }
        if (WidePads)
        {
            int a = Pad1, b = Pad2, c = Pad3, d = Pad4;
            return new PortInput
            {
                Pad1 = (byte)a, Pad2 = (byte)(a >> 8), Pad3 = (byte)b, Pad4 = (byte)(b >> 8),
                Turbo = (byte)c, TurboPeriod = (byte)(c >> 8), ZapperX = (byte)d, ZapperY = (byte)(d >> 8),
            };
        }
        var p = new PortInput
        {
            Pad1 = (byte)Pad1, Pad2 = (byte)Pad2, Pad3 = (byte)Pad3, Pad4 = (byte)Pad4,
            Turbo = (byte)Turbo, TurboPeriod = (byte)TurboPeriod, Paddle = (byte)Paddle, PowerPad = (ushort)(PowerPad & 0xFFF),
        };
        p.SetZapper(AimX, AimY);
        p.Set(PortInput.FlagPaddleButton, PaddleButton);
        p.Set(PortInput.FlagMic, Mic);
        int f = _fire;
        if (f > 0) { p.Flags |= PortInput.FlagTrigger; Interlocked.CompareExchange(ref _fire, f - 1, f); }
        if (MahjongPlugged) JissenMahjong.ToInput(ref p, Mahjong);
        byte panel = Panel.Sample();
        if (PanelPlugged) p.Tail[NesInputLayout.PanelByte - PortInput.Size] = panel;
        if (FamilyKeyboard)
        {
            long k = Interlocked.Read(ref _familyKeys);
            p.ZapperX = (byte)k; p.ZapperY = (byte)(k >> 8); p.Paddle = (byte)(k >> 16); p.PowerPad = (ushort)(k >> 24);
            p.Pad3 = (byte)(k >> 40); p.Pad4 = (byte)(k >> 48);
            p.Flags &= unchecked((byte)~(PortInput.FlagZapperAim | PortInput.FlagTrigger | PortInput.FlagPaddleButton));
        }
        return p;
    }
}

/// <summary>NES Four Score: 24-bit serial per port. $4016 = P1, P3, signature $08; $4017 = P2, P4, signature $04 (LSB first).</summary>
public sealed class FourScore
{
    readonly Controller[] _pads;
    uint _s0, _s1;
    bool _strobe;
    public FourScore(Controller[] pads) { _pads = pads; }

    uint Frame(int line) => line == 0
        ? (uint)(_pads[0].Buttons | _pads[2].Buttons << 8 | 0x08 << 16)
        : (uint)(_pads[1].Buttons | _pads[3].Buttons << 8 | 0x04 << 16);

    public void Strobe(bool level)
    {
        _strobe = level;
        if (level) { _s0 = Frame(0); _s1 = Frame(1); }
    }

    public byte Read(int line, bool peek)
    {
        if (_strobe) return (byte)(_pads[line].Buttons & 1);
        uint s = line == 0 ? _s0 : _s1;
        byte r = (byte)(s & 1);
        if (!peek)
        {
            s = (s >> 1) | 0x800000; // exhausted: ones
            if (line == 0) _s0 = s; else _s1 = s;
        }
        return r;
    }
}

/// <summary>
/// Arkanoid "Vaus" paddle. NES version: $4017 D3 = button, D4 = position (8 bits, MSB first). Famicom version: $4016 D1 = button,
/// $4017 D1 = position. The latch is taken while the strobe is high.
/// </summary>
public sealed class Arkanoid : IInputDevice
{
    /// <summary>Paddle position range as the game interprets it (left = $62, right = $F2). The wire carries the bitwise inverse
    /// (the pot count "increases counterclockwise", i.e. towards the left), shifted out MSB first.</summary>
    public const int PosLeft = 0x62, PosRight = 0xF2;
    byte _paddle = 128;
    bool _button, _strobe;
    byte _shift;

    public void Update(in PortInput p) { _paddle = p.Paddle; _button = p.Has(PortInput.FlagPaddleButton); }

    /// <summary>Position in the $62..$F2 range.</summary>
    public byte Position => (byte)(PosLeft + (_paddle * (PosRight - PosLeft) + 127) / 255);
    /// <summary>Value latched into the shift register (inverted position).</summary>
    public byte Count => (byte)~Position;

    public void Strobe(bool level)
    {
        _strobe = level;
        if (level) _shift = Count;
    }

    byte Bit() => (byte)((_shift & 0x80) != 0 ? 1 : 0);
    public byte Peek() => (byte)((_button ? 0x08 : 0) | (Bit() << 4));
    public byte Read()
    {
        byte v = Peek(); // NES: D3 = button (1 = pressed), D4 = serial data
        if (!_strobe) _shift <<= 1;
        return v;
    }

    /// <summary>Famicom expansion read of $4016 (line 0: button on D1) / $4017 (line 1: data on D1).</summary>
    public byte ReadExp(int line, bool peek)
    {
        if (line == 0) return (byte)(_button ? 0x02 : 0);
        byte v = (byte)(Bit() << 1);
        if (!peek && !_strobe) _shift <<= 1;
        return v;
    }
}

/// <summary>Power Pad / Family Trainer mat: $4017 D3 and D4 serial (8 bits each), 1 = pressed.</summary>
public sealed class PowerPad : IInputDevice
{
    // Buttons (printed numbers) in the order they are shifted out.
    static readonly int[] D4Order = { 2, 1, 5, 9, 6, 10, 11, 7 };
    static readonly int[] D3Order = { 4, 3, 12, 8 };
    ushort _buttons;
    byte _s3, _s4;
    bool _strobe;

    /// <summary>Side A / side B of the mat are electrically identical (only the printed overlay differs), so there is no per-side logic here.</summary>
    public void Update(in PortInput p) => _buttons = (ushort)(p.PowerPad & 0xFFF);

    void Latch()
    {
        int a = 0, b = 0;
        for (int i = 0; i < 8; i++) if ((_buttons >> (D4Order[i] - 1) & 1) != 0) a |= 1 << i;
        for (int i = 0; i < 4; i++) if ((_buttons >> (D3Order[i] - 1) & 1) != 0) b |= 1 << i;
        _s4 = (byte)a; _s3 = (byte)b;
    }

    public void Strobe(bool level) { _strobe = level; if (level) Latch(); }
    public byte Peek() => (byte)(((_s3 & 1) != 0 ? 0x08 : 0) | ((_s4 & 1) != 0 ? 0x10 : 0));
    public byte Read()
    {
        if (_strobe) Latch();
        byte v = Peek();
        if (!_strobe) { _s3 = (byte)(_s3 >> 1 | 0x80); _s4 = (byte)(_s4 >> 1 | 0x80); }
        return v;
    }
}
