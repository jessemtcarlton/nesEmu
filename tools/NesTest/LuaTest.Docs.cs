using NesCore;

/// <summary>The Lua manual's example scripts (docs/site/lua/examples/*.lua) run on nestest without a Lua error and do what the
/// manual says: the bot passes nestest's menu, the recorder replays its recording exactly, the TAS search finds the frame.
/// nestest comes from testroms/other (testroms is not in git: found above the working folder or the test binary, or in
/// $NES_TESTROMS); without it the checks are skipped.</summary>
static partial class LuaTest
{
    /// <summary>Walks up from the test binary and the working folder until <paramref name="relative"/> exists.</summary>
    internal static string? FindUp(string relative)
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
            {
                string p = Path.Combine(d.FullName, relative);
                if (File.Exists(p) || Directory.Exists(p)) return p;
            }
        return null;
    }

    static void DocsExampleTests()
    {
        string? dir = FindUp(Path.Combine("docs", "site", "lua", "examples"));
        if (dir == null) { Check(false, "docs/site/lua/examples found"); return; }
        string? env = Environment.GetEnvironmentVariable("NES_TESTROMS");
        string? rom = env != null && File.Exists(Path.Combine(env, "other", "nestest.nes")) ? Path.Combine(env, "other", "nestest.nes")
            : FindUp(Path.Combine("testroms", "other", "nestest.nes"));
        if (rom == null) { Console.WriteLine("SKIP  docs examples: testroms/other/nestest.nes not found (set NES_TESTROMS)"); return; }

        foreach (var file in Directory.GetFiles(dir, "*.lua").OrderBy(f => f, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(file);
            var r = new Rig(rom);
            r.Env.Dir = dir;
            r.Env.MouseVal = new(100, 60, false, false, false);
            // a little input, so the recorder has something to record (Right, then A + Down)
            r.Input = f => f is >= 10 and < 20 ? new PortInput { Pad1 = 0x80 } : f is >= 40 and < 44 ? new PortInput { Pad1 = 0x21 } : default;
            if (name == "memory_watch.lua") r.Input = f => f is 60 or 61 ? new PortInput { Pad1 = 0x08 } : default; // Start: nestest runs its tests, which write zero page
            r.Lua.Start(File.ReadAllText(file), name);
            int frames = name switch { "bot.lua" => 360, "tas_helpers.lua" => 360, _ => 300 };
            for (int i = 0; i < frames && r.Lua.LastError == null; i++)
            {
                r.Run(1);
                foreach (var c in r.Lua.Canvases) { c.MouseX = 120; c.MouseY = 40; } // the canvas example's mouse inspector
            }
            int cmds = r.Lua.Overlay.Cmds.Length, canvases = r.Lua.Canvases.Length;
            r.Lua.Stop(); // runs the exit callbacks (memory_watch prints its write counts)
            string err = r.Lua.LastError ?? "";
            bool ok = r.Lua.LastError == null;
            string detail = string.Join(" | ", r.Out.Where(l => l != "Script stopped."));
            if (detail.Length > 240) detail = detail[..240] + "...";
            switch (name)
            {
                case "bot.lua":
                    ok &= r.Out.Contains("bot: official opcodes: passed") && r.Out.Contains("bot: unofficial opcodes: passed") && r.Out.Any(l => l.StartsWith("bot: done", StringComparison.Ordinal));
                    break;
                case "input_recorder.lua":
                    ok &= r.Out.Contains("replayed 120 frames, 0 mismatches") && r.Out.Any(l => l.Contains("0x80", StringComparison.Ordinal) && l.Contains("0x21", StringComparison.Ordinal));
                    break;
                case "tas_helpers.lua":
                    ok &= r.Out.Any(l => l.StartsWith("search: start is accepted after", StringComparison.Ordinal));
                    break;
                case "memory_watch.lua":
                    ok &= r.Out.Count(l => l.EndsWith(" writes", StringComparison.Ordinal)) == 5 && r.Out.Any(l => l.EndsWith(" writes", StringComparison.Ordinal) && !l.EndsWith(" 0 writes", StringComparison.Ordinal));
                    break;
                case "canvas.lua":
                    ok &= canvases == 1;
                    break;
                case "fighting-moves.lua":
                case "smrpg-battle.lua": // written for one console's games: on nestest they say so and end
                    ok &= r.Out.Any(l => l.Contains("nothing to do here", StringComparison.Ordinal));
                    break;
                default:
                    break;
            }
            Check(ok, $"docs example {name}: {frames} frames on nestest, {cmds} draw commands, no Lua error {err} [{detail}]");
        }
    }
}
