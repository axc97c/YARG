"""Bakes the moves in moves.txt from Warriors of Rock's files, for BandMovesBuilder in the Unity project to turn into the
game's own format.

  python moves.py <DATA folder> <output folder> [name ...]

Each file has the number of bones, of frames (30 a second) and the names of the bones, then for each frame the rotation of
each bone in its parent, the place of the first two bones, and the guitar's place and rotation seen from the pelvis. All of
it in Unity's axes, as floats.
"""
import os
import struct
import sys
from concurrent.futures import ProcessPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '../neversoft-characters'))
from animate import bake, matrices, multiply, read_animation
from extract_models import Characters, Exporter, Game, crc, inflate, pak_entries

BONES = 21  # Control_Root and the body, without fingers; toes don't move
FLIP = np.array([1, -1, -1, 1])  # the importer mirrors x


def read_list():
    with open(os.path.join(HERE, 'moves.txt')) as f:
        return [line.strip().split('; ') for line in f if line.strip() and line[0] != '#']


def export(root, output, wanted):
    game, archive = Game(root), os.path.join(root, 'PAK', 'ARCHIVE', 'ANIM_LOOPS')
    with open(archive + '.PAK.PS3', 'rb') as f:
        found = {path: (start, size) for kind, path, _, start, size in pak_entries(inflate(f.read()), True) if kind == crc('.ska')}
    by_name = {game.names.get(path, '').split('/')[-1].split('.')[0].lower(): place for path, place in found.items()}
    exporter = Exporter(game)
    exporter.add_character(Characters(game), 'axel_1')
    bones = exporter.bones
    names = [game.names.get(bone[0], '').lower() for bone in bones]
    guitar = names.index('bone_guitar_body')
    for name in wanted:
        clip = read_animation(inflate(game.read(archive + '.PAB.PS3', *by_name[name.lower()])))
        _, turn, move = bake(bones, names, *clip)
        back = turn[1] * (-1, -1, -1, 1)
        place = np.einsum('fji,fj->fi', matrices(turn[1]), move[guitar] - move[1])
        frames = np.concatenate([np.concatenate([t * FLIP for t in turn[:BONES]], 1), move[0] * (-1, 1, 1), move[1] * (-1, 1, 1),
                                 place * (-1, 1, 1), multiply(back, turn[guitar]) * FLIP], 1)
        with open(os.path.join(output, name + '.pose'), 'wb') as f:
            f.write(struct.pack('<2i', BONES, len(frames)) + '\n'.join(names[:BONES]).encode().ljust(1024))
            f.write(frames.astype('<f4').tobytes())


def main(root, output, *names):
    os.makedirs(output, exist_ok=True)
    names = names or [row[3] for row in read_list()]
    workers = 4
    with ProcessPoolExecutor(workers) as pool:
        list(pool.map(export, [root] * workers, [output] * workers, [names[i::workers] for i in range(workers)]))
    print(len(names), 'moves')


if __name__ == '__main__':
    main(*sys.argv[1:])
