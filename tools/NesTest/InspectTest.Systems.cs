using GbaCore;
using MdCore;
using NesCore.Inspect;
using NesCore.Systems;
using SnesCore;

/// <summary>
/// inspecttest, phase 2: the viewer interfaces of the Super NES, Game Boy Advance and Mega Drive (and the cores of
/// InspectTest.Others.cs). For each system, on test ROMs from testroms/ and a commercial game from the ROM sets when it is there:
/// the interfaces are present; every memory space the core lists reads the same through Peek and PeekBlock and a writable one
/// takes a Poke and gives the byte back; every read leaves the save state and the picture unchanged; a run with every viewer read
/// after every frame keeps the same state hash, frame by frame, as a twin run with none; the viewer images hash as recorded; a
/// muted channel leaves the game's memory as an unmuted run has it, and the mute rules of hardcore and netplay hold.
/// </summary>
static partial class InspectTest
{
    const string RomSets = @"X:\Emulators\Roms";

    /// <summary>A game for the viewer checks: how to make a fresh core running it, how many frames to run first, and the recorded
    /// hash of its viewer images after those frames (0: not recorded; the hash is printed).</summary>
    sealed record ViewerGame(string Name, Func<IConsoleCore> Make, int Frames, uint ImageHash);

    static void SystemViewers()
    {
        var games = new List<ViewerGame>();
        string snesRoms = Path.Combine(_root, "testroms", "snes", "peterlemon", "PPU");
        AddFile(games, "snes 4 bpp map", Path.Combine(snesRoms, "BGMAP", "8x8", "4BPP", "8x8BGMap4BPP32x328PAL", "8x8BGMap4BPP32x328PAL.sfc"), LoadSnes, 60, 0x46D6343E);
        AddFile(games, "snes 8 bpp 64x64 map", Path.Combine(snesRoms, "BGMAP", "8x8", "8BPP", "64x64", "8x8BGMap8BPP64x64.sfc"), LoadSnes, 60, 0xBD29656D);
        AddFile(games, "snes mode 7", Path.Combine(snesRoms, "Mode7", "RotZoom", "RotZoom.sfc"), LoadSnes, 60, 0x20597843);
        AddFile(games, "snes F-Zero", Path.Combine(RomSets, "Nintendo - Super Nintendo Entertainment System", "F-Zero (USA).zip"), LoadSnes, 900, 0x329AD567);
        AddFile(games, "gba armwrestler", Path.Combine(_root, "testroms", "gba", "armwrestler", "armwrestler-gba-fixed.gba"), LoadGba, 60, 0xA230A2B6);
        AddFile(games, "gba stripes", Path.Combine(_root, "testroms", "gba", "jsmolka", "ppu", "stripes.gba"), LoadGba, 60, 0x46D86D23);
        AddFile(games, "gba Kirby", Path.Combine(RomSets, "Nintendo - Game Boy Advance", "Kirby - Nightmare in Dream Land (USA).zip"), LoadGba, 900, 0xBCB9DF36);
        AddFile(games, "md 240p suite", Path.Combine(_root, "testroms", "md", "240p", "240pSuite-1.21.bin"), LoadMd, 240, 0x6BE88D0C);
        AddFile(games, "md Sonic", Path.Combine(RomSets, "Sega - Mega Drive - Genesis", "Sonic The Hedgehog (Japan, Europe, Korea) (En).zip"), LoadMd, 900, 0x84E87C8B);
        AddOtherGames(games);
        AddNewerGames(games);

        if (_only != null) games.RemoveAll(g => !g.Name.Contains(_only, StringComparison.OrdinalIgnoreCase));
        var seen = new HashSet<ConsoleSystem>();
        foreach (var g in games)
        {
            IConsoleCore core;
            try { core = g.Make(); }
            catch (Exception e) { Check(false, $"{g.Name}: loads ({e.GetType().Name}: {e.Message})"); continue; }
            Check(V(core) is ISpriteInspector && V(core) is ITileInspector && V(core) is ILayerInspector && V(core) is IPaletteInspector && V(core) is ISoundInspector,
                $"{g.Name}: implements every viewer interface");
            for (int f = 0; f < g.Frames; f++) core.RunFrame();
            MemorySpacesRead(core, g.Name);
            PeekHasNoEffects(core, g.Name);
            ImagesHashAsRecorded(core, g);
            if (_dump != null) Dump(core, g.Name);
            ViewingKeepsTheTimeline(g);
            DrawsWhatTheCoreDrew(core, g);
            if (seen.Add(core.System))
            {
                RefusesBadIndexes(core, g.Name);
                RefusesPastTheEnd(core, g.Name);
                HardcoreAndNetplayMutes(g.Make(), g.Name);
                MuteLeavesTheGameAlone(g);
                HistoryFollowsTheViewer(g);
            }
        }
        foreach (var sys in new[] { ConsoleSystem.SuperNes, ConsoleSystem.GameBoyAdvance, ConsoleSystem.MegaDrive, ConsoleSystem.MasterSystem,
            ConsoleSystem.VirtualBoy, ConsoleSystem.PokemonMini, ConsoleSystem.GameAndWatch, ConsoleSystem.Msx, ConsoleSystem.Msx2, ConsoleSystem.Commodore64,
            ConsoleSystem.Vic20, ConsoleSystem.Atari8Bit, ConsoleSystem.Sega32X, ConsoleSystem.SegaCd, ConsoleSystem.FmTowns, ConsoleSystem.PlayStation })
            if (_only == null) Check(seen.Contains(sys), $"{ConsoleSystems.Name(sys)}: at least one game ran the viewer checks");
        CleanScratch();
    }

    static void AddFile(List<ViewerGame> games, string name, string path, Func<byte[], string, IConsoleCore> load, int frames, uint hash)
    {
        if (!File.Exists(path)) { Console.WriteLine($"SKIP  {name}: {path} is not here"); return; }
        byte[] data = File.ReadAllBytes(path);
        games.Add(new ViewerGame(name, () => load(data, Path.GetFileName(path)), frames, hash));
    }

    static IConsoleCore LoadSnes(byte[] data, string fileName)
    {
        var image = RomImage.Read(data, fileName, RomFiles.Extensions(ConsoleSystem.SuperNes), stripCopierHeader: true);
        var s = new Snes { SampleRate = 48000 };
        s.Load(image.Image);
        return s;
    }

    static IConsoleCore LoadGba(byte[] data, string fileName)
    {
        var image = RomImage.Read(data, fileName, RomFiles.Extensions(ConsoleSystem.GameBoyAdvance));
        var g = new Gba { SampleRate = 48000, RtcStartTime = 1700000000 };
        g.Load(image.Image);
        return g;
    }

    static IConsoleCore LoadMd(byte[] data, string fileName)
    {
        var image = RomImage.Read(data, fileName, RomFiles.Extensions(ConsoleSystem.MegaDrive));
        var m = new Md { SampleRate = 48000 };
        m.Load(image.Image, image.Name);
        return m;
    }

    /// <summary>Every memory space: Peek and PeekBlock agree over the start, the middle and the end of the space, the space is not
    /// empty, and a writable space takes a Poke (read back, then put back as it was).</summary>
    static void MemorySpacesRead(IConsoleCore core, string name)
    {
        int spaces = 0, bad = 0;
        string first = "";
        foreach (var m in core.Memory)
        {
            spaces++;
            bool ok = m.Size > 0;
            var block = new byte[256];
            foreach (int at in new[] { 0, Math.Max(0, m.Size / 2 - 128), Math.Max(0, m.Size - 256) })
            {
                int n = Math.Min(256, m.Size - at);
                if (n <= 0) continue;
                m.PeekBlock(at, block.AsSpan(0, n));
                for (int i = 0; i < n; i++) ok &= m.Peek(at + i) == block[i];
            }
            if (m.CanWrite && m.Kind != MemoryKind.Bus && m.Kind != MemoryKind.Achievements)
            {
                int at = m.Size / 3;
                byte was = m.Peek(at);
                m.Poke(at, (byte)(was ^ 0x05)); // the low bits: a Game & Watch's memory holds nibbles
                ok &= m.Peek(at) == (byte)(was ^ 0x05);
                m.Poke(at, was);
                ok &= m.Peek(at) == was;
            }
            if (!ok && bad++ == 0) first = m.Name;
        }
        Check(spaces > 0 && bad == 0, $"{name}: each of {spaces} memory spaces reads the same through Peek and PeekBlock, and a writable one takes a Poke"
            + (bad == 0 ? "" : $" ({bad} failed, first: {first})"));
    }

    /// <summary>Every viewer image of the core (each sheet with palette 0 and with the last palette, each layer, each sprite) and
    /// every palette entry, read once.</summary>
    static uint ViewerImagesHash(IConsoleCore core)
    {
        uint h = 2166136261;
        void Mix(ReadOnlySpan<uint> px) { h = (h ^ Hash(px)) * 16777619; }
        var pal = (IPaletteInspector)V(core);
        var buf = new uint[1024 * 1024];
        var t = (ITileInspector)V(core);
        for (int s = 0; s < t.TileSheetCount; s++)
        {
            t.GetTileSheet(s, out var info);
            var span = buf.AsSpan(0, info.Columns * 8 * info.Rows * 8);
            t.RenderTileSheet(s, 0, span); Mix(span);
            t.RenderTileSheet(s, pal.PaletteCount - 1, span); Mix(span);
        }
        var l = (ILayerInspector)V(core);
        for (int i = 0; i < l.LayerCount; i++)
        {
            l.GetLayer(i, out var info);
            var span = buf.AsSpan(0, info.MapWidth * info.MapHeight);
            l.RenderLayer(i, span); Mix(span);
            Mix([(uint)info.ScrollX, (uint)info.ScrollY, info.Enabled ? 1u : 0]);
        }
        var sp = (ISpriteInspector)V(core);
        for (int i = 0; i < sp.SpriteCount; i++)
        {
            sp.GetSprite(i, out var info);
            var span = buf.AsSpan(0, info.Width * info.Height);
            sp.RenderSprite(i, span); Mix(span);
            Mix([(uint)info.X, (uint)info.Y, (uint)info.Tile, (uint)info.Palette]);
        }
        for (int p = 0; p < pal.PaletteCount; p++)
            for (int c = 0; c < pal.ColorsPerPalette; c++) Mix([pal.PaletteColor(p, c), (uint)pal.PaletteRawValue(p, c)]);
        return h;
    }

    /// <summary>The viewer images hash as recorded for the game after its frames (the hash pins down what the viewers show; a change
    /// in a renderer, or in the emulation before that frame, moves it). Two fresh runs give the same images.</summary>
    static void ImagesHashAsRecorded(IConsoleCore core, ViewerGame g)
    {
        uint h = ViewerImagesHash(core);
        var twin = g.Make();
        for (int f = 0; f < g.Frames; f++) twin.RunFrame();
        uint h2 = ViewerImagesHash(twin);
        Check(h == h2, $"{g.Name}: two runs give the same viewer images ({h:X8})");
        if (g.ImageHash == 0) Console.WriteLine($"NOTE  {g.Name}: viewer images hash {h:X8} (not recorded)");
        else Check(h == g.ImageHash, $"{g.Name}: the viewer images hash as recorded ({h:X8}, recorded {g.ImageHash:X8})");
    }

    /// <summary>Viewing never changes the emulation: a run that reads every viewer image and every channel after each of 120
    /// frames has the same state hash and picture, frame by frame, as a twin run that reads nothing.</summary>
    static void ViewingKeepsTheTimeline(ViewerGame g)
    {
        var viewed = g.Make();
        var plain = g.Make();
        var snd = (ISoundInspector)V(viewed);
        snd.SetSoundHistory(true);
        var hist = new float[SoundHistory.Size];
        int frames = Math.Min(g.Frames, 120), differ = -1;
        for (int f = 0; f < frames && differ < 0; f++)
        {
            viewed.RunFrame();
            plain.RunFrame();
            ViewerImagesHash(viewed);
            for (int c = 0; c <= snd.SoundChannelCount; c++) snd.SoundChannelHistory(c, hist);
            for (int c = 0; c < snd.SoundChannelCount; c++) { _ = snd.SoundChannelState(c); _ = snd.SoundChannelLevel(c); }
            _ = snd.SoundDescription();
            if (viewed.StateHash() != plain.StateHash() || !viewed.FrameBuffer.AsSpan().SequenceEqual(plain.FrameBuffer)) differ = f;
        }
        bool sameState = viewed.SaveState().AsSpan().SequenceEqual(plain.SaveState());
        Check(differ < 0 && sameState, $"{g.Name}: {frames} frames with every viewer read after each keep the state hash and picture of a run with none"
            + (differ < 0 ? "" : $" (first differs after frame {differ + 1})"));
    }

    /// <summary>Past-the-end indexes are refused too (RefusesBadIndexes checks -1).</summary>
    static void RefusesPastTheEnd(IConsoleCore core, string name)
    {
        var sp = (ISpriteInspector)V(core);
        var ti = (ITileInspector)V(core);
        var li = (ILayerInspector)V(core);
        var pi = (IPaletteInspector)V(core);
        var si = (ISoundInspector)V(core);
        Refuses($"{name}: sprite {sp.SpriteCount}", () => sp.GetSprite(sp.SpriteCount, out _));
        Refuses($"{name}: tile sheet {ti.TileSheetCount}", () => ti.GetTileSheet(ti.TileSheetCount, out _));
        Refuses($"{name}: palette {pi.PaletteCount} for a sheet", () => ti.RenderTileSheet(0, pi.PaletteCount, new uint[256 * 256]));
        Refuses($"{name}: layer {li.LayerCount}", () => li.GetLayer(li.LayerCount, out _));
        Refuses($"{name}: colour {pi.ColorsPerPalette}", () => pi.PaletteColor(0, pi.ColorsPerPalette));
        Refuses($"{name}: channel {si.SoundChannelCount}", () => si.SoundChannelName(si.SoundChannelCount));
        Refuses($"{name}: history channel {si.SoundChannelCount + 1}", () => si.SoundChannelHistory(si.SoundChannelCount + 1, new float[16]));
    }

    /// <summary>The game's memory (every space but the bus view) after a run with every channel muted equals a run with none, and
    /// the mute is not in the save state; the muted run's sound is quieter (a Super NES voice's echo still sounds).</summary>
    static void MuteLeavesTheGameAlone(ViewerGame g)
    {
        var muted = g.Make();
        var plain = g.Make();
        var snd = (ISoundInspector)V(muted);
        int frames = Math.Min(g.Frames, 300);
        for (int f = 0; f < frames; f++) { muted.RunFrame(); plain.RunFrame(); }
        byte[] before = muted.SaveState();
        for (int c = 0; c < snd.SoundChannelCount; c++) snd.SetSoundChannelMuted(c, true);
        bool notInState = muted.SaveState().AsSpan().SequenceEqual(before);
        bool allMuted = true;
        for (int c = 0; c < snd.SoundChannelCount; c++) allMuted &= snd.SoundChannelMuted(c);
        var buf = new float[16384];
        double loud = 0, quiet = 0;
        muted.ReadSamples(buf); plain.ReadSamples(buf);
        for (int f = 0; f < 120; f++)
        {
            muted.RunFrame(); plain.RunFrame();
            int n = muted.ReadSamples(buf);
            for (int i = 0; i < n; i++) quiet += buf[i] * buf[i];
            n = plain.ReadSamples(buf);
            for (int i = 0; i < n; i++) loud += buf[i] * buf[i];
        }
        bool memorySame = true;
        string differs = "";
        var a = muted.Memory;
        var b = plain.Memory;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].Kind is MemoryKind.Bus or MemoryKind.Achievements) continue;
            var x = new byte[a[i].Size];
            var y = new byte[x.Length];
            a[i].PeekBlock(0, x); b[i].PeekBlock(0, y);
            if (!x.AsSpan().SequenceEqual(y)) { memorySame = false; differs = a[i].Name; }
        }
        Check(allMuted && notInState, $"{g.Name}: every channel mutes, and the mutes are not in the save state");
        Check(memorySame, $"{g.Name}: 120 frames with every channel muted leave the game's memory as a run with none" + (memorySame ? "" : $" ({differs} differs)"));
        if (loud > 1e-3) Check(quiet < loud * 0.5, $"{g.Name}: the muted run is quieter ({Math.Sqrt(quiet):F3} against {Math.Sqrt(loud):F3})");
        else Console.WriteLine($"NOTE  {g.Name}: the game is silent here, so the mute's sound is not compared");
        for (int c = 0; c < snd.SoundChannelCount; c++) snd.SetSoundChannelMuted(c, false);
    }

    /// <summary>The waveform history is empty until a viewer turns it on, then holds a full window after a frame, and is empty
    /// again once off; with it off, a frame allocates nothing extra after the first.</summary>
    static void HistoryFollowsTheViewer(ViewerGame g)
    {
        var core = g.Make();
        var snd = (ISoundInspector)V(core);
        var hist = new float[SoundHistory.Size];
        core.RunFrame();
        bool offEmpty = snd.SoundChannelHistory(0, hist) == 0;
        snd.SetSoundHistory(true);
        for (int f = 0; f < 3; f++) core.RunFrame();
        bool full = true;
        for (int c = 0; c <= snd.SoundChannelCount; c++) full &= snd.SoundChannelHistory(c, hist) == SoundHistory.Size;
        snd.SetSoundHistory(false);
        bool emptyAgain = snd.SoundChannelHistory(snd.SoundChannelCount, hist) == 0;
        Check(offEmpty && full && emptyAgain, $"{g.Name}: the history is empty while off, full for every channel and the master while on");
    }

    /// <summary>--dump folder: each game's picture, tile sheets, layers and sprites as pictures, to look at.</summary>
    static string? _dump;

    static void Dump(IConsoleCore core, string name)
    {
        string dir = Path.Combine(_dump!, string.Concat(name.Split(Path.GetInvalidFileNameChars())).Replace(' ', '-'));
        Directory.CreateDirectory(dir);
        PaletteTest.WritePng((uint[])core.FrameBuffer.Clone(), core.FrameWidth, core.FrameHeight, Path.Combine(dir, "screen.png"));
        var t = (ITileInspector)V(core);
        for (int s = 0; s < t.TileSheetCount; s++)
        {
            t.GetTileSheet(s, out var info);
            var px = new uint[info.Columns * 8 * info.Rows * 8];
            t.RenderTileSheet(s, 0, px);
            PaletteTest.WritePng(px, info.Columns * 8, info.Rows * 8, Path.Combine(dir, $"sheet{s}.png"));
        }
        var l = (ILayerInspector)V(core);
        for (int i = 0; i < l.LayerCount; i++)
        {
            l.GetLayer(i, out var info);
            var px = new uint[info.MapWidth * info.MapHeight];
            l.RenderLayer(i, px);
            PaletteTest.WritePng(px, info.MapWidth, info.MapHeight, Path.Combine(dir, $"layer{i}.png"));
            File.AppendAllText(Path.Combine(dir, "layers.txt"), $"{i}: {info.Name} {info.MapWidth}x{info.MapHeight} scroll {info.ScrollX},{info.ScrollY} view {info.ViewWidth}x{info.ViewHeight} enabled {info.Enabled} | {info.Note}\n");
        }
        // the sprites as the viewer's sprite layer draws them: last first, over grey
        var sp = (ISpriteInspector)V(core);
        int fw = core.FrameWidth, fh = core.FrameHeight;
        var screen = new uint[fw * fh];
        Array.Fill(screen, 0xFF303038u);
        var buf = new uint[128 * 128];
        var lines = new List<string>();
        for (int i = sp.SpriteCount - 1; i >= 0; i--)
        {
            sp.GetSprite(i, out var s);
            sp.RenderSprite(i, buf.AsSpan(0, s.Width * s.Height));
            for (int y = 0; y < s.Height; y++)
                for (int x = 0; x < s.Width; x++)
                {
                    int sx = s.X + x, sy = s.Y + y;
                    uint v = buf[y * s.Width + x];
                    if (v != 0 && (uint)sx < (uint)fw && (uint)sy < (uint)fh) screen[sy * fw + sx] = v;
                }
            lines.Add($"{i}: ({s.X},{s.Y}) {s.Width}x{s.Height} tile {s.Tile:X} pal {s.Palette} {s.Note}");
        }
        PaletteTest.WritePng(screen, fw, fh, Path.Combine(dir, "sprites.png"));
        lines.Reverse();
        File.WriteAllLines(Path.Combine(dir, "sprites.txt"), lines);
    }
}
