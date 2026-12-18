"""BeamRacer icon and store art generator (Python 3 + Pillow).

    python tools/branding/make_brand.py

Writes, relative to the repository root:
  src/NesEmu/BeamRacer.ico                                 Windows exe / window icon (16-256 px)
  src/NesAndroid/Resources/mipmap-<density>/appicon.png    legacy launcher icon (rounded square)
  src/NesAndroid/Resources/mipmap-<density>/appicon_round.png
  src/NesAndroid/Resources/mipmap-<density>/appicon_foreground.png  adaptive icon foreground (108 dp)
  docs/store/icon-512.png                                  Play Store listing icon (full square; Play rounds it)
  docs/store/feature-graphic.png                           Play Store feature graphic (1024x500)
  artifacts/icon_preview.png                               contact sheet of all of the above (build output, not committed)

The picture: a dark CRT screen with the picture drawn so far (dim phosphor lines) above a bright amber beam that is
drawing the current line, with a short motion trail and one red pixel at its leading edge. Geometry is defined per
output size and snapped to whole pixels, then rendered 8x supersampled and box-filtered, so small sizes stay crisp.
"""
import os
import struct
import io
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

NAVY = (0x1E, 0x22, 0x30)        # screen
NAVY_EDGE = (0x3A, 0x42, 0x5A)   # bezel rim (keeps the tile visible on dark backgrounds)
BACKDROP = (0x12, 0x15, 0x1E)    # outside the screen (feature graphic)
AMBER = (0xFF, 0xB0, 0x00)       # phosphor
AMBER_DEEP = (0xC8, 0x5A, 0x00)  # tail of the trail
HOT = (0xFF, 0xE8, 0xA0)         # beam head
RED = (0xE0, 0x20, 0x20)         # leading pixel (the app's slowdown indicator colour)

SS = 8  # supersampling factor


def lerp(a, b, t):
    return tuple(int(round(a[i] + (b[i] - a[i]) * t)) for i in range(len(a)))


def snap(v, s):
    """Unit coordinate -> whole target pixel."""
    return int(round(v * s))


def beam_layer(s, x0, x1, y0, y1, dot_w, detail):
    """The beam (trail from x0 to the head at x1, rows y0..y1, target pixels) and the red pixel after it, on a
    transparent s*SS canvas."""
    w = s * SS
    layer = Image.new("RGBA", (w, w), (0, 0, 0, 0))
    px = layer.load()
    span = max(1, x1 - x0)
    for X in range(x0 * SS, x1 * SS):
        t = (X / SS - x0) / span                    # 0 at the tail, 1 at the head
        a = 0.1 + 0.9 * t ** 1.3                    # motion trail: fades in towards the head
        col = lerp(AMBER_DEEP, AMBER, min(1.0, t * 1.4)) if t < 0.85 else lerp(AMBER, HOT, (t - 0.85) / 0.15)
        for Y in range(y0 * SS, y1 * SS):
            px[X, Y] = col + (int(255 * a),)
    d = ImageDraw.Draw(layer)
    dy0 = y0 - (dot_w - (y1 - y0)) // 2
    d.rectangle([x1 * SS, dy0 * SS, (x1 + dot_w) * SS - 1, (dy0 + dot_w) * SS - 1], fill=RED + (255,))
    if detail:  # soft phosphor glow around the head
        glow = Image.new("RGBA", (w, w), (0, 0, 0, 0))
        gd = ImageDraw.Draw(glow)
        r = (y1 - y0) * SS * 1.3
        cx, cy = (x1 - (y1 - y0) * 0.5) * SS, (y0 + y1) / 2 * SS
        gd.ellipse([cx - r * 2.4, cy - r, cx + r * 0.5, cy + r], fill=AMBER + (120,))
        glow = glow.filter(ImageFilter.GaussianBlur(r * 0.6))
        layer = Image.alpha_composite(glow, layer)
    return layer


def glyph(s, inset, detail=None):
    """The beam for an s x s icon whose screen spans [inset, 1-inset] (unit coordinates)."""
    if detail is None:
        detail = s >= 48
    w = s * SS
    out = Image.new("RGBA", (w, w), (0, 0, 0, 0))
    inner = 1 - 2 * inset
    left, right = snap(inset + inner * 0.10, s), snap(1 - inset - inner * 0.12, s)
    bh = max(2, snap(inner * (0.14 if s < 48 else 0.11), s))                          # beam thickness
    by0 = snap(inset + inner * 0.56, s) - bh // 2
    head = right - bh
    out = Image.alpha_composite(out, beam_layer(s, left, head, by0, by0 + bh, bh, detail))
    return out


def scanlines(img, s, x0, x1, alpha):
    """Faint horizontal scanlines over the screen area x0..x1 (supersampled pixels; large sizes only)."""
    if s < 128:
        return img
    w = s * SS
    lay = Image.new("RGBA", (w, w), (0, 0, 0, 0))
    d = ImageDraw.Draw(lay)
    pitch = max(2, s // 48)
    for y in range(x0 // SS, x1 // SS, pitch):
        d.rectangle([x0, y * SS, x1, y * SS + SS * pitch // 2 - 1], fill=(0, 0, 0, alpha))
    return Image.alpha_composite(img, lay)


def finish(img, s):
    return img.resize((s, s), Image.BOX)


def tile(s, shape="rounded"):
    """Complete icon: 'rounded' (desktop / legacy launcher), 'circle' (round launcher) or 'square' (Play listing)."""
    w = s * SS
    img = Image.new("RGBA", (w, w), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    if shape == "square":
        inset = 0.0
        d.rectangle([0, 0, w - 1, w - 1], fill=NAVY + (255,))
        rim = 0
    else:
        inset = 0.0 if s <= 16 else (1 / 32 if s < 48 else 0.04)
        x0 = snap(inset, s) * SS
        x1 = snap(1 - inset, s) * SS - 1
        rim = max(1, round(s / 40)) * SS
        if shape == "circle":
            d.ellipse([x0, x0, x1, x1], fill=NAVY_EDGE + (255,))
            d.ellipse([x0 + rim, x0 + rim, x1 - rim, x1 - rim], fill=NAVY + (255,))
        else:
            r = int((x1 - x0) * 0.22)
            d.rounded_rectangle([x0, x0, x1, x1], radius=r, fill=NAVY_EDGE + (255,))
            d.rounded_rectangle([x0 + rim, x0 + rim, x1 - rim, x1 - rim], radius=max(1, r - rim), fill=NAVY + (255,))
    img = scanlines(img, s, snap(inset, s) * SS + rim, snap(1 - inset, s) * SS - 1 - rim, 26)
    g_inset = inset + (0.06 if shape == "circle" else 0.0)
    img = Image.alpha_composite(img, glyph(s, g_inset))
    if shape != "square":  # keep the glyph inside the shape
        mask = Image.new("L", (w, w), 0)
        md = ImageDraw.Draw(mask)
        x0 = snap(inset, s) * SS
        x1 = snap(1 - inset, s) * SS - 1
        if shape == "circle":
            md.ellipse([x0, x0, x1, x1], fill=255)
        else:
            md.rounded_rectangle([x0, x0, x1, x1], radius=int((x1 - x0) * 0.22), fill=255)
        img.putalpha(Image.composite(img.getchannel("A"), mask, mask))
    return finish(img, s)


def adaptive_foreground(s):
    """Adaptive icon foreground: 108 dp canvas, glyph inside the 66 dp safe circle; the background layer is the
    navy colour resource, so the launcher's mask shape becomes the screen."""
    w = s * SS
    img = Image.new("RGBA", (w, w), (0, 0, 0, 0))
    img = Image.alpha_composite(img, glyph(s, 0.20, detail=True))
    return finish(img, s)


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


def font(name, size):
    return ImageFont.truetype(os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Fonts", name), size)


def feature_graphic(tagline):
    W, H = 1024, 500
    S = 2
    img = Image.new("RGBA", (W * S, H * S), BACKDROP + (255,))
    d = ImageDraw.Draw(img)
    # screen: the whole graphic is a CRT screen with a rounded inner edge
    d.rounded_rectangle([18 * S, 18 * S, (W - 18) * S, (H - 18) * S], radius=48 * S, fill=NAVY + (255,))
    lay = Image.new("RGBA", img.size, (0, 0, 0, 0))
    ld = ImageDraw.Draw(lay)
    for y in range(18 * S, (H - 18) * S, 4 * S):
        ld.rectangle([18 * S, y, (W - 18) * S, y + 2 * S - 1], fill=(0, 0, 0, 38))
    img = Image.alpha_composite(img, lay)
    # wordmark and tagline (the picture drawn so far, above the beam)
    d = ImageDraw.Draw(img)
    f1, f2 = font("segoeuib.ttf", 112 * S), font("segoeuisl.ttf", 34 * S)
    tx, ty = 330 * S, 92 * S
    d.text((tx, ty), "Beam", font=f1, fill=(0xF2, 0xF2, 0xF4, 255))
    bw = d.textlength("Beam", font=f1)
    d.text((tx + bw, ty), "Racer", font=f1, fill=AMBER + (255,))
    d.text((tx + 6 * S, ty + 150 * S), tagline, font=f2, fill=(0xB8, 0xBE, 0xCC, 255))
    # the beam drawing the current line, with its red leading pixel
    y0, bh = 360 * S, 14 * S
    x0, x1 = 60 * S, 900 * S
    beam = Image.new("RGBA", img.size, (0, 0, 0, 0))
    bd = ImageDraw.Draw(beam)
    for X in range(x0, x1):
        t = (X - x0) / (x1 - x0)
        col = lerp(AMBER_DEEP, AMBER, min(1.0, t * 1.4)) if t < 0.9 else lerp(AMBER, HOT, (t - 0.9) / 0.1)
        bd.line([(X, y0), (X, y0 + bh - 1)], fill=col + (int(255 * t ** 1.6),))
    glow = Image.new("RGBA", img.size, (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.ellipse([x1 - 160 * S, y0 - 26 * S, x1 + 10 * S, y0 + bh + 26 * S], fill=AMBER + (90,))
    glow = glow.filter(ImageFilter.GaussianBlur(18 * S))
    img = Image.alpha_composite(img, glow)
    img = Image.alpha_composite(img, beam)
    d = ImageDraw.Draw(img)
    d.rectangle([x1, y0, x1 + bh - 1, y0 + bh - 1], fill=RED + (255,))
    # the icon, left of the wordmark
    icon = tile(200 * S, "rounded")
    img.alpha_composite(icon, (84 * S, 72 * S))
    return img.resize((W, H), Image.LANCZOS).convert("RGB")


def preview(paths):
    """Contact sheet: every icon size on a dark and a light strip, the Android shapes, the store art."""
    sheet = Image.new("RGB", (1100, 1000), (0x20, 0x20, 0x24))
    d = ImageDraw.Draw(sheet)
    f = font("segoeui.ttf", 14)
    x = 20
    for bg, y in (((0x20, 0x20, 0x24), 20), ((0xF0, 0xF0, 0xF0), 300)):
        d.rectangle([0, y - 10, 1100, y + 270], fill=bg)
        x = 20
        for s in (16, 24, 32, 48, 64, 128, 256):
            sheet.paste(tile(s), (x, y + 256 - s), tile(s))
            d.text((x, y + 258), str(s), font=f, fill=(128, 128, 128))
            x += s + 24
    y = 590
    x = 20
    for name in ("appicon.png", "appicon_round.png"):
        im = Image.open(paths[name]).convert("RGBA").resize((120, 120), Image.LANCZOS)
        sheet.paste(im, (x, y), im)
        x += im.width + 20
    # adaptive icon as a launcher would show it (circle and squircle masks)
    fg = Image.open(paths["appicon_foreground.png"]).convert("RGBA")
    for kind in ("circle", "squircle"):
        bgim = Image.new("RGBA", fg.size, NAVY + (255,))
        comp = Image.alpha_composite(bgim, fg)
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
    fgr = Image.open(paths["feature"]).resize((512, 250), Image.LANCZOS)
    sheet.paste(fgr, (20, 730))
    store = Image.open(paths["store"]).resize((250, 250), Image.LANCZOS)
    sheet.paste(store, (560, 730))
    return sheet


def main():
    tagline = "Races the beam. Every dot on time."
    paths = {}
    write_ico(os.path.join(ROOT, "src", "NesEmu", "BeamRacer.ico"), [16, 24, 32, 48, 64, 128, 256])
    res = os.path.join(ROOT, "src", "NesAndroid", "Resources")
    for dens, scale in (("mdpi", 1), ("hdpi", 1.5), ("xhdpi", 2), ("xxhdpi", 3), ("xxxhdpi", 4)):
        folder = os.path.join(res, "mipmap-" + dens)
        os.makedirs(folder, exist_ok=True)
        ic, fg = int(48 * scale), int(108 * scale)
        outs = {"appicon.png": tile(ic, "rounded"), "appicon_round.png": tile(ic, "circle"),
                "appicon_foreground.png": adaptive_foreground(fg)}
        for name, im in outs.items():
            p = os.path.join(folder, name)
            im.save(p, optimize=True)
            if dens == "xxxhdpi":
                paths[name] = p
        stale = os.path.join(folder, "appicon_background.png")  # the background layer is now a colour resource
        if os.path.exists(stale):
            os.remove(stale)
    store = os.path.join(ROOT, "docs", "store")
    os.makedirs(store, exist_ok=True)
    paths["store"] = os.path.join(store, "icon-512.png")
    tile(512, "square").convert("RGB").save(paths["store"], optimize=True)
    paths["feature"] = os.path.join(store, "feature-graphic.png")
    feature_graphic(tagline).save(paths["feature"], optimize=True)
    art = os.path.join(ROOT, "artifacts")
    os.makedirs(art, exist_ok=True)
    preview(paths).save(os.path.join(art, "icon_preview.png"))
    print("written: BeamRacer.ico, Android mipmaps, docs/store/icon-512.png, docs/store/feature-graphic.png, artifacts/icon_preview.png")


if __name__ == "__main__":
    main()
