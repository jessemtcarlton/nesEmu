namespace NesCore.Vr;

/// <summary>
/// The Cardboard view's geometry: a phone in landscape behind two lenses, each half of the screen pre-warped so that the lens's
/// barrel distortion shows the game's picture flat, on a virtual screen straight ahead (a cinema screen at infinity: the same
/// picture to both eyes for 2-D games, each eye its own picture for the Virtual Boy and the shutter-glasses games). The lens model
/// is the viewer profile's: a screen point at tan-angle r from the lens centre is seen at r (1 + K1 r^2 + K2 r^4); tan-angle is
/// distance on the screen divided by the screen-to-lens distance. For every screen pixel this computes where the eye sees it
/// and samples the picture there (no inverse needed). The GLSL ES program (<see cref="FragmentShader"/>) and the CPU renderer
/// (<see cref="Render"/>, tests, previews and the Canvas fallback) do the same sums.
/// </summary>
public sealed class CardboardDistortion
{
    /// <summary>The viewer.</summary>
    public CardboardParams Viewer { get; }
    /// <summary>Screen size in pixels (landscape) and pixels per metre across and down (the display's xdpi / ydpi / 0.0254).</summary>
    public int ScreenWidth { get; }
    public int ScreenHeight { get; }
    public double PixelsPerMetreX { get; }
    public double PixelsPerMetreY { get; }
    /// <summary>The virtual screen's half height in tan-angle units (0.4: about 44 degrees from top to bottom).</summary>
    public double ScreenHalfHeight { get; }

    /// <param name="screenSize">The picture's size on the virtual screen, 0.1-1.2 tan-angle half height (a "how big" setting).</param>
    public CardboardDistortion(CardboardParams viewer, int screenWidth, int screenHeight, double pixelsPerMetreX, double pixelsPerMetreY, double screenSize = 0.4)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        if (screenWidth <= 0 || screenHeight <= 0 || !(pixelsPerMetreX > 0) || !(pixelsPerMetreY > 0))
            throw new ArgumentOutOfRangeException(nameof(screenWidth), "The screen size and density must be positive.");
        Viewer = viewer;
        ScreenWidth = screenWidth; ScreenHeight = screenHeight;
        PixelsPerMetreX = pixelsPerMetreX; PixelsPerMetreY = pixelsPerMetreY;
        ScreenHalfHeight = Math.Clamp(screenSize, 0.1, 1.2);
    }

    /// <summary>Where a lens's optical centre is on the screen, in pixels from the top-left (<paramref name="right"/>: the right
    /// eye's lens). The lenses sit <see cref="CardboardParams.InterLens"/> apart about the screen's middle; their height follows
    /// the viewer's <see cref="CardboardParams.Alignment"/>.</summary>
    public (double X, double Y) LensCentre(bool right)
    {
        double half = Viewer.InterLens / 2 * PixelsPerMetreX;
        double x = ScreenWidth / 2.0 + (right ? half : -half);
        double y = Viewer.Alignment switch
        {
            CardboardAlignment.Bottom => ScreenHeight - Viewer.TrayToLens * PixelsPerMetreY,
            CardboardAlignment.Top => Viewer.TrayToLens * PixelsPerMetreY,
            _ => ScreenHeight / 2.0,
        };
        return (x, y);
    }

    /// <summary>The distortion factor at tan-angle distance <paramref name="r"/>: 1 + K1 r^2 + K2 r^4.</summary>
    public static double Factor(double k1, double k2, double r)
    {
        double r2 = r * r;
        return 1 + k1 * r2 + k2 * r2 * r2;
    }

    /// <summary>
    /// Where the eye looking through a lens sees screen pixel (<paramref name="px"/>, <paramref name="py"/>) (pixel centres at
    /// +0.5): the tan-angles (x right, y up) of the virtual image, and whether that is inside the lens's field of view and on this
    /// eye's half of the screen.
    /// </summary>
    public (double X, double Y, bool Visible) SeenAt(bool right, double px, double py)
    {
        var (cx, cy) = LensCentre(right);
        double d = Viewer.ScreenToLens;
        double tx = (px - cx) / PixelsPerMetreX / d, ty = -(py - cy) / PixelsPerMetreY / d;
        double f = Factor(Viewer.K1, Viewer.K2, Math.Sqrt(tx * tx + ty * ty));
        double vx = tx * f, vy = ty * f;
        // the left eye's angles are left, right, bottom, top; the right eye sees the mirror image of them
        double outer = Math.Tan(Viewer.FovLeft * Math.PI / 180), inner = Math.Tan(Viewer.FovRight * Math.PI / 180);
        double lo = right ? inner : outer, hi = right ? outer : inner;
        bool half = right ? px >= ScreenWidth / 2.0 : px < ScreenWidth / 2.0;
        bool visible = half && vx >= -lo && vx <= hi && vy >= -Math.Tan(Viewer.FovBottom * Math.PI / 180) && vy <= Math.Tan(Viewer.FovTop * Math.PI / 180);
        return (vx, vy, visible);
    }

    /// <summary>The picture's position (0-1 across and down) for a virtual tan-angle, the picture being
    /// <paramref name="aspect"/> (width / height) wide; outside 0-1 is off the picture.</summary>
    public (double U, double V) PictureAt(double vx, double vy, double aspect)
    {
        double hh = ScreenHalfHeight, hw = hh * aspect;
        return ((vx + hw) / (2 * hw), (hh - vy) / (2 * hh));
    }

    /// <summary>
    /// Draws the Cardboard view on the CPU into <paramref name="dest"/> (<see cref="ScreenWidth"/> x <see cref="ScreenHeight"/>,
    /// 0xAARRGGBB): the left half shows <paramref name="left"/>, the right half <paramref name="right"/> (the same array for a 2-D
    /// game), each <paramref name="width"/> x <paramref name="height"/> with <paramref name="aspect"/> as its shown width / height,
    /// sampled nearest; outside the picture <paramref name="background"/>, outside the lens black.
    /// </summary>
    public void Render(ReadOnlySpan<uint> left, ReadOnlySpan<uint> right, int width, int height, double aspect, uint background, Span<uint> dest)
    {
        if (width <= 0 || height <= 0 || left.Length < width * height || right.Length < width * height)
            throw new ArgumentException("The pictures are smaller than their size says.");
        if (dest.Length < ScreenWidth * ScreenHeight) throw new ArgumentException("The destination is smaller than the screen.", nameof(dest));
        for (int y = 0; y < ScreenHeight; y++)
            for (int x = 0; x < ScreenWidth; x++)
            {
                bool r = x >= ScreenWidth / 2;
                var (vx, vy, visible) = SeenAt(r, x + 0.5, y + 0.5);
                uint c = 0xFF000000;
                if (visible)
                {
                    var (u, v) = PictureAt(vx, vy, aspect);
                    if (u is >= 0 and < 1 && v is >= 0 and < 1)
                    {
                        int sx = Math.Min(width - 1, (int)(u * width)), sy = Math.Min(height - 1, (int)(v * height));
                        c = (r ? right : left)[sy * width + sx] | 0xFF000000;
                    }
                    else c = background;
                }
                dest[y * ScreenWidth + x] = c;
            }
    }

    /// <summary>
    /// The uniforms <see cref="FragmentShader"/> takes for one eye, in its order: uLens (lens centre x, y in pixels from the
    /// top-left), uScale (1 / (pixels per metre x * screen-to-lens), the same for y), uK (K1, K2, half-height, aspect), uFov
    /// (tan of the eye's left, right, bottom, top limits), uHalf (this eye's first and last screen column + 1, screen height).
    /// </summary>
    public float[] Uniforms(bool right, double aspect)
    {
        var (cx, cy) = LensCentre(right);
        double outer = Math.Tan(Viewer.FovLeft * Math.PI / 180), inner = Math.Tan(Viewer.FovRight * Math.PI / 180);
        double half = ScreenWidth / 2.0;
        return
        [
            (float)cx, (float)cy, 0, 0,
            (float)(1 / (PixelsPerMetreX * Viewer.ScreenToLens)), (float)(1 / (PixelsPerMetreY * Viewer.ScreenToLens)), 0, 0,
            (float)Viewer.K1, (float)Viewer.K2, (float)ScreenHalfHeight, (float)aspect,
            (float)(right ? inner : outer), (float)(right ? outer : inner),
            (float)Math.Tan(Viewer.FovBottom * Math.PI / 180), (float)Math.Tan(Viewer.FovTop * Math.PI / 180),
            (float)(right ? half : 0), (float)(right ? ScreenWidth : half), ScreenHeight, 0,
        ];
    }

    /// <summary>Vertex program for one eye's half: a full-viewport strip of 4 vertices (no attributes).</summary>
    public const string VertexShader = """
        #version 300 es
        void main() {
            vec2 p = vec2(float(gl_VertexID & 1), float(gl_VertexID >> 1));
            gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    /// <summary>Fragment program: <see cref="SeenAt"/> and <see cref="PictureAt"/> per pixel (gl_FragCoord's origin is the
    /// bottom-left, the maths' the top-left), the picture sampled with the texture's own filter.</summary>
    public const string FragmentShader = """
        #version 300 es
        precision highp float;
        uniform vec4 uLens, uScale, uK, uFov, uHalf;
        uniform vec4 uBackground;
        uniform sampler2D uSrc;
        out vec4 fragColor;
        void main() {
            vec2 px = vec2(gl_FragCoord.x, uHalf.z - gl_FragCoord.y);
            vec2 t = vec2((px.x - uLens.x) * uScale.x, -(px.y - uLens.y) * uScale.y);
            float r2 = dot(t, t);
            vec2 v = t * (1.0 + uK.x * r2 + uK.y * r2 * r2);
            bool lens = px.x >= uHalf.x && px.x < uHalf.y && v.x >= -uFov.x && v.x <= uFov.y && v.y >= -uFov.z && v.y <= uFov.w;
            if (!lens) { fragColor = vec4(0.0, 0.0, 0.0, 1.0); return; }
            float hh = uK.z, hw = uK.z * uK.w;
            vec2 uv = vec2((v.x + hw) / (2.0 * hw), (hh - v.y) / (2.0 * hh));
            if (uv.x < 0.0 || uv.x >= 1.0 || uv.y < 0.0 || uv.y >= 1.0) { fragColor = uBackground; return; }
            fragColor = vec4(texture(uSrc, uv).rgb, 1.0);
        }
        """;
}
