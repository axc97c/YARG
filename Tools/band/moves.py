"""Bakes the moves in moves.txt from the files of Guitar Hero games, for BandMovesBuilder in the Unity project to turn into the
game's own format.

  python moves.py <output folder> <DATA folder of Warriors of Rock> <of Metallica> <of Van Halen>

Those of women are in the folder "women", captured with their proportions. Each file has the number of bones, of frames (30 a second) and the names of the bones, then for each frame the rotation of
each bone in its parent and the place of the first two bones. After that comes the guitar's place and rotation seen from the
pelvis, or for singers which hand has the microphone (1 for the right one) and its place and rotation in that hand. With a
microphone stand it is instead the microphone's place and rotation and the places of both ends of the stand, all seen from
where the bones start, after the guitar's if there is one. Moves after songs also say how much each hand holds on to the
guitar, last. All of it in Unity's axes, as floats.
"""
import os
import struct
import sys
from concurrent.futures import ProcessPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '../neversoft-characters'))
from animate import bake, matrices, multiply, read_animation, sample
from extract_models import Characters, Exporter, Game, crc, inflate, pak_entries, read_skeleton

BODY, FINGERS = list(range(21)), list(range(33, 63))  # the body starts with Control_Root; toes don't move
NAMES_LENGTH = 2048
FLIP = np.array([1, -1, -1, 1])  # the importer mirrors x
MEN, WOMEN, DRUMMERS = 'axel_1', 'judy_1', 'gh_drummer_male'  # whose bones the moves are for
SEATED = 'drum_s1t3'  # what drummers' gestures are on top of
IN_HAND = '_hand'  # for what a singer does with a microphone on a stand, but holding it here
GRIP = 'sing_morgan_bleedme_100_ns_m'  # how that is held
COUNTS = 6  # times that a clip of one beat is repeated, so that there are some bars of it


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


def hold_guitar(bones, names, turn, move):
    """For each frame how much the left and right hand hold on to the guitar: 0 if they are away from its neck and strings."""
    guitar, at = world(bones, turn, move, names.index('bone_guitar_body'))
    left, right = (np.einsum('fji,fj->fi', matrices(guitar), world(bones, turn, move, names.index('bone_palm_' + side))[1] - at)
                   for side in 'lr')
    neck = np.c_[np.clip(left[:, 0], 0.1, 1.1), np.full((len(left), 2), (-0.06, -0.03))]
    away = np.c_[np.linalg.norm(left - neck, axis=1) - 0.15, np.linalg.norm(right - (0.1, 0.05, -0.12), axis=1) - 0.2]  # metres
    share = 1 - np.clip(away / 0.2, 0, 1)
    return share * share * (3 - 2 * share)


def bake_gesture(bones, gesture, seated):
    """Drummers' gestures only have what changes from the way they sit. Both are as read_animation returns them."""
    frames = np.arange(max(keys[-1][0] for keys in gesture[0] if keys) // 2 + 1) * 2
    turn = [multiply(sample(change, frames, (0, 0, 0, 1)), sample(keys[:1], frames, bone[3]))
            for bone, keys, change in zip(bones, seated[0], gesture[0])]
    move = [sample(change, frames, (0, 0, 0)) + sample(keys[:1], frames, (0, 0, 0)) + bone[2]
            for bone, keys, change in zip(bones, seated[1], gesture[1])]
    return turn, move


def export(root, artist_roots, output, whose, wanted):
    """Writes the moves, a list of their kind, moment or style, name and artist, with the bones of the character."""
    game, archive = Game(root), os.path.join(root, 'PAK', 'ARCHIVE', 'ANIM_LOOPS')
    with open(archive + '.PAK.PS3', 'rb') as f:
        found = {path: (start, size) for kind, path, _, start, size in pak_entries(inflate(f.read()), True) if kind == crc('.ska')}
    by_name = {game.names.get(path, '').split('/')[-1].split('.')[0].lower(): place for path, place in found.items()}
    if whose == DRUMMERS:
        bones = read_skeleton(game.load('.ske', whose)[0])
    else:
        exporter = Exporter(game)
        exporter.add_character(Characters(game), whose)
        bones = exporter.bones
    names = [game.names.get(bone[0], '').lower() for bone in bones]
    guitar = names.index('bone_guitar_body')

    def read(name):
        return read_animation(inflate(game.read(archive + '.PAB.PS3', *by_name[name.lower()])))

    def bake_all(clip):
        _, turn, move = bake(bones, names, *clip)
        count = max(len(keys) for keys in turn)
        return [np.broadcast_to(keys, (count, 4)) for keys in turn], [np.broadcast_to(keys, (count, 3)) for keys in move]

    for kind, moment, name, *artist in wanted:
        if kind in ('DrumsBreak', 'DrumsOutro', 'DrumsCount'):
            turn, move = bake_gesture(bones, read(name), read(SEATED))
            if kind == 'DrumsCount':
                turn, move = ([np.concatenate([keys[:-1]] * COUNTS) for keys in part] for part in (turn, move))
        else:
            turn, move = bake_all(read_animation(find_artist_move(artist_roots, name)) if artist else read(name.removesuffix(IN_HAND)))
        count = len(turn[0])
        has_guitar = kind in ('Guitar', 'GuitarWait', 'BassWait', 'Bass', 'SingWithGuitar')
        used = BODY + ([] if has_guitar or whose == DRUMMERS else FINGERS)
        held = np.empty((count, 0))
        if has_guitar:
            place = np.einsum('fji,fj->fi', matrices(turn[1]), move[guitar] - move[1])
            held = np.c_[place * (-1, 1, 1), multiply(turn[1] * (-1, -1, -1, 1), turn[guitar]) * FLIP]
        if name.endswith(IN_HAND):
            grip = bake_all(read(GRIP))
            held = np.repeat(held_microphone(bones, names, *grip)[:1], count, 0)
            hand = 'bone_palm_' + 'lr'[int(held[0, 0])]
            for finger in (finger for finger in FINGERS if names[finger][-1] == hand[-1]):
                turn[finger] = np.repeat(grip[0][finger][:1], count, 0)
        elif kind in ('Sing', 'NoSing'):
            held = held_microphone(bones, names, turn, move)
        elif 'Sing' in kind:
            held = np.c_[held, standing_microphone(bones, names, turn, move)]
        if has_guitar and moment in ('Win', 'Lose'):
            held = np.c_[held, hold_guitar(bones, names, turn, move)]
        frames = np.concatenate([turn[bone] * FLIP for bone in used] + [move[0] * (-1, 1, 1), move[1] * (-1, 1, 1), held], 1)
        with open(os.path.join(output, name + '.pose'), 'wb') as f:
            f.write(struct.pack('<2i', len(used), count) + '\n'.join(names[bone] for bone in used).encode().ljust(NAMES_LENGTH))
            f.write(frames.astype('<f4').tobytes())


def split(moves):
    """The moves for each of the skeletons. Women also need to know how a guitar hangs from them."""
    lists = {MEN: [], WOMEN: [], DRUMMERS: []}
    for kind, moment, _, names, *artist in moves:
        name, *for_women = names.split(', ')
        lists[DRUMMERS if kind.startswith('Drums') else MEN].append((kind, moment, name, *artist))
        if for_women or kind == 'GuitarWait':
            lists[WOMEN].append((kind, moment, *(for_women or [name])))
    return lists


def main(output, root, *artist_roots):
    women = os.path.join(output, 'women')
    os.makedirs(women, exist_ok=True)
    workers = 2
    with ProcessPoolExecutor(workers) as pool:
        jobs = [pool.submit(export, root, artist_roots, women if whose == WOMEN else output, whose, moves[i::workers])
                for whose, moves in split(read_list()).items() for i in range(workers)]
        for job in jobs:
            job.result()


if __name__ == '__main__':
    main(*sys.argv[1:])
