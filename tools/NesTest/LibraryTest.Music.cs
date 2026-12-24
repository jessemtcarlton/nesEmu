using System.IO.Compression;
using NesCore.Library;
using NesCore.Music;
using NesCore.Systems;

// libtest, part 3: a folder of music rips and playlists in the library. The rips are listed under the console their header names
// (a VGZ's header is inside its gzip), a playlist of music is listed under "Music" and a playlist of discs is not music: it stays
// with its console (RomIndex.ShowsUnder, TileSystems, IsMusic, the .m3u split, RomProbe's music branch, RomFiles.Detect).
static partial class LibraryTest
{
    static byte[] Gzip(byte[] raw)
    {
        using var o = new MemoryStream();
        using (var z = new GZipStream(o, CompressionLevel.Fastest, true)) z.Write(raw);
        return o.ToArray();
    }

    /// <summary>A 128-byte VGM 1.71 header with one chip's clock (the rest of the log is not needed to name the console).</summary>
    static byte[] VgmHeader(int at, uint clock)
    {
        var h = new byte[0x80];
        "Vgm "u8.CopyTo(h);
        BitConverter.GetBytes(0x171u).CopyTo(h, 8);
        BitConverter.GetBytes(clock).CopyTo(h, at);
        return h;
    }

    static void MusicListing()
    {
        string dir = Path.Combine(Path.GetTempPath(), "libtest-music-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "a.spc"), new byte[0x200]);
            File.WriteAllBytes(Path.Combine(dir, "b.vgz"), Gzip(VgmHeader(0x2C, 7670453))); // YM2612: Mega Drive
            File.WriteAllBytes(Path.Combine(dir, "c.vgz"), Gzip(VgmHeader(0x0C, 3579545))); // SN76489 only: Master System
            File.WriteAllText(Path.Combine(dir, "music.m3u"), "a.spc\nb.vgz\nc.vgz::VGM,0,,0:30\n");
            File.WriteAllText(Path.Combine(dir, "disc1.cue"), "FILE \"disc1.bin\" BINARY\n  TRACK 01 MODE1/2048\n    INDEX 01 00:00:00\n");
            File.WriteAllText(Path.Combine(dir, "disc2.cue"), "FILE \"disc2.bin\" BINARY\n  TRACK 01 MODE1/2048\n    INDEX 01 00:00:00\n");
            File.WriteAllText(Path.Combine(dir, "discs.m3u"), "disc1.cue\ndisc2.cue\n");

            var idx = RomIndex.Scan(dir, readHeaders: true);
            RomEntry Find(string file) => idx.Entries.Single(e => e.File == file);
            bool Listed(string file) => idx.Entries.Any(e => e.File == file);
            Check("music: the rips and the music list are listed", Listed("a.spc") && Listed("b.vgz") && Listed("c.vgz") && Listed("music.m3u"));
            Check("music: a .spc is under SNES, a VGZ under the console its chips name", Find("a.spc").System == ConsoleSystem.SuperNes
                && Find("b.vgz").System == ConsoleSystem.MegaDrive && Find("c.vgz").System == ConsoleSystem.MasterSystem,
                $"({Find("a.spc").System} {Find("b.vgz").System} {Find("c.vgz").System})");
            Check("music: the music list is under Music", Find("music.m3u").System == ConsoleSystem.Music && Find("music.m3u").IsMusic);
            Check("music: a rip is music (IsMusic), and shows under Music", Find("a.spc").IsMusic && Find("b.vgz").IsMusic && Find("c.vgz").IsMusic
                && RomIndex.ShowsUnder(Find("a.spc"), ConsoleSystem.Music) && RomIndex.ShowsUnder(Find("c.vgz"), ConsoleSystem.Music));
            Check("music: a rip's tiles include Music", RomIndex.TileSystems(Find("b.vgz")).Contains(ConsoleSystem.Music));
            var music = idx.Query(new LibraryQuery { Category = null, System = ConsoleSystem.Music });
            Check("music: the Music filter shows the 4 music entries (not the discs)", music.Count == 4 && music.All(e => e.IsMusic || e.System == ConsoleSystem.Music),
                $"({string.Join(", ", music.Select(e => e.File))})");
            // the disc list: not a playlist of music, and not under Music by any route
            bool discsMusic = Listed("discs.m3u") && (Find("discs.m3u").IsMusic || RomIndex.ShowsUnder(Find("discs.m3u"), ConsoleSystem.Music)
                || RomIndex.TileSystems(Find("discs.m3u")).Contains(ConsoleSystem.Music));
            Check("music: a playlist of discs is not listed as music", !discsMusic && !MusicPlaylist.IsMusicPlaylist(Path.Combine(dir, "discs.m3u")));
            Check("music: RomFiles.Detect: the music list is Music, the disc list is not", RomFiles.Detect(Path.Combine(dir, "music.m3u")) == ConsoleSystem.Music
                && RomFiles.Detect(Path.Combine(dir, "discs.m3u")) != ConsoleSystem.Music);
            Check("music: RomFiles.Detect of a rip is Music (its console is the library's)", RomFiles.Detect(Path.Combine(dir, "c.vgz")) == ConsoleSystem.Music);
            // M2: a Music folder of rips of three consoles is one folder of one system: its folder tabs do not repeat each console
            var tabs = LibrarySystems.FolderViews(idx.Entries.Where(e => e.IsMusic), RomIndex.KnownCategories, null);
            var perConsole = idx.Entries.Where(e => e.IsMusic).Select(e => new RomEntry { System = e.System, Category = e.Category }).ToList(); // every game, not a music rip
            Check("music: rips of three consoles in one Music folder give no folder tabs (one folder of one system)", tabs.Count == 0 && LibrarySystems.FolderViews(perConsole, RomIndex.KnownCategories, null).Count > 0,
                $"(tabs {tabs.Count}, per-console tabs {LibrarySystems.FolderViews(perConsole, RomIndex.KnownCategories, null).Count})");
            // S4: All systems counts each game once: a music rip is in its console's tile and in Music's, and is one game
            var tiles = LibrarySystems.Tiles(idx.Entries.SelectMany(RomIndex.TileSystems));
            int allGames = LibrarySystems.Chips(tiles, null, idx.Entries.Count)[0].Games;
            Check("music: All systems counts each game once (a music rip is under two tiles)", allGames == idx.Entries.Count && tiles.Sum(t => t.Games) > idx.Entries.Count,
                $"(all {allGames}, entries {idx.Entries.Count}, tile sum {tiles.Sum(t => t.Games)})");
            // the folder rule in both layouts (synthetic entries in the desktop's and Android's categories): a NES folder holding its NSF is one
            // system (no folder buttons); a Music folder of several consoles is one system; with NES chosen, a folder's button counts its NES rows
            var nesFolder = new[]
            {
                new RomEntry { File = "Nintendo - NES/game.nes", System = ConsoleSystem.Nes, Category = "Nintendo - NES" },
                new RomEntry { File = "Nintendo - NES/song.nsf", System = ConsoleSystem.Nes, IsMusic = true, Category = "Nintendo - NES" },
            };
            var musicFolder3 = new[]
            {
                new RomEntry { File = "Music/a.spc", System = ConsoleSystem.SuperNes, IsMusic = true, Category = "Music" },
                new RomEntry { File = "Music/b.vgz", System = ConsoleSystem.MegaDrive, IsMusic = true, Category = "Music" },
                new RomEntry { File = "Music/c.vgz", System = ConsoleSystem.MasterSystem, IsMusic = true, Category = "Music" },
            };
            var hacks = new RomEntry { File = "NES hacks/h.nes", System = ConsoleSystem.Nes, Category = "NES hacks" };
            Check("folder rule: a NES folder with its NSF is one system: no folder buttons", LibrarySystems.FolderViews(nesFolder, RomIndex.KnownCategories, null).Count == 0);
            Check("folder rule: a Music folder of three consoles is one system: no folder buttons", LibrarySystems.FolderViews(musicFolder3, RomIndex.KnownCategories, null).Count == 0);
            var withNes = LibrarySystems.FolderViews(nesFolder.Append(hacks), RomIndex.KnownCategories, ConsoleSystem.Nes);
            Check("folder rule: with NES chosen, a folder's count is its rows under NES (the NSF counts in its folder), as ShowsUnder says",
                withNes.Contains(("Nintendo - NES", 2)) && withNes.Contains(("NES hacks", 1))
                && nesFolder.Append(hacks).Count(e => RomIndex.ShowsUnder(e, ConsoleSystem.Nes) && e.Category == "Nintendo - NES") == 2,
                $"({string.Join(", ", withNes)})");
            var withMusic = LibrarySystems.FolderViews(nesFolder.Concat(musicFolder3), RomIndex.KnownCategories, ConsoleSystem.Music);
            Check("folder rule: with Music chosen, the Music folder counts its rips and the NES folder its NSF", withMusic.Contains(("Music", 3)) && withMusic.Contains(("Nintendo - NES", 1)),
                $"({string.Join(", ", withMusic)})");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } // best effort: the temp folder
        }
    }
}
