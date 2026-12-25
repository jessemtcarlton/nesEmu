using System.Buffers.Binary;
using NesCore;

namespace SnesCore;

/// <summary>The MSU-1 add-on chip of the game in the console (<see cref="SnesMsu1"/>): present when the host gives the game's
/// files (<see cref="MsuMedia"/>) and the game has a "&lt;base&gt;.msu" beside it. Its registers are not part of the console's own
/// save-state layout (so a game without the chip keeps its save states); they are a section after the console's snapshot, written
/// only for a game with the chip (see <see cref="WriteBody"/>).</summary>
public sealed partial class Snes
{
    /// <summary>The MSU-1 chip of the loaded game, or null for a game without one.</summary>
    [NonState] public SnesMsu1? Msu;

    /// <summary>The files beside the next game (the host's choice, read by <see cref="Load"/>): null for a game without them.</summary>
    [NonState] public SnesMsuMedia? MsuMedia;

    /// <summary>Tags the MSU-1 section of a save state: the bytes "MSS1" (a tag, not a name), then the chip's layout signature and length.</summary>
    const uint MsuSectionMagic = 0x3153534D;

    const string MsuFilesMissing =
        "This save state was made while the game used its MSU-1 files (the .msu data file and the -n.pcm tracks beside it). " +
        "Those files are not beside the game now, so the state cannot be loaded. Put them beside the game, or load a state made without them.";

    /// <summary>Drops the MSU-1 chip of the previous game (a game that is not loaded, or an add-on game, has none).</summary>
    void ClearMsu()
    {
        Msu?.Dispose();
        Msu = null;
        Apu.Msu = null;
    }

    /// <summary>Closes the game's MSU-1 files and drops the chip (a game closed or another system chosen): nothing stays open.</summary>
    public void CloseMsu()
    {
        ClearMsu();
        MsuMedia = null;
    }

    /// <summary>Opens the chip of the game being loaded, when its files are there. A file that cannot be opened runs the game without
    /// the chip (the game then sees open bus at $2000), so a failed open never leaves a half-loaded console.</summary>
    SnesMsu1? OpenMsuChip()
    {
        if (MsuMedia == null) return null;
        try { return SnesMsu1.Open(MsuMedia); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    /// <summary>Makes <paramref name="chip"/> the console's MSU-1 chip (null: none), dropping the previous one.</summary>
    void AttachMsu(SnesMsu1? chip)
    {
        ClearMsu();
        Msu = chip;
        Apu.Msu = chip;
    }

    /// <summary>The body of a save state: the console's snapshot, then (for a game with the chip) the chip's section.</summary>
    void WriteBody(MemoryStream body)
    {
        StateSnapshot.Save(this, body, Excluded);
        if (Msu == null) return;
        using var chip = new MemoryStream();
        StateSnapshot.Save(Msu, chip, Array.Empty<Array>());
        byte[] data = chip.ToArray();
        using var bw = new BinaryWriter(body, System.Text.Encoding.UTF8, true);
        bw.Write(MsuSectionMagic);
        bw.Write(StateSnapshot.LayoutSignature(Msu, Array.Empty<Array>()));
        bw.Write(data.Length);
        bw.Write(data);
    }

    /// <summary>Restores a body from <see cref="WriteBody"/>. A body without a chip section (a state from before the chip, or of a game
    /// without it) leaves a game with the chip at the chip's power-on state; a chip section for a game without the chip is refused
    /// with the reason (the game cannot run without its files as it did).</summary>
    void ApplyBody(ReadOnlyMemory<byte> body, Func<bool>? isValid)
    {
        int used = StateSnapshot.Load(this, body, Excluded, isValid);
        Board?.AfterStateLoad();
        ApplyMsuSection(body.Slice(used));
    }

    /// <summary>The chip's own check of a loaded state, made once: a delegate made per load would allocate on every rewind frame.</summary>
    [NonState] Func<bool>? _msuValid;

    void ApplyMsuSection(ReadOnlyMemory<byte> rest)
    {
        if (rest.Length == 0)
        {
            if (Msu == null) return;
            Msu.Reset();
            Msu.AfterStateLoad();
            return;
        }
        if (Msu == null) throw new InvalidDataException(MsuFilesMissing);
        LoadMsuSection(Msu, rest);
    }

    /// <summary>Restores the chip's part of a state. Its header is checked before the chip changes; a part whose walk does not use
    /// exactly its length is damaged (the undo of the caller restores the console). A separate method: a closure over the chip in
    /// <see cref="ApplyMsuSection"/> would be allocated on every load, the game without files included.</summary>
    void LoadMsuSection(SnesMsu1 chip, ReadOnlyMemory<byte> rest)
    {
        ReadOnlySpan<byte> head = rest.Span;
        if (rest.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(head) != MsuSectionMagic)
            throw new InvalidDataException("Damaged save state (the MSU-1 part)");
        if (BinaryPrimitives.ReadUInt32LittleEndian(head.Slice(4)) != StateSnapshot.LayoutSignature(chip, Array.Empty<Array>()))
            throw new InvalidDataException("Save state is from another build (its MSU-1 part)");
        int length = BinaryPrimitives.ReadInt32LittleEndian(head.Slice(8));
        if (length != rest.Length - 12) throw new InvalidDataException("Damaged save state (the MSU-1 part)");
        _msuValid ??= () => Msu != null && Msu.StateIsConsistent();
        int used = StateSnapshot.Load(chip, rest.Slice(12), Array.Empty<Array>(), _msuValid);
        if (used != length) throw new InvalidDataException("Damaged save state (the MSU-1 part)");
        Apu.Msu = chip;
        chip.AfterStateLoad();
    }
}
