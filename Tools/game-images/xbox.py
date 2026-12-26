"""Decodes Xbox 360 textures: byte order, tiling and pixel formats."""
import io
import struct

import numpy as np
from PIL import Image


def untile(blocks, width, height, size):
    """Puts tiled blocks (rows of `size` bytes) in plain order. width and height, in blocks, are multiples of 32."""
    x, y = np.meshgrid(np.arange(width), np.arange(height))
    log = {1: 0, 2: 1, 4: 2, 8: 3, 16: 4}[size]
    macro = ((x >> 5) + (y >> 5) * (width >> 5)) << (log + 7)
    micro = ((x & 7) + ((y & 6) << 2)) << log
    offset = macro + ((micro & ~15) << 1) + (micro & 15) + ((y & 8) << (3 + log)) + ((y & 1) << 4)
    place = (((offset & ~511) << 3) + ((offset & 448) << 2) + (offset & 63) + ((y & 16) << 7)
             + ((((y & 8) >> 2) + (x >> 3) & 3) << 6)) >> log
    return blocks[place]


def dds(w, h, kind, data):
    head = (b'DDS ' + struct.pack('<7I', 124, 0x81007, h, w, len(data), 0, 1) + bytes(44)
            + struct.pack('<2I4s5I', 32, 4, kind, 0, 0, 0, 0, 0) + struct.pack('<5I', 0x1000, 0, 0, 0, 0))
    return Image.open(io.BytesIO(head + data)).convert('RGBA')


def decode(fetch, w, h, data):
    """fetch: the texture's GPU record (6 numbers of 32 bits); data: starts with the largest image."""
    tiled, pitch = fetch[0] >> 31, (fetch[0] >> 22 & 0x1FF) * 32
    form, order = fetch[1] & 63, fetch[1] >> 6 & 3
    kind, size, side = {18: (b'DXT1', 8, 4), 19: (b'DXT3', 16, 4), 20: (b'DXT5', 16, 4), 6: ('ARGB', 4, 1), 2: ('L', 1, 1)}[form]
    columns, rows = max(pitch, w) // side, -(-h // side)
    if tiled:
        columns, rows = (columns + 31) & ~31, (rows + 31) & ~31
    need = columns * rows * size
    if len(data) < need:
        rows = len(data) // (columns * size)
        if rows < -(-h // side) or tiled:
            data = data + bytes(need - len(data)) if tiled else data
        need = min(need, len(data) // (columns * size) * columns * size)
        rows = need // (columns * size)
    raw = np.frombuffer(data, np.uint8, need)
    if order == 1:
        raw = raw.reshape(-1, 2)[:, ::-1]
    elif order == 2:
        raw = raw.reshape(-1, 4)[:, ::-1]
    raw = raw.reshape(-1, size)
    raw = untile(raw, columns, rows, size) if tiled else raw.reshape(rows, columns, size)
    # Images of 16 pixels or less sit inside a larger block, next to where their smaller copies are.
    if min(w, h) <= 16 and fetch[5] >> 11 & 1:
        raw = raw[16 // side:] if w > h else raw[:, 16 // side:]
    raw = raw[:-(-h // side), :-(-w // side)].copy()
    if side == 4:
        return dds(w, h, kind, raw.tobytes())
    if kind == 'L':
        return Image.fromarray(raw[..., 0], 'L').convert('RGBA')
    return Image.fromarray(raw[..., [2, 1, 0, 3]] if order == 2 else raw[..., [1, 2, 3, 0]], 'RGBA')
