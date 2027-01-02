using System.IO.Compression;
using NesCore.Media;
using NesCore.Systems;

/// <summary>
/// mediatest: the shared removable-media layer (NesCore/Media): commands in the input frame, the queue, the bay's insert / eject /
/// next / side / write-protect, images' write overlays (blocks, revert), bay state round trip and refusal of another set without
/// changing anything, the per-game overlay files (the user's image untouched), and sets from a zip, an .m3u and "(Disk n of m)"
/// siblings. Exit code 1 on any failure. Each machine's drives are tested with its core.
/// </summary>
static class MediaTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    static readonly string[] Ext = [".d64"];
    static MediaImage Img(string name, int size, byte fill) { var d = new byte[size]; Array.Fill(d, fill); return new MediaImage(name, name + ".d64", d); }

    static MediaBay Bay(out MediaSet set)
    {
        set = new MediaSet([Img("Disk 1", 1000, 1), Img("Disk 2", 1000, 2), Img("Disk 3", 700, 3)]);
        set[1].Sides = 2;
        var bay = new MediaBay([new MediaSlot("drive8", "Drive 8", MediaKind.Floppy, Ext) { Writable = true }, new MediaSlot("tape", "Tape", MediaKind.Tape, [".tap"])]);
        bay.Load(set);
        bay.Insert(0, 0);
        return bay;
    }

    public static int Run(string[] args)
    {
        _ = args;
        Commands();
        BayActions();
        Overlays();
        States();
        StateCopies();
        Files();
        _fail += MediaCdTest.Run();
        _fail += ArchiveTest.RunAll(300); // the 7z reader (ArchiveTest.cs; archivetest runs its fuzzer longer)
        _fail += MediaMusicStateTest.Run(Path.Combine(Path.GetTempPath(), "BeamRacer-mediatest-music-" + Environment.ProcessId));
        Console.WriteLine(_fail == 0 ? "mediatest: all passed" : $"mediatest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static void Commands()
    {
        var f = new InputFrame();
        new MediaCommand(MediaAction.Side, 3, 1).WriteTo(ref f);
        Check(MediaCommand.From(f) == new MediaCommand(MediaAction.Side, 3, 1) && f[InputFrame.MediaOffset] == (3 << 5 | 3) && f[InputFrame.MediaOffset + 1] == 1
              && InputFrame.MediaOffset == InputFrame.Size - 2, "command: two bytes at the end of the frame");
        Check(MediaCommand.From(new InputFrame()).IsNone, "command: zero is none");
        var q = new MediaQueue();
        q.Post(new MediaCommand(MediaAction.Eject, 0, 0)); q.Post(new MediaCommand(MediaAction.Insert, 0, 2));
        var a = new InputFrame(); q.Fill(ref a);
        var b = new InputFrame(); q.Fill(ref b);
        var c = new InputFrame(); c[InputFrame.MediaOffset] = 0xFF; q.Fill(ref c);
        Check(MediaCommand.From(a).Action == MediaAction.Eject && MediaCommand.From(b).Argument == 2 && MediaCommand.From(c).IsNone, "queue: one command per frame, cleared after");
        Check(Throws(() => _ = new InputKeyboard("K", InputFrame.MediaOffset - 10, [new KeyboardKey("A", "A", 80, 0, 0)])), "command: a keyboard may not use the media bytes");
    }

    static bool Throws(Action a) { try { a(); return false; } catch (ArgumentException) { return true; } }

    static void BayActions()
    {
        var bay = Bay(out var set);
        int changes = 0; bay.Changed += _ => changes++;
        Check(bay.Image(0) == set[0] && bay.Image(1) == null && bay.SlotFor("x.TAP") == 1 && bay.SlotFor("x.prg") == -1, "bay: first disk in, tape empty, slots by extension");
        Check(bay.Apply(new MediaCommand(MediaAction.Next, 0, 0)) && bay.Mounted(0) == 1, "bay: next disk");
        Check(bay.Apply(new MediaCommand(MediaAction.Side, 0, 1)) && bay.Side(0) == 1 && !bay.Apply(new MediaCommand(MediaAction.Side, 0, 2)), "bay: flip side (no third side)");
        bay.Apply(new MediaCommand(MediaAction.Next, 0, 0)); bay.Apply(new MediaCommand(MediaAction.Next, 0, 0));
        Check(bay.Mounted(0) == 0 && bay.Side(0) == 0, "bay: next wraps to the first disk, side 0");
        Check(!bay.WriteProtected(0) && bay.Apply(new MediaCommand(MediaAction.WriteProtect, 0, 1)) && bay.WriteProtected(0), "bay: write-protect switch");
        Check(bay.WriteProtected(1), "bay: an empty or read-only slot is protected");
        Check(bay.Apply(new MediaCommand(MediaAction.Eject, 0, 0)) && bay.Image(0) == null && !bay.Apply(new MediaCommand(MediaAction.Eject, 0, 0)), "bay: eject (twice is nothing)");
        Check(!bay.Apply(new MediaCommand(MediaAction.Insert, 0, 9)) && !bay.Apply(new MediaCommand(MediaAction.Insert, 7, 0)), "bay: commands that do not fit are ignored");
        Check(changes == 5, $"bay: the core hears every change ({changes})");
    }

    static void Overlays()
    {
        var img = Img("Disk", 1000, 0);
        img.Write(5, 0);
        Check(!img.Changed && !img.Modified, "image: writing the same value changes nothing");
        img.Write(300, 7); img.Write(999, 9);
        Check(img.Changed && img.Modified && img.Data[300] == 7, "image: writes change the working copy");
        var ov = img.OverlayBytes();
        Check(ov.Length == 12 + 2 * 4 + 256 + (1000 - 768), $"image: the overlay holds only the written blocks ({ov.Length} bytes)");
        var fresh = Img("Disk", 1000, 0);
        fresh.ApplyOverlay(ov);
        Check(fresh.Data.AsSpan().SequenceEqual(img.Data) && fresh.Changed, "image: overlay applied to a fresh copy");
        var other = Img("Other", 1000, 1);
        bool refused = false;
        try { other.ApplyOverlay(ov); } catch (InvalidDataException) { refused = true; }
        Check(refused && other.Data.All(x => x == 1), "image: another image's overlay is refused, nothing changed");
        img.Revert();
        Check(!img.Changed && img.Data.All(x => x == 0), "image: revert");
    }

    static void States()
    {
        var bay = Bay(out var set);
        bay.Apply(new MediaCommand(MediaAction.Next, 0, 0)); bay.Apply(new MediaCommand(MediaAction.Side, 0, 1));
        set[1].Write(10, 0x55);
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) bay.WriteState(w);
        var state = ms.ToArray();
        set[1].Write(10, 0x66); set[2].Write(0, 9);
        bay.Apply(new MediaCommand(MediaAction.Eject, 0, 0));
        bay.ReadState(new BinaryReader(new MemoryStream(state)));
        Check(bay.Mounted(0) == 1 && bay.Side(0) == 1 && set[1].Data[10] == 0x55 && set[2].Data[0] == 3, "state: what was inserted and written comes back");
        var bay2 = Bay(out var set2);
        set2[2].Write(0, 1);
        var other = new MediaBay(bay2.Slots);
        other.Load(new MediaSet([Img("Disk 1", 1000, 1), Img("Disk 2", 1000, 9), Img("Disk 3", 700, 3)]));
        other.Insert(0, 2);
        bool refused = false;
        try { other.ReadState(new BinaryReader(new MemoryStream(state))); } catch (InvalidDataException) { refused = true; }
        Check(refused && other.Mounted(0) == 2, "state: another set of images is refused and nothing changes");
        var cut = state.AsSpan(0, state.Length - 5).ToArray();
        refused = false;
        try { bay.ReadState(new BinaryReader(new MemoryStream(cut))); } catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { refused = true; }
        Check(refused, "state: a truncated state is refused");
    }

    /// <summary>A state load of a bay whose disk was written keeps the disk's working copy (rewind, netplay rollback and run-ahead load
    /// a state every frame): 200 loads of a bay, and 200 loads of a C64 with its disk written, allocate far less than a copy of the
    /// disk each.</summary>
    static void StateCopies()
    {
        var img = new MediaImage("Disk", "Disk.d64", new byte[174848]);
        var bay = new MediaBay([new MediaSlot("drive8", "Drive 8", MediaKind.Floppy, Ext) { Writable = true }]);
        bay.Load(new MediaSet([img]));
        bay.Insert(0, 0);
        img.Write(5000, 0x42);
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) bay.WriteState(w);
        byte[] state = ms.ToArray();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) bay.ReadState(new BinaryReader(new MemoryStream(state)));
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(img.Data[5000] == 0x42 && img.Changed, "state: a load of a written disk keeps the disk's written block");
        Check(used < 4 << 20, $"state: 200 loads of a bay with a written disk allocate {used >> 10} KB (a copy of the disk is {img.Length >> 10} KB)");

        var c64 = CbmTest.Empty(CommodoreCore.CbmKind.C64);
        var content = CommodoreCore.CbmContent.Open(new byte[174848], "Disk.d64", null, siblings: false);
        content.LoadInto(c64);
        c64.Media!.Image(0)!.Write(5000, 0x42);
        byte[] machine = c64.SaveState();
        long before64 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) c64.LoadState(machine);
        long used64 = GC.GetAllocatedBytesForCurrentThread() - before64;
        Check(c64.Media.Image(0)!.Data[5000] == 0x42, "state: a C64 state load keeps the written disk block");
        // the machine's own state work is most of this; the disk's share is what the bay check above measures
        Console.WriteLine($"      measured: 200 loads, bay alone {used >> 10} KB; C64 with a written 170 KB disk {used64 >> 10} KB");
    }

    static void Files()
    {
        string dir = Path.Combine(Path.GetTempPath(), "beamracer-mediatest-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            for (int i = 1; i <= 3; i++) File.WriteAllBytes(Path.Combine(dir, $"Game (USA) (Disk {i} of 3).d64"), Enumerable.Repeat((byte)i, 300).ToArray());
            File.WriteAllBytes(Path.Combine(dir, "Other (Disk 2 of 3).d64"), new byte[10]);
            var set = MediaSet.Open(Path.Combine(dir, "Game (USA) (Disk 2 of 3).d64"), Ext);
            Check(set.Count == 3 && set[0].Data[0] == 2 && set[1].Data[0] == 1 && set[2].Data[0] == 3 && set[0].Name == "Disk 2 of 3",
                "set: the opened disk first, then its siblings in order (not another game's)");
            File.WriteAllText(Path.Combine(dir, "game.m3u"), "# list\nGame (USA) (Disk 3 of 3).d64\n\nGame (USA) (Disk 1 of 3).d64\n");
            set = MediaSet.Open(Path.Combine(dir, "game.m3u"), Ext);
            Check(set.Count == 2 && set[0].Data[0] == 3 && set[1].Data[0] == 1, "set: an .m3u playlist in its order");
            string zip = Path.Combine(dir, "multi.zip");
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                foreach (var (n, v) in new[] { ("b (Disk 10 of 10).d64", 10), ("b (Disk 2 of 10).d64", 2), ("readme.txt", 0) })
                    using (var s = z.CreateEntry(n).Open()) s.Write(Enumerable.Repeat((byte)v, 50).ToArray());
            }
            set = MediaSet.Open(zip, Ext);
            Check(set.Count == 2 && set[0].Data[0] == 2 && set[1].Data[0] == 10, "set: a zip's images in disk order, other files left out");
            bool refused = false;
            try { MediaSet.Open(zip, [".tap"]); } catch (InvalidDataException) { refused = true; }
            Check(refused, "set: a file without usable images is refused with a message");
            // overlays next to the saves; the user's file untouched
            string img = Path.Combine(dir, "Game (USA) (Disk 1 of 3).d64");
            var before = File.ReadAllBytes(img);
            set = MediaSet.Open(img, Ext, siblings: false);
            set[0].Write(100, 0xEE);
            string saveBase = Path.Combine(dir, "saves", "Game");
            MediaOverlay.SaveModified(saveBase, set);
            Check(File.Exists(MediaOverlay.PathFor(saveBase, set[0])) && !set[0].Modified && File.ReadAllBytes(img).SequenceEqual(before), "overlay file written, the image untouched");
            var again = MediaSet.Open(img, Ext, siblings: false);
            var problems = MediaOverlay.LoadAll(saveBase, again);
            Check(problems.Count == 0 && again[0].Data[100] == 0xEE && again[0].Data[99] == 1, "overlay file applied when the game opens again");
            File.WriteAllBytes(MediaOverlay.PathFor(saveBase, again[0]), [1, 2, 3]);
            var third = MediaSet.Open(img, Ext, siblings: false);
            problems = MediaOverlay.LoadAll(saveBase, third);
            Check(problems.Count == 1 && third[0].Data[100] == 1, "a damaged overlay file is reported and the disk starts as the original");
            again[0].Revert();
            MediaOverlay.SaveModified(saveBase, again);
            Check(!File.Exists(MediaOverlay.PathFor(saveBase, again[0])), "an image back to its original removes the overlay file");
            Check(MediaSet.SiblingPattern("X (Side B).d64") == MediaSet.SiblingPattern("X (Side A).d64") && MediaSet.SiblingPattern("X.d64") == null,
                "set: sides are siblings too; a plain name has none");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
