"""Extracts the interface images of Guitar Hero 1 (PS2) and 2 (Xbox 360) as PNG files.

  python harmonix.py "Guitar Hero 1" | "Guitar Hero 2" [output folder]

harmonix_ark.py reads the archives. Images are loose files: a header of 32 bytes, then pixels (.bmp_xbox, .png_ps2).
"""
import glob
import io
import os
import re
import struct
import sys

import numpy as np
from PIL import Image

from harmonix_ark import Ark
from sorting import OUT, Output
from xbox import dds

HERE = os.path.dirname(os.path.abspath(__file__))
GAMES = {'Guitar Hero 1': 'E:/Temp/Guitar Hero (Europe)/GEN/MAIN.HDR', 'Guitar Hero 2': 'E:/Temp/Guitar Hero 2*RF*/gen/main.hdr'}

# The first pattern that is found in the path wins. Pictures of scenes come from picks.txt.
CATEGORIES = [
    ('Highways', r'^track/|surfaces'),
    ('HUD', r'^hud/'),
    ('Loading screens', r'loading|splash'),
    ('Tutorials', r'tutorial'),
    ('Album covers and setlist', r'us_logo_|setlist'),
    ('Fonts', r'dyingmarker|tapeworm|oldenglish|serif|hand_gw|bubble_?test|kowalski|reciept|cutout|readable|helvetica|impact|clarendon|blockletters|gunsho|font|courier|times|arial|letters|pentatonic|deez|perly'),
    ('Posters and signs', r'poster'),
    ('Characters', r'photo_|/char_|status_|picture_keep|/cs_'),
    ('Venues and career', r'/map|(austin|boston|detroit|nyc|oakland|providence|midwest|stonehenge)_gw|banner_|venue|backstage|/van|newspaper_map'),
    ('Logos and sponsors', r'logo|_pic$|ernieball|line6|krank|orange|mesa|sponsor|activision|octane|roland|boss'),
    ('Pause and results', r'newspaper|pause|win|lose|stats|goldstar|review|encore'),
    ('Rewards', r'shop|store|unlock|cash|check'),
    ('Menus', r'^(gh)?ui/'),
]


def decode_ps2(bits, w, h, data):
    """A palette, whose opacity goes to 128, then the pixels; or plain colours."""
    if bits in (4, 8):
        count = 1 << bits
        colours = np.frombuffer(data, np.uint8, count * 4).reshape(-1, 4).copy()
        pixels = np.frombuffer(data, np.uint8, w * h * bits // 8, count * 4)
        if bits == 4:
            pixels = np.stack([pixels & 15, pixels >> 4], 1).reshape(-1)
        else:  # the PS2 keeps the colours in another order: bits 3 and 4 of the number are swapped
            order = np.arange(256)
            colours = colours[(order & 0xE7) | (order & 8) << 1 | (order & 16) >> 1]
        image = colours[pixels].reshape(h, w, 4)
    else:
        size = bits // 8
        image = np.frombuffer(data, np.uint8, w * h * size).reshape(h, w, size)
        if size == 3:
            return Image.fromarray(image.copy(), 'RGB').convert('RGBA')
        image = image.copy()
    image[..., 3] = np.minimum(image[..., 3].astype(int) * 255 // 128, 255)
    return Image.fromarray(image, 'RGBA')


def decode_xbox(bits, form, w, h, data):
    if form in (8, 24):
        size = max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * (8 if form == 8 else 16)
        swapped = np.frombuffer(data, np.uint8, size).reshape(-1, 2)[:, ::-1].tobytes()
        return dds(w, h, b'DXT1' if form == 8 else b'DXT5', swapped)
    if form == 3 and bits in (4, 8):
        count = 1 << bits
        colours = np.frombuffer(data, np.uint8, count * 4).reshape(-1, 4)
        pixels = np.frombuffer(data, np.uint8, w * h * bits // 8, count * 4)
        if bits == 4:
            pixels = np.stack([pixels & 15, pixels >> 4], 1).reshape(-1)
        return Image.fromarray(colours[pixels].reshape(h, w, 4).copy(), 'RGBA')
    if form == 3 and bits == 32:
        return Image.fromarray(np.frombuffer(data, np.uint8, w * h * 4).reshape(h, w, 4)[..., [2, 1, 0, 3]].copy(), 'RGBA')
    raise ValueError(f'{bits} bits, format {form}')


def load(path, data):
    if data[:4] == b'\x89PNG' or data[:2] == b'BM':
        return Image.open(io.BytesIO(data)).convert('RGBA')
    bits, form, _, w, h = struct.unpack_from('<BIBHH', data, 1)
    return decode_ps2(bits, w, h, data[32:]) if path.endswith('_ps2') else decode_xbox(bits, form, w, h, data[32:])


def is_normal_map(path, data):
    return re.search(r'(norm|normal|specular|spec|nm|_nrm)(_keep)?\.', path) or data[2] == 32 and path.endswith('_xbox')


def open_ark(game):
    hdr = glob.glob(GAMES[game])[0]
    ark = Ark(hdr)
    ark.parts = [os.path.join(os.path.dirname(hdr), 'main_0.ark')]
    return ark


def pictures(ark):
    """{path without gen/ and the platform: path in the archive}; the makers' own PNG and BMP files come first."""
    found = {}
    for path in sorted(ark.files, key=lambda p: '/gen/' in p):
        if re.search(r'\.(bmp|png|tga)(_xbox|_ps2)?$', path):
            found.setdefault(re.sub(r'_(xbox|ps2)$', '', path.replace('/gen/', '/')), path)
    return found


def main(game, out=None):
    ark, output = open_ark(game), Output(out or OUT, game)
    with open(os.path.join(HERE, 'picks.txt'), encoding='utf-8') as f:
        chosen = {row[2]: row[1] for row in (line.rstrip('\n').split('\t') for line in f) if row[0] == game}
    for name, path in sorted(pictures(ark).items()):
        interface = re.match(r'(gh)?ui/image|hud|track/|\.\./\.\./system/run/ui', name)
        if not interface and name not in chosen:
            continue
        data = ark.read(path)
        if is_normal_map(name, data):
            continue
        try:
            image = load(path, data)
        except Exception as error:
            output.fail(name, 'main_0', error)
            continue
        stem = name.rsplit('.', 1)[0]
        category = chosen.get(name) or next((c for c, pattern in CATEGORIES if re.search(pattern, stem)), 'Menus')
        output.save(name, image, 'main_0', category)
    output.finish()


if __name__ == '__main__':
    main(*sys.argv[1:])
