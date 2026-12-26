"""Writes the scripts about careers, venues and songs of the Harmonix games (Guitar Hero 1 and 2, Rock Band) as readable text.

  py harmonix_scripts.py <game> <output folder>     game: a key of GAMES below

Makes <output folder>/<game>/ with a file for each script (.dtb) and files.txt, which lists everything in the game's archive.
docs/original-careers.md says where to find the careers.
"""
import glob
import os
import re
import struct
import sys
import zlib

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'rock-band-venues'))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'game-images'))
import ark
import dtb
from harmonix_ark import Ark

GAMES = {'GH1': 'E:/Temp/Guitar Hero (Europe)/GEN', 'GH2': (glob.glob('E:/Temp/Guitar Hero 2*RF*') or [''])[0] + '/gen', **ark.GAMES}
WANTED = re.compile(r'tour|camp|venue|career|song|store|cit(y|ies)|locale|coop|multi')
SKIPPED = re.compile(r'framerate|/(deu|esl|fre|ita|jpn)/|(venues|arena)/[a-z_0-9]+/gen/|camera')


def decrypt_old(data):
    """The cipher of Guitar Hero 1's scripts."""
    value, table = struct.unpack_from('<I', data)[0], []
    for _ in range(0x100):
        middle = (value * 0x41C64E6D + 0x3039) & 0xFFFFFFFF
        value = (middle * 0x41C64E6D + 0x3039) & 0xFFFFFFFF
        table.append(value & 0x7FFF0000 | middle >> 16)
    a, b, out = 0, 0x67, bytearray(data[4:])
    for i in range(len(out)):
        table[a] ^= table[b]
        out[i] ^= table[a] & 255
        a, b = (a + 1) % 0xF9, (b + 1) % 0xF9
    return bytes(out)


def encrypt_new(data):
    """Hides a script the way the later games do, which is what dtb.load undoes."""
    seed, out = 1, bytearray(data)
    for i in range(len(out)):
        seed = (seed % 0x1F31D) * 0x41A7 - (seed // 0x1F31D) * 0xB14
        if seed <= 0:
            seed += 0x7FFFFFFF
        out[i] ^= seed & 255
    return struct.pack('<i', 1) + bytes(out)


def main(game, out):
    if game in ('GH1', 'GH2'):
        header = next(x for x in os.listdir(GAMES[game]) if x.lower().endswith('.hdr'))
        archive = Ark(f'{GAMES[game]}/{header}')
    else:
        archive = ark.Archive(GAMES[game])
    out = f'{out}/{game}'
    os.makedirs(out, exist_ok=True)
    with open(f'{out}/files.txt', 'w', encoding='utf-8') as f:
        f.write('\n'.join(sorted(archive.files)))
    count = 0
    for path in archive.files:
        if not path.endswith('.dtb') or not WANTED.search(path) or SKIPPED.search(path):
            continue
        data = archive.read(path)
        if data[:2] == b'\x1f\x8b':
            data = zlib.decompress(data, 31)
        try:
            tree = dtb.load(encrypt_new(decrypt_old(data)) if game == 'GH1' else data)
        except struct.error as e:
            print(game, 'cannot read', path, e)
            continue
        with open(f"{out}/{path.replace('../', '').replace('/', '_')[:-4]}.txt", 'w', encoding='utf-8') as f:
            f.write(dtb.dump(tree))
        count += 1
    print(game, count, 'scripts')


if __name__ == '__main__':
    main(*sys.argv[1:3])
