"""Draws the crowd sprites of a Rock Band game for export_venue.py, from its own crowd models and moves.

Run with Blender:
  blender -b --factory-startup -P crowd_sheet.py -- <RB1|RB2|RB3|LRB|GDRB> <people, with commas> <output .png>
"""
import math
import os
import re
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, '../neversoft-venues')]
import milo
import objects
from ark import GAMES, Archive
from export_venue import METRES, bones_of, decode, unpack_vertices, write_png
from render_crowd import STEPS, draw

LEGO_SCALE = 1.5  # minifigures are a metre tall, and drawn larger on their sprites
TYPES = dict(pos=0, scale=1, quat=2, rotx=3, roty=4, rotz=5)
ANGLE = 20 / 32768
# How high the raised hand should be for the people of the sheet, in heads above the shoulders, so that they differ.
RAISED = [1.7, .7, 1.9, 1.2, 1.8, .4, 1.4, .9]


def files_of(directory):
    yield directory
    for _, sub in directory.subdirs + ([directory.inlined] if directory.inlined else []):
        if sub: yield from files_of(sub)
    for _, _, o in directory.objects:
        if isinstance(o, milo.Dir): yield from files_of(o)


def read_clip(data):
    """The hand to show, and the values of each bone in each 30th of a second."""
    r = milo.Reader(data)
    at = data.find(b'\0\0\0\x04hand\0\0\0\x05')
    hand = ''
    if at >= 0: r.at = at + 12; hand = r.name()
    values, r.at = {}, re.search(rb'\0\0\0[\x04-\x40][\w-]+\.(pos|scale|quat|rot[xyz])\x3f\x80\0\0', data).start() - 8
    for _ in range(2):  # the moving bones and the still ones
        if r.left() < 8: break  # a face, which has still ones only
        version = r.int()
        bones = [(r.name(), r.float())[0] for _ in range(r.count(500))]
        r.take(f'{7 if version > 15 else 10}I')
        packing, samples = r.int(), r.count(20000)
        frames = np.array([r.float() for _ in range(r.count(20000))])
        if version == 14: r.byte()
        short = (6 if packing >= 2 else 16, '>i2' if packing >= 2 else '>f4')
        quat = (4, 'i1') if packing >= 3 else (8, '>i2') if packing else (16, '>f4')
        angle = (2, '>i2') if packing else (4, '>f4')
        shapes = [((short, short, quat, angle, angle, angle)[TYPES[b.rsplit('.', 1)[1]]]) for b in bones]
        size = sum(s for s, _ in shapes) + 15 & ~15
        raw = np.frombuffer(data, np.uint8, size * samples, r.at).reshape(samples, size)
        r.at += size * samples
        start = 0
        for bone, (length, kind) in zip(bones, shapes):
            v = raw[:, start:start + length].copy().view(kind).astype(float)[:, :3 if TYPES[bone.rsplit('.', 1)[1]] < 2 else 4]
            start += length
            what = TYPES[bone.rsplit('.', 1)[1]]
            if kind == '>i2': v *= 1300 / 32767 if what < 2 else 1 / 32767 if what == 2 else ANGLE
            if len(frames) and samples > 1:  # which sample each 30th of a second is at, as slow parts have fewer
                if what == 2:
                    for i in range(1, len(v)):
                        if v[i] @ v[i - 1] < 0: v[i] *= -1
                v = np.stack([np.interp(frames, np.arange(samples), c) for c in v.T], 1)
            values[bone] = v
    return hand, values


def turns(q):
    x, y, z, w = (q / np.linalg.norm(q, axis=1, keepdims=True)).T
    return np.stack([1 - 2 * (y * y + z * z), 2 * (x * y + z * w), 2 * (x * z - y * w),
                     2 * (x * y - z * w), 1 - 2 * (x * x + z * z), 2 * (y * z + x * w),
                     2 * (x * z + y * w), 2 * (y * z - x * w), 1 - 2 * (x * x + y * y)], -1).reshape(-1, 3, 3)


def pose(model, values):
    """The place (three axes and a position) of each bone in each frame."""
    count, places = max(len(v) for v in values.values()), {}
    known = {k.lower(): v for k, v in values.items()}
    all_frames = lambda v: v if len(v) == count else np.tile(v[:1], (count, 1))

    def place(name):
        if name in places: return places[name]
        bone, t = name.rsplit('.', 1)[0].lower(), model[name]['trans']
        local = np.tile(t['local'].astype(float), (count, 1, 1))
        if bone + '.quat' in known: local[:, :3] = turns(all_frames(known[bone + '.quat']))
        if bone + '.rotz' in known:
            angle = all_frames(known[bone + '.rotz'])[:, 0]
            local[:, :3] = turns(np.stack([0 * angle, 0 * angle, np.sin(angle / 2), np.cos(angle / 2)], 1))
        if bone + '.pos' in known: local[:, 3] = all_frames(known[bone + '.pos'])
        if t['parent'] in model and model[t['parent']]['kind'] == 'Trans':
            above = place(t['parent'])
            local = local @ above[:, :3] + np.pad(above[:, 3:], ((0, 0), (3, 0), (0, 0)))
        places[name] = local
        return local

    for name in model:
        if model[name]['kind'] == 'Trans' and name.endswith('.mesh'): place(name)
    shift = [*next(places[n + '.mesh'] for n in ('bone_pelvis', 'Hips', 'Root_M') if n + '.mesh' in places)[:, 3, :2].mean(0), 0]
    for local in places.values(): local[:, 3] -= shift
    return places


def loop(places):
    """The frames of the part (of one to two seconds) that ends most like it starts, next to how much it moves."""
    joints = np.concatenate([p[:, 3] for p in places.values()], 1)
    best = None
    for length in range(26, min(60, len(joints) - 2)):
        a, b = joints[:-length - 1], joints[length:-1]
        gap = np.abs(a - b).sum(1) + 4 * np.abs(joints[1:-length] - a - joints[length + 1:] + b).sum(1)
        first = gap.argmin()
        moved = np.abs(np.diff(joints[first:first + length], axis=0)).sum() / length
        score = gap[first] / (moved + 1)
        if best is None or score < best[0]: best = score, first, length
    if best is None: return np.linspace(0, len(joints) - 1, STEPS).astype(int)
    return np.round(best[1] + best[2] * np.arange(STEPS) / STEPS).astype(int)


def liveliness(clip):
    """How high the higher hand is held on average, in heads above the shoulders, and how much the hands move."""
    places = pose(SKELETON, clip[1])
    if 'Root_M.mesh' in places: return 1, 1, 0  # penguins
    get = lambda n: next(p[:, 3] for k, p in places.items() if k.lower() in (n + '.mesh', LEGO[n] + '.mesh'))
    frames = loop(places)
    hands = np.stack([get('bone_l-hand'), get('bone_r-hand')])[:, frames]
    shoulders, head = (get('bone_l-upperarm') + get('bone_r-upperarm'))[frames, 2] / 2, get('bone_head')[frames, 2]
    height = ((hands[..., 2].max(0) - shoulders) / (head - shoulders).clip(3)).mean()
    turned = abs(np.arctan2(*(get('bone_l-upperarm') - get('bone_r-upperarm'))[frames, :2].mean(0)[::-1]))
    return height, np.abs(np.diff(hands, axis=1)).sum(-1).mean(), min(turned, np.pi - turned)


SKELETON, SCORES = {}, {}
LEGO = {'bone_l-hand': 'lefthand', 'bone_r-hand': 'righthand', 'bone_l-upperarm': 'leftarm', 'bone_r-upperarm': 'rightarm', 'bone_head': 'head'}


def shown_meshes(model, hand):
    """The meshes of the body and of a hand."""
    hands = {n for g in ('clap', 'fist', 'horns', 'lighter') for n in model.get(g + '.grp', {}).get('objects', [])}
    wanted = set(model.get(hand + '.grp', model.get('fist.grp', {})).get('objects', []))
    for name, m in model.items():
        if m['kind'] == 'Mesh' and len(m['faces']) and m['mat'] in model and (name in wanted or name not in hands): yield name, m


def person(model, clip, folder, name):
    hand, values = clip
    places = pose(model, values)
    frames = loop(places)
    points, triangles, uvs, parts, looks = [], [], [], [], []
    for key, mesh in shown_meshes(model, hand):
        if 'lighter' in key: continue
        v = unpack_vertices(mesh)
        solid = np.pad(v[:, :3], ((0, 0), (0, 1)), constant_values=1)
        if mesh['bones']:
            weights, index = bones_of(mesh)
            posed = 0
            for slot in range(4):
                for b, (bone, bind) in enumerate(mesh['bones']):
                    chosen = (index[:, slot] == b) & (weights[:, slot] > 0)
                    if not chosen.any() or bone not in places: continue
                    bound = solid[chosen] @ bind.astype(float)
                    moved = np.einsum('vi,fij->fvj', bound, places[bone][frames, :3]) + places[bone][frames, 3][:, None]
                    if isinstance(posed, int): posed = np.zeros((STEPS, len(v), 3))
                    posed[:, chosen] += moved * weights[chosen, slot, None]
        else:
            bone = mesh['trans']['parent']
            if bone not in places: continue
            posed = np.einsum('vi,fij->fvj', solid @ mesh['trans']['local'].astype(float), places[bone][frames, :3]) + places[bone][frames, 3][:, None]
        look = model[mesh['mat']]
        texture = model.get(look['tex'])
        path = os.path.join(folder, f'{name}_{mesh["mat"]}.png')
        if not os.path.exists(path):
            image = decode(texture['bmp']) if texture and texture.get('bmp') else np.full((4, 4, 4), 255, np.uint8)
            write_png(path, np.ascontiguousarray((image * np.clip([*look['color'][:3], 1], 0, 1)).astype(np.uint8)))
        see_through = bool(look['cut'] or look['blend'] == 3)
        if (path, see_through) not in looks: looks.append((path, see_through))
        triangles.append(mesh['faces'] + sum(len(u) for u in uvs))
        parts.append(np.full(len(mesh['faces']), looks.index((path, see_through))))
        uvs.append(v[:, 10:12])
        points.append(posed * METRES * [-1, -1, 1])  # to face -y
    points = np.concatenate(points, 1)
    points[..., 2] -= points[..., 2].min()
    return points, np.concatenate(triangles), np.concatenate(uvs), np.concatenate(parts), looks


def main(game, people, output):
    archive, lego = Archive(GAMES[game]), game == 'LRB'
    folder = 'fusion/char/crowd' if lego else 'char/crowd'
    path = lambda n: f'{folder}/gen/{n}.milo_ps3'
    names = (people.split(',') * 8)[:8]
    kind_of = lambda n: next((k for k in ('penguin', 'rockmonster') if k in n), 'female' if re.search('female|witch', n) else 'male')
    clips = {kind_of(n): {} for n in names}
    for f in archive.files:
        if not f.startswith(folder + '/anim') or not f.endswith('milo_ps3') or 'cutscene' in f: continue
        own = next((k for k in ('penguin', 'rockmonster', 'female', 'male') if k in f), None)
        for d in files_of(milo.load(archive.read(f))):
            for kind, name, data in d.objects:
                if kind in ('CharClip', 'CharClipSamples') and re.search(rb'(bone_pelvis|Hips|Root_M)\.', data):
                    for s in clips:
                        if own in (None, s): clips[s].setdefault(name, data)
    print(game, names, {s: len(c) for s, c in clips.items()})
    with tempfile.TemporaryDirectory() as temporary:
        cells, used = [], set()
        for raised, name in zip(RAISED, names):
            sex = kind_of(name)
            d = milo.load(archive.read(path(name)))
            model = {}
            for kind, n, data in d.objects:
                if kind in ('Mesh', 'Trans', 'Mat', 'Tex', 'Group'): model[n] = {'kind': kind, **objects.parse(kind, data, d.version)}
            if sex not in SCORES:
                SKELETON.clear(); SKELETON.update({n: o for n, o in model.items() if o['kind'] == 'Trans'})
                SCORES[sex] = {}
                for n in sorted(clips[sex]):
                    if lego and 'grinder' not in n or re.search('ext_|norm_|clap_|pump|pogo|wave_two|cheer', n) and 'slow' not in n:
                        height, moves, turned = liveliness(read_clip(clips[sex][n]))
                        if turned < .6 or lego: SCORES[sex][n] = height, moves
            busy = np.median([m for _, m in SCORES[sex].values()])
            choice = min((n for n in SCORES[sex] if n not in used or len(used) >= len(SCORES[sex])), key=lambda n: abs(SCORES[sex][n][0] - raised) + max(0, 1 - SCORES[sex][n][1] / busy))
            used.add(choice)
            cells.append(person(model, read_clip(clips[sex][choice]), temporary, name))
            if lego: cells[-1] = (cells[-1][0] * LEGO_SCALE, *cells[-1][1:])
            print(name, choice, np.round(SCORES[sex][choice], 2), cells[-1][0][..., 2].min().round(2), cells[-1][0][..., 2].max().round(2))
        draw(cells, output)


if __name__ == '__main__':
    main(*sys.argv[sys.argv.index('--') + 1:])
