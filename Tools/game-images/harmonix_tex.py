"""Decodes the pictures of Harmonix's PS3 games: loose .png_ps3 / .bmp_ps3 files, and the Tex objects in milo scenes.

  image = decode_file(ark.read('...png_ps3'))                     # a Pillow image (RGBA)
  for name, load, info in textures(inflate_milo(ark.read(p))):    # load() gives the image
"""
import io
import re
import struct

import numpy as np
from PIL import Image

# Bitmap header, 32 bytes: 1 (2 in Lego Rock Band), bits per pixel, format (4 bytes), number of mipmaps, width, height, bytes per row, zeros.
# Lego Rock Band sets 0x200 in many formats. Loose files have it in little endian, scenes in big endian.
HEADER = re.compile(rb'[\x01\x02]([\x04\x08\x10\x18\x20])\0\0[\0-\x0f]([\x01-\x7f])([\0-\x0c])(..)(..)(..)\0{19}', re.S)


def decode(bits, form, w, h, data):
    if form in (8, 24, 32):  # DXT1, DXT5, ATI2 (normal maps)
        size = max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * (8 if form == 8 else 16)
        if len(data) < size:
            raise ValueError(f'{len(data)} of {size} bytes')
        dds = (b'DDS ' + struct.pack('<7I', 124, 0x81007, h, w, size, 0, 1) + bytes(44)
               + struct.pack('<2I4s5I', 32, 4, {8: b'DXT1', 24: b'DXT5', 32: b'ATI2'}[form], 0, 0, 0, 0, 0)
               + struct.pack('<5I', 0x1000, 0, 0, 0, 0) + data[:size])
        return Image.open(io.BytesIO(dds)).convert('RGBA')
    if form == 3 and bits in (4, 8):  # a palette of RGBA colours, then the pixels
        count = 1 << bits
        colours = np.frombuffer(data, np.uint8, count * 4).reshape(-1, 4)
        pixels = np.frombuffer(data, np.uint8, w * h * bits // 8, count * 4)
        if bits == 4:
            pixels = np.stack([pixels & 15, pixels >> 4], 1).reshape(-1)
        return Image.fromarray(colours[pixels].reshape(h, w, 4).copy(), 'RGBA')
    if form == 3 and bits == 32:
        return Image.frombytes('RGBA', (w, h), data[:w * h * 4])
    if form == 3 and bits == 24:
        return Image.frombytes('RGB', (w, h), data[:w * h * 3]).convert('RGBA')
    raise ValueError(f'format {form}, {bits} bits')


def decode_file(data):
    if data[:4] == b'\x89PNG':
        return Image.open(io.BytesIO(data)).convert('RGBA')
    bits, form, _, w, h = struct.unpack_from('<BIBHH', data, 1)
    return decode(bits, form & 0xFF, w, h, data[32:])


def textures(scene):
    """(source path that the makers used, function that decodes it, (bits, format, width, height)) of each picture."""
    at = 0
    while m := HEADER.search(scene, at):
        bits, form, start = m[1][0], m[2][0], m.start()
        w, h, row = (int.from_bytes(m[i], 'big') for i in (4, 5, 6))
        at = start + 1
        if not (0 < w <= 4096 and 0 < h <= 4096) or row != w * bits // 8:
            continue
        # Before it: path (length and text), a float, a number (4 bytes) and 1 or 2 flags.
        name = ''
        for flags in (1, 2):
            end = start - flags - 8
            for length in range(1, 200):
                if scene[end - length - 4:end - length] == struct.pack('>I', length):
                    name = scene[end - length:end].decode('latin1')
                    break
            if name.isprintable() and name:
                break
            name = ''
        data = scene[m.end():m.end() + w * h * bits // 8 + 1024 + 16]
        at = start + 32 + w * h * bits // 8
        yield name, (lambda b=bits, f=form, w=w, h=h, d=data: decode(b, f, w, h, d)), (bits, form, w, h)
