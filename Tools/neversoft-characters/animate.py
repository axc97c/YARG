"""Exports a character with one of Warriors of Rock's own band animations (.ska) in the .glb.

    animate.py <DATA folder> list [text]
    animate.py <DATA folder> <character> <animation> <.glb>
"""
import os
import struct
import sys

import numpy as np

from extract_models import Characters, Exporter, Game, inflate, pak_entries, crc, u16, u32

# Flags of a .ska: rotation times apart from the size bits, translation times as floats, rotations without size bits,
# and one key of plain floats per bone (the drummers' poses to blend between).
LONG_TIMES, FLOAT_TIMES, PLAIN, ONE_POSE = 1 << 8, 1 << 31, 1 << 28, 1 << 6


def read_animation(s):
    """Per bone (order as in the .ske): rotation keys [(frame, xyzw)] and translation keys [(frame, xyz)],
    60 frames per second. Translations count from the rest pose."""
    flags, count = u32(s, 0x24), s[0x2D]
    rotations_at, places_at, rotation_sizes, place_sizes = (u32(s, 0x74 + 4 * i) for i in range(1, 5))
    if flags & ONE_POSE:
        turns, places = (np.frombuffer(s, '>f4', 4 * count, at).reshape(count, 4) for at in (rotations_at, places_at))
        return [[(0, q * (-1, -1, -1, 1))] for q in turns], [[(0, p[:3])] for p in places]
    rotations, places, o = [], [], rotations_at
    for bone in range(count):
        end, keys = o + u16(s, rotation_sizes + 2 * bone), []
        while o < end:
            packed = time = 0
            if flags & (LONG_TIMES | PLAIN):
                time, o = u16(s, o), o + 2
            if not flags & PLAIN:
                packed, o = u16(s, o), o + 2
                if not flags & LONG_TIMES:
                    time = packed & 0x7FF
            if packed & 0x4000:  # some of x, y and z are a single byte; without any they are all 0
                value, small = [], [packed & 0x2000, packed & 0x1000, packed & 0x800]
                for one_byte in small if any(small) else ():
                    if one_byte:
                        value.append(struct.unpack_from('>b', s, o)[0])
                        o += 1
                    else:
                        o += o & 1
                        value.append(struct.unpack_from('>h', s, o)[0])
                        o += 2
                o += (o & 1) if value else 2
                value = value or [0, 0, 0]
            else:
                value, o = struct.unpack_from('>3h', s, o), o + 6
            x, y, z = np.array(value) / 32768
            keys.append((time, (-x, -y, -z, max(0, 1 - x * x - y * y - z * z) ** .5)))
        rotations.append(keys)
        o = end + (8 if s[end:end + 2] == b'\xde\xad' else 0)
    o, first = places_at, not flags & FLOAT_TIMES
    for bone in range(count):
        end, keys = o + u16(s, place_sizes + 2 * bone), []
        while o + 16 <= end:
            if flags & FLOAT_TIMES:
                time = struct.unpack_from('>f', s, o)[0]
            else:
                time = s[o] & 0x3F if s[o] & 0x40 else u16(s, o + 1)
            o += 16 if first else 4
            first = False
            keys.append((time, struct.unpack_from('>3f', s, o)))
            o += 12
        places.append(keys)
        o = end
    return rotations, places


def matrices(xyzw):
    x, y, z, w = np.moveaxis(xyzw, -1, 0)
    return np.stack([1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w),
                     2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w),
                     2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], -1).reshape(*x.shape, 3, 3)


def multiply(a, b):
    (ax, ay, az, aw), (bx, by, bz, bw) = np.moveaxis(a, -1, 0), np.moveaxis(b, -1, 0)
    return np.stack([aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
                     aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz], -1)


def sample(keys, frames, rest):
    """Values at the frames, straight between keys; rest where the bone has none."""
    if not keys:
        return np.tile(np.array(rest, float), (len(frames), 1))
    times, values = np.array([t for t, _ in keys], float), np.array([v for _, v in keys], float)
    if len(rest) == 4:  # neighbouring rotations must not take the long way round
        values *= np.r_[1, np.cumprod(np.where((values[1:] * values[:-1]).sum(1) < 0, -1, 1))][:, None]
    out = np.stack([np.interp(frames, times, column) for column in values.T], 1)
    return out / np.linalg.norm(out, axis=1, keepdims=True) if len(rest) == 4 else out


def bake(bones, names, rotations, places):
    """
    The clip at 30 frames a second: rotations and translations by [bone]. Elbows, knees, hands and feet have no keys:
    the game bends them so that hands and feet reach their targets (the ik bones), and so does this.
    """
    frames = np.arange(0, max(k[-1][0] for k in rotations if k) + 1, 2)
    turn = [sample(keys, frames, bone[3]) for bone, keys in zip(bones, rotations)]
    move = [sample(keys, frames, (0, 0, 0)) + bone[2] for bone, keys in zip(bones, places)]

    def world(bone):
        """Rotation (xyzw) and place of a bone in every frame."""
        parent = bones[bone][1]
        if parent is None:
            return turn[bone], move[bone]
        above, place = world(parent)
        return multiply(above, turn[bone]), place + np.einsum('fij,fj->fi', matrices(above), move[bone])

    for upper, lower, end, target, side in (('bicep', 'forearm', 'palm', 'ik_hand_slave', 1), ('thigh', 'knee', 'ankle', 'ik_foot_slave', -1)):
        for limb in 'lr':
            upper_, lower_, end_, target_ = (names.index(f'bone_{n}_{limb}') for n in (upper, lower, end, target))
            goal_turn, goal = world(target_)
            start = world(upper_)[1]
            a, b = np.linalg.norm(bones[lower_][2]), np.linalg.norm(bones[end_][2])
            reach = np.linalg.norm(goal - start, axis=1)
            bend = np.pi - np.arccos(np.clip((a * a + b * b - reach ** 2) / (2 * a * b), -1, 1))
            turn[lower_] = np.stack([0 * bend, 0 * bend, side * np.sin(bend / 2), np.cos(bend / 2)], 1)
            # Swing the whole limb the rest of the way.
            now = (world(end_)[1] - start) / np.linalg.norm(world(end_)[1] - start, axis=1, keepdims=True)
            swing = np.c_[np.cross(now, goal := (goal - start) / reach[:, None]), 1 + (now * goal).sum(1)]
            swing /= np.linalg.norm(swing, axis=1, keepdims=True)
            above = world(bones[upper_][1])[0] * (-1, -1, -1, 1)
            turn[upper_] = multiply(above, multiply(swing, world(upper_)[0]))
            turn[end_] = multiply(world(lower_)[0] * (-1, -1, -1, 1), goal_turn)
    return frames / 60, turn, move


def add_animation(glb, name, times, turn, move):
    samplers, channels, clock = [], [], glb.accessor(times[:, None].astype('f4'), 'SCALAR', bounds=True)
    for joint, *tracks in zip(glb.json['skins'][0]['joints'], turn, move):
        for path, kind, values in zip(('rotation', 'translation'), ('VEC4', 'VEC3'), tracks):
            samplers.append(dict(input=clock, output=glb.accessor(values.astype('f4'), kind)))
            channels.append(dict(sampler=len(samplers) - 1, target=dict(node=joint, path=path)))
    glb.json['animations'] = [dict(name=name, samplers=samplers, channels=channels)]


def main(root, *arguments):
    game, archive = Game(root), os.path.join(root, 'PAK', 'ARCHIVE', 'ANIM_LOOPS')
    with open(archive + '.PAK.PS3', 'rb') as f:
        found = {game.names.get(path, f'{path:08x}').split('/')[-1].split('.')[0].lower(): (start, size)
                 for kind, path, _, start, size in pak_entries(inflate(f.read()), True) if kind == crc('.ska')}
    if arguments[0] == 'list':
        print('\n'.join(sorted(n for n in found if n.find(''.join(arguments[1:]).lower()) >= 0)))
        return
    character, name, path = arguments
    exporter, characters = Exporter(game), Characters(game)
    exporter.add_character(characters, character)
    bones = exporter.bones
    names = [game.names.get(bone[0], '').lower() for bone in bones]
    clip = read_animation(inflate(game.read(archive + '.PAB.PS3', *found[name])))
    add_animation(exporter.glb, name, *bake(bones, names, *clip))
    exporter.glb.save(path)


if __name__ == '__main__':
    main(*sys.argv[1:])
