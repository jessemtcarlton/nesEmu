using System.Reflection;
using CommodoreCore;
using NesCore.Media;
using NesCore.Systems;

// cbmtest's media checks: a disk put in reaches the virtual drive and the true 1541, a state puts its disks back, a state the bay
// refuses leaves the machine as it was, and the message a refused state gives names the setting that makes it load. In its own file
// (the same class, partial) so the Commodore branches touch CbmTest.cs as little as possible.
static partial class CbmTest
{
    /// <summary>A blank D64 named <paramref name="name"/>; with <paramref name="mark"/> not 0 its byte 0x1000 is changed (a disk changed
    /// outside since a state was saved: the same name, other bytes).</summary>
    static MediaImage Disk(string name, byte mark = 0)
    {
        byte[] data = CbmDisk.Blank(name, "BR");
        if (mark != 0) data[0x1000] = mark;
        return new MediaImage(name, name + ".d64", data);
    }

    /// <summary>A machine with the disks in its bay (the first one is the content of the game, so its CRC is the game's), on the built-in
    /// firmware, or on the original firmware with a 1541 ROM (the true drive).</summary>
    static CbmMachine WithDisks(CbmKind kind, bool trueDrive, params MediaImage[] disks)
    {
        CbmMachine m = kind == CbmKind.C64 ? new C64() : new Vic20();
        m.SampleRate = 44100;
        if (trueDrive) { m.SetOriginals(FakeOriginals(true)); m.FirmwareChoice = CbmFirmwareChoice.Original; }
        else m.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
        m.Load("disk0.d64", disks[0].Data, [], new MediaSet(disks));
        Frames(m, 20);
        return m;
    }

    static object Field(object o, string name) =>
        o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(o)!;

    static void SetField(object o, string name, object v) =>
        o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(o, v);

    static object? TrueDriveOf(CbmMachine m) => m.GetType().GetField("TrueDrive")?.GetValue(m);

    static int DiskChangeCycles() => (int)typeof(Drive1541).GetField("DiskChangeCycles", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    static bool Lists(VirtualDrive d, string disk) => d.DirectoryListing().AsSpan().IndexOf(CbmDisk.Petscii(disk)) >= 0;

    static int ChannelMode(VirtualDrive d, int channel) => Convert.ToInt32(Channels(d, "_mode").GetValue(channel));

    /// <summary>Opens channel 2 of the virtual drive as a direct-access buffer with data (what OPEN 2,8,2 with "#" leaves).</summary>
    static byte[] OpenChannel(VirtualDrive d)
    {
        var buffer = new byte[256];
        for (int i = 0; i < buffer.Length; i++) buffer[i] = (byte)(i * 11 + 3);
        Channels(d, "_data").SetValue(buffer, 2);
        SetItem(Channels(d, "_mode"), 2, 3);
        SetItem(Channels(d, "_length"), 2, 256);
        return buffer;
    }

    /// <summary>A media swap (the bay's insert, which the app's command makes) reaches both drives: the virtual drive lists the new disk
    /// and closes the channel it had open on the old one; the true drive has the new image and starts its disk-change timer.</summary>
    static void MediaSwap(CbmKind kind, string n, bool trueDrive)
    {
        string d = trueDrive ? n + " with the true drive" : n;
        var a = Disk("ALPHA"); var b = Disk("BRAVO"); var c = Disk("CHARLIE");
        var m = WithDisks(kind, trueDrive, a, b, c);
        var vd = (VirtualDrive)Field(m, "Drive8");
        bool listedA = Lists(vd, "ALPHA");
        OpenChannel(vd);
        m.Media!.Insert(CbmMachine.SlotDisk, 1);
        bool listsB = Lists(vd, "BRAVO") && !Lists(vd, "ALPHA") && ReferenceEquals(Field(vd, "_image"), b);
        bool closed = ChannelMode(vd, 2) == 0;
        bool true1541 = true;
        if (trueDrive)
        {
            object t = TrueDriveOf(m)!;
            true1541 = ReferenceEquals(Field(t, "_image"), b) && Convert.ToInt32(Field(t, "_diskChange")) == DiskChangeCycles();
        }
        Check(listedA && listsB && closed && true1541,
            $"{d}: a media swap to BRAVO reaches both drives (the virtual drive lists BRAVO: {listsB}, its channel on ALPHA is closed: {closed}, the true drive has BRAVO and its disk-change timer started: {true1541})");
    }

    /// <summary>A state with ALPHA in the bay and its channel open, loaded while BRAVO is in the bay: the bay and both drives go back to
    /// ALPHA, and the channel is open again with its buffer.</summary>
    static void MediaSwapBack(CbmKind kind, string n, bool trueDrive)
    {
        string d = trueDrive ? n + " with the true drive" : n;
        var a = Disk("ALPHA"); var b = Disk("BRAVO"); var c = Disk("CHARLIE");
        var m = WithDisks(kind, trueDrive, a, b, c);
        var vd = (VirtualDrive)Field(m, "Drive8");
        byte[] buffer = OpenChannel(vd);
        byte[] state = m.SaveState();
        m.Media!.Insert(CbmMachine.SlotDisk, 1);
        bool swapped = ChannelMode(vd, 2) == 0 && Lists(vd, "BRAVO");
        string got = Refusal(m, state);
        var kept = (byte[]?)Channels(vd, "_data").GetValue(2);
        bool back = m.Media.Mounted(CbmMachine.SlotDisk) == 0 && ReferenceEquals(m.Media.Image(CbmMachine.SlotDisk), a)
            && ReferenceEquals(Field(vd, "_image"), a) && Lists(vd, "ALPHA") && !Lists(vd, "BRAVO")
            && ChannelMode(vd, 2) == 3 && kept != null && kept.AsSpan().SequenceEqual(buffer);
        bool true1541 = !trueDrive || ReferenceEquals(Field(TrueDriveOf(m)!, "_image"), a);
        Check(got == "loaded" && swapped && back && true1541,
            $"{d}: a state with ALPHA in the bay loads while BRAVO is in it: the bay and both drives are on ALPHA again, and its channel is open with its buffer ({got}; swapped {swapped}, back {back}, true drive {true1541})");
    }

    /// <summary>A state the bay refuses: a disk changed outside since (the same name, other bytes), another disk in its place, or the same
    /// disks opened in another order. Each refusal leaves the machine as it was (its state, the disk in the bay).</summary>
    static void MediaSwapRefusals(CbmKind kind, string n, bool trueDrive)
    {
        string d = trueDrive ? n + " with the true drive" : n;
        var a = Disk("ALPHA"); var b = Disk("BRAVO"); var c = Disk("CHARLIE");
        var source = WithDisks(kind, trueDrive, a, b, c);
        source.Media!.Insert(CbmMachine.SlotDisk, 1);
        byte[] state = source.SaveState(); // ALPHA, BRAVO, CHARLIE in the set; BRAVO in the bay
        var cases = new (string What, MediaImage[] Set)[]
        {
            ("BRAVO changed outside since", [a, Disk("BRAVO", 0x5A), c]),
            ("another disk in BRAVO's place", [a, Disk("DELTA"), c]),
            ("the same disks in another order", [a, c, b]),
        };
        foreach (var (what, set) in cases)
        {
            var m = WithDisks(kind, trueDrive, set);
            m.Media!.Insert(CbmMachine.SlotDisk, 1);
            uint before = m.StateHash();
            int mounted = m.Media.Mounted(CbmMachine.SlotDisk);
            string got = Refusal(m, state);
            bool same = got.Contains("not in this game's set", StringComparison.Ordinal) && m.StateHash() == before
                && m.Media.Mounted(CbmMachine.SlotDisk) == mounted;
            Check(same, $"{d}: a state refused for {what} leaves the machine as it was ({got}; same state {m.StateHash() == before}, same disk {m.Media.Mounted(CbmMachine.SlotDisk) == mounted})");
        }
    }

    /// <summary>A refused state names the setting that makes it load: a state made without the true 1541 loaded where it runs (the original
    /// firmware with a 1541 ROM) and the other way round, where the firmware choice is the cause. The missing-ROM message names the setting too.</summary>
    static void DriveMessages(CbmKind kind, string n)
    {
        var builtIn = Empty(kind);
        Frames(builtIn, 20);
        byte[] noDrive = builtIn.SaveState();
        var original = Empty(kind, false, FakeOriginals(true));
        Frames(original, 20);
        byte[] withDrive = original.SaveState();
        string onHere = Refusal(original, noDrive), offHere = Refusal(builtIn, withDrive);
        bool onOk = onHere.Contains("the 1541 drive is on here", StringComparison.Ordinal) && onHere.Contains("made without one", StringComparison.Ordinal)
            && onHere.Contains("Firmware setting", StringComparison.Ordinal);
        bool offOk = offHere.Contains("the 1541 drive is off here", StringComparison.Ordinal) && offHere.Contains("the built-in firmware is in use", StringComparison.Ordinal)
            && offHere.Contains("Firmware setting", StringComparison.Ordinal) && offHere.Contains("Import 1541 drive ROM", StringComparison.Ordinal);
        Check(onOk && offOk, $"{n}: a refused state names the Firmware setting, and the 1541 when the firmware is the cause ({onHere}; {offHere})");
        string set = kind == CbmKind.C64 ? "C64" : "VIC-20";
        string missing = BiosIds.Missing(kind == CbmKind.C64 ? ConsoleSystem.Commodore64 : ConsoleSystem.Vic20, 0x1234ABCD, "save state");
        Check(missing.Contains("Firmware setting", StringComparison.Ordinal) && missing.Contains($"Import {set} ROM set", StringComparison.Ordinal),
            $"{n}: the missing-ROM message names the Firmware setting and the import ({missing})");
    }
}
