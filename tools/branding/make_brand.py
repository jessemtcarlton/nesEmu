"""BeamRacer icon and store art generator, "Night Drive" identity (Python 3 + Pillow).

    python tools/branding/make_brand.py          everything
    python tools/branding/make_brand.py banner   only the TV banner

Writes, relative to the repository root:
  src/NesEmu/BeamRacer.ico                                 Windows exe / window icon (16-256 px)
  src/NesAndroid/Resources/mipmap-<density>/appicon.png    legacy launcher icon (rounded square)
  src/NesAndroid/Resources/mipmap-<density>/appicon_round.png
  src/NesAndroid/Resources/mipmap-<density>/appicon_foreground.png  adaptive icon foreground (108 dp): the beam
  src/NesAndroid/Resources/mipmap-<density>/appicon_background.png  adaptive icon background (108 dp): the night scene
  docs/store/icon-512.png                                  Play Store listing icon (full square; Play rounds it)
  docs/store/feature-graphic.png                           Play Store feature graphic (1024x500)
  src/NesAndroid/Resources/drawable-xhdpi/tv_banner.png    Android TV / Google TV home-screen banner (320x180)
  artifacts/icon_preview.png                               contact sheet of all of the above (build output, not committed)

The picture: a CRT night sky over a receding magenta scanline floor, the lines drawn so far as faint amber phosphor
streaks, and the beam itself as a slanted streak (magenta -> orange -> amber -> hot white) ending in the red
leading pixel, drawn as a parallelogram. At 64 px and below only the sky, horizon and a thicker beam are kept.
Colours match src/NesCore/Branding/Theme.cs; the wordmark uses the bundled fonts in src/NesCore/Branding/Fonts.
No console names, logos or game art appear anywhere in the art.
"""
import io
import os
import struct
from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
FONTS = os.path.join(ROOT, "src", "NesCore", "Branding", "Fonts")

# ---- palette (NesCore.Branding.Theme)
VOID = (0x0A, 0x0A, 0x14)
RIM = (0x2E, 0x2B, 0x55)
INK = (0xF3, 0xF1, 0xFF)
CYAN = (0x2E, 0xE6, 0xFF)
MAGENTA = (0xFF, 0x2E, 0x97)
ORANGE = (0xFF, 0x7A, 0x1A)
AMBER = (0xFF, 0xB8, 0x00)
HOT = (0xFF, 0xF4, 0xC2)
RED = (0xFF, 0x2B, 0x2B)    # the leading pixel: the same red the app keeps for its slowdown mark
PURPLE = (0x24, 0x0E, 0x45)  # sky at the horizon (art only)
BEAM = [(0.0, MAGENTA), (0.45, ORANGE), (0.8, AMBER), (1.0, HOT)]


def font(file, size):
    return ImageFont.truetype(os.path.join(FONTS, file), size)


def lerp(a, b, t):
    return tuple(int(round(a[i] + (b[i] - a[i]) * t)) for i in range(3))


def ramp(stops, t):
    t = max(0.0, min(1.0, t))
    for (t0, c0), (t1, c1) in zip(stops, stops[1:]):
        if t <= t1:
            return lerp(c0, c1, (t - t0) / max(1e-6, t1 - t0))
    return stops[-1][1]


def hgrad(w, h, stops, alpha_fn=None):
    row = Image.new("RGBA", (w, 1))
    for x in range(w):
        t = x / max(1, w - 1)
        a = 255 if alpha_fn is None else int(255 * alpha_fn(t))
        row.putpixel((x, 0), ramp(stops, t) + (a,))
    return row.resize((w, h), Image.NEAREST)


def vgrad(w, h, stops):
    col = Image.new("RGBA", (1, h))
    for y in range(h):
        col.putpixel((0, y), ramp(stops, y / max(1, h - 1)) + (255,))
    return col.resize((w, h), Image.NEAREST)


def glow(base, shape_fn, radius):
    lay = Image.new("RGBA", base.size, (0, 0, 0, 0))
    shape_fn(ImageDraw.Draw(lay))
    return Image.alpha_composite(base, lay.filter(ImageFilter.GaussianBlur(radius)))


def scanlines(img, pitch=3, alpha=30):
    lay = Image.new("RGBA", img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(lay)
    for y in range(0, img.size[1], pitch):
        d.line([(0, y), (img.size[0], y)], fill=(0, 0, 0, alpha))
    return Image.alpha_composite(img, lay)


def streak(img, x0, x1, yc, h, slant=0.5, glow_r=None, dot=None):
    """The signature: a slanted beam streak in the beam gradient, with the red parallelogram at its head."""
    y0, y1 = int(round(yc - h / 2)), int(round(yc + h / 2))
    sh = (y1 - y0) * slant
    span = max(1, int(x1 - x0 + sh))
    g = Image.new("RGBA", img.size, (0, 0, 0, 0))
    g.paste(hgrad(span, y1 - y0, BEAM, alpha_fn=lambda t: min(1, t / 0.85) ** 1.6), (int(x0), y0))
    m = Image.new("L", img.size, 0)
    ImageDraw.Draw(m).polygon([(x0 + sh, y0), (x1 + sh, y0), (x1, y1), (x0, y1)], fill=255)
    g.putalpha(ImageChops.multiply(g.getchannel("A"), m))
    glow_r = h if glow_r is None else glow_r
    out = img
    for r, a in ((glow_r * 2.2, 0.96), (glow_r * 0.8, 1.6)):
        gl = g.filter(ImageFilter.GaussianBlur(r))
        gl.putalpha(gl.getchannel("A").point(lambda v, a=a: min(255, int(v * a))))
        out = Image.alpha_composite(out, gl)
    out = Image.alpha_composite(out, g)
    dw = dot or h
    hx = x1 + max(2, h * 0.22)
    hd = Image.new("RGBA", img.size, (0, 0, 0, 0))
    ImageDraw.Draw(hd).polygon([(hx + sh, y0), (hx + dw + sh, y0), (hx + dw, y1), (hx, y1)], fill=RED + (255,))
    out = Image.alpha_composite(out, hd.filter(ImageFilter.GaussianBlur(h * 0.5)))
    return Image.alpha_composite(out, hd)


def night_scene(W, H, hz_frac, detail, grid_alpha=170):
    """Sky, horizon glow and (when detail) the receding scanline floor."""
    img = vgrad(W, H, [(0, (0x08, 0x08, 0x12)), (hz_frac - 0.02, PURPLE), (hz_frac, PURPLE),
                       (hz_frac + 0.005, (0x0A, 0x06, 0x16)), (1, (0x05, 0x04, 0x0C))])
    hz = int(H * hz_frac)
    img = glow(img, lambda d: d.rectangle([0, hz - H * 0.02, W, hz + H * 0.01], fill=MAGENTA + (200,)), H * 0.04)
    ImageDraw.Draw(img).line([(0, hz), (W, hz)], fill=lerp(MAGENTA, HOT, 0.3) + (255,), width=max(2, H // 256))
    if detail:
        floor = Image.new("RGBA", (W, H), (0, 0, 0, 0))
        fd = ImageDraw.Draw(floor)
        y, step, i = hz, H * 0.012, 0
        while y < H:
            y += step
            step *= 1.38
            fd.line([(0, y), (W, y)], fill=MAGENTA + (max(30, grid_alpha - i * 12),), width=max(1, H // 300))
            i += 1
        vx = W / 2
        for k in range(-30, 31):
            fd.line([(vx + k * H * 0.035, hz), (vx + k * H * 0.32, H)], fill=MAGENTA + (110,), width=max(1, H // 400))
        img = Image.alpha_composite(img, floor)
    return img


def sky_lines(img, S):
    """The picture drawn so far: three faint slanted phosphor lines above the beam."""
    sky = Image.new("RGBA", img.size, (0, 0, 0, 0))
    sd = ImageDraw.Draw(sky)
    lh = S * 0.018
    off = (img.size[0] - S) / 2  # centred: S is the visible part of a larger (adaptive) canvas
    for y0, x0, x1, a in ((0.20, 0.30, 0.78, 45), (0.26, 0.22, 0.84, 70), (0.32, 0.18, 0.86, 100)):
        yy, sl = S * y0 + (img.size[1] - S) / 2, 0.45 * lh
        sd.polygon([(off + S * x0 + sl, yy), (off + S * x1 + sl, yy), (off + S * x1, yy + lh), (off + S * x0, yy + lh)],
                   fill=AMBER + (a,))
    return Image.alpha_composite(img, sky)


def beam(img, S, small, ox=0.0, oy=0.0, scale=1.0):
    """The beam streak for an icon of side S (unit layout scaled by `scale`, shifted by ox, oy pixels)."""
    h = int(S * scale * (0.20 if small else 0.13))
    x0 = ox + S * scale * 0.04
    x1 = ox + S * scale * (0.66 if small else 0.68)
    yc = oy + S * scale * (0.44 if small else 0.465)
    return streak(img, int(x0), int(x1), int(yc), h, slant=0.5, glow_r=h * 0.8, dot=int(h * 0.9))


def mask(img, shape):
    if shape == "square":
        return img
    s = img.size[0]
    m = Image.new("L", (s * 4, s * 4), 0)
    md = ImageDraw.Draw(m)
    if shape == "circle":
        md.ellipse([0, 0, s * 4 - 1, s * 4 - 1], fill=255)
    else:
        md.rounded_rectangle([0, 0, s * 4 - 1, s * 4 - 1], radius=int(s * 4 * 0.22), fill=255)
    img.putalpha(m.resize((s, s), Image.LANCZOS))
    return img


def tile(s, shape="rounded"):
    """Complete icon: 'rounded' (desktop / legacy launcher), 'circle' (round launcher) or 'square' (Play listing)."""
    ss = 4 if s <= 128 else 2
    S = s * ss
    small = s <= 64
    img = night_scene(S, S, 0.62, detail=not small)
    if not small:
        img = sky_lines(img, S)
    img = beam(img, S, small)
    img = scanlines(img, pitch=max(3, S // 170), alpha=34)
    return mask(img.resize((s, s), Image.LANCZOS), shape)


def adaptive_background(s):
    """108 dp background layer: the night scene, horizon placed so it sits under the beam inside the 66 dp mask."""
    S = s * 2
    img = night_scene(S, S, 0.60, detail=True)
    img = sky_lines(img, int(S * 66 / 108))
    img = scanlines(img, pitch=max(3, S // 170), alpha=34)
    return img.resize((s, s), Image.LANCZOS)


def adaptive_foreground(s):
    """108 dp foreground layer: only the beam, laid out on the visible 66 dp and kept inside the safe zone."""
    S = s * 2
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    inner = S * 66 / 108
    off = (S - inner) / 2
    img = beam(img, inner, False, ox=off + inner * 0.04, oy=off + inner * 0.03, scale=0.92)
    return img.resize((s, s), Image.LANCZOS)


def write_ico(path, sizes):
    """ICO with 32-bit DIB frames up to 128 px and a PNG frame at 256 (what Windows and System.Drawing expect)."""
    frames = []
    for s in sizes:
        im = tile(s)
        if s >= 256:
            b = io.BytesIO()
            im.save(b, "PNG")
            frames.append((s, b.getvalue()))
            continue
        hdr = struct.pack("<IiiHHIIiiII", 40, s, s * 2, 1, 32, 0, 0, 0, 0, 0, 0)
        px = im.load()
        xor = bytearray()
        for y in range(s - 1, -1, -1):
            for x in range(s):
                r, g, b_, a = px[x, y]
                xor += bytes((b_, g, r, a))
        row = ((s + 31) // 32) * 4
        andmask = bytearray()
        for y in range(s - 1, -1, -1):
            bits = bytearray(row)
            for x in range(s):
                if px[x, y][3] == 0:
                    bits[x // 8] |= 0x80 >> (x % 8)
            andmask += bits
        frames.append((s, hdr + bytes(xor) + bytes(andmask)))
    out = bytearray(struct.pack("<HHH", 0, 1, len(frames)))
    offset = 6 + 16 * len(frames)
    for s, data in frames:
        out += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    for _, data in frames:
        out += data
    with open(path, "wb") as f:
        f.write(out)


def text_w(f, s, tracking=0):
    return f.getlength(s) + tracking * (len(s) - 1) if s else 0


def draw_text(d, xy, s, f, fill, tracking=0, anchor="ls"):
    x, y = xy
    w = text_w(f, s, tracking)
    if anchor[0] == "m":
        x -= w / 2
    for ch in s:
        d.text((x, y), ch, font=f, fill=fill, anchor="l" + anchor[1])
        x += f.getlength(ch) + tracking
    return w


def gradient_text(base, xy, s, f, stops, tracking=0):
    m = Image.new("L", base.size, 0)
    draw_text(ImageDraw.Draw(m), xy, s, f, 255, tracking)
    bbox = m.getbbox()
    if not bbox:
        return base
    g = Image.new("RGBA", base.size, (0, 0, 0, 0))
    g.paste(hgrad(bbox[2] - bbox[0], bbox[3] - bbox[1], stops), (bbox[0], bbox[1]))
    g.putalpha(ImageChops.multiply(g.getchannel("A"), m))
    return Image.alpha_composite(base, g)


def feature_graphic(tagline, features):
    W, H = 1024, 500
    img = night_scene(W, H, 0.70, detail=True, grid_alpha=150)
    sky = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    sd = ImageDraw.Draw(sky)
    for j in range(16):
        yy = 34 + j * 9
        sd.rectangle([0, yy, W, yy + 2], fill=AMBER + (10 + j * 3,))
    img = Image.alpha_composite(img, sky)
    # wordmark: BEAM in Ink, RACER in the beam gradient, soft magenta glow behind
    size, y = 132, 222
    f = font("ChakraPetch-BoldItalic.ttf", size)
    tr = int(size * 0.02)
    wb, wr = text_w(f, "BEAM", tr), text_w(f, "RACER", tr)
    total = wb + tr + wr
    x = W / 2 - total / 2
    img = glow(img, lambda dd: draw_text(dd, (x, y), "BEAMRACER", f, (255, 60, 160, 120), tr), size * 0.18)
    draw_text(ImageDraw.Draw(img), (x, y), "BEAM", f, INK + (255,), tr)
    img = gradient_text(img, (x + wb + tr, y), "RACER", f, [(0, MAGENTA), (0.55, ORANGE), (1, AMBER)], tr)
    img = streak(img, int(x - 140), int(x + total - 30), 262, 16, slant=0.6, glow_r=12, dot=16)
    d = ImageDraw.Draw(img)
    draw_text(d, (W / 2, 318), tagline.upper(), font("Silkscreen-Regular.ttf", 22), INK + (235,), 2, anchor="ms")
    # feature strip on the floor: cut-corner plate, cyan slanted separators
    f2, sep = font("ChakraPetch-SemiBold.ttf", 17), 34
    tot = sum(text_w(f2, s, 2) for s in features) + sep * (len(features) - 1)
    fx = (W - tot) / 2
    bar = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    x0, y0, x1, y1, c = fx - 26, 404, fx + tot + 26, 446, 12
    ImageDraw.Draw(bar).polygon([(x0 + c, y0), (x1, y0), (x1, y1 - c), (x1 - c, y1), (x0, y1), (x0, y0 + c)],
                                fill=(10, 8, 22, 215), outline=RIM + (255,), width=2)
    img = Image.alpha_composite(img, bar)
    d = ImageDraw.Draw(img)
    for i, s in enumerate(features):
        fx += draw_text(d, (fx, 432), s, f2, INK + (255,), 2)
        if i < len(features) - 1:
            m = fx + sep / 2
            d.polygon([(m - 3, 420), (m + 5, 420), (m + 1, 428), (m - 7, 428)], fill=CYAN + (255,))
        fx += sep
    return scanlines(img, pitch=3, alpha=22).convert("RGB")


def tv_banner():
    """The Android TV home-screen banner (320 x 180 at xhdpi): the night scene with the wordmark and the beam under it.
    Drawn at 4x and scaled down. The TV launcher puts no name under a banner, so the wordmark is the app's name here."""
    ss = 4
    W, H = 320 * ss, 180 * ss
    img = night_scene(W, H, 0.74, detail=True, grid_alpha=150)
    sky = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    sd = ImageDraw.Draw(sky)
    for j in range(7):  # the picture drawn so far: faint amber phosphor lines
        yy = H * 0.10 + j * H * 0.035
        sd.rectangle([0, yy, W, yy + ss * 1.5], fill=AMBER + (8 + j * 4,))
    img = Image.alpha_composite(img, sky)
    size, y = 42 * ss, int(H * 0.50)
    f = font("ChakraPetch-BoldItalic.ttf", size)
    tr = int(size * 0.02)
    wb, wr = text_w(f, "BEAM", tr), text_w(f, "RACER", tr)
    total = wb + tr + wr
    x = W / 2 - total / 2
    img = glow(img, lambda dd: draw_text(dd, (x, y), "BEAMRACER", f, (255, 60, 160, 130), tr), size * 0.18)
    draw_text(ImageDraw.Draw(img), (x, y), "BEAM", f, INK + (255,), tr)
    img = gradient_text(img, (x + wb + tr, y), "RACER", f, [(0, MAGENTA), (0.55, ORANGE), (1, AMBER)], tr)
    img = streak(img, int(x - 30 * ss), int(x + total - 14 * ss), int(H * 0.61), 5 * ss, slant=0.6, glow_r=4 * ss, dot=5 * ss)
    img = scanlines(img, pitch=3 * ss, alpha=22)
    return img.resize((320, 180), Image.LANCZOS).convert("RGB")


def write_banner():
    folder = os.path.join(ROOT, "src", "NesAndroid", "Resources", "drawable-xhdpi")
    os.makedirs(folder, exist_ok=True)
    p = os.path.join(folder, "tv_banner.png")
    tv_banner().save(p, optimize=True)
    return p


def preview(paths):
    """Contact sheet: every icon size on a dark and a light strip, the Android shapes, the store art."""
    sheet = Image.new("RGB", (1100, 1000), VOID)
    d = ImageDraw.Draw(sheet)
    f = font("ChakraPetch-Regular.ttf", 14)
    for bg, y in ((VOID, 20), ((0xF0, 0xF0, 0xF0), 300)):
        d.rectangle([0, y - 10, 1100, y + 270], fill=bg)
        x = 20
        for s in (16, 24, 32, 48, 64, 128, 256):
            t = tile(s)
            sheet.paste(t, (x, y + 256 - s), t)
            d.text((x, y + 258), str(s), font=f, fill=(128, 128, 128))
            x += s + 24
    y, x = 590, 20
    for name in ("appicon.png", "appicon_round.png"):
        im = Image.open(paths[name]).convert("RGBA").resize((120, 120), Image.LANCZOS)
        sheet.paste(im, (x, y), im)
        x += im.width + 20
    fg = Image.open(paths["appicon_foreground.png"]).convert("RGBA")
    bgl = Image.open(paths["appicon_background.png"]).convert("RGBA")
    for kind in ("circle", "squircle"):
        comp = Image.alpha_composite(bgl, fg)
        m = Image.new("L", fg.size, 0)
        md = ImageDraw.Draw(m)
        inset = int(fg.width * 21 / 108)  # the visible 66 dp
        if kind == "circle":
            md.ellipse([inset, inset, fg.width - inset, fg.width - inset], fill=255)
        else:
            md.rounded_rectangle([inset, inset, fg.width - inset, fg.width - inset], radius=fg.width // 6, fill=255)
        comp.putalpha(m)
        comp = comp.crop((inset, inset, fg.width - inset, fg.width - inset)).resize((120, 120), Image.LANCZOS)
        sheet.paste(comp, (x, y), comp)
        x += comp.width + 20
    for s_ in (16, 24, 32):  # small sizes, pixel for pixel
        z = tile(s_).resize((s_ * 5, s_ * 5), Image.NEAREST)
        sheet.paste(z, (x, y), z)
        x += s_ * 5 + 16
    sheet.paste(Image.open(paths["feature"]).resize((512, 250), Image.LANCZOS), (20, 730))
    sheet.paste(Image.open(paths["store"]).resize((250, 250), Image.LANCZOS), (560, 730))
    sheet.paste(Image.open(paths["banner"]), (830, 730))
    return sheet


def main():
    tagline = "Race the beam. Every dot on time."  # NesCore.Branding.Theme.Tagline
    features = ["CYCLE-ACCURATE", "RUN-AHEAD", "REWIND", "ROLLBACK NETPLAY", "CRT + TV FRAMES"]
    paths = {}
    write_ico(os.path.join(ROOT, "src", "NesEmu", "BeamRacer.ico"), [16, 24, 32, 48, 64, 128, 256])
    res = os.path.join(ROOT, "src", "NesAndroid", "Resources")
    for dens, scale in (("mdpi", 1), ("hdpi", 1.5), ("xhdpi", 2), ("xxhdpi", 3), ("xxxhdpi", 4)):
        folder = os.path.join(res, "mipmap-" + dens)
        os.makedirs(folder, exist_ok=True)
        ic, fgs = int(48 * scale), int(108 * scale)
        outs = {"appicon.png": tile(ic, "rounded"), "appicon_round.png": tile(ic, "circle"),
                "appicon_foreground.png": adaptive_foreground(fgs), "appicon_background.png": adaptive_background(fgs)}
        for name, im in outs.items():
            p = os.path.join(folder, name)
            im.save(p, optimize=True)
            if dens == "xxxhdpi":
                paths[name] = p
    store = os.path.join(ROOT, "docs", "store")
    os.makedirs(store, exist_ok=True)
    paths["store"] = os.path.join(store, "icon-512.png")
    tile(512, "square").convert("RGB").save(paths["store"], optimize=True)
    paths["feature"] = os.path.join(store, "feature-graphic.png")
    feature_graphic(tagline, features).save(paths["feature"], optimize=True)
    paths["banner"] = write_banner()
    art = os.path.join(ROOT, "artifacts")
    os.makedirs(art, exist_ok=True)
    preview(paths).save(os.path.join(art, "icon_preview.png"))
    print("written: BeamRacer.ico, Android mipmaps, docs/store/icon-512.png, docs/store/feature-graphic.png, the TV banner, artifacts/icon_preview.png")


if __name__ == "__main__":
    import sys
    if sys.argv[1:] == ["banner"]:
        print("written:", write_banner())
    else:
        main()
