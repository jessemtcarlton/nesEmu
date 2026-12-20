using System.IO.Compression;

namespace NesCore;

// Camera pictures in movies: a camera game's capture is an input like a button press, so a movie keeps every picture the game
// took, by the frame it was taken on (Sensors.CameraFeed records and replays them). Stored in a "pictures" extension block:
// Brotli of u16 width, u16 height, i32 count, then per picture i32 frame, u8 kind (0 = width*height bytes follow, 1 = the same as
// the previous picture: a still image or the test pattern costs nothing after the first).
public sealed partial class Movie
{
    /// <summary>Camera pictures (8-bit luminance, <see cref="PictureWidth"/> x <see cref="PictureHeight"/>) by the frame they were taken on.</summary>
    public readonly SortedDictionary<int, byte[]> Pictures = new();
    public int PictureWidth, PictureHeight;

    /// <summary>Most pictures one movie may hold (about 3.4 hours of a camera game taking a picture every other frame).</summary>
    const int MaxPictures = 400_000;
    /// <summary>Largest decompressed picture block.</summary>
    const int MaxPictureBytes = 1 << 30;

    /// <summary>Drops the pictures from <paramref name="frame"/> on (rerecording).</summary>
    public void TrimPictures(int frame)
    {
        foreach (var k in Pictures.Keys.Where(k => k >= frame).ToList()) Pictures.Remove(k);
    }

    byte[]? PicturesBlock()
    {
        if (Pictures.Count == 0) return null;
        int size = PictureWidth * PictureHeight;
        var raw = new MemoryStream();
        using (var w = new BinaryWriter(raw, global::System.Text.Encoding.UTF8, true))
        {
            w.Write((ushort)PictureWidth); w.Write((ushort)PictureHeight); w.Write(Pictures.Count);
            byte[]? prev = null;
            foreach (var (frame, pic) in Pictures)
            {
                w.Write(frame);
                if (pic.Length != size) throw new InvalidOperationException("Movie pictures of different sizes");
                if (prev != null && pic.AsSpan().SequenceEqual(prev)) { w.Write((byte)1); continue; }
                w.Write((byte)0); w.Write(pic);
                prev = pic;
            }
        }
        var comp = new MemoryStream();
        using (var z = new BrotliStream(comp, CompressionLevel.Optimal, true)) z.Write(raw.GetBuffer(), 0, (int)raw.Length);
        return comp.ToArray();
    }

    void ReadPictures(byte[] block)
    {
        byte[] raw;
        try
        {
            using var z = new BrotliStream(new MemoryStream(block), CompressionMode.Decompress);
            var ms = new MemoryStream();
            var buf = new byte[81920];
            int k;
            while ((k = z.Read(buf)) > 0)
            {
                ms.Write(buf, 0, k);
                if (ms.Length > MaxPictureBytes) throw new InvalidDataException("Movie pictures too large");
            }
            raw = ms.ToArray();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { throw new InvalidDataException("Damaged movie pictures", e); }
        using var r = new BinaryReader(new MemoryStream(raw));
        int w = r.ReadUInt16(), h = r.ReadUInt16(), n = r.ReadInt32();
        if (w == 0 || h == 0 || n < 0 || n > MaxPictures) throw new InvalidDataException("Bad movie pictures");
        Pictures.Clear();
        PictureWidth = w; PictureHeight = h;
        byte[]? prev = null;
        for (int i = 0; i < n; i++)
        {
            int frame = r.ReadInt32();
            byte kind = r.ReadByte();
            byte[] pic;
            if (kind == 1 && prev != null) pic = prev;
            else if (kind == 0) { pic = r.ReadBytes(w * h); if (pic.Length != w * h) throw new EndOfStreamException(); }
            else throw new InvalidDataException("Bad movie picture");
            if (frame < 0) throw new InvalidDataException("Bad movie picture frame");
            Pictures[frame] = pic;
            prev = pic;
        }
    }
}
