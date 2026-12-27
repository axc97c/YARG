"""Exports the 3D people and moves of a Rock Band 2 crowd for the game's LiveCrowd, which draws them while playing.

Run with Blender, like crowd_sheet.py:
  blender -b --factory-startup -P crowd_people.py -- <RB2> <people, with commas> <output folder>

Writes people.json, people.bytes (meshes), poses_<n>.bytes (the bones of each frame of all moves) and the textures.
The moves come in the game's own groups for each mood and tempo, with the beats they start and end on, and the beats at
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


def square(m):
    return np.column_stack([m, [0, 0, 0, 1]])


def main(game, people, output):
    archive, names = Archive(GAMES[game]), (people.split(',') * 8)[:8]
    os.makedirs(output, exist_ok=True)
    models = {}
    for name in dict.fromkeys(names):
        d = milo.load(archive.read(f'char/crowd/gen/{name}.milo_ps3'))
        models[name] = {n: {'kind': kind, **objects.parse(kind, data, d.version)}
                        for kind, n, data in d.objects if kind in ('Mesh', 'Trans', 'Mat', 'Tex', 'Group')}

    kinds = ['female', 'male']
    kind_of = lambda name: 'female' if 'female' in name else 'male'
    out = dict(kinds=[], people=[])
    palettes = {k: [] for k in kinds}  # bone and bind pose; the people of a kind share nearly all of them

    def slot(kind, bone, bind):
        for i, (b, m) in enumerate(palettes[kind]):
            if b == bone and np.abs(m - bind).max() < 1e-3: return i
        palettes[kind].append((bone, bind))
        return len(palettes[kind]) - 1

    blob = bytearray()
    for name, model in models.items():
        kind, groups, vertices, count = kind_of(name), {}, [], 0
        for hand in range(1, len(HANDS)):
            for key, mesh in shown_meshes(model, HANDS[hand]):
                in_hand = any(key in model.get(g + '.grp', {}).get('objects', []) for g in HANDS[1:])
                if key == 'lighter.mesh' or not mesh['bones'] or (not in_hand and hand > 1): continue
                v, (weights, index) = unpack_vertices(mesh), bones_of(mesh)
                slots = np.array([slot(kind, bone, np.asarray(bind, float)) for bone, bind in mesh['bones']])
                index = slots[np.where(weights > 0, index, 0).clip(0, len(slots) - 1)]
                uv = np.column_stack([v[:, 10], 1 - v[:, 11], np.full(len(v), hand if in_hand else 0)])
                vertices.append(np.concatenate([v[:, :6], uv, index, weights], 1))
                look, texture = model[mesh['mat']], f'{name}_{mesh["mat"].split(".")[0]}.png'
                bitmap = model.get(look['tex'], {}).get('bmp')
                image = decode(bitmap) if bitmap else np.full((4, 4, 4), 255, np.uint8)
                write_png(os.path.join(output, texture), np.ascontiguousarray((image * np.clip([*look['color'][:3], 1], 0, 1)).astype(np.uint8)))
                groups.setdefault((texture, bool(look['cut'] or look['blend'] == 3)), []).append(mesh['faces'] + count)
                count += len(v)
        # Hands that this person has no mesh for are shown as fists.
        have = {int(h) for v in vertices for h in np.unique(v[:, 8])}
        person = dict(name=name, kind=kinds.index(kind), hands=[h if h in have else HANDS.index('fist') for h in range(len(HANDS))],
                      offset=len(blob), vertexCount=count, parts=[])
        blob += np.concatenate(vertices).astype('<f4').tobytes()
        for (texture, cut), faces in groups.items():
            faces = np.concatenate(faces)
            person['parts'].append(dict(texture=texture, cut=cut, offset=len(blob), indexCount=faces.size))
            blob += faces.astype('<i4').tobytes()
        out['people'].append(person)
    order = list(models)
    out['cells'] = [order.index(n) for n in names]
    with open(os.path.join(output, 'people.bytes'), 'wb') as f: f.write(blob)

    for k, kind in enumerate(kinds):
        model = next((m for n, m in models.items() if kind_of(n) == kind), None)
        found = {}
        for path in archive.files if model else ():
            if not re.match(rf'char/crowd/anims/(gen/{kind}_base|{kind}/tempo/gen/\w+)\.milo_ps3$', path): continue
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
            whole = lambda m: np.concatenate([m, np.tile([[0], [0], [0], [1]], (len(m), 1, 1))], 2)
            bones = np.stack([square(bind) @ whole(places[bone]) @ TO_UNITY for bone, bind in palettes[kind]], 1)
            lowest.append(min(places[b][:, 3, 2].min() for b in places if 'ankle' in b or 'toe' in b))
            rows.append(bones[..., :3].transpose(0, 1, 3, 2))  # a texel for each of x, y and z
            clips.append(dict(name=name, mood=MOODS[mood], tempo=TEMPOS.get(tempo, -1), hand=HANDS.index(hand.replace('lighters', 'lighter') or 'fist'),
                              start=start, frames=frames, firstBeat=first, lastBeat=last, beatsPerSecond=rate,
                              next=[dict(clip=places_of.index(n), leave=a, arrive=b) for n, a, b in following if n in found and n != name]))
            start += frames
        poses = np.concatenate(rows) if rows else np.zeros((0, 0, 3, 4))
        poses.astype('<f2').tofile(os.path.join(output, f'poses_{k}.bytes'))
        out['kinds'].append(dict(bones=len(palettes[kind]), frames=start, clips=clips))
        print(kind, len(clips), 'moves,', start, 'frames,', len(palettes[kind]), 'bones, ankles', np.round(np.percentile(lowest, [0, 50, 100]), 2) if lowest else '',
              'most', np.abs(poses).max().round(2) if rows else '')
    with open(os.path.join(output, 'people.json'), 'w') as f: json.dump(out, f)


if __name__ == '__main__':
    main(*sys.argv[sys.argv.index('--') + 1:])
