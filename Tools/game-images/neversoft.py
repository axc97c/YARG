"""Extracts the interface images of Neversoft's PS3 Guitar Hero games (3 to Warriors of Rock) as PNG files.

  python neversoft.py <game> [output folder]     game: a key of GAMES below

Interface images are pairs of files in the .PAK archives: .img (128 bytes: size and format) and .imv (the pixels, in
the _VRAM archive). Textures of scenes come in sets (.tex and .tvx). DBG.PAK holds the names of all checksums.
"""
import glob
import hashlib
import io
import os
import re
import struct
import subprocess
import sys
import tempfile

import numpy as np
from PIL import Image

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '../neversoft-characters'))
from extract_models import crc, inflate, load_names, u16, u32
from sorting import OUT, Output

HERE = os.path.dirname(os.path.abspath(__file__))
DISC = 'E:/Temp/{0}/{0}/PS3_GAME/USRDIR/DATA'
GAMES = {
    'Guitar Hero 5': 'E:/Temp/DATA',
    'Guitar Hero World Tour': os.environ.get('WORLD_TOUR', 'F:/PS3_GAME/USRDIR/DATA'),
    'Guitar Hero Metallica': DISC.format('Guitar Hero Metallica BLUS30257'),
    'Guitar Hero Smash Hits': DISC.format('Guitar Hero Smash Hits BLUS30290'),
    'Guitar Hero Van Halen': DISC.format('Guitar Hero Van Halen BLUS30291'),
    'Guitar Hero Warriors of Rock': DISC.format('Guitar Hero Warriors Of Rock BLUS30487'),
    'Guitar Hero 3': 'E:/Temp/Guitar Hero 3 Legends of Rock BLES00134/PS3_GAME/USRDIR/DATA',
}
LAST = (crc('.last'), crc('last'), 0)


def read(path):
    with open(path, 'rb') as f:
        return f.read()


def entries(pak, pab=None):
    """(type, path key, short name key, bytes) of each file; with a .pab, the files are in there."""
    offset, first = 0, None
    while offset + 32 <= len(pak):
        kind, start, size, _, path, short, _, flags = struct.unpack_from('>8I', pak, offset)
        if kind in LAST:
            break
        if pab is None:
            yield kind, path, short, pak[offset + start:offset + start + size]
        else:
            place = offset + start  # the .pab continues where the .pak ends
            first = place if first is None else first
            yield kind, path, short, pab[place - first:place - first + size]
        offset += 32 + (160 if flags & 0x20 else 0)


def open_pak(path):
    pab = path.replace('.PAK.', '.PAB.')
    return entries(inflate(read(path)), inflate(read(pab)) if os.path.exists(pab) else None)


def names_in(listing):
    """{checksum: name} in the lists that the makers left in the games."""
    names = {}
    for m in re.finditer(rb'0x([0-9a-f]{8}) ([^\r\n\0]{1,200})', listing):
        key, name = int(m[1], 16), m[2].decode('latin1')
        if '/' in name or key not in names:  # some are listed by their bare name too
            names[key] = name
    return names


def debug_names(root):
    paths = (f'{root}/COMPRESSED/PS3/PAK/DBG.PAK.PS3', f'{root}/PAK/DBG.PAK.PS3')
    return names_in(b''.join(inflate(read(path)) for path in paths if os.path.exists(path)))


def unswizzle(pixels, w, h):
    """Uncompressed textures whose sides are powers of 2 may be stored in Morton order."""
    x, y = np.meshgrid(np.arange(w), np.arange(h))
    place, shift, bit = np.zeros((h, w), int), 0, 0
    while (1 << bit) < max(w, h):
        for values, size in ((x, w), (y, h)):
            if (1 << bit) < size:
                place |= ((values >> bit) & 1) << shift
                shift += 1
        bit += 1
    return pixels[place]


def decode(w, h, form, data, remap=0):
    """form: the PS3's texture format; bit 0x20 is set when the rows are in plain order."""
    linear, form = form & 0x20, form & ~0x60
    if form in (0x86, 0x87, 0x88):  # DXT1, 3 and 5
        size = max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * (8 if form == 0x86 else 16)
        if len(data) < size:
            raise ValueError(f'{len(data)} of {size} bytes')
        dds = (b'DDS ' + struct.pack('<7I', 124, 0x81007, h, w, size, 0, 1) + bytes(44)
               + struct.pack('<2I4s5I', 32, 4, {0x86: b'DXT1', 0x87: b'DXT3', 0x88: b'DXT5'}[form], 0, 0, 0, 0, 0)
               + struct.pack('<5I', 0x1000, 0, 0, 0, 0) + data[:size])
        return Image.open(io.BytesIO(dds)).convert('RGBA')
    if form == 0x85:  # ARGB
        argb = np.frombuffer(data, np.uint8, w * h * 4).reshape(-1, 4)
        argb = argb.reshape(h, w, 4) if linear else unswizzle(argb, w, h)
        return Image.fromarray(argb[..., [1, 2, 3, 0]].copy(), 'RGBA')
    if form == 0x81:  # one channel: brightness, or only opacity, which is shown as white shapes
        value = np.frombuffer(data, np.uint8, w * h)
        value = value.reshape(h, w) if linear else unswizzle(value, w, h)
        full = np.full((h, w), 255, np.uint8)
        return Image.fromarray(np.dstack([full] * 3 + [value] if remap == 0x02FF else [value] * 3 + [full]), 'RGBA')
    if form == 0x8B:  # opacity and brightness
        pair = np.frombuffer(data, np.uint8, w * h * 2).reshape(-1, 2)
        pair = pair.reshape(h, w, 2) if linear else unswizzle(pair, w, h)
        return Image.fromarray(pair[..., [1, 1, 1, 0]].copy(), 'RGBA')
    raise ValueError(f'format {form:02x}')


def read_img(header, bulk):
    if header[:2] != b'\x0c\x30':
        raise ValueError('no image header')
    return decode(u16(header, 8), u16(header, 10), header[0x30], bulk, u32(header, 0x34))


def read_tex(header, bulk):
    """(checksum of the name, function that decodes it, width, height) of each texture in a set."""
    if header[:4] != b'\xfa\xce\xca\xa7' or bulk is None:
        return
    for i in range(u16(header, 6)):
        e = u32(header, 8) + 48 * i
        w, h, more, start = u16(header, e + 8), u16(header, e + 10), u32(header, e + 40), u32(header, e + 28)
        if header[e + 22] == 6 or header[e + 3] == 5:  # normal maps and 3D textures
            continue
        yield (u32(header, e + 4), lambda w=w, h=h, more=more, start=start:
               decode(w, h, header[more], bulk[start:], u32(header, more + 4)), w, h)


def paks(root):
    """All archives except the _VRAM halves; Guitar Hero 3 also has them unpacked."""
    folder = root if os.path.isdir(f'{root}/ZONES') else f'{root}/COMPRESSED/PS3'
    for sub in ('ZONES', 'ZONESCMP', 'PAK'):
        for path in sorted(glob.glob(f'{folder}/{sub}/*.PAK.PS3')):
            if '_VRAM' not in path:
                yield path


def files(path):
    """(kind, path key, header, bulk) of the images and texture sets in an archive."""
    listed = list(open_pak(path))
    wanted = {crc('.img'): crc('.imv'), crc('.tex'): crc('.tvx')}
    if not any(kind in wanted for kind, *_ in listed):
        return
    vram, bulk = path.replace('.PAK.', '_VRAM.PAK.'), {}
    if os.path.exists(vram):
        bulk = {(kind, short): data for kind, _, short, data in entries(inflate(read(vram)))}
    for kind, key, short, data in listed:
        if kind in wanted:
            yield '.img' if kind == crc('.img') else '.tex', key, inflate(data), bulk.get((wanted[kind], short))


# Movies that are moving pictures: which part of the way through the best still is, and where it belongs.
MOVIES = [(r'^VENUE_UNLOCK', 0.95, 'movies/posters/'), (r'LOAD|^INSTRUCTIONS', 0.5, 'movies/loading/'),
          (r'^VENUE_', 0.5, 'movies/venue/'), (r'^BG_FLIP|^STONE_INTRO', 0.5, 'movies/menu/')]


def stills(root, output):
    for path in sorted(glob.glob(f'{root}/MOVIE*/**/*.BIK*', recursive=True)):
        name = os.path.basename(path).split('.')[0]
        moment, folder = next(((m, f) for pattern, m, f in MOVIES if re.search(pattern, name, re.I)), (0, ''))
        if not folder:
            continue
        data = read(path)
        if data[:4] == b'iKIB':  # the same as a normal Bink file, with each word the other way round
            data = np.frombuffer(data[:len(data) // 4 * 4], '>u4').astype('<u4').tobytes()
        with tempfile.TemporaryDirectory() as temp:
            movie, still = os.path.join(temp, 'movie.bik'), os.path.join(temp, 'still.png')
            with open(movie, 'wb') as f:
                f.write(data)
            length = float(subprocess.run(['ffprobe', '-v', 'error', '-show_entries', 'format=duration', '-of', 'csv=p=0', movie],
                                          capture_output=True, text=True).stdout)
            subprocess.run(['ffmpeg', '-v', 'error', '-threads', '2', '-ss', str(length * moment), '-i', movie, '-frames:v', '1', still],
                           stdin=subprocess.DEVNULL)
            output.attempt(folder + name, 'movie', lambda: Image.open(still).convert('RGB'))


def picks(game):
    """{checksum: (category, name)} of scene textures that are pictures of their own, chosen by eye."""
    found = {}
    with open(os.path.join(HERE, 'picks.txt'), encoding='utf-8') as f:
        for line in f:
            if line.startswith(game + '\t'):
                _, category, key, name = line.rstrip('\n').split('\t')
                found[int(key, 16)] = category, name
    return found


def main(game, out=None):
    root, output = GAMES[game], Output(out or OUT, game)
    names = {**load_names(), **debug_names(root)}
    for path in sorted(glob.glob(f'{root}/../../*.PNG')) if 'E:/Temp/DATA' not in root else ():
        output.save('console/' + os.path.basename(path), Image.open(path).convert('RGBA'), 'disc')
    loose = [p for sub in ('COMPRESSED/PS3/UI_IMAGES', 'COMPRESSED/PS3/IMAGES', 'IMAGES')
             for p in glob.glob(f'{root}/{sub}/**/*.IMG.PS3', recursive=True)
             if os.path.exists(p.replace('.IMG.', '.IMV.'))]
    for path in sorted(loose):
        name = re.sub(r'.*?/(UI_)?IMAGES/', '', path.replace('\\', '/')).lower()
        output.attempt(name, 'loose', lambda: read_img(inflate(read(path)), inflate(read(path.replace('.IMG.', '.IMV.')))))
    stills(root, output)
    done, chosen = set(), picks(game)
    for path in paks(root):
        source = os.path.basename(path).split('.')[0]
        for kind, key, header, bulk in files(path):
            if kind == '.tex':
                for texture, load, *_ in read_tex(header, inflate(bulk) if bulk else None):
                    name = names.get(texture, '').replace('\\', '/')
                    if texture in chosen:
                        category, title = chosen[texture]
                        output.attempt(title, source, load, category)
                    elif re.search(r'models/highway/|models/gem|highways?/', name, re.I):
                        output.attempt(name, source, load)
                continue
            if (key, len(header), hashlib.md5(bulk or b'').digest()) in done:
                continue
            done.add((key, len(header), hashlib.md5(bulk or b'').digest()))
            if bulk is None:
                output.fail(names.get(key, f'{key:08x}'), source, 'pixels not found')
                continue
            output.attempt(names.get(key, f'unnamed/{source.lower()}_{key:08x}'), source, lambda: read_img(header, inflate(bulk)))
    output.finish()


if __name__ == '__main__':
    main(*sys.argv[1:])
