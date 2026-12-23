"""Exports a Guitar Hero 1 (PlayStation 2) venue for NeversoftVenueImporter, like export_milo.py does for Guitar Hero 2.

Run with Blender's Python:
  blender -b --factory-startup -P export_milo_gh1.py -- <folder with MAIN.HDR> <venue, e.g. basement> <output folder>
      <crowd .png from render_milo_crowd_gh1.py>

The game's scripts switch its lights between states; the export has the state of a chorus that goes well.
"""
import os
import re
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from export_milo import MEMBERS, Venue, save_picture, subject
from milo import Archive, picture, script

BAND = dict(Guitarist='walk_spot_01', Vocalist='stage_spot_01', Bassist='stage_spot_02', Drummer='stage_spot_03')
# What the game runs until the crowd is happy and the chorus starts.
MOMENTS = ['init', 'finish_loading', 'finish_load', 'intro_start', 'music_start', 'excitement_great', 'set_lights_great_chorus']
# The band's own things, which YARG has too, and helpers that the game hides.
NOT_DRAWN = re.compile(r'drum ?kit|drum kit|band_shadow|(stage|walk|floor|fire)_?spot_|crowd_limits|crowd_[a-f]\d|target|color_plane|floorspot', re.I)
DRUM_KIT = re.compile(r'drum_?head|drumshells|hardware|ride5')
BEAM = re.compile(r'light_(beam|stream|cone|spotlight|solo)|bigbeam|spot_beam', re.I)
OTHER_SHOTS = ('WIN', 'LOSE', 'INTRO', 'SINGER', 'TUTORIAL', 'FINAL')
CHEST, TICKS = 1.4, 960  # a performer's height that the camera looks at, in metres; parts of a second at 120 beats per minute


class OldVenue(Venue):
    brightest = 1  # as on the PlayStation 2

    def __init__(self, archive, name, out):
        self.name, self.out, self.archive = name, out, archive
        self.world, self.people = {}, {}
        scene = {}
        for part in (name, 'lighting', 'crowd', 'campaths'):
            path = f'venues/{name}/gen/{part}.rnd_ps2'
            if path in archive.files:
                scene.update(archive.scene(path))
        self.materials, self.used, self.meshes, self.blob, self.textures = [], {}, [], bytearray(), {}
        self.beams = []
        self.starts = {role: scene[spot + '.mesh']['transform']['world'][3] for role, spot in BAND.items()}
        self.origin = np.mean(list(self.starts.values()), 0)
        self.origin[2] = np.median([p[2] for p in self.starts.values()])
        self.light_up(scene)
        for key, o in list(scene.items()):
            if o['type'] == 'Mat':
                before = o
                for i, layer in enumerate(o['layers']):
                    if layer['texture'] and layer['uv_from'] < 2:  # no reflections
                        before['next'] = f'{key}#{i}'
                        scene[f'{key}#{i}'] = before = dict({**o, **layer}, next='', depth=2, cut=0)
        self.scenes = dict(g={k: o for k, o in scene.items() if o['type'] not in ('Mesh', 'View')
                              or not NOT_DRAWN.search(k) and not DRUM_KIT.match(o.get('material', ''))})
        self.scenes['l'] = {}
        self.all = scene

    def add(self, key, name, mesh, environment, world=None):
        """Lamps have pictures of their beams, in all the colours that they can have; these become one of YARG's beams."""
        points = mesh['vertices'][:, :3].astype(float)
        if not BEAM.search(name + ' ' + mesh['material']) or not len(points):
            return super().add(key, name, mesh, environment, world)
        world = mesh['transform']['world'] if world is None else world
        points = self.place(points @ world[:3] + world[3])
        along = np.linalg.svd(points - points.mean(0), full_matrices=False)[2][0]
        along *= -np.sign(along[1])  # downwards
        far = (points - points[(points @ along).argmin()]) @ along
        if far.max() < 1.2:  # a pool of light on the floor, or a lens
            return super().add(key, name, mesh, environment, world)
        ends = [points[far < 0.1 * far.max()], points[far > 0.9 * far.max()]]
        start, end = (e.mean(0) for e in ends)
        wide = [np.linalg.norm(np.ptp(e - np.outer(e @ along, along), axis=0)) / 2 for e in ends]
        if wide[0] > 0.8 * wide[1]:  # a rectangle, with a cone in its picture
            wide = [0.15 * wide[1], 0.8 * wide[1]]
        if all(np.linalg.norm(start - b['position']) > 0.5 or np.linalg.norm(end - start - b['direction']) > 1 for b in self.beams):
            self.beams.append(dict(position=start.tolist(), direction=(end - start).tolist(), radius=wide[0], endRadius=wide[1]))

    def light_up(self, scene):
        """Sets lights, materials and what is shown as the venue's script does, at the brightest time of that state."""
        commands = script(self.archive.read(f'venues/{self.name}/gen/{self.name}.dtb'))
        macros = {name[1:]: body for name, body in zip(commands, commands[1:]) if isinstance(name, str) and name[0] == '#'}
        blocks = {c[1]: c[2:] for c in commands if isinstance(c, list) and c[0] == 'func'}
        for c in commands:
            if isinstance(c, list) and c[:2] == ['arena', 'add_handlers']:
                blocks.update({h[0]: h[1:] for h in c[2:] if h[0] not in blocks})
        playing = {}

        def run(c):
            if isinstance(c, str) and c in macros:
                for part in macros[c]:
                    run(part)
            if not isinstance(c, list) or not c or c[0] in ('if', 'if_else', 'switch', 'delete'):
                return
            if c[0] == 'arena' and str(c[1]).startswith('switch_anim'):
                span = next((a for part in c[3:] for a in (macros.get(part, []) if isinstance(part, str) else [part])
                             if isinstance(a, list) and a[0] in ('loop', 'range')), None)
                if span and not isinstance(span[1], list):
                    playing[c[2].split('::')[-1]] = span[1:3]
            elif len(c) == 3 and c[1] == 'set_showing' and c[2] in ('TRUE', 'FALSE', 0, 1):
                scene.get(c[0].split('::')[-1], {})['showing'] = int(c[2] in ('TRUE', 1))
            elif c[0] in blocks:
                for part in blocks[c[0]]:
                    run(part)

        for moment in MOMENTS:
            for part in blocks.get(moment, []):
                run(part)

        def colours(share):
            out = {}

            def play(name, frame):
                o = scene.get(name, {})
                if len(o.get('colours', ())):
                    keys = o['colours'].astype(float)
                    out[o['target']] = np.array([np.interp(frame, keys[:, 4], keys[:, i]) for i in range(4)])
                for other in o.get('plays', []):
                    if other != name and other not in playing:
                        play(other, frame)
            for name, (first, last) in playing.items():
                play(name, first + (last - first) * share)
            return out

        best = max((colours(i / 16) for i in range(16)), key=lambda c: sum(v[:3].sum() * v[3] for v in c.values()))
        for name, colour in best.items():
            o = scene.get(name, {})
            if o.get('type') == 'Environ':
                o['ambient'] = colour[:3]
            elif o.get('type') == 'Mat':
                o['color'] = tuple(colour)
            elif o:
                o['color'] = colour[:3]

    def drawn(self, scene):
        """The game draws two trees; a thing's environment stays until the next one."""
        environment, seen = None, set()

        def visit(name):
            nonlocal environment
            o = scene.get(name)
            if o is None or not o.get('showing', 1) or name in seen:
                return
            seen.add(name)
            if o['type'] == 'Environ':
                environment = o
            elif o['type'] == 'Mesh':
                yield name, o, environment
            before = environment
            for child in o.get('children', []):
                yield from visit(child)
            environment = before
        for root in ('venue.view', 'smoke.view', 'lighting.view'):
            yield from visit(root)

    @staticmethod
    def see_through(texture):
        return picture(texture)[..., 3].min() < 250

    @staticmethod
    def has_solid_parts(texture):
        return picture(texture)[..., 3].max() > 234

    def save_texture(self, texture, path, fade):
        save_picture(picture(texture), path, fade)

    def crowds(self):
        """The game has five groups, but the sheet has eight people."""
        places = np.concatenate([o['places'] for o in self.all.values() if o['type'] == 'MultiMesh'])
        return [dict(people=list(range(8)), places=[places[i::8] for i in range(8)])]

    def lamps(self):
        lamps = [self.all[n] for n in self.all['stagechar.env']['lights'] if n in self.all]
        return [lamp for lamp in lamps if max(lamp['color']) > 0.02]

    def shots(self, markers):
        shots = []
        for group in script(self.archive.read(f'venues/{self.name}/gen/camera.dtb')):
            if group[0] != 'set' or group[1].split('.')[1].startswith(OTHER_SHOTS):
                continue
            for shot in group[2]:
                if shot[1] != 'switch_cam':
                    continue
                path, name = shot[2:4]
                s = {k[0]: k[1:] for k in shot[4:] if isinstance(k, list)}
                if '_np_' not in path or 0 in s.get('bad_walk_spots', [[]])[0] or path + '.tnm' not in self.all:
                    continue
                target = 'Guitarist' if '_t_' in path else 'Vocalist'
                still = not s['duration'][0] or not any(s['offset_in'] + s['singer_in'])
                track, keys = self.all[path + '.tnm']['places'], []
                length = 0 if still else s['duration'][0] / (1000 if 'real_time' in s else TICKS)
                for share in [1] if still else np.linspace(0, 1, 9):
                    between = lambda what, i=0: s[what + '_in'][i] * (1 - share) + s[what + '_out'][i] * share
                    frame = (s['start'][0] * (1 - share) + s['end'][0] * share) / 100 * track[-1, 3]
                    where = np.array([np.interp(frame, track[:, 3], track[:, i]) + between('offset', i) for i in range(3)])
                    towards = self.starts[target] - where
                    keys.append(dict(position=self.place(where).tolist(), forward=self.turn(towards / np.linalg.norm(towards)).tolist(),
                                     up=[0, 1, 0], fov=between('fov') if 'fov_in' in s and 'fov_out' in s else 45,
                                     height=CHEST if target == 'Guitarist' else 0, offset=[between('singer', 0), between('singer', 1)],
                                     time=length * share))
                shots.append(dict(name=name, target=target, subject=subject(target if target == 'Guitarist' else '', markers, keys[0]), keys=keys))
        return shots


if __name__ == '__main__':
    folder, venue, output, image = sys.argv[sys.argv.index('--') + 1:]
    OldVenue(Archive(folder), venue, output).export(image)
