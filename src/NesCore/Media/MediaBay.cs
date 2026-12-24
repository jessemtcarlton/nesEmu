using NesCore.Systems;

namespace NesCore.Media;

/// <summary>
/// A core's removable media: its <see cref="Slots"/>, the game's <see cref="Set"/> of images, and what is in each slot (image,
/// side, the user's write-protect switch). The core owns one, applies each frame's <see cref="MediaCommand"/> through
/// <see cref="Apply(in InputFrame)"/> (so a change happens on the same frame everywhere), reads and writes the inserted image
/// (<see cref="Image"/>), and saves the bay with its state (<see cref="WriteState"/> / <see cref="ReadState"/>: what is inserted, by
/// image CRC, and each image's overlay of written blocks). The drive emulation (a 1541, an SIO drive, a cassette deck) stays in
/// the core; the bay only says which medium it sees.
/// </summary>
public sealed class MediaBay
{
    readonly int[] _mounted, _side;
    readonly bool[] _protect;

    public MediaBay(IReadOnlyList<MediaSlot> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);
        if (slots.Count is 0 or > 32) throw new ArgumentException("A bay has 1 to 32 slots", nameof(slots));
        Slots = slots;
        _mounted = new int[slots.Count]; _side = new int[slots.Count]; _protect = new bool[slots.Count];
        Array.Fill(_mounted, -1);
    }

    public IReadOnlyList<MediaSlot> Slots { get; }

    /// <summary>The game's images (empty until the host sets them at load).</summary>
    public MediaSet Set { get; private set; } = new();

    /// <summary>Raised (emulation thread) after a slot's medium changed: the core resets what the drive knew of it (a disk-change
    /// line, the tape position). Argument: the slot.</summary>
    public event Action<int>? Changed;

    /// <summary>Replaces the set (a game was opened) and empties every slot; then <see cref="Insert"/> puts the first images in.</summary>
    public void Load(MediaSet set)
    {
        Set = set ?? throw new ArgumentNullException(nameof(set));
        for (int s = 0; s < Slots.Count; s++) { _mounted[s] = -1; _side[s] = 0; _protect[s] = false; }
    }

    /// <summary>The index of the image in a slot, or -1 when it is empty.</summary>
    public int Mounted(int slot) => (uint)slot < (uint)_mounted.Length ? _mounted[slot] : -1;
    /// <summary>The side of the medium in a slot (0 = the first).</summary>
    public int Side(int slot) => (uint)slot < (uint)_side.Length ? _side[slot] : 0;
    /// <summary>The image in a slot, or null.</summary>
    public MediaImage? Image(int slot) => Mounted(slot) is int i and >= 0 && i < Set.Count ? Set[i] : null;
    /// <summary>The user's write-protect switch for a slot.</summary>
    public bool Protected(int slot) => (uint)slot < (uint)_protect.Length && _protect[slot];
    /// <summary>Writes to the slot's medium are refused: no medium, a read-only slot or image, or the user's switch.</summary>
    public bool WriteProtected(int slot) => Image(slot) is not { } img || !Slots[slot].Writable || img.ReadOnly || _protect[slot];

    /// <summary>The first slot that takes a file of this name, or -1.</summary>
    public int SlotFor(string fileName)
    {
        for (int s = 0; s < Slots.Count; s++) if (Slots[s].Takes(fileName)) return s;
        return -1;
    }

    /// <summary>Puts an image in a slot directly (at load and power on, before the first frame; later changes come as commands).</summary>
    public void Insert(int slot, int image)
    {
        if ((uint)slot >= (uint)Slots.Count) return;
        _mounted[slot] = (uint)image < (uint)Set.Count ? image : -1;
        _side[slot] = 0;
        Changed?.Invoke(slot);
    }

    /// <summary>Applies the frame's media command, if any. True when something changed.</summary>
    public bool Apply(in InputFrame frame) => Apply(MediaCommand.From(frame));

    /// <summary>Applies a command (ignored when it does not fit: another slot count, an image the set lacks).</summary>
    public bool Apply(MediaCommand c)
    {
        int s = c.Slot;
        if (c.IsNone || (uint)s >= (uint)Slots.Count) return false;
        switch (c.Action)
        {
            case MediaAction.Insert:
                if ((uint)c.Argument >= (uint)Set.Count) return false;
                Insert(s, c.Argument);
                return true;
            case MediaAction.Eject:
                if (_mounted[s] < 0 || !Slots[s].Removable) return false;
                _mounted[s] = -1; _side[s] = 0;
                Changed?.Invoke(s);
                return true;
            case MediaAction.Next:
                if (Set.Count == 0) return false;
                Insert(s, _mounted[s] < 0 ? 0 : (_mounted[s] + 1) % Set.Count);
                return true;
            case MediaAction.Side:
                if (Image(s) is not { } img || (uint)c.Argument >= (uint)img.Sides) return false;
                _side[s] = c.Argument;
                Changed?.Invoke(s);
                return true;
            case MediaAction.WriteProtect:
                _protect[s] = c.Argument != 0;
                return true;
            default:
                return false; // Tape: the core's own deck handles it (it reads the frame itself)
        }
    }

    const uint Magic = 0x5942444D; // "MDBY"

    /// <summary>The bay in a state: per slot the inserted image's CRC (0 and -1 index when empty), side and switch; then each
    /// image's overlay (<see cref="MediaImage.WriteState"/>).</summary>
    public void WriteState(BinaryWriter w)
    {
        ArgumentNullException.ThrowIfNull(w);
        w.Write(Magic); w.Write((byte)Slots.Count); w.Write((byte)Set.Count);
        for (int s = 0; s < Slots.Count; s++)
        {
            w.Write((sbyte)_mounted[s]); w.Write(Image(s)?.Crc ?? 0); w.Write((byte)_side[s]); w.Write(_protect[s]);
        }
        foreach (var img in Set.Images) img.WriteState(w);
    }

    /// <summary>The most a state's media can take: every block of every image changed (its index and its bytes), and the slot table.
    /// A console's state limit is its own state plus this, so a save never writes what its load would refuse.</summary>
    public long MaxStateBytes
    {
        get
        {
            long n = 16L + 16L * Slots.Count;
            foreach (var img in Set.Images) n += 12 + img.Data.Length + 4L * ((img.Data.Length + MediaImage.BlockSize - 1) / MediaImage.BlockSize);
            return n;
        }
    }

    /// <summary>Reads a bay saved by <see cref="WriteState"/>: checked completely first (the same images, by CRC and in order; an
    /// image the set lacks is named in the message), then applied. Throws <see cref="InvalidDataException"/> without changing
    /// anything when it does not fit.</summary>
    public void ReadState(BinaryReader r)
    {
        ArgumentNullException.ThrowIfNull(r);
        long start = r.BaseStream.Position;
        // a state cut short is a damaged state, the same refusal as any other (the documented one)
        try { Read(r, false); }
        catch (EndOfStreamException) { throw new InvalidDataException("The saved state's media is cut short."); }
        r.BaseStream.Position = start;
        Read(r, true);
    }

    void Read(BinaryReader r, bool apply)
    {
        if (r.ReadUInt32() != Magic) throw new InvalidDataException("Bad media state");
        int slots = r.ReadByte(), images = r.ReadByte();
        if (slots != Slots.Count) throw new InvalidDataException("The saved state is from a machine with other drives");
        var m = new (int Index, uint Crc, int Side, bool Protect)[slots];
        for (int s = 0; s < slots; s++) m[s] = (r.ReadSByte(), r.ReadUInt32(), r.ReadByte(), r.ReadBoolean());
        if (images != Set.Count)
            throw new InvalidDataException($"The saved state was made with {images} disk / tape image(s) for this game, here there are {Set.Count}: open the same set of files");
        for (int s = 0; s < slots; s++)
        {
            int i = m[s].Index;
            // -1 is an empty slot; anything below it is a damaged state (it would index the set)
            if (i < -1) throw new InvalidDataException($"Bad media state (the {Slots[s].Name} image index {i})");
            if (i >= Set.Count || (i >= 0 && Set[i].Crc != m[s].Crc)) throw new InvalidDataException($"The saved state's {Slots[s].Name} held an image (CRC {m[s].Crc:X8}) that is not in this game's set");
            if (i >= 0 && m[s].Side >= Set[i].Sides) throw new InvalidDataException("Bad media state (side)");
        }
        foreach (var img in Set.Images) img.ReadState(r, apply);
        if (!apply) return;
        // no Changed events: the core's own state, read after the bay, holds what its drives knew
        for (int s = 0; s < slots; s++) { _mounted[s] = m[s].Index; _side[s] = m[s].Side; _protect[s] = m[s].Protect; }
    }
}
