using NesCore;
using NesCore.Media;

namespace NesEmu;

/// <summary>One item of the Media or Disk menu: text with an &amp; before its access key (a name's own &amp; doubled), whether it is
/// ticked or can be chosen, what choosing it does, and its submenu.</summary>
public sealed record MediaMenuItem(string Text, bool Checked = false, bool Enabled = true, Action? Click = null, IReadOnlyList<MediaMenuItem>? Items = null)
{
    /// <summary>A separator line.</summary>
    public bool IsSeparator => Text.Length == 0;
    public static readonly MediaMenuItem Separator = new("");
}

/// <summary>
/// The Media menu (every core with removable media: disk drives, tape decks, CD drives, a game's other discs, through its
/// <see cref="MediaBay"/>) and the NES Disk menu (Famicom Disk System sides), the same in the Windows app and the cross-platform
/// app. A change is queued as input (<see cref="EmulatorHost.PostMedia"/>), so it is in movies, netplay and rewind; a movie that
/// plays and a netplay guest cannot change disks. Each item says what it did through the status line it is given.
/// </summary>
public static class MediaMenuModel
{
    public const string NoDrives = "(no drives)";
    public const string MenuTip = "Insert, swap and eject the game's disks, tapes and discs.";
    public const string RevertTitle = "Revert disk";

    static string Esc(string name) => name.Replace("&", "&&", StringComparison.Ordinal);

    /// <summary>The Media menu: a submenu per drive (its images, Next disk, the sides, Eject, Write protect, Revert); empty when the
    /// game has no drives. <paramref name="revert"/> asks and reverts (<see cref="RevertQuestion"/>, <see cref="Revert"/>).</summary>
    public static List<MediaMenuItem> Bay(EmulatorHost host, Action<string> status, Action<int> revert)
    {
        ArgumentNullException.ThrowIfNull(host);
        var list = new List<MediaMenuItem>();
        var bay = host.MediaBay;
        if (bay == null) return list;
        MediaSet set;
        int[] mounted, sides;
        bool[] protect;
        lock (host.EmuLock)
        {
            set = bay.Set;
            mounted = [.. Enumerable.Range(0, bay.Slots.Count).Select(bay.Mounted)];
            sides = [.. Enumerable.Range(0, bay.Slots.Count).Select(bay.Side)];
            protect = [.. Enumerable.Range(0, bay.Slots.Count).Select(bay.Protected)];
        }
        void Post(MediaCommand c, string done) => status(PostText(host, c, done));
        for (int s = 0; s < bay.Slots.Count; s++)
        {
            var slot = bay.Slots[s];
            int si = s;
            bool has = mounted[s] >= 0 && mounted[s] < set.Count;
            var sub = new List<MediaMenuItem>();
            for (int i = 0; i < set.Count; i++)
            {
                if (!slot.Takes(set[i].FileName)) continue;
                int ii = i;
                sub.Add(new MediaMenuItem(Esc(set[i].Name), mounted[s] == i, true, () => Post(new MediaCommand(MediaAction.Insert, si, ii), "Inserted " + set[ii].Name)));
            }
            if (sub.Count > 0) sub.Add(MediaMenuItem.Separator);
            sub.Add(new MediaMenuItem("&Next disk", false, set.Count > 1 || mounted[s] < 0, () => Post(new MediaCommand(MediaAction.Next, si, 0), "Next disk")));
            if (has && set[mounted[s]].Sides > 1)
                for (int side = 0; side < set[mounted[s]].Sides; side++)
                {
                    int sd = side;
                    string name = "Side " + (char)('A' + side);
                    sub.Add(new MediaMenuItem(name, sides[s] == side, true, () => Post(new MediaCommand(MediaAction.Side, si, sd), name)));
                }
            if (slot.Removable) sub.Add(new MediaMenuItem("&Eject", false, has, () => Post(new MediaCommand(MediaAction.Eject, si, 0), "Ejected")));
            if (slot.Writable)
            {
                bool p = protect[s];
                sub.Add(new MediaMenuItem("&Write protect", p, true, () => Post(new MediaCommand(MediaAction.WriteProtect, si, p ? 0 : 1), p ? "Write protection off" : "Write protected")));
                sub.Add(new MediaMenuItem("&Revert disk to the original…", false, has, () => revert(si)));
            }
            list.Add(new MediaMenuItem(Esc(slot.Name + (has ? ": " + set[mounted[s]].Name : ": empty")), Items: sub));
        }
        return list;
    }

    /// <summary>Queues a media change, or says why not (a movie plays, or a netplay guest); the status line.</summary>
    public static string PostText(EmulatorHost host, MediaCommand c, string done)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.Movies.Mode == MovieMode.Playing) return "A movie is playing: media changes come from the movie";
        if (host.Netplay != null && host.Netplay.PlayerIndex != 0) return "In netplay only the host changes disks";
        host.PostMedia(c);
        return done;
    }

    /// <summary>Why a disk cannot be reverted now, or null.</summary>
    public static string? RevertRefusal(EmulatorHost host) => host.Netplay != null || host.Movies.Active ? "Not during netplay or a movie" : null;

    /// <summary>The question before reverting the disk in <paramref name="slot"/>, or null when it holds none.</summary>
    public static string? RevertQuestion(EmulatorHost host, int slot) =>
        host.MediaBay?.Image(slot) is { } img ? $"Forget everything the machine wrote to {img.Name} and go back to the original image?" : null;

    /// <summary>Forgets what the machine wrote to the disk in <paramref name="slot"/>; the status line.</summary>
    public static string Revert(EmulatorHost host, int slot)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (RevertRefusal(host) is { } no) return no;
        var img = host.MediaBay?.Image(slot);
        if (img == null) return "No disk in the drive";
        lock (host.EmuLock) img.Revert();
        return img.Name + " is the original again";
    }

    /// <summary>The Famicom Disk System's sides (the NES Disk menu, before its BIOS items): Eject, a side each, Switch side (last;
    /// its hotkey is shown beside it by the app).</summary>
    public static List<MediaMenuItem> Fds(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        int sides = host.DiskSides, cur = host.DiskSide;
        var list = new List<MediaMenuItem> { new("&Eject disk", sides > 0 && cur == -1, sides > 0, host.EjectDisk) };
        for (int i = 0; i < sides; i++)
        {
            int s = i;
            list.Add(new MediaMenuItem($"Insert disk {(s / 2) + 1} side {(char)('A' + (s & 1))}", cur == s, true, () => host.InsertDisk(s)));
        }
        list.Add(new MediaMenuItem("&Switch side / next disk", false, sides > 0, host.NextDiskSide));
        return list;
    }
}
