using NesEmu.Viewers;
using NesCore.Systems;

namespace NesEmu;

// Selftest: every shared viewer opened headlessly on the NES and on a Game Boy, each drawn into a bitmap in the --out folder. The
// viewers are given a few frames to fill; nothing polls screen pixels.
static partial class Program
{
    static int ViewersSelfTest(MainForm form, EmulatorHost host, string? nesRom, string? gbRom, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: viewers: FAIL " + what); } }
        gbRom ??= FindUp(Path.Combine("testroms", "gb", "acid2", "dmg-acid2.gb"));

        if (nesRom != null && File.Exists(nesRom))
        {
            host.Paused = false;
            if (!form.OpenRom(nesRom)) { Console.Error.WriteLine("selftest: viewers: could not open " + nesRom); return 30; }
            Pump(200);
            Check(host.RunningSystem == ConsoleSystem.Nes, "the NES viewers run on the NES");
            Check(form.OtherSystemItemsAvailable == 0, "no other system's menu item is offered on the NES");
            fail += OpenEachViewer("nes", new (string, Func<ViewerForm>)[]
            {
                ("memory", () => form.ShowMemory()), ("pattern", () => form.ShowPatterns()),
                ("nametable", () => form.ShowNametables()), ("audio", () => form.ShowAudio()),
            }, shot, Check);
        }

        if (gbRom != null && File.Exists(gbRom))
        {
            if (!form.OpenRom(gbRom)) { Console.Error.WriteLine("selftest: viewers: could not open " + gbRom); return 31; }
            Pump(200);
            Check(host.RunningSystem == ConsoleSystem.GameBoy, "the Game Boy viewers run on the Game Boy");
            Check(form.OtherSystemItemsAvailable == 0, "no NES-only item (debugger, status, logger) is offered on the Game Boy");
            fail += OpenEachViewer("gb", new (string, Func<ViewerForm>)[]
            {
                ("memory", () => form.ShowMemory()), ("sprites-and-palettes", () => form.ShowPatterns()),
                ("layers", () => form.ShowNametables()), ("sound", () => form.ShowAudio()),
            }, shot, Check);
        }
        Console.WriteLine($"selftest: viewers pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 32;
    }

    static int OpenEachViewer(string system, (string Name, Func<ViewerForm> Open)[] viewers, Action<Form, string> shot, Action<bool, string> check)
    {
        int fail = 0;
        foreach (var (name, open) in viewers)
        {
            var v = open();
            Pump(150);
            bool shown = v.Visible && !v.IsDisposed;
            check(shown, $"{system} {name} viewer opens");
            v.SafeRefresh();
            check(v.RefreshFailures == 0, $"{system} {name} viewer refreshes without an error ({v.RefreshFailures} failed)");
            shot(v, $"viewer-{system}-{name}");
            if (!shown || v.RefreshFailures != 0) fail++;
            v.Close();
            Pump(20);
        }
        return fail;
    }
}
