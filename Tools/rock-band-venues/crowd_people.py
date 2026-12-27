"""Exports the 3D people of Rock Band 2, 3 and Green Day for the game's LiveCrowd, which draws them while playing.

Run with Blender, like crowd_sheet.py:
  blender -b --factory-startup -P crowd_people.py -- <output folder>

Writes people.json, meshes.bytes, poses_<n>.bytes (the bones of each frame of all moves) and the textures.
The people of Green Day are those of Rock Band 3 in other clothes. All of them make the moves of Rock Band 2, which come
in the game's own groups for each mood and tempo, with the beats they start and end on, and the beats at
which each can go over into others.
"""
import json
import os
import re
import struct
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, '../neversoft-venues')]
import milo
import objects
from ark import GAMES, Archive
from crowd_sheet import files_of, pose, read_clip, shown_meshes
from export_venue import METRES, bones_of, decode, unpack_vertices, write_png

IDLE, BAD, OK, GREAT, BOO, CHEER = range(6)
MOODS = dict(realtime_idle=IDLE, mel=BAD, norm=OK, ext=GREAT, boo=BOO, cheer=CHEER)
TEMPOS = dict(slow=0, med=1, fast=2)
HANDS = ['', 'clap', 'fist', 'horns', 'lighter']
NAME = re.compile(r'crowd_(realtime_idle|mel|norm|ext|boo|cheer)(?:_(slow|med|fast))?_\d+$')
FPS = 30
FINGER = re.compile(r'(index|thumb)\d+')  # they keep still
FIRST_BONE = re.compile(rb'\0\0\0[\x04-\x40][\w-]+\.(pos|scale|quat|rot[xyz])\x3f\x80\0\0')
# From the game's inches, z up, to Unity's metres, y up; people face -z.
TO_UNITY = np.array([[-1, 0, 0, 0], [0, 0, -1, 0], [0, 1, 0, 0], [0, 0, 0, 1 / METRES]]) * METRES


def timing(data, frames):
    """First and last beat, beats per second, and per following clip the beat to leave at and the one to arrive at."""
    end = FIRST_BONE.search(data).start()
    for at in range(20, min(end, 140)):
        first, last, rate = struct.unpack('>3f', data[at:at + 12])
        if 1 < rate < 4 and last > first and abs((last - first) / rate * FPS + 1 - frames) < 3: break
    else:
        raise ValueError('no beats')
    r, following = milo.Reader(data), []
    r.at = at + 12 + 16 + 4 + 1 + 4  # flags, blend width, range, relative clip, a flag, size of what follows
    for _ in range(r.count(200)):
        name = r.name()
        following += [(name, *r.take('2f')) for _ in range(r.count(200))]
    return first, last, rate, following


def phone_path(poses, hands):
    """Where a phone in the higher hand is in each frame, for moves that hold it up nearly all the time."""
    paths = [np.einsum('fij,j->fi', poses[:, bone], [*middle, 1]) for bone, middle in hands]
    path = max(paths, key=lambda p: (p[:, 1] > 1.65).mean())
    if (path[:, 1] > 1.65).mean() < 0.95: return []
    path = path + [0, 0.1, 0]
    return [dict(zip('xyz', p)) for p in path.round(3).tolist()]


def hands_of(vertices):
    """The bones that move the hands of a person, with the middle of what each moves."""
    hand = vertices[vertices[:, 8] > 0]
    bones = hand[np.arange(len(hand)), 9 + hand[:, 13:17].argmax(1)].astype(int)
    return [(int(b), hand[bones == b, :3].mean(0)) for b in np.unique(bones)]


def square(m):
    return np.column_stack([m, [0, 0, 0, 1]])


def load(archive, name):
    d = milo.load(archive.read(f'char/crowd/gen/{name}.milo_ps3'))
    return {n: {'kind': kind, **objects.parse(kind, data, d.version)} for kind, n, data in d.objects if kind in ('Mesh', 'Trans', 'Mat', 'Tex', 'Group')}


def save_look(model, mat, path):
    look = model[mat]
    bitmap = model.get(look['tex'], {}).get('bmp')
    image = decode(bitmap) if bitmap else np.full((4, 4, 4), 255, np.uint8)
    write_png(path, np.ascontiguousarray((image * np.clip([*look['color'][:3], 1], 0, 1)).astype(np.uint8)))


def main(output):
    archives = {game: Archive(GAMES[game]) for game in ('RB2', 'RB3', 'GDRB')}
    archive = archives['RB2']
    os.makedirs(output, exist_ok=True)

    # Those of a kind have the same skeleton.
    kinds = [(game, sex) for game in ('RB2', 'RB3') for sex in ('female', 'male')]
    out, blob, binds, models = dict(kinds=[], people=[]), bytearray(), {k: {} for k in kinds}, {}
    hands = {}
    for k, kind in enumerate(kinds):
        for number in range(1, 9 if kind[0] == 'RB2' else 5):
            file = f'crowd_{kind[1]}0{number}'
            name, known = f'{kind[0]}_{file}', binds[kind]
            model = models[kind] = load(archives[kind[0]], file)
            groups, vertices, count = {}, [], 0
            for hand in range(1, len(HANDS)):
                for key, mesh in shown_meshes(model, HANDS[hand]):
                    in_hand = any(key in model.get(g + '.grp', {}).get('objects', []) for g in HANDS[1:])
                    if 'lighter' in mesh['mat'] or not mesh['bones'] or (not in_hand and hand > 1): continue
                    v, (weights, index) = unpack_vertices(mesh), bones_of(mesh)
                    # Some meshes were made lying down; turned like the others they can share the bones.
                    bones = [(FINGER.sub('hand', bone), square(np.asarray(bind, float))) for bone, bind in mesh['bones'] if not FINGER.search(bone)]
                    turn = next((bind @ np.linalg.inv(known[bone]) for bone, bind in bones if bone in known), np.eye(4))
                    for bone, bind in bones: known.setdefault(bone, np.linalg.inv(turn) @ bind)
                    slots = np.array([list(known).index(FINGER.sub('hand', bone)) for bone, _ in mesh['bones']])
                    index = slots[np.where(weights > 0, index, 0).clip(0, len(slots) - 1)]
                    uv = np.column_stack([v[:, 10], 1 - v[:, 11], np.full(len(v), hand if in_hand else 0)])
                    vertices.append(np.concatenate([v[:, :3] @ turn[:3, :3] + turn[3, :3], v[:, 3:6] @ turn[:3, :3], uv, index, weights], 1))
                    look, texture = model[mesh['mat']], f'{name}_{mesh["mat"].split(".")[0]}.png'
                    save_look(model, mesh['mat'], os.path.join(output, texture))
                    groups.setdefault((texture, bool(look['cut'] or look['blend'] == 3)), []).append(mesh['faces'] + count)
                    count += len(v)
            # Hands that this person has no mesh for are shown as fists.
            have = {int(h) for v in vertices for h in np.unique(v[:, 8])}
            person = dict(name=name, kind=k, hands=[h if h in have else HANDS.index('fist') for h in range(len(HANDS))],
                          offset=len(blob), vertexCount=count, parts=[])
            blob += np.concatenate(vertices).astype('<f4').tobytes()
            hands.setdefault(k, hands_of(np.concatenate(vertices)))
            for (texture, cut), faces in groups.items():
                faces = np.concatenate(faces)
                person['parts'].append(dict(texture=texture, cut=cut, offset=len(blob), indexCount=faces.size))
                blob += faces.astype('<i4').tobytes()
            out['people'].append(person)
            if kind[0] == 'RB3':
                other, texture = load(archives['GDRB'], file), f'GDRB_{file}.png'
                save_look(other, next(m['mat'] for m in other.values() if m['kind'] == 'Mesh'), os.path.join(output, texture))
                out['people'].append({**person, 'name': f'GDRB_{file}', 'parts': [{**part, 'texture': texture} for part in person['parts']]})
    with open(os.path.join(output, 'meshes.bytes'), 'wb') as f: f.write(blob)

    ground = {}  # where the feet of the people that the moves are made for are
    for k, kind in enumerate(kinds):
        sex, model, found = kind[1], models[kind], {}
        for path in archive.files:
            if not re.match(rf'char/crowd/anims/(gen/{sex}_base|{sex}/tempo/gen/\w+)\.milo_ps3$', path): continue
            for d in files_of(milo.load(archive.read(path))):
                for what, name, data in d.objects:
                    if what in ('CharClip', 'CharClipSamples') and NAME.match(name): found.setdefault(name, data)
        clips, rows, start, lowest = [], [], 0, []
        places_of = sorted(found)
        for name in places_of:
            mood, tempo = NAME.match(name).groups()
            hand, values = read_clip(found[name])
            frames = max(len(v) for v in values.values())
            first, last, rate, following = timing(found[name], frames)
            places = pose(model, values)
            feet = min(places[b][:, 3, 2].min() for b in places if 'ankle' in b or 'toe' in b)
            for place in places.values(): place[:, 3, 2] += ground.setdefault((sex, name), feet) - feet
            whole = lambda m: np.concatenate([m, np.tile([[0], [0], [0], [1]], (len(m), 1, 1))], 2)
            bones = np.stack([bind @ whole(places[bone]) @ TO_UNITY for bone, bind in binds[kind].items()], 1)
            lowest.append(feet)
            rows.append(bones[..., :3].transpose(0, 1, 3, 2))  # a texel for each of x, y and z
            clips.append(dict(name=name, mood=MOODS[mood], tempo=TEMPOS.get(tempo, -1), hand=HANDS.index(hand.replace('lighters', 'lighter') or 'fist'),
                              start=start, frames=frames, firstBeat=first, lastBeat=last, beatsPerSecond=rate,
                              phone=phone_path(rows[-1], hands[k]) if (mood, tempo) == ('norm', 'slow') else [],
                              next=[dict(clip=places_of.index(n), leave=a, arrive=b) for n, a, b in following if n in found and n != name]))
            start += frames
        poses = np.concatenate(rows)
        poses.astype('<f2').tofile(os.path.join(output, f'poses_{k}.bytes'))
        out['kinds'].append(dict(bones=len(binds[kind]), frames=start, clips=clips))
        print(kind, len(clips), 'moves,', start, 'frames,', len(binds[kind]), 'bones, ankles', np.round(np.percentile(lowest, [0, 50, 100]), 2),
              'most', np.abs(poses).max().round(2))
    with open(os.path.join(output, 'people.json'), 'w') as f: json.dump(out, f)


if __name__ == '__main__':
    main(*sys.argv[sys.argv.index('--') + 1:])
