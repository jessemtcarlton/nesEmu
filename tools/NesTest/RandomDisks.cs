using NesCore.Media;

/// <summary>Disk images for the tests of states that hold many disks. A machine loads them blank (its state is for those images), then
/// each block is written with incompressible data, so the state's compressed size is the size of the disks.</summary>
static class RandomDisks
{
    public static List<MediaImage> Empty(int count, int size, string ext) =>
        Enumerable.Range(0, count).Select(d => new MediaImage("disk" + d, "disk" + d + ext, new byte[size])).ToList();

    public static void Fill(Random rnd, IReadOnlyList<MediaImage> images)
    {
        var pattern = new byte[MediaImage.BlockSize];
        foreach (var img in images)
            for (int off = 0; off < img.Length; off += MediaImage.BlockSize)
            {
                rnd.NextBytes(pattern);
                img.Write(off, pattern.AsSpan(0, Math.Min(MediaImage.BlockSize, img.Length - off))); // the last block may be shorter
            }
    }

    public static bool Same(IReadOnlyList<MediaImage> a, IReadOnlyList<MediaImage> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Data.AsSpan().SequenceEqual(p.Second.Data));
}
