using System.Buffers.Binary;
using NesCore;

namespace AtariCore;

/// <summary>The Atari cores' save states: the object graph through NesCore's state walker behind a signature of its layout (a
/// state of another build or cartridge type is refused), loaded all or nothing.</summary>
static class StateIo
{
    public static void Save(object root, uint signature, Stream output, ref MemoryStream? buffer)
    {
        ArgumentNullException.ThrowIfNull(output);
        buffer ??= new MemoryStream();
        StateSnapshot.Save(root, buffer, []);
        Span<byte> sig = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(sig, signature);
        output.Write(sig);
        output.Write(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    public static void Load(object root, uint signature, ReadOnlySpan<byte> data, Func<bool> consistent, string machine)
    {
        if (data.Length < 4 || BinaryPrimitives.ReadUInt32LittleEndian(data) != signature)
            throw new InvalidDataException($"This state was made by another build of the {machine} core or for another cartridge type.");
        var undo = new MemoryStream();
        StateSnapshot.Save(root, undo, []);
        try
        {
            StateSnapshot.Load(root, data[4..].ToArray(), []);
            if (!consistent()) throw new InvalidDataException("The state's values are out of range.");
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException)
        {
            StateSnapshot.Load(root, undo.ToArray(), []);
            throw e as InvalidDataException ?? new InvalidDataException($"Damaged {machine} state.", e);
        }
    }
}
