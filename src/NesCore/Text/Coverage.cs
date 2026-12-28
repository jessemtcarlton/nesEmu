namespace NesCore.Text;

/// <summary>
/// Anti-aliased polygon coverage by signed-area accumulation: each edge adds the area it covers to the cells of its rows,
/// and a running sum along a row gives each pixel's coverage. Plain floating-point arithmetic with no trigonometry, so the
/// result is the same on every machine. Used by the documentation diagrams (NesTest diagrams) and the Lua overlay's smooth
/// text (<see cref="Scripting.SmoothFont"/>).
/// </summary>
public static class Coverage
{
    /// <summary>Adds one edge's signed area to <paramref name="acc"/> (<paramref name="w"/> x <paramref name="h"/> cells, row
    /// major). x may not go below 0 (it is clamped); the last column collects everything to its right, so give the buffer
    /// two spare columns past the shape.</summary>
    public static void AddEdge(float[] acc, int w, int h, float px0, float py0, float px1, float py1)
    {
        if (py0 == py1) return;
        float dir = 1;
        if (py0 > py1) { (px0, px1) = (px1, px0); (py0, py1) = (py1, py0); dir = -1; }
        px0 = Math.Max(0, px0); px1 = Math.Max(0, px1);
        float dxdy = (px1 - px0) / (py1 - py0);
        float x = px0;
        if (py0 < 0) x -= py0 * dxdy;
        int yStart = Math.Max(0, (int)py0), yEnd = Math.Min(h, (int)Math.Ceiling(py1));
        for (int y = yStart; y < yEnd; y++)
        {
            int line = y * w;
            float dy = Math.Min(y + 1, py1) - Math.Max(y, py0);
            float xNext = x + dxdy * dy;
            float d = dy * dir;
            float xa = Math.Min(x, xNext), xb = Math.Max(x, xNext);
            float xaFloor = MathF.Floor(xa);
            int xai = (int)xaFloor;
            float xbCeil = MathF.Ceiling(xb);
            int xbi = (int)xbCeil;
            if (xai >= w - 1) { acc[line + w - 1] += d; x = xNext; continue; }
            if (xbi <= xai + 1)
            {
                float xmf = 0.5f * (x + xNext) - xaFloor;
                acc[line + xai] += d - d * xmf;
                acc[line + xai + 1] += d * xmf;
            }
            else
            {
                float s = 1 / (xb - xa);
                float xaf = xa - xaFloor;
                float a0 = 0.5f * s * (1 - xaf) * (1 - xaf);
                float xbf = xb - xbCeil + 1;
                float am = 0.5f * s * xbf * xbf;
                acc[line + xai] += d * a0;
                if (xbi == xai + 2) acc[line + xai + 1] += d * (1 - a0 - am);
                else
                {
                    float a1 = s * (1.5f - xaf);
                    acc[line + xai + 1] += d * (a1 - a0);
                    for (int xi = xai + 2; xi < xbi - 1 && xi < w; xi++) acc[line + xi] += d * s;
                    float a2 = a1 + (xbi - xai - 3) * s;
                    if (xbi - 1 < w) acc[line + xbi - 1] += d * (1 - a2 - am);
                }
                if (xbi < w) acc[line + xbi] += d * am;
            }
            x = xNext;
        }
    }
}
