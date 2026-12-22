namespace NesCore.Vr;

/// <summary>
/// The latest game picture handed from the emulation thread to the VR thread. The emulator keeps its own pace and publishes
/// every frame it shows; the headset runs at its own rate and takes whatever is newest (a frame may be shown twice or skipped,
/// the sound is never stretched). Each eye's picture for 3-D content (<see cref="Systems.IStereoCore"/>), else one picture for
/// both eyes. Thread-safe: both sides copy under a short lock.
/// </summary>
public sealed class VrFeed
{
    readonly object _lk = new();
    uint[] _left = [], _right = [];
    int _width, _height;
    double _aspect = 4.0 / 3;
    bool _stereo;
    long _version;

    /// <summary>Set while a VR session wants pictures (the emulation thread publishes only then: no cost otherwise).</summary>
    public volatile bool Wanted;

    /// <summary>Publishes a picture: <paramref name="right"/> empty for the same picture to both eyes. <paramref name="aspect"/>
    /// is its shown width / height.</summary>
    public void Publish(ReadOnlySpan<uint> left, ReadOnlySpan<uint> right, int width, int height, double aspect)
    {
        int n = width * height;
        if (width <= 0 || height <= 0 || left.Length < n || (!right.IsEmpty && right.Length < n)) return;
        lock (_lk)
        {
            if (_left.Length != n) _left = new uint[n];
            left[..n].CopyTo(_left);
            _stereo = !right.IsEmpty;
            if (_stereo)
            {
                if (_right.Length != n) _right = new uint[n];
                right[..n].CopyTo(_right);
            }
            _width = width; _height = height; _aspect = aspect;
            _version++;
        }
    }

    /// <summary>Copies the newest picture into <paramref name="into"/> when it is newer than <paramref name="into"/>'s version;
    /// false when there is nothing new.</summary>
    public bool TakeLatest(VrPicture into)
    {
        ArgumentNullException.ThrowIfNull(into);
        lock (_lk)
        {
            if (_version == into.Version || _width == 0) return false;
            int n = _width * _height;
            if (into.Left.Length != n) into.Left = new uint[n];
            _left.AsSpan(0, n).CopyTo(into.Left);
            if (_stereo)
            {
                if (into.Right.Length != n) into.Right = new uint[n];
                _right.AsSpan(0, n).CopyTo(into.Right);
            }
            into.Width = _width; into.Height = _height; into.Aspect = _aspect; into.Stereo = _stereo; into.Version = _version;
            return true;
        }
    }

    /// <summary>
    /// The picture scaled up by a whole number so its height is at least <paramref name="minHeight"/> (at most 4x), nearest pixels
    /// (the compositor's filtering then softens only the edges of big pixels), with <paramref name="crtLite"/> darkening the last
    /// line of each scaled line by a quarter (light scanlines). Returns the scaled width and height (rows of that width in
    /// <paramref name="dest"/>, which grows as needed).
    /// </summary>
    public static (int W, int H) Upscale(ReadOnlySpan<uint> src, int width, int height, int minHeight, bool crtLite, ref uint[] dest)
    {
        int k = Math.Clamp((minHeight + height - 1) / Math.Max(1, height), 1, 4);
        int w = width * k, h = height * k;
        if (dest.Length < w * h) dest = new uint[w * h];
        for (int y = 0; y < h; y++)
        {
            var s = src.Slice(y / k * width, width);
            var d = dest.AsSpan(y * w, w);
            bool dim = crtLite && k > 1 && y % k == k - 1;
            for (int x = 0; x < w; x++)
            {
                uint v = s[x / k];
                if (dim) v = (v >> 2 & 0x3F3F3F) * 3 | 0xFF000000u;
                d[x] = v | 0xFF000000u;
            }
        }
        return (w, h);
    }
}
