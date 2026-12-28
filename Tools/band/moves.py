"""Bakes the moves in moves.txt from the files of Guitar Hero games, for BandMovesBuilder in the Unity project to turn into the
game's own format.

  python moves.py <output folder> <DATA folder of Warriors of Rock> <of Metallica> <of Van Halen>

Each file has the number of bones, of frames (30 a second) and the names of the bones, then for each frame the rotation of
each bone in its parent and the place of the first two bones. After that comes the guitar's place and rotation seen from the
pelvis, or for singers which hand has the microphone (1 for the right one) and its place and rotation in that hand. With a
microphone stand it is instead the microphone's place and rotation and the places of both ends of the stand, all seen from
where the bones start, after the guitar's if there is one. All of it in Unity's axes, as floats.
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

BODY, FINGERS = list(range(21)), list(range(33, 63))  # the body starts with Control_Root; toes don't move
NAMES_LENGTH = 2048
FLIP = np.array([1, -1, -1, 1])  # the importer mirrors x


def read_list():
    with open(os.path.join(HERE, 'moves.txt')) as f:
        return [line.strip().split('; ') for line in f if line.strip() and line[0] != '#']


def world(bones, turn, move, bone):
    """The rotation and place of a bone, not seen from its parent."""
    parent = bones[bone][1]
    if parent is None:
        return turn[bone], move[bone]
    above, place = world(bones, turn, move, parent)
    return multiply(above, turn[bone]), place + np.einsum('fij,fj->fi', matrices(above), move[bone])


def held_microphone(bones, names, turn, move):
    """For each frame if the right hand has the microphone, and its place and rotation in the hand that does."""
    microphone, at = world(bones, turn, move, names.index('bone_mic_microphone'))
    hands = []
    for side in 'lr':
        palm, wrist = world(bones, turn, move, names.index('bone_palm_' + side))
        hands.append(np.c_[np.einsum('fji,fj->fi', matrices(palm), at - wrist), multiply(palm * (-1, -1, -1, 1), microphone)])
    left, right = hands
    is_right = np.linalg.norm(right[:, :3], axis=1) < np.linalg.norm(left[:, :3], axis=1)
    return np.c_[is_right, np.where(is_right[:, None], right, left) * (-1, 1, 1, *FLIP)]


def standing_microphone(bones, names, turn, move):
    """For each frame the place and rotation of the microphone, and the places of the foot and top of its stand."""
    microphone, foot, top = (world(bones, turn, move, names.index('bone_mic_' + part))
                             for part in ('microphone', 'stand', 'adjust_angle'))
    return np.c_[microphone[1] * (-1, 1, 1), microphone[0] * FLIP, foot[1] * (-1, 1, 1), top[1] * (-1, 1, 1)]


def find_artist_move(roots, name):
    """Artists' moves are in an archive for each performance."""
    archive = 'L_' + '_'.join(name.upper().split('_')[:3]) + '_ANIMS.PAK.PS3'
    path = next(path for root in roots if os.path.exists(path := os.path.join(root, 'COMPRESSED', 'PS3', 'PAK', archive)))
    with open(path, 'rb') as f:
        pak = inflate(f.read())
    return next(pak[start:start + size] for _, found, _, start, size in pak_entries(pak) if found == crc(name.lower()))


def export(root, artist_roots, output, wanted):
    game, archive = Game(root), os.path.join(root, 'PAK', 'ARCHIVE', 'ANIM_LOOPS')
    with open(archive + '.PAK.PS3', 'rb') as f:
        found = {path: (start, size) for kind, path, _, start, size in pak_entries(inflate(f.read()), True) if kind == crc('.ska')}
    by_name = {game.names.get(path, '').split('/')[-1].split('.')[0].lower(): place for path, place in found.items()}
    exporter = Exporter(game)
    exporter.add_character(Characters(game), 'axel_1')
    bones = exporter.bones
    names = [game.names.get(bone[0], '').lower() for bone in bones]
    guitar = names.index('bone_guitar_body')
    for kind, _, _, name, *artist in wanted:
        clip = read_animation(find_artist_move(artist_roots, name) if artist else
                              inflate(game.read(archive + '.PAB.PS3', *by_name[name.lower()])))
        _, turn, move = bake(bones, names, *clip)
        count = max(len(keys) for keys in turn)
        turn = [np.broadcast_to(keys, (count, 4)) for keys in turn]
        move = [np.broadcast_to(keys, (count, 3)) for keys in move]
        has_guitar = 'Guitar' in kind or kind == 'BassWait'
        used = BODY + ([] if has_guitar else FINGERS)
        back = turn[1] * (-1, -1, -1, 1)
        place = np.einsum('fji,fj->fi', matrices(turn[1]), move[guitar] - move[1])
        held = np.c_[place * (-1, 1, 1), multiply(back, turn[guitar]) * FLIP] if has_guitar else np.empty((count, 0))
        if kind in ('Sing', 'NoSing'):
            held = held_microphone(bones, names, turn, move)
        elif 'Sing' in kind:
            held = np.c_[held, standing_microphone(bones, names, turn, move)]
        frames = np.concatenate([turn[bone] * FLIP for bone in used] + [move[0] * (-1, 1, 1), move[1] * (-1, 1, 1), held], 1)
        with open(os.path.join(output, name + '.pose'), 'wb') as f:
            f.write(struct.pack('<2i', len(used), count) + '\n'.join(names[bone] for bone in used).encode().ljust(NAMES_LENGTH))
            f.write(frames.astype('<f4').tobytes())


def main(output, root, *artist_roots):
    os.makedirs(output, exist_ok=True)
    moves = read_list()
    workers = 2
    with ProcessPoolExecutor(workers) as pool:
        list(pool.map(export, [root] * workers, [artist_roots] * workers, [output] * workers, [moves[i::workers] for i in range(workers)]))
    print(len(moves), 'moves')


if __name__ == '__main__':
    main(*sys.argv[1:])
