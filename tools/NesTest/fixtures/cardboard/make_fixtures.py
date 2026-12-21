"""Makes the Cardboard fixtures of `NesTest vrtest`: a sample viewer profile (a CardboardDevice.DeviceParams protocol buffer
written here by hand from the public cardboard_device.proto field list, independently of the C# encoder) and QR code pictures
of viewer URLs made by an independent QR encoder (segno, BSD), clean and as a phone camera might see them (turned, tilted,
blurred, unevenly lit, noisy). Run: python make_fixtures.py (needs segno, Pillow and numpy)."""
import base64, math, os, random, struct
import numpy as np
import segno
from PIL import Image, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))

def varint(v):
    out = bytearray()
    while v >= 0x80:
        out.append((v & 0x7F) | 0x80); v >>= 7
    out.append(v)
    return bytes(out)

def key(field, wire): return varint(field << 3 | wire)
def f32(field, v): return key(field, 5) + struct.pack('<f', v)
def packed(field, vals):
    body = b''.join(struct.pack('<f', v) for v in vals)
    return key(field, 2) + varint(len(body)) + body
def text(field, s):
    b = s.encode('utf-8'); return key(field, 2) + varint(len(b)) + b

# vendor, model, screen-to-lens 0.042, inter-lens 0.063, FOV 50/50/50/50, tray 0.035, k1 0.3 k2 0.2, CENTER alignment, TOUCH button
params = (text(1, 'BeamRacer test') + text(2, 'Sample viewer') + f32(3, 0.042) + f32(4, 0.063) + packed(5, [50, 50, 50, 50])
          + f32(6, 0.035) + packed(7, [0.3, 0.2]) + key(11, 0) + varint(1) + key(12, 0) + varint(2))
url = 'https://google.com/cardboard/cfg?p=' + base64.urlsafe_b64encode(params).decode().rstrip('=')
with open(os.path.join(HERE, 'sample_params.txt'), 'w', newline='\n') as f:
    f.write(params.hex() + '\n' + url + '\n')

def matrix(content, error, mode=None):
    q = segno.make_qr(content, error=error, mode=mode, boost_error=False)
    return q, np.array([[1 if v else 0 for v in row] for row in q.matrix], dtype=np.uint8)

def clean(content, error, name, scale=4, mode=None):
    q, m = matrix(content, error, mode)
    m = np.pad(m, 4)
    img = np.where(np.kron(m, np.ones((scale, scale), dtype=np.uint8)) == 1, 0, 255).astype(np.uint8)
    Image.fromarray(img, 'L').save(os.path.join(HERE, name), optimize=True)
    return q.version

def camera(content, error, name, angle, tilt, seed):
    rnd = random.Random(seed)
    q, m = matrix(content, error)
    m = np.pad(m, 4)
    big = Image.fromarray(np.where(np.kron(m, np.ones((8, 8), dtype=np.uint8)) == 1, 30, 225).astype(np.uint8), 'L')
    big = big.rotate(angle, resample=Image.BILINEAR, expand=True, fillcolor=225)
    w, h = big.size
    # a mild perspective: the top edge narrower than the bottom (the phone tilted back)
    d = tilt * w
    coeffs = perspective_coeffs([(0, 0), (w, 0), (w, h), (0, h)], [(d, 0), (w - d, 0), (w, h), (0, h)])
    big = big.transform((w, h), Image.PERSPECTIVE, coeffs, Image.BILINEAR, fillcolor=225)
    small = big.resize((int(w * 230 / max(w, h)), int(h * 230 / max(w, h))), Image.BILINEAR)
    canvas = Image.new('L', (400, 300), 200)
    canvas.paste(small, ((400 - small.size[0]) // 2 + 10, (300 - small.size[1]) // 2 - 5))
    a = np.array(canvas.filter(ImageFilter.GaussianBlur(0.8)), dtype=np.float64)
    yy, xx = np.mgrid[0:300, 0:400]
    a = a * (0.55 + 0.45 * xx / 400) + np.array([[rnd.gauss(0, 6) for _ in range(400)] for _ in range(300)])
    Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), 'L').save(os.path.join(HERE, name), optimize=True)
    return q.version

def perspective_coeffs(dst, src):
    # PIL wants the coefficients mapping output (dst) points to input (src) points
    rows = []
    for (x, y), (u, v) in zip(dst, src):
        rows.append([x, y, 1, 0, 0, 0, -u * x, -u * y]); rows.append([0, 0, 0, x, y, 1, -v * x, -v * y])
    A = np.array(rows, dtype=np.float64); b = np.array([c for p in src for c in p], dtype=np.float64)
    return np.linalg.solve(A, b).tolist()

print('cfg M', clean(url, 'm', 'qr_cfg_m.png'))
print('cfg L', clean(url, 'l', 'qr_cfg_l.png'))
print('short L', clean('https://goo.gl/aBcDeF', 'l', 'qr_short_l.png', scale=6))
print('hello Q', clean('HELLO WORLD', 'q', 'qr_hello_q.png', scale=6, mode='alphanumeric'))
print('digits H', clean('01234567890123', 'h', 'qr_digits_h.png', scale=5, mode='numeric'))
print('camera 1', camera(url, 'm', 'qr_cfg_camera1.png', 17, 0.06, 1))
print('camera 2', camera('https://goo.gl/aBcDeF', 'q', 'qr_short_camera2.png', -31, 0.03, 2))
