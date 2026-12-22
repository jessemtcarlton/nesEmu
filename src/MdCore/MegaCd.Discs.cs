using NesCore;
using NesCore.Media;

namespace MdCore;

// The game's discs as removable media: the media bay has one CD drive; each disc of a multi-disc game is an image of the bay's
// set whose bytes are the disc's identity (CdImage.Identity: small, and what states and netplay compare), while the sectors are
// read from the disc's own files. A change of disc comes in the input frame (MediaCommand) and opens and closes the tray.
public sealed partial class MegaCd
{
    /// <summary>The media bay's one slot.</summary>
    public const int DriveSlot = 0;

    [NonState] readonly MediaBay _media = new([new MediaSlot("cd", "CD drive", MediaKind.CdRom, NesCore.Systems.RomFiles.CdExtensions)]);
    [NonState] CdImage[] _discs = [];
    [NonState] bool _quietMedia;

    /// <summary>The disc in the drive by its index in <see cref="Discs"/> (-1: none, the tray open): kept in states.</summary>
    int _discIndex = -1;

    /// <summary>The game's discs (the first is the one opened, or disc 1 of a set).</summary>
    public IReadOnlyList<CdImage> Discs => _discs;

    /// <summary>The bay the apps' Media menu shows.</summary>
    public MediaBay Media => _media;

    /// <summary>Sets the game's discs and puts <paramref name="first"/> in the drive (at power-on: no tray cycle). <paramref name="names"/>:
    /// the discs' names for menus and their file names.</summary>
    internal void SetDiscs(IReadOnlyList<CdImage> discs, IReadOnlyList<(string Name, string FileName)> names, int first)
    {
        _discs = [.. discs];
        var set = new MediaSet();
        for (int i = 0; i < _discs.Length; i++) set.Add(new MediaImage(names[i].Name, names[i].FileName, _discs[i].Identity()) { ReadOnly = true });
        _media.Changed -= OnMediaChanged;
        _media.Changed += OnMediaChanged;
        _media.Load(set);
        Quiet(() => _media.Insert(DriveSlot, first));
        _discIndex = first;
        InsertDisc(_discs[first], atPowerOn: true);
    }

    void Quiet(Action a)
    {
        _quietMedia = true;
        try { a(); }
        finally { _quietMedia = false; }
    }

    void OnMediaChanged(int slot)
    {
        if (_quietMedia || slot != DriveSlot) return;
        CatchUp(_md.NowMaster);
        _discIndex = _media.Mounted(DriveSlot);
        InsertDisc(_discIndex >= 0 && _discIndex < _discs.Length ? _discs[_discIndex] : null, atPowerOn: false);
    }

    /// <summary>After a state load: the disc the state had in the drive (by index; the set itself was checked by the state's
    /// identity), without a tray cycle.</summary>
    void RestoreDisc()
    {
        if (_discIndex >= _discs.Length) _discIndex = _discs.Length - 1;
        _disc = _discIndex >= 0 ? _discs[_discIndex] : null;
        Quiet(() =>
        {
            if (_discIndex >= 0) _media.Insert(DriveSlot, _discIndex);
            else _media.Apply(new MediaCommand(MediaAction.Eject, DriveSlot, 0));
        });
    }

    /// <summary>Closes the discs' files (the game was closed).</summary>
    internal void CloseDiscs()
    {
        foreach (var d in _discs) d.Dispose();
        _discs = [];
        _disc = null;
        _media.Load(new MediaSet());
    }
}
