namespace GbCore.Mbcs;

/// <summary>
/// What the M64282FP sensor and the camera controller make of a scene (A. Niño Díaz, "Game Boy Camera" write-up v1.1.1,
/// sections 2.2 and 3; Pan Docs "Game Boy Camera"):
/// <list type="number">
/// <item><b>Exposure.</b> The charge of a pixel grows with light and time: level = scene x exposure / 0x1000 (0x1000 is the
/// exposure the camera program starts with), clipped to the sensor's range.</item>
/// <item><b>Invert</b> (register 7 bit 3) comes before any edge processing.</item>
/// <item><b>Edge control</b> (register 1 bit 7 N and bits 5-6 VH, register 7 bit 7 E3 and bits 4-6 the ratio a of 50, 75, 100,
/// 125, 200, 300, 400 or 500 %). VH picks the kernel: 01 horizontal {2P - (W + E)}, 10 vertical {2P - (N + S)}, 11 both
/// {4P - (N + S + W + E)}, 00 none. E3 = 0 enhances (P + kernel x a), E3 = 1 extracts (kernel x a). Neighbours past the
/// picture's edge repeat the edge pixel.</item>
/// <item><b>1-D filter</b>, only when N = 0: the sensor adds the lines its P mask selects and subtracts the lines its M mask
/// selects (bit 0 = this line, bit 1 = the next line down). The controller sets P and M from A000 bits 1-2: 00 gives P 0, M 1
/// (negative), 01 gives P 1, M 0 (positive), 1x gives P 1, M 2 (edge extraction).</item>
/// <item><b>Output and conversion.</b> The processed signal is centred on the sensor's 2.5 V origin and spans its 0.9-4.0 V output
/// range; the controller's converter reads 0x00 at 0.8 V and 0xFF at 4.1 V. Each pixel's code is compared with its matrix cell
/// (x mod 4, y mod 4): below the first threshold black, below the second dark grey, below the third light grey, else white.</item>
/// </list>
/// Output gain (register 1 bits 0-4), the output reference voltage and zero-point calibration (register 0) and Vref (register 7
/// bits 0-2) are kept in the registers but do not change the picture: the write-up notes that only edge control is needed to
/// emulate the camera, since the picture source already sets its own brightness, and that modelling the rest breaks the picture.
/// Integer arithmetic throughout, so a picture is the same on every machine (movies, netplay).
/// </summary>
public static class GbCameraSensor
{
    public const int Width = PocketCamera.Width, Height = PocketCamera.Height;
    /// <summary>Exposure at which the scene's level passes through unchanged.</summary>
    public const int UnitExposure = 0x1000;
    /// <summary>Edge ratio a in quarters, by register 7 bits 4-6.</summary>
    static readonly int[] EdgeQuarters = [2, 3, 4, 5, 8, 12, 16, 20];

    /// <summary>The sensor's signal after exposure, invert, edge control and the 1-D filter: -128 (darkest) .. 127 (brightest),
    /// row-major. <paramref name="regs"/> are the camera registers A000-A035 the capture started with.</summary>
    public static void Signal(ReadOnlySpan<byte> scene, ReadOnlySpan<byte> regs, Span<int> signal)
    {
        int exposure = regs[2] << 8 | regs[3];
        bool invert = (regs[4] & 0x08) != 0;
        var level = new int[Width * Height];
        for (int i = 0; i < level.Length; i++)
        {
            int v = (int)Math.Min(255L, (long)scene[i] * exposure / UnitExposure);
            level[i] = (invert ? 255 - v : v) - 128;
        }

        int vh = regs[1] >> 5 & 3;
        bool n = (regs[1] & 0x80) != 0, extract = (regs[4] & 0x80) != 0;
        int quarters = EdgeQuarters[regs[4] >> 4 & 7];
        var edged = vh == 0 ? level : new int[level.Length];
        if (vh != 0)
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                {
                    int p = level[y * Width + x], k = 0;
                    if ((vh & 1) != 0) k += 2 * p - At(level, x - 1, y) - At(level, x + 1, y);
                    if ((vh & 2) != 0) k += 2 * p - At(level, x, y - 1) - At(level, x, y + 1);
                    int e = (k * quarters) >> 2;
                    edged[y * Width + x] = Math.Clamp(extract ? e : p + e, -128, 127);
                }

        if (n)
        {
            edged.AsSpan().CopyTo(signal);
            return;
        }
        // the 1-D filter's line masks, from the value that started the capture
        int pm = regs[0] >> 1 & 3;
        int plus = pm == 0 ? 0 : 1, minus = pm == 0 ? 1 : pm == 1 ? 0 : 2;
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int here = edged[y * Width + x], below = At(edged, x, y + 1), v = 0;
                if ((plus & 1) != 0) v += here;
                if ((plus & 2) != 0) v += below;
                if ((minus & 1) != 0) v -= here;
                if ((minus & 2) != 0) v -= below;
                signal[y * Width + x] = Math.Clamp(v, -128, 127);
            }
    }

    static int At(int[] a, int x, int y) => a[Math.Clamp(y, 0, Height - 1) * Width + Math.Clamp(x, 0, Width - 1)];

    /// <summary>The controller's converter code for a signal value: the signal spans 0.9-4.0 V around 2.5 V, and the converter reads
    /// 0x00 at 0.8 V and 0xFF at 4.1 V. In millivolts: V = 900 + (s + 128) x 3100 / 255, code = (V - 800) x 255 / 3300.</summary>
    public static int Code(int signal)
    {
        int mv = 900 + (signal + 128) * 3100 / 255;
        return Math.Clamp((mv - 800) * 255 / 3300, 0, 255);
    }

    /// <summary>The shade (0 white .. 3 black) the matrix gives a converter code at (x, y).</summary>
    public static int Shade(int code, ReadOnlySpan<byte> regs, int x, int y)
    {
        int cell = 6 + ((y & 3) * 4 + (x & 3)) * 3;
        if (code < regs[cell]) return 3;
        if (code < regs[cell + 1]) return 2;
        if (code < regs[cell + 2]) return 1;
        return 0;
    }

    /// <summary>Takes the picture: <paramref name="tiles"/> gets 16 x 14 Game Boy tiles (2 bits per pixel, 16 bytes per tile,
    /// tiles left to right then top to bottom), as the controller writes them to RAM.</summary>
    public static void Process(ReadOnlySpan<byte> scene, ReadOnlySpan<byte> regs, Span<byte> tiles)
    {
        var signal = new int[Width * Height];
        Signal(scene, regs, signal);
        tiles[..(16 * 14 * 16)].Clear();
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int shade = Shade(Code(signal[y * Width + x]), regs, x, y);
                int o = ((y >> 3) * 16 + (x >> 3)) * 16 + (y & 7) * 2;
                byte bit = (byte)(0x80 >> (x & 7));
                if ((shade & 1) != 0) tiles[o] |= bit;
                if ((shade & 2) != 0) tiles[o + 1] |= bit;
            }
    }
}
