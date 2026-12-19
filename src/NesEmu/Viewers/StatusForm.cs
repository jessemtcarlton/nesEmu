using System.Text;
using NesCore;
using System.Globalization;

namespace NesEmu.Viewers;

public sealed class StatusForm : ViewerForm
{
    readonly TextBox _text = new()
    {
        Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 10f),
        BorderStyle = BorderStyle.None, BackColor = Color.White, ScrollBars = ScrollBars.Vertical,
    };

    public StatusForm(EmulatorHost host) : base(host, "CPU / PPU Status")
    {
        ClientSize = new Size(520, 780);
        Controls.Add(_text);
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    static string Flags(byte p)
    {
        const string names = "NV-BDIZC";
        var sb = new StringBuilder(8);
        for (int i = 0; i < 8; i++) sb.Append((p & (0x80 >> i)) != 0 ? names[i] : '.');
        return sb.ToString();
    }

    protected override void RefreshView()
    {
        var sb = new StringBuilder();
        var nes = Nes;
        if (!nes.IsLoaded)
        {
            sb.AppendLine("No ROM loaded.");
        }
        else
        {
            var c = nes.Cpu; var p = nes.Ppu; var cart = nes.Cart!;
            sb.AppendLine("== CPU ==");
            sb.AppendLine(CultureInfo.InvariantCulture, $"PC ${c.PC:X4}   A ${c.A:X2}   X ${c.X:X2}   Y ${c.Y:X2}");
            sb.AppendLine($"SP ${c.SP:X2}   P ${c.P:X2}  [{Flags(c.P)}]" + (c.Jammed ? "  JAMMED" : ""));
            sb.AppendLine(CultureInfo.InvariantCulture, $"Cycles {nes.CycleCount}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"IRQ line: {(nes.IrqLine ? "on" : "off")}   NMI line: {(nes.NmiLine ? "on" : "off")}");
            sb.AppendLine();
            sb.AppendLine("== PPU ==");
            sb.AppendLine(CultureInfo.InvariantCulture, $"Scanline {p.Scanline,3}   Dot {p.Dot,3}   Frame {p.FrameCount}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"PPUCTRL   ${p.Ctrl:X2}  NMI={(p.Ctrl >> 7) & 1} sprH={(p.Ctrl >> 5) & 1} bgPT={(p.Ctrl >> 4) & 1} spPT={(p.Ctrl >> 3) & 1} inc={((p.Ctrl & 4) != 0 ? 32 : 1)} nt={p.Ctrl & 3}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"PPUMASK   ${p.Mask:X2}  bg={(p.Mask >> 3) & 1} spr={(p.Mask >> 4) & 1} bgL={(p.Mask >> 1) & 1} sprL={(p.Mask >> 2) & 1} gray={p.Mask & 1}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"PPUSTATUS ${p.Status:X2}  vblank={(p.Status >> 7) & 1} spr0={(p.Status >> 6) & 1} ovf={(p.Status >> 5) & 1}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"V ${p.V:X4}   T ${p.T:X4}   fineX {p.FineX}   W {(p.W ? 1 : 0)}");
            sb.AppendLine();
            sb.AppendLine("== Cartridge ==");
            sb.AppendLine(CultureInfo.InvariantCulture, $"ROM       {RomName()}");
            sb.AppendLine($"Mapper    {cart.MapperNumber} ({nes.Mapper.Name})" + (cart.SubMapper != 0 ? $" sub {cart.SubMapper}" : ""));
            sb.AppendLine(CultureInfo.InvariantCulture, $"Mirroring {nes.Mapper.Mirroring}");
            if (cart.DbMatch is { } db) sb.AppendLine($"Game DB   {db}" + (cart.DbApplied ? " (applied)" : cart.IsNes20 ? " (NES 2.0 header kept)" : ""));
            sb.AppendLine(CultureInfo.InvariantCulture, $"PRG {cart.Prg.Length / 1024} KB   CHR {cart.Chr.Length / 1024} KB{(cart.ChrIsRam ? " (RAM)" : "")}   PRG RAM {cart.Mapper.SaveRam.Length / 1024} KB{(cart.HasBattery ? " (battery)" : "")}");
            sb.AppendLine();
            sb.AppendLine("== Disassembly (from PC) ==");
            ushort addr = c.PC;
            for (int i = 0; i < 16; i++)
            {
                string d;
                int len;
                try { d = Disassembler.Disassemble(a => nes.Peek(a), addr, out len); }
                catch { d = "???"; len = 1; }
                if (len < 1) len = 1;
                sb.AppendLine(CultureInfo.InvariantCulture, $"{(i == 0 ? ">" : " ")}{addr:X4}  {d}");
                addr = (ushort)(addr + len);
            }
            sb.AppendLine();
            sb.AppendLine("== Emulator ==");
            sb.AppendLine(CultureInfo.InvariantCulture, $"{Host.Fps:0.0} fps   {(Host.Paused ? "paused" : "running")}   speed {(Host.SpeedPercent == 0 ? "unlimited" : Host.SpeedPercent + "%")}{(Host.RateText is { Length: > 0 } rt ? "   " + rt : "")}");
        }
        string s = sb.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
        if (_text.Text != s) _text.Text = s;
    }

    string RomName() => Host.RomName;
}
