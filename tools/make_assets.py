#!/usr/bin/env python3
"""Builds the binary files the programs need, from plain sources, so the
repository holds no binaries:

  res/vocab_mel128.bin   word list + 128 mel filters of every Whisper large-v3
                         model (what whisper.cpp's converter writes after the
                         header). Made from OpenAI's whisper assets and checked
                         against a known checksum.
  res/icon.png/.ico/.icns  the app icon, drawn here (needs Pillow).
  res/fonts/Vazirmatn-*.ttf  the Persian typeface (SIL Open Font License), so
                         Persian looks the same on every system.

Run:  python3 tools/make_assets.py            (everything)
      python3 tools/make_assets.py vocab      (only the word list)
"""

import base64
import hashlib
import io
import os
import struct
import sys
import urllib.request
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RES = os.path.join(ROOT, "res")
OPENAI = "https://raw.githubusercontent.com/openai/whisper/main/whisper/assets/"
VOCAB_SHA256 = "ac24a4a8e5028dbbbbf943a9341b57b2b736ba006540bc862b4861809bb39268"


def fetch(name):
    with urllib.request.urlopen(OPENAI + name, timeout=60) as r:
        return r.read()


def npy_float32(data):
    """The array in a .npy file (little-endian float32 only, as in mel_filters.npz)."""
    if data[:6] != b"\x93NUMPY":
        raise ValueError("not a .npy file")
    major = data[6]
    if major == 1:
        hlen = struct.unpack("<H", data[8:10])[0]
        start = 10
    else:
        hlen = struct.unpack("<I", data[8:12])[0]
        start = 12
    header = data[start:start + hlen].decode("latin-1")
    if "'descr': '<f4'" not in header or "'fortran_order': False" not in header:
        raise ValueError("unexpected .npy layout: " + header)
    shape = tuple(int(v) for v in header.split("'shape': (")[1].split(")")[0].split(",") if v.strip())
    return shape, data[start + hlen:]


def make_vocab():
    os.makedirs(RES, exist_ok=True)
    out_path = os.path.join(RES, "vocab_mel128.bin")
    if os.path.exists(out_path) and hashlib.sha256(open(out_path, "rb").read()).hexdigest() == VOCAB_SHA256:
        print("vocab_mel128.bin: up to date")
        return
    with zipfile.ZipFile(io.BytesIO(fetch("mel_filters.npz"))) as z:
        shape, mel = npy_float32(z.read("mel_128.npy"))
    if shape != (128, 201):
        raise ValueError("unexpected mel_128 shape %r" % (shape,))
    tokens = []
    for line in fetch("multilingual.tiktoken").splitlines():
        if not line.strip():
            tokens.append(b"")
            continue
        tokens.append(base64.b64decode(line.split()[0]))
    blob = bytearray(struct.pack("<ii", 128, 201))
    blob += mel[:128 * 201 * 4]
    blob += struct.pack("<i", len(tokens))
    for t in tokens:
        blob += struct.pack("<i", len(t)) + t
    digest = hashlib.sha256(blob).hexdigest()
    if digest != VOCAB_SHA256:
        raise SystemExit("vocab_mel128.bin checksum mismatch (%s): OpenAI's assets changed" % digest)
    with open(out_path, "wb") as f:
        f.write(blob)
    print("vocab_mel128.bin: %d bytes, checksum OK" % len(blob))


def draw_icon(size):
    from PIL import Image, ImageDraw
    s = size / 256.0
    big = 4  # draw large, then shrink: smooth edges
    W = int(256 * big)
    im = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    k = big
    d.rounded_rectangle([0, 0, W - 1, W - 1], radius=56 * k, fill=(255, 106, 26, 255))
    ink = (20, 20, 22, 255)
    for x0, x1, y0, y1 in ((48, 69, 86, 118), (83, 103, 73, 131), (117, 138, 60, 139),
                           (152, 173, 73, 131), (186, 207, 86, 118)):
        d.rounded_rectangle([x0 * k, y0 * k, x1 * k, y1 * k], radius=(x1 - x0) / 2 * k, fill=ink)
    d.rounded_rectangle([46 * k, 180 * k, 209 * k, 196 * k], radius=8 * k, fill=ink)
    d.rounded_rectangle([76 * k, 210 * k, 179 * k, 225 * k], radius=7.5 * k, fill=(20, 20, 22, 230))
    return im.resize((size, size), Image.LANCZOS)


def make_icons():
    try:
        from PIL import Image  # noqa: F401
    except ImportError:
        raise SystemExit("Pillow is needed for the icon: pip install pillow")
    os.makedirs(RES, exist_ok=True)
    big = draw_icon(1024)
    big.resize((512, 512)).save(os.path.join(RES, "icon.png"))
    draw_icon(256).save(os.path.join(RES, "icon.ico"),
                        sizes=[(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)])
    big.save(os.path.join(RES, "icon.icns"))
    print("icons: icon.png, icon.ico, icon.icns")


VAZIRMATN = "https://raw.githubusercontent.com/rastikerdar/vazirmatn/v33.003/"


def make_fonts():
    out = os.path.join(RES, "fonts")
    os.makedirs(out, exist_ok=True)
    for weight in ("Regular", "Medium", "SemiBold", "Bold"):
        name = "Vazirmatn-%s.ttf" % weight
        path = os.path.join(out, name)
        if os.path.exists(path) and os.path.getsize(path) > 50000:
            continue
        with urllib.request.urlopen(VAZIRMATN + "fonts/ttf/" + name, timeout=60) as r:
            data = r.read()
        if data[:4] not in (b"\x00\x01\x00\x00", b"OTTO", b"true"):
            raise SystemExit(name + " is not a font file")
        with open(path, "wb") as f:
            f.write(data)
    with urllib.request.urlopen(VAZIRMATN + "OFL.txt", timeout=60) as r:
        open(os.path.join(out, "Vazirmatn-OFL.txt"), "wb").write(r.read())
    print("fonts: Vazirmatn")


if __name__ == "__main__":
    what = sys.argv[1:] or ["vocab", "icons", "fonts"]
    if "vocab" in what:
        make_vocab()
    if "icons" in what:
        make_icons()
    if "fonts" in what:
        make_fonts()
