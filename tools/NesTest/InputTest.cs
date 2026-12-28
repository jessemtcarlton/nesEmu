using NesCore;

/// <summary>Controller device tests driven through the real $4016/$4017 bus (Four Score, Hori 4P, Arkanoid, Power Pad, mic, turbo, state).</summary>
static class InputTest
{
    static Nes Build()
    {
        var rom = new byte[16 + 0x8000 + 0x2000];
        rom[0] = (byte)'N'; rom[1] = (byte)'E'; rom[2] = (byte)'S'; rom[3] = 0x1A; rom[4] = 2; rom[5] = 1;
        rom[16] = 0x4C; rom[17] = 0x00; rom[18] = 0x80; // JMP $8000
        for (int v = 0x7FFA; v <= 0x7FFF; v += 2) { rom[16 + v] = 0x00; rom[16 + v + 1] = 0x80; }
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromBytes(nes, rom));
        return nes;
    }

    // $4016 writes reach the ports at the end of the next get cycle (as on a 2A03), so keep each level for 2 cycles
    static void Latch(Nes n) { n.CpuWrite(0x4016, 1); n.CpuRead(0); n.CpuWrite(0x4016, 0); n.CpuRead(0); }
    static byte Rd(Nes n, ushort a) => n.CpuRead(a);
    /// <summary>Reads count bits from addr and returns them LSB first assembled (bit k = k-th read) at the given data bit.</summary>
    static uint Bits(Nes n, ushort a, int bit, int count)
    {
        uint r = 0;
        for (int i = 0; i < count; i++) r |= (uint)((Rd(n, a) >> bit) & 1) << i;
        return r;
    }
    /// <summary>MSB-first assembly (as the vaus-test ROM does).</summary>
    static uint BitsMsb(Nes n, ushort a, int bit, int count)
    {
        uint r = 0;
        for (int i = 0; i < count; i++) r = r << 1 | (uint)((Rd(n, a) >> bit) & 1);
        return r;
    }

    public static int Run()
    {
        int fail = 0;
        void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} {extra}"); if (!ok) fail++; }

        // PortInput block
        {
            var p = new PortInput { Pad1 = 1, Pad2 = 2, Pad3 = 3, Pad4 = 4, Turbo = 0x15, TurboPeriod = 3, Paddle = 77, PowerPad = 0xABC };
            p.SetZapper(100, 200); p.Set(PortInput.FlagTrigger, true); p.Set(PortInput.FlagMic, true);
            var q = PortInput.ReadFrom(p.ToBytes());
            Check("PortInput serializes to 12 bytes and round-trips", p.ToBytes().Length == 12 && p.Equals(q) && q.ZapperX == 100 && q.ZapperY == 200 && q.PowerPad == 0xABC);
        }

        // standard pads
        var nes = Build();
        nes.ApplyInput(new PortInput { Pad1 = 0xA5, Pad2 = 0x3C });
        Latch(nes);
        Check("pad 1 serial LSB first", Bits(nes, 0x4016, 0, 8) == 0xA5);
        Check("pad 1 reads 1 after 8 bits", Bits(nes, 0x4016, 0, 3) == 7);
        Check("pad 2 serial", Bits(nes, 0x4017, 0, 8) == 0x3C);

        // Four Score
        nes.InputConfig = new InputConfig { FourScore = true };
        nes.ApplyInput(new PortInput { Pad1 = 0x11, Pad2 = 0x22, Pad3 = 0x33, Pad4 = 0x44 });
        Latch(nes);
        Check("four score $4016: P1, P3, signature 08", Bits(nes, 0x4016, 0, 24) == (0x11u | 0x33u << 8 | 0x08u << 16));
        Check("four score $4017: P2, P4, signature 04", Bits(nes, 0x4017, 0, 24) == (0x22u | 0x44u << 8 | 0x04u << 16));
        Check("four score: ones after 24 reads", Bits(nes, 0x4016, 0, 4) == 0xF);
        // save state mid-serial: restores the shift position
        Latch(nes);
        Bits(nes, 0x4016, 0, 10);
        var st = nes.SaveState();
        uint a = Bits(nes, 0x4016, 0, 14);
        Bits(nes, 0x4016, 0, 5);
        nes.LoadState(st);
        uint b = Bits(nes, 0x4016, 0, 14);
        Check("state: four score shift position restored", a == b && a == (0x33u >> 2 | 0x08u << 6), $"(a={a:X} b={b:X})");

        // Famicom 4 player adapter (Hori): P3 on $4016 D1, P4 on $4017 D1
        nes.InputConfig = new InputConfig { Expansion = ExpansionDevice.Famicom4Player };
        nes.ApplyInput(new PortInput { Pad1 = 0x81, Pad2 = 0x42, Pad3 = 0x18, Pad4 = 0xE7 });
        Latch(nes);
        Check("hori: P1 D0 / P3 D1 on $4016", Bits(nes, 0x4016, 0, 8) == 0x81 && true);
        Latch(nes);
        Check("hori: P3 on D1", Bits(nes, 0x4016, 1, 8) == 0x18);
        Latch(nes);
        Check("hori: P2 D0", Bits(nes, 0x4017, 0, 8) == 0x42);
        Latch(nes);
        Check("hori: P4 on $4017 D1", Bits(nes, 0x4017, 1, 8) == 0xE7);

        // Bandai Hyper Shot (NESdev wiki): the built-in controller on $4016 D1 with player 1's buttons, its A never registers;
        // the gun is the Zapper in port 2 ($4017 D3 / D4)
        nes.InputConfig = InputConfig.FromHeader(0x0A) ?? default;
        Check("header 0x0A = Hyper Shot with the Zapper in port 2", nes.InputConfig is { Expansion: ExpansionDevice.HyperShot, Port2: PortDevice.Zapper });
        nes.ApplyInput(new PortInput { Pad1 = 0x83 });
        Latch(nes);
        Check("hyper shot: the built-in controller on $4016 D1 (B, Right; A never)", Bits(nes, 0x4016, 1, 8) == 0x82);
        Latch(nes);
        Check("hyper shot: player 1 still on $4016 D0", Bits(nes, 0x4016, 0, 8) == 0x83);

        // Jissen Mahjong controller (NESdev wiki): $4016 bits 1-2 pick the row, $4017 D1 returns it in the order the wiki lists
        // it (row 2: H..A, row 1: two empty bits then N..I, row 3: empty, Ron, Riichi, Chii, Pon, Kan, Start, Select; row 0 = 1 | 2),
        // 1 = held, ones after the eighth read
        nes.InputConfig = InputConfig.FromHeader(0x15) ?? default;
        Check("header 0x15 = Jissen Mahjong controller", nes.InputConfig.Expansion == ExpansionDevice.JissenMahjong);
        var mj = new PortInput { Pad1 = 0x08 };
        int held = 1 << 0 | 1 << 2 | 1 << 7 | 1 << 8 | 1 << 13 | 1 << JissenMahjong.Select | 1 << JissenMahjong.Ron; // A, C, H, I, N, Select, Ron
        JissenMahjong.ToInput(ref mj, held);
        nes.ApplyInput(mj);
        uint Row(int row)
        {
            nes.CpuWrite(0x4016, (byte)(1 | row << 1)); nes.CpuRead(0); nes.CpuWrite(0x4016, (byte)(row << 1)); nes.CpuRead(0);
            return Bits(nes, 0x4017, 1, 10);
        }
        Check("mahjong: row 2 = H..A (H first, A eighth)", Row(2) == (0x0A1 | 0x300), $"{Row(2):X3}");
        Check("mahjong: row 1 = two empty bits, then N..I", Row(1) == (0x084 | 0x300), $"{Row(1):X3}");
        Check("mahjong: row 3 = empty, Ron second ... Select eighth", Row(3) == (0x082 | 0x300), $"{Row(3):X3}");
        Check("mahjong: row 0 = rows 1 and 2 ORed", Row(0) == (0x0A5 | 0x300), $"{Row(0):X3}");
        Check("mahjong: no buttons on $4016 D1", (Bits(nes, 0x4016, 1, 8) & 0xFF) == 0);
        Latch(nes);
        Check("mahjong: player 1 still on $4016 D0", Bits(nes, 0x4016, 0, 8) == 0x08);
        nes.CpuWrite(0x4016, 5); // strobe high: the row is reloaded on every read
        Check("mahjong: strobe high keeps returning the first button (H)", Bits(nes, 0x4017, 1, 3) == 0x7);
        nes.InputConfig = default;
        nes.ApplyInput(mj);
        Check("mahjong unplugged: $4017 D1 silent", (Row(2) & 0xFF) == 0);
        var smp = new InputSampler { MahjongPlugged = true, Mahjong = held };
        Check("sampler: the mahjong buttons ride in the frame", JissenMahjong.FromInput(smp.Sample()) == held);

        // Arkanoid (NES, port 2)
        nes.InputConfig = new InputConfig { Port2 = PortDevice.Arkanoid };
        var pi = new PortInput { Paddle = 0 };
        nes.ApplyInput(pi); Latch(nes);
        Check("arkanoid left = ~$62 = $9D (MSB first on D4)", BitsMsb(nes, 0x4017, 4, 8) == 0x9D);
        pi.Paddle = 255; nes.ApplyInput(pi); Latch(nes);
        Check("arkanoid right = ~$F2 = $0D", BitsMsb(nes, 0x4017, 4, 8) == 0x0D);
        pi.Paddle = 128; pi.Set(PortInput.FlagPaddleButton, true); nes.ApplyInput(pi); Latch(nes);
        byte r = Rd(nes, 0x4017);
        uint mid = (uint)(r >> 4 & 1) << 7 | BitsMsb(nes, 0x4017, 4, 7);
        Check("arkanoid button on D3, mid position monotonic", (r & 8) != 0 && mid > 0x0D && mid < 0x9D, $"(mid={mid:X})");
        Check("arkanoid: $4016 unaffected (pad 1)", (Rd(nes, 0x4016) & 0x18) == 0);

        // Arkanoid (Famicom expansion)
        nes.InputConfig = new InputConfig { Expansion = ExpansionDevice.ArkanoidFamicom };
        pi.Paddle = 0; nes.ApplyInput(pi); Latch(nes);
        Check("fc arkanoid: button $4016 D1", (Rd(nes, 0x4016) & 2) != 0);
        Check("fc arkanoid: position $4017 D1 = $9D", BitsMsb(nes, 0x4017, 1, 8) == 0x9D);
        pi.Set(PortInput.FlagPaddleButton, false); nes.ApplyInput(pi);
        Check("fc arkanoid: button released", (Rd(nes, 0x4016) & 2) == 0);

        // Power Pad (port 2): D4 order 2,1,5,9,6,10,11,7; D3 order 4,3,12,8
        nes.InputConfig = new InputConfig { Port2 = PortDevice.PowerPadA };
        ushort mask = (ushort)(1 << 1 | 1 << 8 | 1 << 11 | 1 << 3); // buttons 2, 9, 12, 4
        nes.ApplyInput(new PortInput { PowerPad = mask }); Latch(nes);
        byte[] seq = new byte[8];
        for (int i = 0; i < 8; i++) seq[i] = Rd(nes, 0x4017);
        uint d4 = 0, d3 = 0;
        for (int i = 0; i < 8; i++) { d4 |= (uint)(seq[i] >> 4 & 1) << i; d3 |= (uint)(seq[i] >> 3 & 1) << i; }
        // D4: 2 -> bit0, 9 -> bit3 ; D3: 4 -> bit0, 12 -> bit2
        Check("power pad D4 bit order (buttons 2,1,5,9,6,10,11,7)", d4 == (1u | 1u << 3), $"(d4={d4:X})");
        Check("power pad D3 bit order (buttons 4,3,12,8)", d3 == (1u | 1u << 2), $"(d3={d3:X})");
        nes.InputConfig = new InputConfig { Port2 = PortDevice.PowerPadB };
        nes.ApplyInput(new PortInput { PowerPad = 1 }); Latch(nes);
        Check("power pad side B: same wiring (button 1 = 2nd read on D4)", Rd(nes, 0x4017) == 0 && (Rd(nes, 0x4017) & 0x10) != 0);

        // microphone: $4016 D2
        nes.InputConfig = default;
        nes.ApplyInput(new PortInput { Flags = PortInput.FlagMic });
        Check("mic sets $4016 bit 2", (Rd(nes, 0x4016) & 4) != 0 && (Rd(nes, 0x4017) & 4) == 0);
        nes.ApplyInput(new PortInput());
        Check("mic released", (Rd(nes, 0x4016) & 4) == 0);

        // turbo: pattern derived from the frame counter (period 4 -> 2 on / 2 off), deterministic across runs
        string Pattern(int period, byte turbo, byte raw, byte bit)
        {
            var n = Build();
            var sb = new System.Text.StringBuilder();
            for (int f = 0; f < 12; f++)
            {
                n.ApplyInput(new PortInput { Pad1 = raw, Turbo = turbo, TurboPeriod = (byte)period });
                sb.Append((n.Pads[0].Buttons & bit) != 0 ? 'X' : '.');
                n.RunFrame();
            }
            return sb.ToString();
        }
        Check("turbo A period 4 (15 Hz): 2 on / 2 off", Pattern(4, PortInput.TurboA, 0, Controller.A) == "XX..XX..XX..", Pattern(4, PortInput.TurboA, 0, Controller.A));
        Check("turbo A period 2 (30 Hz): alternates", Pattern(2, PortInput.TurboA, 0, Controller.A) == "X.X.X.X.X.X.", Pattern(2, PortInput.TurboA, 0, Controller.A));
        Check("turbo A period 3 (20 Hz)", Pattern(3, PortInput.TurboA, 0, Controller.A) == "XX.XX.XX.XX.", Pattern(3, PortInput.TurboA, 0, Controller.A));
        Check("turbo A period 6 (10 Hz)", Pattern(6, PortInput.TurboA, 0, Controller.A) == "XXX...XXX...", Pattern(6, PortInput.TurboA, 0, Controller.A));
        Check("turbo B only affects B", Pattern(4, PortInput.TurboB, 0, Controller.B) == "XX..XX..XX.." && Pattern(4, PortInput.TurboB, 0, Controller.A) == "............");
        Check("turbo does not release a held A", Pattern(4, PortInput.TurboA, Controller.A, Controller.A) == "XXXXXXXXXXXX");

        // header -> config
        Check("header 0x02 = Four Score", InputConfig.FromHeader(0x02) is { FourScore: true });
        Check("header 0x0F = Arkanoid on port 2", InputConfig.FromHeader(0x0F) is { Port2: PortDevice.Arkanoid });
        Check("header 0x10 = Famicom Arkanoid", InputConfig.FromHeader(0x10) is { Expansion: ExpansionDevice.ArkanoidFamicom });
        Check("header 0x0B/0x0C = Power Pad A/B", InputConfig.FromHeader(0x0B) is { Port2: PortDevice.PowerPadA } && InputConfig.FromHeader(0x0C) is { Port2: PortDevice.PowerPadB });
        Check("header 0x08 = Zapper", InputConfig.FromHeader(0x08) is { Port2: PortDevice.Zapper });

        Console.WriteLine(fail == 0 ? "inputtest: all passed" : $"inputtest: {fail} FAILED");
        return fail == 0 ? 0 : 1;
    }
}
