"""Makes faces.json, the shapes that the game's FaceAnimator moves the faces of converted characters with.

Run with Blender, like the crowd scripts:
  blender -b --factory-startup -P faces.py -- <content folder>/band/neversoft-faces.json <output folder>

The shapes have Rock Band's names, which are also those of the lip sync in a song. Rock Band's own characters get its own
shapes, a man's and a woman's. For those of Neversoft's games the same shapes were fitted to their bones by GXNova Launcher
(neversoft-faces.json, from its rb_poses.inc and rb_face.cpp, MIT License, see Assets/StreamingAssets/GXNova-License.txt).
"""
import json
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [os.path.join(HERE, '../rock-band-venues'), os.path.join(HERE, '../neversoft-venues')]
import milo
from ark import GAMES, Archive
from crowd_sheet import read_clip
from export_venue import METRES

MOUTH, CLOSES, BROWS, LIDS = range(4)
MOUTH_AMOUNT, LIDS_CLOSED = 1.12, 0.34  # GXNova Launcher's too: a fit is flatter than what it was made from
KINDS = dict(kMouth=MOUTH, kCloses=CLOSES, kBrows=BROWS, kLids=LIDS)
NEVERSOFT_BONES = '''Jaw Eye_L Eye_R Eyelid_Upper_L Eyelid_Upper_R Mouth_L Mouth_R Lip_Lower_Mid Lip_Upper_Mid Brow_L Brow_R Brow_Mid
Brow_Mid_L Brow_Mid_R Cheek_L Cheek_R Cheek_Upper_L Cheek_Upper_R Eyelid_Lower_L Eyelid_Lower_R Lip_Lower_Corner_L
Lip_Lower_Corner_R Lip_Lower_L Lip_Lower_R Lip_Upper_Corner_L Lip_Upper_Corner_R Lip_Upper_L Lip_Upper_R Nostrils Tongue'''.split()


def shape(name, kind, turns, moves, opening=0.0, closing=0.0):
    """
    In Unity's axes: the importer mirrors x. opening is how far apart it moves the lips, in metres, and closing how much of
    the way it moves the upper lids down.
    """
    turns, moves = np.asarray(turns, float) * (1, -1, -1), np.asarray(moves, float) * (-1, 1, 1)
    return dict(name=name, kind=kind, opening=round(float(opening), 5), closing=round(float(closing), 3), turns=turns.round(5).ravel().tolist(), moves=moves.round(5).ravel().tolist())


def neversoft(path, names):
    with open(path) as f:
        data = json.load(f)
    shapes = []
    for name in names:
        parts = [p for p in data['shapes'] if p[0] == name] or \
            [p for p in data['expressions'] if name.startswith('exp_') and p[0] in name]
        for kind in {p[3] for p in parts}:
            pose = sum(np.array(data['poses'][p[1]]) * p[2] for p in parts if p[3] == kind)
            if KINDS[kind] in (MOUTH, CLOSES): pose *= MOUTH_AMOUNT
            # The game's files have the inverse of each turn.
            shapes.append(shape(name, KINDS[kind], -pose[:, :3], pose[:, 3:],
                                pose[8, 3] - pose[7, 3], -pose[3, 2] / LIDS_CLOSED))
    return dict(name='neversoft', turnsInParent=True, bones=['Bone_' + b for b in NEVERSOFT_BONES], shapes=shapes)


def harmonix(name, file):
    directory = milo.load(Archive(GAMES['RB2']).read(file))
    clips = {n: read_clip(data)[1] for kind, n, data in directory.objects if kind == 'CharClipSamples'}
    bones = sorted({k.rsplit('.', 1)[0] for k in clips['Base']})
    axes = np.array([[-1, 0, 0], [0, 0, 1], [0, 1, 0]])  # the game's to those of the extracted models
    shapes, lid = [], bones.index('bone_L-lid')
    blink = axes @ clips['Blink']['bone_L-lid.quat'][-1][:3]
    for clip, values in clips.items():
        if clip == 'Base': continue
        turns, moves = np.zeros((len(bones), 3)), np.zeros((len(bones), 3))
        for i, bone in enumerate(bones):
            # Some take a while to get to the shape.
            if f'{bone}.quat' in values:
                q = values[f'{bone}.quat']
                q = q[np.abs(q[:, :3]).sum(1).argmax()]
                turns[i] = axes @ (q[:3] * np.sign(q[3] or 1))
            if f'{bone}.pos' in values:
                p = values[f'{bone}.pos']
                moves[i] = axes @ p[np.abs(p).sum(1).argmax()] * METRES
        # An expression can lose its mouth to a word and keep the rest.
        for kind in (MOUTH, BROWS, LIDS):
            part = np.array([(LIDS if 'lid' in b else BROWS if re.search('brow|forehead|crease', b) else MOUTH) == kind for b in bones])
            if clip.startswith('exp_'): own = part[:, None]
            elif kind == (LIDS if clip in ('Blink', 'Squint', 'Wide_eyed') else BROWS if clip.startswith('Brow') else MOUTH): own = 1
            else: continue
            shapes.append(shape(clip, kind, turns * own, moves * own, closing=(turns * own)[lid] @ blink / (blink @ blink)))
    return dict(name=name, turnsInParent=False, bones=bones, shapes=shapes)


def main(neversoft_faces, output):
    sets = [harmonix(f'harmonix_{sex}', f'char/{sex}/anim/gen/{sex}_viseme_head_1.milo_ps3') for sex in ('male', 'female')]
    names = sorted({s['name'] for group in sets for s in group['shapes']})
    sets.insert(0, neversoft(neversoft_faces, names))
    os.makedirs(output, exist_ok=True)
    with open(os.path.join(output, 'faces.json'), 'w') as f:
        json.dump(dict(sets=sets), f, separators=(',', ':'))
    for group in sets: print(group['name'], len(group['bones']), 'bones', len(group['shapes']), 'shapes')


if __name__ == '__main__':
    main(*sys.argv[sys.argv.index('--') + 1:])
