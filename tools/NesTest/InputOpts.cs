using NesCore;

/// <summary>
/// Command-line input scripting shared by `shot`: builds one <see cref="PortInput"/> per frame.
///   --press[2|3|4] &lt;buttonsHex&gt;@&lt;from&gt;-&lt;to&gt;   pad buttons (P1 without suffix)
///   --turbo &lt;hex&gt;@&lt;from&gt;-&lt;to&gt;                 held turbo bits (bit0 = P1 A, bit1 = P1 B, bit2 = P2 A ...)
///   --zapper x,y[,fire]@&lt;from&gt;-&lt;to&gt;               aim (and trigger when fire = 1) in that range
///   --paddle pos[,btn]@&lt;from&gt;-&lt;to&gt;                 Arkanoid position 0-255 (button when btn = 1)
///   --powerpad &lt;hex12&gt;@&lt;from&gt;-&lt;to&gt;              Power Pad buttons (bit n = button n+1)
///   --mic &lt;from&gt;-&lt;to&gt;                           microphone blow
///   --dev p1=..,p2=..,exp=..,fourscore             controller | zapper | arkanoid | powerpada | powerpadb; exp = none | fc4p | fcarkanoid
///   --auto                                       pick devices from the NES 2.0 header byte 15
/// </summary>
static class InputOpts
{
    public sealed class Script
    {
        public InputConfig? Config;
        public bool Auto;
        readonly List<(int from, int to, Func<PortInput, PortInput> f)> _fs = new();
        public PortInput At(int frame)
        {
            var p = new PortInput { TurboPeriod = 4 };
            foreach (var (from, to, f) in _fs) if (frame >= from && frame <= to) p = f(p);
            return p;
        }
        public void Add(int from, int to, Func<PortInput, PortInput> f) => _fs.Add((from, to, f));
    }

    static (int, int) Range(string r) { var q = r.Split('-'); return (int.Parse(q[0]), int.Parse(q.Length > 1 ? q[1] : q[0])); }

    public static Script Parse(string[] a, int start)
    {
        var s = new Script();
        for (int i = start; i < a.Length; i++)
        {
            string o = a[i];
            if (o == "--auto") { s.Auto = true; continue; }
            if (o == "--dev")
            {
                var c = new InputConfig();
                foreach (var kv in a[++i].Split(','))
                {
                    var t = kv.Split('=');
                    switch (t[0])
                    {
                        case "p1": c.Port1 = Dev(t[1]); break;
                        case "p2": c.Port2 = Dev(t[1]); break;
                        case "exp": c.Expansion = t[1] switch { "fc4p" => ExpansionDevice.Famicom4Player, "fcarkanoid" => ExpansionDevice.ArkanoidFamicom, _ => ExpansionDevice.None }; break;
                        case "fourscore": c.FourScore = true; break;
                    }
                }
                s.Config = c;
                continue;
            }
            if (o == "--mic") { var (f, t) = Range(a[++i]); s.Add(f, t, p => { p.Set(PortInput.FlagMic, true); return p; }); continue; }
            if (!o.StartsWith("--press") && o is not ("--turbo" or "--zapper" or "--paddle" or "--powerpad")) continue;
            var parts = a[++i].Split('@');
            var (from, to) = Range(parts[1]);
            string v = parts[0];
            if (o.StartsWith("--press"))
            {
                int pad = o.Length > 7 ? o[7] - '1' : 0;
                byte b = Convert.ToByte(v, 16);
                s.Add(from, to, p => { p[pad] |= b; return p; });
            }
            else if (o == "--turbo") { byte b = Convert.ToByte(v, 16); s.Add(from, to, p => { p.Turbo |= b; return p; }); }
            else if (o == "--zapper")
            {
                var q = v.Split(','); int x = int.Parse(q[0]), y = int.Parse(q[1]); bool fire = q.Length > 2 && q[2] == "1";
                s.Add(from, to, p => { p.SetZapper(x, y); if (fire) p.Set(PortInput.FlagTrigger, true); return p; });
            }
            else if (o == "--paddle")
            {
                var q = v.Split(','); int pos = int.Parse(q[0]); bool btn = q.Length > 1 && q[1] == "1";
                s.Add(from, to, p => { p.Paddle = (byte)pos; if (btn) p.Set(PortInput.FlagPaddleButton, true); return p; });
            }
            else if (o == "--powerpad") { ushort m = Convert.ToUInt16(v, 16); s.Add(from, to, p => { p.PowerPad |= m; return p; }); }
        }
        return s;
    }

    static PortDevice Dev(string n) => n switch
    {
        "zapper" => PortDevice.Zapper, "arkanoid" => PortDevice.Arkanoid, "powerpada" => PortDevice.PowerPadA, "powerpadb" => PortDevice.PowerPadB, _ => PortDevice.Controller,
    };
}
