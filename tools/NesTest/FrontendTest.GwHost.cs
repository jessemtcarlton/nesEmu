using System.Reflection;
using GwCore;
using NesCore;
using NesCore.GameAndWatch;
using NesCore.Systems;
using NesEmu;

/// <summary>
/// The desktop host's picture of a narrow Game &amp; Watch artwork (EmulatorHost.System.cs, FrontFrame.PlaceNarrowHd): a headless host
/// starts a wide unit (an HD picture filling the 768 x 720 buffer), then a narrow one. The narrow one's HD picture sits at the
/// buffer's top-left, the raw HD screenshot holds only that part and equals the core's picture, and nothing of the wide unit's
/// picture is left in the buffer. Synthetic units and packages (GwArtTest's), maps put in the built-in cache for the test, user
/// data in a temp folder.
/// </summary>
static partial class FrontendTest
{
    static void GwHostNarrowHd(string tmp)
    {
        string dir = Path.Combine(tmp, "gwhost");
        string? oldDir = Settings.TestDir;
        var cache = typeof(GwArtMap).GetField("_builtIn", BindingFlags.NonPublic | BindingFlags.Static)!;
        object? oldCache = cache.GetValue(null);
        EmulatorHost? host = null;
        try
        {
            Directory.CreateDirectory(dir);
            Settings.TestDir = Path.Combine(dir, "data");
            // two programs (differing in one byte, so in their CRC), each in its own folder beside its unit's package
            string Unit(string name, byte tag, int backWidth)
            {
                string folder = Path.Combine(dir, name);
                Directory.CreateDirectory(folder);
                var rom = new byte[RomFiles.GameAndWatchSm510Size];
                for (int i = 0; i < 63; i++) rom[i] = (byte)(i * 7 + tag); // a page of code, the rest empty (RomFiles.IsGameAndWatchProgram)
                string path = Path.Combine(folder, name + ".bin");
                File.WriteAllBytes(path, rom);
                File.WriteAllBytes(Path.Combine(folder, name + ".mgw"), GwArtTest.TestPackage(backWidth: backWidth));
                return path;
            }
            string wide = Unit("Wide", 1, 300), narrow = Unit("Narrow", 2, 40);
            GwArtMap Map(string romPath, string name)
            {
                string crc = Cartridge.Crc32Of(File.ReadAllBytes(romPath)).ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
                string text = GwArtTest.TestMapText.Replace("rom 0BADF00D 1234ABCD", "rom " + crc, StringComparison.Ordinal)
                    .Replace("mgw Test Unit (Synthetic).mgw", $"mgw {name}.mgw", StringComparison.Ordinal);
                return GwArtMap.Parse(text, name, GwInputLayout.Buttons);
            }
            var record = typeof(GwArtMap).GetNestedType("BuiltInMaps", BindingFlags.NonPublic)!;
            cache.SetValue(null, Activator.CreateInstance(record, [(object)GwInputLayout.Buttons.ToArray(), new[] { Map(wide, "Wide"), Map(narrow, "Narrow") }]));

            host = new EmulatorHost(new MediaHostileTest.HeadlessPlatform());
            // one frame, then the host's copy of it (SetGlassesView copies the shown frame at once; no emulation thread runs)
            void Frame()
            {
                lock (host.EmuLock) host.Gw.RunFrame();
                host.SetGlassesView(null);
            }
            host.LoadRom(wide, null, ConsoleSystem.GameAndWatch);
            Frame();
            var wideHd = host.CaptureRawHd(out int ww, out int wh);
            Check("gw host: a wide unit's artwork fills the 768 x 720 HD picture", wideHd != null && (ww, wh) == (768, 720) && host.Gw.ArtworkHdWidth == 768, $"{ww} x {wh}, {host.GwArtworkStatus}");

            host.LoadRom(narrow, null, ConsoleSystem.GameAndWatch);
            Frame();
            uint[]? shot, core;
            int sw, sh, hdW, hdH, hdScale, coreW;
            uint[] buf;
            lock (host.EmuLock)
            {
                core = host.Gw.ArtworkHd?.ToArray();
                coreW = host.Gw.ArtworkHdWidth;
                lock (host.FrontLock) { buf = host.HdFront.ToArray(); hdW = host.HdW; hdH = host.HdH; hdScale = host.HdScale; }
                shot = host.CaptureRawHd(out sw, out sh);
            }
            int coreH = core == null || coreW == 0 ? 0 : core.Length / coreW;
            Check("gw host: the narrow unit has an HD picture of its own (40 x 20 at 3x)", core != null && (coreW, coreH) == (120, 60), $"{coreW} x {coreH}");
            Check("gw host: the renderers get the 768 x 720 buffer at 3x, as for a wide picture", (hdW, hdH, hdScale) == (768, 720, 3), $"{hdW} x {hdH} at {hdScale}");
            Check("gw host: the raw HD screenshot is the narrow picture's size, not the buffer's", shot != null && (sw, sh) == (coreW, coreH), $"{sw} x {sh}");
            Check("gw host: the raw HD screenshot equals the core's HD picture", shot != null && core != null && shot.AsSpan().SequenceEqual(core));
            // beside and below the picture: its last column and row once, then nothing (the wide unit's picture is gone)
            bool clear = buf.Length == 768 * 720 && coreH > 0;
            for (int y = 0; clear && y < 720; y++)
                for (int x = 0; x < 768; x++)
                {
                    if (x <= coreW && y <= coreH) continue;
                    if (buf[(y * 768) + x] != 0) { clear = false; break; }
                }
            Check("gw host: nothing of the wide unit's picture is left beside or below the narrow one", clear);

            // and back to the wide unit: the whole buffer again
            host.LoadRom(wide, null, ConsoleSystem.GameAndWatch);
            Frame();
            host.CaptureRawHd(out ww, out wh);
            Check("gw host: a wide unit after the narrow one shoots the whole buffer again", (ww, wh) == (768, 720), $"{ww} x {wh}");
        }
        finally
        {
            host?.Dispose();
            cache.SetValue(null, oldCache);
            Settings.TestDir = oldDir;
        }
    }
}
