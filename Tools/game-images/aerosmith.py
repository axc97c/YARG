"""Extracts the interface images of Guitar Hero Aerosmith (Xbox 360) as PNG files: python aerosmith.py [output folder]

The archives are those of Guitar Hero 3, compressed whole. Images are one .img file: 4096 bytes of header, then pixels.
"""
import glob
import os
import re
import struct
import sys
import zlib

import neversoft
from neversoft import crc, entries, names_in, picks, read, stills, u16, u32
from sorting import OUT, Output
from xbox import decode

GAME = 'Guitar Hero Aerosmith'


def unpack(path):
    return zlib.decompress(read(path), -15)


def fetch(data, place):
    """The GPU's record, 28 bytes into the description of a texture."""
    return struct.unpack_from('>6I', data, place + 28)


def read_img(data):
    if data[:2] != b'\x0a\x28':
        raise ValueError('no image header')
    return decode(fetch(data, u32(data, 0x1C)), u16(data, 8), u16(data, 10), data[0x1000:])


def read_tex(data):
    if data[:4] != b'\xfa\xce\xca\xa7':
        return
    for i in range(u16(data, 6)):
        e = u32(data, 8) + 40 * i
        w, h = u16(data, e + 8), u16(data, e + 10)
        yield (u32(data, e + 4), lambda e=e, w=w, h=h:
               decode(fetch(data, u32(data, e + 28)), w, h, data[u32(data, e + 36):]), w, h)


def files(root):
    for path in sorted(glob.glob(glob.escape(root) + '/ZONES/*.pak.xen') + glob.glob(glob.escape(root) + '/PAK/*.pak.xen')):
        if '_anims' in path.lower() or 'dbg' in path or os.path.basename(path).startswith('qb'):
            continue
        pab = path.replace('.pak.', '.pab.')
        for kind, key, _, data in entries(unpack(path), unpack(pab) if os.path.exists(pab) else None):
            if kind in (crc('.img'), crc('.tex')):
                yield os.path.basename(path).split('.')[0], '.img' if kind == crc('.img') else '.tex', key, data


def root():
    return glob.glob('E:/Temp/Guitar Hero Aerosmith*RF*')[0].replace('\\', '/') + '/DATA'


def main(out=None):
    top = root()
    packed, output = top + '/COMPRESSED', Output(out or OUT, GAME)
    chosen, done = picks(GAME), set()
    # Many textures are those of Guitar Hero 3, and only that game has their names.
    names = {**neversoft.debug_names(neversoft.GAMES['Guitar Hero 3']), **names_in(unpack(packed + '/PAK/dbg.pak.xen'))}
    for path in sorted(glob.glob(glob.escape(packed) + '/IMAGES/**/*.img.xen', recursive=True)):
        output.attempt('loadingscreens/' + os.path.basename(path), 'loose', lambda: read_img(unpack(path)))
    stills(glob.escape(top), output)
    for source, kind, key, data in files(packed):
        if kind == '.img':
            output.attempt(names.get(key, f'unnamed/{source}_{key:08x}'), source, lambda: read_img(data))
            continue
        for texture, load, *_ in read_tex(data):
            name = names.get(texture, '').replace('\\', '/')
            if texture in chosen and texture not in done:
                done.add(texture)
                category, title = chosen[texture]
                output.attempt(title, source, load, category)
            elif re.search(r'models/highway/|models/gem|highways?/', name, re.I):
                output.attempt(name, source, load)
    output.finish()


if __name__ == '__main__':
    main(*sys.argv[1:])
