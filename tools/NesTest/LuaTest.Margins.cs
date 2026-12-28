using NesCore.Display;
using NesCore.Scripting;

/// <summary>gui.margin and gui.reserve (LuaHost.Margins.cs, ScriptMargins): the bars' size as the front end reported the view,
/// drawing placed and clipped in a bar, room reserved beside the picture and given back when the script stops.</summary>
static partial class LuaTest
{
    static void MarginTests(Func<Rig> New)
    {
        var view = new OverlayView(640, 480, 64, 0, 512, 480, 0, 0, 256, 240); // 64-pixel bars left and right
        ScriptMargins.Report(view);
        var r = New();
        r.Start(@"
            local l, rt, t = gui.margin('left'), gui.margin('right'), gui.margin('top')
            local w, h = l:size()
            assert(w == 64 and h == 480 and l:width() == 64, 'left ' .. w .. 'x' .. h)
            assert(rt:width() == 64 and t:height() == 0, 'right / top')
            local ok, e = pcall(gui.margin, 'middle')
            assert(not ok and tostring(e):find('left'), tostring(e))
            while true do
              l:box(0, 0, 9, 9, 'red', 'red')
              rt.box(0, 0, 9, 9, 'lime', 'lime')
              l:box(-10, 100, -1, 109, 'blue', 'blue')   -- negative x: from the bar's right edge
              l:box(0, 200, 200, 209, 'yellow', 'yellow') -- wider than the bar: clipped to it
              l:text(2, 300, 'P1', 'white')
              emu.frameadvance()
            end");
        r.Run(2);
        var buf = new uint[640 * 480];
        OverlayRenderer.Render(r.Lua.Overlay, view, buf);
        uint At(int x, int y) => buf[y * 640 + x] & 0xFFFFFF;
        Check(r.Lua.LastError == null && At(5, 5) == 0xFF0000 && At(581, 5) == 0x00FF00 && At(60, 105) == 0x0000FF,
            $"gui.margin: size from the reported view, boxes in the left and right bars, right-anchored x ({At(5, 5):X6} {At(581, 5):X6} {At(60, 105):X6}) {r.Lua.LastError}");
        Check(At(30, 205) == 0xFFFF00 && At(100, 205) == 0, "gui.margin: drawing is clipped to the bar (the picture is untouched)");
        Check(Enumerable.Range(0, 64 * 10).Any(i => At(i % 64, 300 + i / 64) == 0xFFFFFF), "gui.margin: text in the bar");

        r.Lua.Stop();
        var o = new DisplayOptions();
        var before = DisplayGeometry.ComputeDestRect(o, 800, 480);
        r = New();
        r.Start("gui.reserve('left', 200) gui.reserve('bottom', 40) print('reserved') while true do emu.frameadvance() end");
        var after = DisplayGeometry.ComputeDestRect(o, 800, 480);
        Check(r.Out.Contains("reserved") && after.X >= 200 && after.Bottom <= 440 && after.H < before.H,
            $"gui.reserve: the picture moves out of the reserved room ({before} -> {after})");
        r.Lua.Stop();
        Check(DisplayGeometry.ComputeDestRect(o, 800, 480) == before, "gui.reserve: the room is given back when the script stops");
        ScriptMargins.ResetView();
    }
}
