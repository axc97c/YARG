"""Writes the scripts of Neversoft's Guitar Hero games (3 to Warriors of Rock, and Aerosmith) as readable text.

  py neversoft_scripts.py <game> <output folder>     game: a key of GAMES below

Every value of every script file (.qb in QB.PAK) is written: careers, song lists, characters and so on. Only the names of
functions are given, not their code. Names come from the checksum lists in the games' own DBG.PAK; one that isn't in there
stays a number. Texts shown on screen are mostly references to another file, written as <1c>number.
docs/original-careers.md says where to find the careers.
"""
import glob
import os
import re
import struct
import sys
import zlib

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'neversoft-characters'))
from extract_models import crc, inflate, u32

DISC = 'E:/Temp/{0}/{0}/PS3_GAME/USRDIR/DATA'
GAMES = {
    'GH3': 'E:/Temp/Guitar Hero 3 Legends of Rock BLES00134/PS3_GAME/USRDIR/DATA',
    'GHA': (glob.glob('E:/Temp/Guitar Hero Aerosmith*RF*') or [''])[0].replace('\\', '/') + '/DATA',
    'GHWT': os.environ.get('WORLD_TOUR', 'F:/PS3_GAME/USRDIR/DATA'),  # the mounted .iso
    'GHM': DISC.format('Guitar Hero Metallica BLUS30257'),
    'GHSH': DISC.format('Guitar Hero Smash Hits BLUS30290'),
    'GHVH': DISC.format('Guitar Hero Van Halen BLUS30291'),
    'GH5': 'E:/Temp/DATA',
    'WOR': DISC.format('Guitar Hero Warriors Of Rock BLUS30487'),
}


def read(path):
    with open(path, 'rb') as f:
        return f.read()


def load_names():
    """{checksum: name} from all games, as a name missing in one is often in another."""
    names = {}
    for root in GAMES.values():
        lists = [inflate(read(p)) for p in (f'{root}/COMPRESSED/PS3/PAK/DBG.PAK.PS3', f'{root}/PAK/DBG.PAK.PS3') if os.path.exists(p)]
        lists += [zlib.decompress(read(p), -15) for p in glob.glob(glob.escape(root) + '/COMPRESSED/PAK/*dbg*.xen')]
        for data in lists:
            for m in re.finditer(rb'0x([0-9a-f]{8}) ([^\r\n\0]{1,200})', data):
                names.setdefault(int(m[1], 16), m[2].decode('latin1'))
    return names


NAMES = load_names()


def name(key):
    return NAMES.get(key, f'0x{key:08x}')


def script_files(game):
    """(path, contents) of each script file. The .pak is the index, the .pab has the contents."""
    root = GAMES[game]
    if game == 'GHA':
        pak, pab = (zlib.decompress(read(f'{root}/COMPRESSED/PAK/qb.{x}.xen'), -15) for x in ('pak', 'pab'))
    else:
        # Guitar Hero 3 also has them uncompressed, which is much faster
        folder = f'{root}/PAK' if game == 'GH3' else f'{root}/COMPRESSED/PS3/PAK'
        pak, pab = (inflate(read(f'{folder}/QB.{x}.PS3')) for x in ('PAK', 'PAB'))
    offset, first = 0, None
    while offset + 32 <= len(pak):
        kind, start, size, _, path, short, _, flags = struct.unpack_from('>8I', pak, offset)
        if kind in (crc('.last'), crc('last'), 0):
            break
        # From 5 on, places count from the start of the .pab; before, from the entry in the .pak
        place = start if game in ('GH5', 'WOR') else offset + start
        first = place if first is None else first
        if kind == crc('.qb'):
            yield f'{name(path)} {name(short)}', pab[place - first:place - first + size]
        offset += 32 + (160 if flags & 0x20 else 0)


def text(data, at, step):
    end = at
    while end < len(data) and data[end:end + step] != bytes(step):
        end += step
    return repr(data[at:end].decode('latin1' if step == 1 else 'utf-16-be', 'replace'))


def value(data, kind, at):
    v = u32(data, at)
    if kind == 1:
        return struct.unpack_from('>i', data, at)[0]
    if kind == 2:
        return round(struct.unpack_from('>f', data, at)[0], 4)
    if kind in (3, 4):
        return text(data, v, kind - 2) if v else "''"
    if kind in (5, 6):
        return tuple(round(x, 3) for x in struct.unpack_from(f'>{kind - 3}f', data, v + 4))
    if kind == 0xA:
        return structure(data, v)
    if kind == 0xC:
        return array(data, v)
    return name(v) if kind == 0xD else f'<{kind:x}>{name(v)}'


def structure(data, at):
    items, item = [], u32(data, at + 4)
    while item:
        flags, key, _, following = struct.unpack_from('>4I', data, item)
        kind = (flags >> 16) & 0x7F if flags >> 16 & 0x80 else flags >> 8 & 0xFF
        items.append((name(key) if key else '', value(data, kind, item + 8)))
        item = following
    return items


def array(data, at):
    kind, count = u32(data, at) >> 8 & 0xFF, u32(data, at + 4)
    if kind == 0 or count == 0:
        return []
    start = at + 8 if count == 1 else u32(data, at + 8)
    return [value(data, kind, start + 4 * i) for i in range(count)]


def sections(data):
    at = 0x1C
    while at + 20 <= len(data):
        flags, key, file = struct.unpack_from('>3I', data, at)
        yield key, flags >> 8 & 0xFF, at
        at += 20
        while at + 20 <= len(data) and not (u32(data, at) >> 16 == 0x20 and data[at + 3] == 0 and u32(data, at + 8) == file):
            at += 4


def show(v, depth=0):
    if isinstance(v, list) and v and isinstance(v[0], tuple) and len(v[0]) == 2 and isinstance(v[0][0], str):
        pad = '  ' * depth
        return '{\n' + ''.join(f'{pad}  {key} = {show(x, depth + 1)}\n' for key, x in v) + pad + '}'
    if isinstance(v, list):
        return '[' + ', '.join(show(x, depth + 1) for x in v) + ']'
    return str(v)


def main(game, out):
    os.makedirs(out, exist_ok=True)
    count = 0
    with open(f'{out}/{game}.txt', 'w', encoding='utf-8') as f:
        for path, data in script_files(game):
            if len(data) < 0x1C:
                continue
            f.write(f'##### {path}\n')
            for key, kind, at in sections(data):
                count += 1
                f.write(f'SCRIPT {name(key)}\n' if kind == 7 else f'{name(key)} = {show(value(data, kind, at + 12))}\n')
    print(game, count, 'values')


if __name__ == '__main__':
    main(*sys.argv[1:3])
