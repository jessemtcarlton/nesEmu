
/// <summary>barcode.*: a swipe reaches the Datach reader of a mapper 157 board, a number the reader refuses comes back with its
/// reason, a game without the reader says so, and netplay blocks the swipe.</summary>
static partial class LuaTest
{
    static void BarcodeTests(Func<Rig> New)
    {
        var rom = CheatTest.SyntheticRom();
        rom[6] = (157 & 0x0F) << 4; rom[7] = 157 & 0xF0; // mapper 157, the Datach Joint ROM System
        var path = Path.Combine(Path.GetTempPath(), "nes-luatest-datach.nes");
        File.WriteAllBytes(path, rom);
        var r = new Rig(path);
        r.Run(2);
        r.Start("""
            local ok, why = barcode.swipe('4901234567894')
            print('swipe', tostring(ok), tostring(why), tostring(barcode.busy()))
            print('check', barcode.check('490123456789'), barcode.check('9638 5074'), barcode.check('400638133393'))
            local n, bad = barcode.check('49012345678')
            print('bad', tostring(n), bad)
            local ok2, why2 = barcode.swipe('4901234567890')
            print('wrong', tostring(ok2), why2)
            """);
        Check(r.Lua.LastError == null && r.Out.Contains("swipe\ttrue\tnil\ttrue") && r.Nes.Barcode?.Busy == true,
            "barcode.swipe starts a swipe on a Datach board, barcode.busy sees it " + string.Join(" | ", r.Out) + (r.Lua.LastError ?? ""));
        Check(r.Out.Contains("check\t4901234567894\t96385074\t4006381333931"), "barcode.check gives the check digit and drops spaces");
        Check(r.Out.Any(l => l.StartsWith("bad\tnil\t", StringComparison.Ordinal) && l.Length > 10), "barcode.check returns nil and the reason for 11 digits");
        Check(r.Out.Any(l => l.StartsWith("wrong\tfalse\t", StringComparison.Ordinal) && l.Contains("check digit", StringComparison.OrdinalIgnoreCase)),
            "barcode.swipe refuses a wrong check digit, with the reason");
        // a save state taken while the swipe passes the reader carries it on: the same levels after a load
        var state = r.Nes.SaveState();
        string Levels() { var sb = new System.Text.StringBuilder(); for (int i = 0; i < 8; i++) { r.Run(1); sb.Append(r.Nes.Barcode!.Level).Append(r.Nes.Barcode.Busy ? 'b' : '.'); } return sb.ToString(); }
        string first = Levels();
        r.Nes.LoadState(state);
        Check(Levels() == first && first.Contains('b'), "a state saved mid-swipe plays the rest of the swipe again " + first);
        r.Run(200);
        Check(r.Nes.Barcode?.Busy == false, "the swipe has passed after 200 frames");

        var n = New(); // nestest: no reader
        n.Start("local ok, why = barcode.swipe('4901234567894') print('none', tostring(ok), why)");
        Check(n.Out.Any(l => l.StartsWith("none\tfalse\tno barcode reader", StringComparison.Ordinal)), "barcode.swipe on a game without a reader: false and why");

        var net = new Rig(path);
        net.Env.Net = true;
        net.Start("barcode.swipe('4901234567894')");
        Check(net.Lua.LastError?.Contains("netplay", StringComparison.Ordinal) == true, "barcode.swipe is disabled during netplay");
        File.Delete(path);
    }
}
