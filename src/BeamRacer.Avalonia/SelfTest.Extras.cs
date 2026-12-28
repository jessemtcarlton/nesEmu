using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Round 5's parity items: the per-system Emulation submenus (SystemMenusModel, shared with the Windows app) with the FDS BIOS
// choice, the keyboard and TAS input items (KeyboardMenuModel), File > Auto states with the resume question, the Speed extras,
// View > Fullscreen and its hotkey, and the Help > Licences… and Plugins… windows drawn headless.
static partial class SelfTest
{
    static void ExtrasChecks(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus, string rom)
    {
        var h = session.Host;
        var s = session.Settings;
        MenuNode Top(string text) => menus.First(m => m.Text == text);
        static string Plain(string t) => t.Replace("_", "", StringComparison.Ordinal);
        MenuNode? Find(MenuNode parent, string start) => parent.Items.FirstOrDefault(n => Plain(n.Text).StartsWith(start, StringComparison.Ordinal));
        if (!commands.OpenGame(rom)) { Check(false, "extras: the NES test game opens"); return; }
        var emu = Top("_Emulation");

        // the system submenus follow the running system; the FDS BIOS choice sets the core's and the setting
        var revision = Find(emu, "Console revision");
        var snes = Find(emu, "Super NES");
        Check(revision != null && revision.ShowsFor(ConsoleSystem.Nes) && snes != null && !snes.ShowsFor(ConsoleSystem.Nes) && snes.ShowsFor(ConsoleSystem.SuperNes),
            $"system menus: Console revision shows for the NES and Super NES only for its games ({revision?.Text}, {snes?.Text})");
        Check(Find(emu, "Run-ahead") is { } ra && ra.Dynamic != null && ra.Dynamic().Count() >= 5, "system menus: Emulation > Run-ahead lists Off and 1 to 4 frames");
        var fds = Find(emu, "FDS BIOS");
        var fdsItems = fds?.Dynamic?.Invoke().ToList() ?? [];
        var builtIn = fdsItems.FirstOrDefault(n => Plain(n.Text).StartsWith("Built-in", StringComparison.Ordinal));
        var choice = NesCore.FdsBios.Choice;
        builtIn?.Click?.Invoke();
        Check(builtIn != null && NesCore.FdsBios.Choice == NesCore.FdsBiosChoice.BuiltIn && s.FdsBios == (int)NesCore.FdsBiosChoice.BuiltIn
              && fdsItems.Any(n => Plain(n.Text).StartsWith("Set disksys.rom", StringComparison.Ordinal)),
            $"FDS BIOS: Emulation > FDS BIOS > Built-in sets the BIOS choice and the setting, with Set disksys.rom… ({fdsItems.Count} items)");
        // "Original disksys.rom only" with none to be found: opening a disk game asks for the file, as the Windows app does
        // (a one-side image made here: the FDS header and the disk info block's check string, nothing that runs)
        string disk = Path.Combine(Path.GetTempPath(), "BeamRacer-avalonia-test-" + Environment.ProcessId, "selftest.fds");
        Directory.CreateDirectory(Path.GetDirectoryName(disk)!);
        var image = new byte[16 + 65500];
        "FDS\x1a"u8.CopyTo(image);
        image[4] = 1;
        image[16] = 1;
        "*NINTENDO-HVC*"u8.CopyTo(image.AsSpan(17));
        File.WriteAllBytes(disk, image);
        NesCore.FdsBios.Choice = NesCore.FdsBiosChoice.Original;
        ui.Answer = false;
        int before = ui.Questions.Count;
        bool opened = commands.OpenGame(disk);
        PumpUntil(() => ui.Questions.Count > before, 2000);
        Check(!opened && ui.Questions.Count > before && ui.Questions[^1].Contains("disksys.rom", StringComparison.Ordinal),
            $"FDS BIOS: Original only with no disksys.rom asks for the file when a disk game opens ({(ui.Questions.Count > before ? ui.Questions[^1].Split('\n')[0] : ui.Warning)})");
        NesCore.FdsBios.Choice = choice;
        s.FdsBios = (int)choice;

        // keyboard and TAS input items
        var input = Top("_Input");
        var capture = input.All().FirstOrDefault(n => Plain(n.Text) == "Keyboard capture");
        var fbMode = input.All().FirstOrDefault(n => n.Text.Replace("_", "", StringComparison.Ordinal).StartsWith("Family BASIC keyboard mode", StringComparison.Ordinal));
        Check(capture != null && fbMode != null && input.All().Any(n => n.Text.Replace("_", "", StringComparison.Ordinal).StartsWith("Family BASIC tape", StringComparison.Ordinal)),
            "keyboard: Input has Keyboard capture, the Family BASIC keyboard mode and its tape");
        commands.RunHotkey(Hotkey.KeyboardCapture);
        Check(!h.KeyboardCapture, $"keyboard: capture is refused on a system with no keyboard ({ui.Last})");
        var rewind = emu.All().FirstOrDefault(n => n.Text.Replace("_", "", StringComparison.Ordinal).StartsWith("Frame rewind", StringComparison.Ordinal));
        var auto = input.All().FirstOrDefault(n => n.Text.Replace("_", "", StringComparison.Ordinal).StartsWith("Autofire / autohold", StringComparison.Ordinal));
        Check(rewind != null && auto != null, "TAS input: Emulation > Frame rewind and Input > Autofire / autohold are there");

        // speed extras
        var speed = emu.Items.First(n => n.Text == "Spee_d");
        var ff = speed.Items.First(n => n.Text == "Fast-forward speed");
        int ffWas = h.FastForwardPercent;
        ff.Items.First(n => n.Text == "4x").Click!();
        Check(h.FastForwardPercent == 400 && s.FastForwardSpeed == 400 && ff.Items.First(n => n.Text == "4x").Checked!(), "speed: Fast-forward speed 4x sets the host and the setting");
        commands.Set(x => x.FastForwardSpeed = ffWas, (hh, x) => hh.FastForwardPercent = x.FastForwardSpeed);
        var skip = speed.Items.First(n => n.Text == "Frameskip");
        skip.Items.First(n => n.Text == "2").Click!();
        Check(h.FrameSkip == 2, "speed: Frameskip 2 sets the host");
        skip.Items.First(n => n.Text == "Auto").Click!();
        bool pitch = h.PitchCorrectAudio;
        speed.Items.First(n => n.Text.StartsWith("Pitch-corrected", StringComparison.Ordinal)).Click!();
        Check(h.PitchCorrectAudio != pitch && s.PitchCorrectAudio == h.PitchCorrectAudio, "speed: Pitch-corrected audio toggles");
        speed.Items.First(n => n.Text.StartsWith("Pitch-corrected", StringComparison.Ordinal)).Click!();

        // File > Auto states and the resume question
        var autoMenu = Find(Top("_File"), "Auto states")!;
        h.SaveExitState();
        var autoItems = autoMenu.Dynamic!().ToList();
        Check(autoItems.Any(n => n.Text.StartsWith("Load Auto", StringComparison.Ordinal)) && autoItems.Any(n => n.Text == "_Resume when a game opens") && autoItems.Any(n => n.Text == "Autosave _every"),
            $"auto states: File > Auto states lists the on-close state, Resume and Autosave ({string.Join(" | ", autoItems.Select(n => n.Text).Take(3))})");
        s.AutoResume = "ask";
        ui.Answer = false;
        int asked = ui.Questions.Count;
        commands.OpenGame(rom);
        PumpUntil(() => ui.Questions.Count > asked, 2000);
        Check(ui.Questions.Count > asked && ui.Questions[^1].StartsWith("Resume where you left off?", StringComparison.Ordinal), "auto states: opening the game again asks to resume (Resume: Ask)");
        s.AutoResume = "always";
        commands.OpenGame(rom);
        PumpUntil(() => ui.Last?.StartsWith("Loaded Auto", StringComparison.Ordinal) == true, 2000);
        Check(ui.Last?.StartsWith("Loaded Auto", StringComparison.Ordinal) == true, $"auto states: Resume: Always loads the on-close state ({ui.Last})");
        s.AutoResume = "never";

        // fullscreen
        var full = Top("_View").Items.First(n => n.Text == "_Fullscreen");
        full.Click!();
        bool on = full.Checked!();
        commands.RunHotkey(Hotkey.Fullscreen);
        Check(on && !ui.IsFullscreen, "fullscreen: View > Fullscreen and the Fullscreen hotkey toggle it");

        // Help > Licences… and Plugins…
        var help = Top("_Help");
        help.Items.First(n => n.Text == "_Licences…").Click!();
        help.Items.First(n => n.Text == "_Plugins…").Click!();
        Check(ui.Infos.SequenceEqual([InfoWindow.Licences, InfoWindow.Plugins]), "help: Licences… and Plugins… open their windows");
        var lic = new LicencesWindow();
        lic.Show();
        Pump();
        try
        {
            Check((lic.Box.Text ?? "").Contains("MIT License", StringComparison.Ordinal), "Licences: the window shows the licence text");
            using (var shot = Shot(lic, "avalonia-licences")) Check(shot != null && DarkCorner(shot), "Licences: drawn in the dark theme");
            TipsAudit(lic, "Licences");
        }
        finally { lic.Close(); }
        var plug = new PluginsWindow(s);
        plug.Show();
        Pump();
        try
        {
            Check(plug.Rows > Platforms.BuiltIn.Count, $"Plugins: the window lists the plugins line and the {Platforms.BuiltIn.Count} built-in platforms ({plug.Rows} rows)");
            using (var shot = Shot(plug, "avalonia-plugins")) Check(shot != null && DarkCorner(shot), "Plugins: drawn in the dark theme");
            TipsAudit(plug, "Plugins");
        }
        finally { plug.Close(); }
    }
}
