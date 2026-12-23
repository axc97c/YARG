"""Draws the crowd sprites of a Guitar Hero 2 (Xbox 360) venue for export_milo.py, from its own crowd models and moves.

Run with Blender:
  blender -b --factory-startup -P render_milo_crowd.py -- <folder with main.hdr> <venue> <output .png>
"""
import math
import os
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, '..', 'neversoft-venues')]
from export_milo import METRES, png_texture
from export_zone import save_png
from milo import Archive, Reader
from render_crowd import STEPS, draw

# Clip of each cell (without its male01_ or female01_), hands left and right, for women and men; the order of the cells
# is that of the people's names, women first.
WOMEN = [('jump_01', 'fist', 'devil'), ('2armpump_01', 'clap', 'clap'), ('1armpump_01', 'fist', 'devil'), ('clap_high', 'clap', 'clap')]
MEN = [('1armpump_01', 'fist', 'fist'), ('jump_02', 'devil', 'devil'), ('2armpump_01', 'fist', 'fist'), ('1armpump_03', 'fist', 'devil')]
SIZES = dict(pos=12, scale=12, quat=8, rotx=2, roty=2, rotz=2)
FULL_TURN = math.radians(1300) / 32767


def read_clip(data):
    """The values of each bone in each 30th of a second, and the length of a beat in those."""
    r = Reader(data)
    old, sets = data[4:].startswith(b'AnimClipSamples'), []  # Guitar Hero 1
    if old:
        r.name(), r.name(), r.int()
        beats_per_second = r.take('3f')[2]
    else:
        r.at = 17
        beats_per_second = r.take('4f')[3]
    r.at = data.index(b'bone_pelvis.pos') - 8
    for _ in range(2 if old else 3):  # the moving bones, the still ones, and one that is empty
        if old:
            names, samples, _ = r.names(), r.int(), r.int()
        else:
            names = [(r.name(), r.float())[0] for _ in range(r.int())]
            samples = r.take('12I')[11]
        sets.append((names, samples))
    values = {}
    for names, samples in sets:
        for name, start in zip(names, np.cumsum([0] + [SIZES[n.rsplit('.', 1)[1]] for n in names])):
            size = SIZES[name.rsplit('.', 1)[1]]
            block = sum(SIZES[n.rsplit('.', 1)[1]] for n in names)
            raw = np.frombuffer(data, np.uint8, block * samples, r.at).reshape(samples, block)
            values[name] = raw[:, start:start + size].copy().view('<f4' if size == 12 else '<i2').astype(float)
        r.at += samples * sum(SIZES[n.rsplit('.', 1)[1]] for n in names)
    return values, 30 / beats_per_second


def turns(q):
    x, y, z, w = (q / np.linalg.norm(q, axis=1, keepdims=True)).T
    return np.stack([1 - 2 * (y * y + z * z), 2 * (x * y + z * w), 2 * (x * z - y * w),
                     2 * (x * y - z * w), 1 - 2 * (x * x + z * z), 2 * (y * z + x * w),
                     2 * (x * z + y * w), 2 * (y * z - x * w), 1 - 2 * (x * x + y * y)], -1).reshape(-1, 3, 3)


def pose(model, values):
    """The place (three axes and a position) of each bone in each frame."""
    count, places = len(values['bone_pelvis.pos']), {}

    def place(name):
        if name in places:
            return places[name]
        bone, local = name.rsplit('.', 1)[0], np.tile(model[name]['transform']['local'].astype(float), (count, 1, 1))
        if bone + '.quat' in values:
            local[:, :3] = turns(values[bone + '.quat'])
        if bone + '.rotz' in values:
            angle = np.resize(values[bone + '.rotz'][:, 0] * FULL_TURN, count)
            local[:, :3] = turns(np.stack([0 * angle, 0 * angle, np.sin(angle / 2), np.cos(angle / 2)], 1))
        if bone + '.pos' in values:
            local[:, 3] = values[bone + '.pos']
        parent = model[name]['transform']['parent']
        if parent.startswith('bone_'):
            local = local @ place(parent)[:, :3] + np.pad(place(parent)[:, 3:], ((0, 0), (3, 0), (0, 0)))
        places[name] = local
        return local

    for name in model:
        if name.startswith('bone_'):
            place(name)
    # Their feet are drawn below the floor.
    ankles = np.minimum(places['bone_L-ankle.mesh'][:, 3, 2], places['bone_R-ankle.mesh'][:, 3, 2])
    shift = [*places['bone_pelvis.mesh'][:, 3, :2].mean(0), ankles.min() - model['bone_L-ankle.mesh']['transform']['world'][3, 2]]
    for local in places.values():
        local[:, 3] -= shift
    return places


def loop(places, beat):
    """The frames of the two beats that end most like they start."""
    length = 2 * beat
    joints = np.concatenate([p[:, 3] for p in places.values()], 1)
    first = min(range(int(len(joints) - length)),
                key=lambda f: np.abs(joints[f] - joints[round(f + length)]).sum()
                + np.abs(joints[f + 1] - joints[f] - joints[min(round(f + length) + 1, len(joints) - 1)] + joints[round(f + length)]).sum())
    return np.round(first + length * np.arange(STEPS) / STEPS).astype(int)


def person(model, clip, shown, folder, name, save=lambda texture, path: save_png(png_texture(texture), path)):
    """A cell of the sheet; shown tells which of the model's meshes to draw."""
    values, beat = clip
    places = pose(model, values)
    frames = loop(places, beat)
    points, triangles, uvs, parts, looks = [], [], [], [], []
    for key, mesh in model.items():
        if mesh['type'] != 'Mesh' or mesh['material'] not in model or not len(mesh['faces']):
            continue
        if not shown(key, mesh):
            continue
        vertices, posed = mesh['vertices'], 0
        solid = np.pad(vertices[:, :3], ((0, 0), (0, 1)), constant_values=1)
        bones = mesh.get('bones')
        if bones:
            for slot, (bone, bind) in enumerate(bones):
                bound = solid @ bind.astype(float)
                moved = np.einsum('vi,fij->fvj', bound, places[bone][frames, :3]) + places[bone][frames, 3][:, None]
                posed = posed + moved * vertices[:, 6 + slot, None]
        else:
            bone = mesh['transform']['parent']
            bound = solid @ mesh['transform']['local'].astype(float)
            posed = np.einsum('vi,fij->fvj', bound, places[bone][frames, :3]) + places[bone][frames, 3][:, None]
        look = model[mesh['material']]
        path = os.path.join(folder, f'{name}_{look["texture"]}.png')
        if not os.path.exists(path):
            save(model[look['texture']], path)
        see_through = bool(look['cut'] or look['blend'] == 3)
        if (path, see_through) not in looks:
            looks.append((path, see_through))
        triangles.append(mesh['faces'] + sum(len(u) for u in uvs))
        parts.append(np.full(len(mesh['faces']), looks.index((path, see_through))))
        uvs.append(vertices[:, 10:12])
        points.append(posed * METRES * [-1, -1, 1])  # to face -y
    return np.concatenate(points, 1), np.concatenate(triangles), np.concatenate(uvs), np.concatenate(parts), looks


def main(folder, venue, output):
    archive = Archive(folder)
    scene = archive.scene(f'world/{venue}/gen/{venue}_chars.milo_xbox')
    names = sorted({name for o in scene.values() if o['type'] == 'WorldCrowd' for name in o['people']})
    names = (names * 2)[:8]
    print(venue, names)
    clips = {sex: {name.split('_', 1)[1]: data for _, name, data in archive.objects(f'char/crowd/anims/gen/{file}_main.milo_xbox')
                   if name.startswith(sex)} for sex, file in (('male01', 'male1'), ('female01', 'female'))}
    with tempfile.TemporaryDirectory() as temporary:
        cells, women, men = [], iter(WOMEN), iter(MEN)
        for name in names:
            female = 'female' in name
            clip, *hands = next(women if female else men)
            model = archive.scene(f'char/crowd/ng/gen/{name}.milo_xbox')
            hands = [f'hand_{side}-{hand}.mesh' for side, hand in zip('LR', hands)]
            shown = lambda key, mesh: key in hands if key.startswith('hand_') else mesh['showing']
            cells.append(person(model, read_clip(clips['female01' if female else 'male01'][clip]), shown, temporary, name))
        draw(cells, output)


if __name__ == '__main__':
    main(*sys.argv[sys.argv.index('--') + 1:])
