using System.Buffers.Binary;
using System.IO.Compression;

namespace NesCore;

/// <summary>
/// The optional rewind-history section of a save-state file ("Save states keep rewind history"). The console's own state comes
/// first, byte for byte what it would be without the section; the history (<see cref="RewindBuffer.Export"/>, Brotli-compressed)
/// follows, and a 16-byte footer ends the file: "BRWH", the section's version (u16), flags (u16, 0), the compressed history's
/// length (u32) and the console state's length (u32), little-endian. A file is read as having the section only when the footer's
/// magic matches and the two lengths plus the footer add up to the file's size exactly; anything else is an ordinary state, so
/// every state written before the section existed loads as it always did, and a reader that ignores the section takes the first
/// <c>stateLength</c> bytes. A newer section version is skipped (the state still loads, without its history).
/// </summary>
public static class StateHistoryChunk
{
    const uint Magic = 0x48575242; // "BRWH" read as little-endian
    /// <summary>The section version this build writes and reads.</summary>
    public const int Version = 1;
    const int FooterSize = 16;

    /// <summary>The file: <paramref name="state"/>, then <paramref name="history"/> compressed, then the footer.</summary>
    public static byte[] Append(byte[] state, ReadOnlySpan<byte> history)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var ms = new MemoryStream(state.Length + history.Length / 3 + FooterSize);
        ms.Write(state);
        using (var z = new BrotliStream(ms, CompressionLevel.Fastest, true)) z.Write(history);
        long comp = ms.Length - state.Length;
        Span<byte> f = stackalloc byte[FooterSize];
        BinaryPrimitives.WriteUInt32LittleEndian(f, Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(f[4..], Version);
        BinaryPrimitives.WriteUInt16LittleEndian(f[6..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(f[8..], (uint)comp);
        BinaryPrimitives.WriteUInt32LittleEndian(f[12..], (uint)state.Length);
        ms.Write(f);
        return ms.ToArray();
    }

    /// <summary>
    /// Splits a state file: <paramref name="state"/> is the console's state (the whole file when it has no section), and
    /// <paramref name="history"/> the compressed history when the file has a section of a version this build reads (null otherwise).
    /// <paramref name="version"/> is the section's version, 0 without one.
    /// </summary>
    public static void Split(byte[] file, out byte[] state, out ReadOnlyMemory<byte>? history, out int version)
    {
        ArgumentNullException.ThrowIfNull(file);
        state = file; history = null; version = 0;
        if (file.Length < FooterSize) return;
        var f = file.AsSpan(file.Length - FooterSize);
        if (BinaryPrimitives.ReadUInt32LittleEndian(f) != Magic) return;
        long comp = BinaryPrimitives.ReadUInt32LittleEndian(f[8..]), len = BinaryPrimitives.ReadUInt32LittleEndian(f[12..]);
        if (comp + len + FooterSize != file.Length || len == 0) return;
        version = BinaryPrimitives.ReadUInt16LittleEndian(f[4..]);
        state = file.AsSpan(0, (int)len).ToArray();
        if (version == Version) history = new ReadOnlyMemory<byte>(file, (int)len, (int)comp);
    }

    /// <summary>The history section inflated, refusing one that comes out over <paramref name="max"/> bytes (a few kilobytes of
    /// Brotli can stand for gigabytes). A damaged or too large stream is an <see cref="InvalidDataException"/>; its message
    /// ends the "not loaded: " note.</summary>
    public static byte[] Inflate(ReadOnlyMemory<byte> compressed, long max)
    {
        using var raw = new MemoryStream();
        try
        {
            var src = System.Runtime.InteropServices.MemoryMarshal.TryGetArray(compressed, out var seg)
                ? new MemoryStream(seg.Array!, seg.Offset, seg.Count, false) : new MemoryStream(compressed.ToArray());
            using var br = new BrotliStream(src, CompressionMode.Decompress);
            var buf = new byte[81920];
            int n;
            while ((n = br.Read(buf)) > 0)
            {
                raw.Write(buf, 0, n);
                if (raw.Length > max) throw new InvalidDataException("it is too large");
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { throw new InvalidDataException("it is damaged", e); }
        return raw.ToArray();
    }
}
