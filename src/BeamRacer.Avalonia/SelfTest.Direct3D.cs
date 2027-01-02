using System.Runtime.Versioning;
using NesCore.Display;
using NesEmu;
using NesEmu.Controls;

namespace BeamRacer.CrossPlatform;

// The Direct3D 11 game view (Windows) without a display: nothing is presented. The view is made on a window that is never shown,
// or the reason it could not start is checked (the app then draws with Skia); every filter program draws the running game off
// screen (RenderToArgb, a handful of frames) and a shader switch changes the picture; the TV frame, the input display and the HUD
// are drawn by Direct3D over it; the HDR choice "always 8-bit SDR" leaves the swap chain 8-bit; the presenter is only active
// while the surface shows. On the headless platform the main window has no native windows, so its view draws with Skia (the
// other checks), and a failure takes the view back to Skia. The VR items and the VR settings window are checked on every system;
// a headset session is never started (it would start the user's VR runtime).
static partial class SelfTest
{
    static bool _d3dChecked;

    static void Direct3DChecks(AppSession session, AppCommands commands, TestUi ui, string tag)
    {
        _d3dChecked = true;
        var s = session.Settings;
        var model = new SettingsModel(s, session.Host, new SettingsApp(commands), SettingApps.Avalonia);
        var d3dRow = SettingsModel.Row("renderer-d3d");
        Check(s.Direct3DView && model.PagesFor(null).Any(p => p.AllRows.Contains(d3dRow)),
            $"d3d: Settings > Video output has the Direct3D 11 game view switch, on by default ({model.OffReason(d3dRow) ?? "offered"})");
        Check(!OperatingSystem.IsWindows() || (model.OffReason(SettingsModel.Row("renderer")) is { Length: > 0 } && model.OffReason(SettingsModel.Row("hdr")) == null),
            $"d3d: with the view on, the Skia renderer row is greyed ({model.OffReason(SettingsModel.Row("renderer"))}) and the HDR rows are offered");
        VrChecks(session, commands, ui, model);
        if (!OperatingSystem.IsWindows())
        {
            Check(model.OffReason(d3dRow) == "Windows only." && model.OffReason(SettingsModel.Row("hdr")) == "Windows only.", "d3d: the Direct3D and HDR rows say Windows only");
            return;
        }

        // the headless main window: no native windows there, so Skia draws, and a failure takes the view back to Skia for good
        var main = new MainWindow(session, null) { Width = 640, Height = 560 };
        main.Show();
        Pump();
        main.View.SyncSurface();
        Check(main.View.Surface != null && main.View.D3DWanted && !main.View.D3DShown && main.View.D3DPresenter == null,
            $"{tag}: the main window has the Direct3D surface; on the headless platform it gets no native window, so Skia draws ({main.View.RendererName})");
        string? said = null;
        main.View.RendererChanged += t => said = t;
        main.View.TestFail("Direct3D device lost (test)");
        Check(!main.View.D3DWanted && main.View.D3DFailure.Length > 0 && said?.EndsWith("Skia draws the game", StringComparison.Ordinal) == true,
            $"{tag}: a Direct3D failure goes back to Skia and says so ({said})");
        main.View.RetryD3D();
        Check(main.View.D3DWanted, $"{tag}: turning the view on again tries Direct3D once more");
        main.Close();
        Pump();

        RenderChecks(session, tag);
    }

    [SupportedOSPlatform("windows")]
    static void RenderChecks(AppSession session, string tag)
    {
        var host = session.Host;
        Check(D3DView.TryCreate(host, IntPtr.Zero, session.View, 64, 64, out string? noWindow) == null && noWindow?.Length > 0,
            $"{tag}: no window, no Direct3D view: the reason is given ({noWindow}) and Skia draws");
        const int W = 640, H = 480;
        using var window = SurfaceWindow.CreateHidden(W, H);
        var view = D3DView.TryCreate(host, window.Handle, session.View, W, H, out string? error);
        if (view == null)
        {
            // a machine without a Direct3D 11 device: the app draws with Skia; nothing more to check here
            Check(error?.Length > 0, $"{tag}: Direct3D 11 could not start ({error}): the app draws with Skia");
            return;
        }
        using (view)
        {
            Check(true, $"{tag}: {view.Name} view made on a window that is never shown (shaders compiled in {D3DRenderer.CompileMs:0} ms)");
            var keep = session.Settings.Display.Clone();
            try { DrawChecks(session, view, tag, W, H); }
            finally { session.Settings.Display = keep; }

            // HDR: "always 8-bit SDR" keeps the swap chain 8-bit whatever the monitor; the status line says what is sent
            view.SetHdrOptions(HdrOutput.ForceSdr, 0);
            bool applied = view.Renderer.ApplyOutputNow();
            Check(applied && !view.HdrActive && view.HdrStatus.Length > 0, $"{tag}: HDR set to always 8-bit SDR: the swap chain stays 8-bit sRGB ({view.HdrStatus})");
            view.SetHdrOptions(HdrOutput.Auto, 0);
            view.Renderer.ApplyOutputNow();
            Console.WriteLine($"selftest: d3d: automatic HDR on this window's monitor: {view.HdrStatus}; swap chain {(view.HdrActive ? "FP16 scRGB" : "8-bit sRGB")}");

            // the presenter: active only while the surface shows; never presented here
            Check(!view.Active && !view.CanWaitVBlank, $"{tag}: the presenter is off while the surface is hidden");
            view.Shown = true;
            Check(view.Active, $"{tag}: the presenter is on while the surface shows (the host then presents there)");
            view.Shown = false;
        }
    }

    [SupportedOSPlatform("windows")]
    static void DrawChecks(AppSession session, D3DView view, string tag, int w, int h)
    {
        var host = session.Host;
        bool wasPaused = host.Paused;
        host.Paused = true; // one still frame for every capture
        try
        {
            var shots = new Dictionary<string, uint[]>();
            foreach (var (name, filter, signal) in new[]
            {
                ("nearest", FilterMode.Nearest, SignalMode.Rgb), ("sharp", FilterMode.SharpBilinear, SignalMode.Rgb), ("smooth", FilterMode.Smooth, SignalMode.Rgb),
                ("scanlines", FilterMode.Scanlines, SignalMode.Rgb), ("crt", FilterMode.Crt, SignalMode.Rgb), ("composite", FilterMode.Scanlines, SignalMode.Composite),
            })
            {
                var d = session.Settings.Display;
                d.Filter = filter; d.Signal = signal; d.TvFrame = TvFrameStyle.None;
                var px = view.Capture(session.View, w, h);
                shots[name] = px;
                int lit = px.Count(p => (p & 0xFFFFFF) > 0x202020);
                Check(lit > 2000, $"{tag}: Direct3D draws the {name} program ({lit} lit pixels)");
                PngWriter.Save(Path.Combine(_outDir, "avalonia-d3d-" + name + ".png"), px, w, h);
            }
            int Diff(string a, string b) => shots[a].Zip(shots[b]).Count(p => p.First != p.Second);
            Check(Diff("nearest", "crt") > 1000 && Diff("nearest", "scanlines") > 1000 && Diff("scanlines", "composite") > 1000,
                $"{tag}: switching the shader changes the picture (nearest / CRT {Diff("nearest", "crt")}, nearest / scanlines {Diff("nearest", "scanlines")}, scanlines / composite {Diff("scanlines", "composite")} pixels)");

            // the TV frame around the CRT picture: Direct3D draws it (the corner is the set's, not black)
            var disp = session.Settings.Display;
            disp.Filter = FilterMode.Crt; disp.Signal = SignalMode.Rgb; disp.TvFrame = TvFrameStyle.WoodConsole;
            var tv = view.Capture(session.View, w, h);
            int framed = tv.Zip(shots["crt"]).Count(p => p.First != p.Second);
            Check(framed > 5000, $"{tag}: Direct3D draws the TV frame around the picture ({framed} pixels differ from the bare CRT picture)");
            disp.TvFrame = TvFrameStyle.None;

            // the input display over the picture (the Lua overlay's pass): captured with it, the picture changes
            bool keepInput = host.InputDisplay.UserEnabled;
            host.InputDisplay.UserEnabled = true;
            var without = view.Capture(session.View, w, h);
            var with = view.Capture(session.View, w, h, inputDisplay: true);
            host.InputDisplay.UserEnabled = keepInput;
            int changed = with.Zip(without).Count(p => p.First != p.Second);
            Check(changed > 100, $"{tag}: Direct3D draws the input display over the picture ({changed} pixels)");

            // the HUD: Avalonia draws the lines into an image, Direct3D blends it at the top left
            var hud = GameView.HudImage([new HudLine("60.0 fps", HudColor.White, false)], 1);
            int opaque = hud.Pixels.Count(p => p >> 24 > 0x80);
            view.SetHud(hud);
            var withHud = view.Capture(session.View, w, h, hud: true);
            view.SetHud(null);
            var noHud = view.Capture(session.View, w, h, hud: true);
            int hudDiff = 0;
            for (int y = 0; y < hud.H; y++)
                for (int x = 0; x < hud.W; x++) if (withHud[y * w + x] != noHud[y * w + x]) hudDiff++;
            Check(opaque > 20 && hudDiff > 20, $"{tag}: the HUD line drawn by Avalonia ({hud.W}x{hud.H}, {opaque} opaque pixels) shows over the Direct3D picture ({hudDiff} pixels)");
            PngWriter.Save(Path.Combine(_outDir, "avalonia-d3d-hud.png"), withHud, w, h);
        }
        finally { host.Paused = wasPaused; }
    }

    /// <summary>View &gt; VR headset and Recenter, and the VR settings window (never a session).</summary>
    static void VrChecks(AppSession session, AppCommands commands, TestUi ui, SettingsModel model)
    {
        var menus = AppMenus.Build(commands);
        var all = menus.SelectMany(m => m.All()).ToList();
        var headset = all.FirstOrDefault(n => n.Text == VrSettingsModel.HeadsetText.Replace('&', '_'));
        var recenter = all.FirstOrDefault(n => n.Text == VrSettingsModel.RecenterText.Replace('&', '_'));
        Check(headset != null && recenter != null && headset.Enabled?.Invoke() == AppCommands.CanVr && recenter.Enabled?.Invoke() == false && !commands.VrRunning,
            $"vr: View > VR headset ({(AppCommands.CanVr ? "offered" : "Windows only")}) and Recenter VR view (off with no session)");
        var row = SettingsModel.Row("vr-settings");
        int before = ui.VrSettingsShown;
        if (model.OffReason(row) == null) model.Press(row);
        Check(OperatingSystem.IsWindows() ? ui.VrSettingsShown == before + 1 : model.OffReason(row) == "Windows only.",
            $"vr: Settings > VR > VR settings {(OperatingSystem.IsWindows() ? "opens the window" : "says Windows only")}");
        var s = session.Settings;
        double keepWidth = s.VrScreenWidth;
        bool keepHead = s.VrHeadLocked;
        int applied = 0;
        var w = new VrSettingsWindow(s, () => applied++);
        w.Show();
        Pump();
        using (Shot(w, "avalonia-vr-settings")) { }
        bool tips = w.Tips.All(t => t is string { Length: > 0 });
        w.TestOk(4.5, !keepHead);
        Pump();
        Check(tips && Math.Abs(s.VrScreenWidth - 4.5) < 1e-9 && s.VrHeadLocked == !keepHead && applied == 1 && VrSettingsModel.FromSettings(s).ScreenWidth == 4.5,
            $"vr: the VR settings window keeps the screen width ({s.VrScreenWidth}) and head-locked ({s.VrHeadLocked}) on OK, every control has a tip");
        s.VrScreenWidth = keepWidth;
        s.VrHeadLocked = keepHead;
        s.Save();
    }
}
