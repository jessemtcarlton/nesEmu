"""Makes the 7z test archives of `NesTest mediatest` (tools/NesTest/fixtures/archives).

Every file inside is generated here (no game data): text, a pseudo-random block that does not compress, a 192 KB file with
repeats far apart (so LZMA2's window wraps and it uses many chunks), an empty file and folder, a tiny iNES image of zeros and
patterns, and a small synthetic CD (a mode 1 data track with an ISO 9660 volume descriptor naming "PLAYSTATION", and an audio
track) with its cue sheet, and a one-track copy whose track file is named after its sheet while the sheet names an older name. The test checks every file against the CRC 7-Zip stored for it and the archives against each other
(files-copy.7z keeps the bytes as they are). The .7z files are made with the 7-Zip command line (7z.exe), used as a black box to make archives only.
Run from the repository root: python scripts/make-archive-fixtures.py [path of 7z.exe] (environment ONLY=renamed: that archive alone)
"""
import os, random, shutil, struct, subprocess, sys, tempfile

SEVENZIP = sys.argv[1] if len(sys.argv) > 1 else r"C:\Program Files\7-Zip\7z.exe"
OUT = os.path.join("tools", "NesTest", "fixtures", "archives")

def files():
    rnd = random.Random(1234)
    text = "".join(f"Line {i}: the quick brown fox jumps over the lazy dog {i * i % 977}\n" for i in range(2000)).encode()
    noise = bytes(rnd.getrandbits(8) for _ in range(40_000))
    # 192 KiB: 16 KiB blocks, each a pseudo-random block repeated with small changes at distances up to 96 KiB, past the 64 KiB dictionary
    blocks = [bytes(rnd.getrandbits(8) for _ in range(16384)) for _ in range(6)]
    big = bytearray()
    for i in range(12):
        b = bytearray(blocks[(i * 7) % 6])
        b[i * 100 % 16384] ^= 0xFF
        big += b
    nes = bytearray(b"NES\x1a\x01\x01\x00\x00" + bytes(8))
    nes += bytes((i * 13) & 0xFF if i % 3 else 0 for i in range(16384)) + bytes((i >> 4) & 0xFF for i in range(8192))
    return {"text/readme.txt": text, "noise.rnd": noise, "big.bin": bytes(big), "empty.txt": b"", "tiny.nes": bytes(nes)}

def disc():
    def bcd(v): return (v // 10) << 4 | v % 10
    data = bytearray()
    for lba in range(300):
        s = bytearray(2352)
        s[0] = 0; s[1:11] = b"\xff" * 10; s[11] = 0
        m, r = divmod(lba + 150, 75 * 60); sec, f = divmod(r, 75)
        s[12:16] = bytes([bcd(m), bcd(sec), bcd(f), 1])
        user = bytearray((lba * 7 + i) & 0xFF for i in range(2048))
        if lba == 16:
            user[:] = bytes(2048)
            user[0] = 1; user[1:6] = b"CD001"; user[6] = 1
            user[8:40] = b"PLAYSTATION".ljust(32)
            user[40:72] = b"BEAMRACER_TEST".ljust(32)
        s[16:2064] = user
        data += s
    audio = bytearray()
    for i in range(150 * 588):
        v = int(8000 * ((i % 100) / 50 - 1))
        audio += struct.pack("<hh", v, -v)
    cue = ('FILE "Test Disc (Track 1).bin" BINARY\r\n  TRACK 01 MODE1/2352\r\n    INDEX 01 00:00:00\r\n'
           'FILE "Test Disc (Track 2).bin" BINARY\r\n  TRACK 02 AUDIO\r\n    INDEX 00 00:00:00\r\n    INDEX 01 00:02:00\r\n').encode()
    return {"Test Disc.cue": cue, "Test Disc (Track 1).bin": bytes(data), "Test Disc (Track 2).bin": bytes(audio)}

def renamed(d):
    # a one-track rip whose track file was renamed after the sheet, the sheet still naming the old file
    cue = b'FILE "OLDRIP.BIN" BINARY\r\n  TRACK 01 MODE1/2352\r\n    INDEX 01 00:00:00\r\n'
    return {"Renamed Disc.cue": cue, "Renamed Disc.bin": d["Test Disc (Track 1).bin"]}

def write(root, items):
    for name, data in items.items():
        p = os.path.join(root, name)
        os.makedirs(os.path.dirname(p), exist_ok=True)
        open(p, "wb").write(data)

def seven(arc, src, *switches, names=None):
    target = os.path.abspath(os.path.join(OUT, arc))
    if os.path.exists(target): os.remove(target)
    subprocess.run([SEVENZIP, "a", "-t7z", "-bd", "-bso0", *switches, target] + (names or ["*"]), cwd=src, check=True)

def main(only=None):
    os.makedirs(OUT, exist_ok=True)
    tmp = tempfile.mkdtemp()
    try:
        f, d = os.path.join(tmp, "files"), os.path.join(tmp, "disc")
        write(f, files()); os.makedirs(os.path.join(f, "emptydir"), exist_ok=True)
        write(d, disc())
        r = os.path.join(tmp, "renamed")
        write(r, renamed(disc()))
        if only == "renamed":
            seven("disc-renamed.7z", r, "-m0=lzma2", "-mx=5")
            return
        seven("files-lzma2-solid.7z", f, "-m0=lzma2:d=64k", "-mx=9", "-ms=on")
        seven("files-lzma.7z", f, "-m0=lzma", "-ms=off")
        seven("files-copy.7z", f, "-mx=0")
        seven("files-deflate.7z", f, "-m0=deflate")
        seven("files-delta.7z", f, "-m0=delta:4", "-m1=lzma2:d=64k")
        seven("files-plainheader.7z", f, "-m0=lzma2", "-mhc=off")
        seven("nes-lzma.7z", f, "-m0=lzma", names=["tiny.nes"])
        seven("refuse-aes.7z", f, "-m0=lzma2", "-pbeamracer", names=["text"])
        seven("refuse-aes-header.7z", f, "-m0=lzma2", "-pbeamracer", "-mhe=on", names=["text"])
        seven("refuse-ppmd.7z", f, "-m0=ppmd", names=["text"])
        seven("refuse-bzip2.7z", f, "-m0=bzip2", names=["text"])
        seven("refuse-bcj.7z", f, "-m0=bcj", "-m1=lzma2", names=["text"])
        seven("disc-solid.7z", d, "-m0=lzma2", "-ms=on", "-mx=5")
        seven("disc-separate.7z", d, "-m0=lzma2", "-ms=off", "-mx=5")
        seven("disc-renamed.7z", r, "-m0=lzma2", "-mx=5")
    finally:
        shutil.rmtree(tmp)

main(os.environ.get("ONLY"))
