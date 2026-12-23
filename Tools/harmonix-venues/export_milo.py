"""Exports a Guitar Hero 2 (Xbox 360) venue for NeversoftVenueImporter, in the format of neversoft-venues/export_zone.py.

Run with Blender's Python, which is only used to turn DDS textures into PNG:
  blender -b --factory-startup -P export_milo.py -- <folder with main.hdr> <venue, e.g. small1> <output folder>
      <crowd .png from render_milo_crowd.py>

Coordinates are converted to Unity's (left-handed, metres) with the band around the origin, facing +z. The game lights
its venues per pixel; that light is worked out here for each vertex, on top of the baked light in the vertex colours.
"""
import json
import math
import os
import re
import shutil
import struct
import sys
import zlib

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, '..', 'neversoft-venues')]
from export_zone import CROWD_TILES, save_png, subject
from milo import Archive

METRES = 0.0254
HEADROOM = 2  # the light is stored divided by this, as vertex colours end at 1
LONGEST_EDGE = 40  # inches; longer ones are split where lamps shine on them
SOURCE, ADD, ALPHA, ALPHA_ADD = 1, 2, 3, 4
BILLBOARDS = (5, 6, 7, 8)  # transform constraints that turn a mesh to the camera
MEMBERS = dict(Guitarist='guitarist0', Bassist='bassist', Drummer='drummer', Vocalist='singer')
CROWD_CELL = 2.5, 0.15  # metres: height of a sprite, part of it below the feet
CARD = 95 * 0.0254  # height of the game's own pictures of people, whose middles are stored
CROWDS = dict(theatre=['crowd'], stone=['crowd', 'crowd_left', 'crowd_right', 'crowd_hill', 'crowd_center'])


NOT_DRAWN = re.compile('spark_glow')  # what the game only shows with its fireworks
OTHER_SHOTS = re.compile('lighter|lose|win|intro|encore|explode|drummer', re.I)  # for moments that YARG does not have
HEIGHTS = {'': 0, 'bone_spine1.mesh': 1.1, 'bone_spine2.mesh': 1.2, 'bone_spine3.mesh': 1.35, 'bone_neck.mesh': 1.5,
           'bone_head.mesh': 1.6}  # of a target above the floor


def drawn(scene):
    """Every visible mesh with the environment (lamps) it is drawn in; an environment stays until the next one."""
    children = {c for o in scene.values() if o['type'] == 'Group' for c in o['children']}
    environment, seen = None, set()

    def visit(name):
        nonlocal environment
        o = scene.get(name)
        if o is None or not o.get('showing', 1) or name in seen or NOT_DRAWN.match(name):
            return
        seen.add(name)
        if o['type'] == 'Environ':
            environment = o
        elif o['type'] == 'Group':
            before = environment
            environment = scene.get(o['environment'], environment)
            for child in o['children']:
                yield from visit(child)
            environment = before
        elif o['type'] == 'Mesh':
            yield name, o, environment

    roots = [n for n, o in scene.items() if n not in children and o['type'] in ('Group', 'Mesh')]
    for name in sorted(roots, key=lambda n: scene[n]['order']):
        yield from visit(name)


def split_edges(vertices, faces):
    while len(vertices) < 20000:
        p = vertices[faces, :3]
        if np.linalg.norm(p - np.roll(p, 1, 1), axis=2).max() <= LONGEST_EDGE:
            break
        edges = np.sort(np.stack([faces, np.roll(faces, -1, 1)], 2).reshape(-1, 2), 1)
        edges, index = np.unique(edges, axis=0, return_inverse=True)
        middle = len(vertices) + index.reshape(-1, 3)
        vertices = np.concatenate([vertices, vertices[edges].mean(1)])
        (a, b, c), (ab, bc, ca) = faces.T, middle.T
        faces = np.concatenate([np.stack(t, 1) for t in ((a, ab, ca), (ab, b, bc), (ca, bc, c), (ab, bc, ca))])
    return vertices, faces


def lamp_light(scene, environment, position, normal):
    light = np.zeros((len(position), 3))
    for name in environment['lights'] if environment else []:
        lamp = scene.get(name)
        if lamp is None:
            continue
        world = lamp['transform']['world']
        if lamp['kind'] == 1:  # directional
            amount = np.maximum(0, normal @ -world[1])
        else:
            towards = world[3] - position
            distance = np.linalg.norm(towards, axis=1)
            amount = (np.maximum(0, (normal * towards).sum(1) / np.maximum(distance, 1e-3))
                      * np.maximum(0, 1 - distance / max(lamp['range'], 1)))
        light += amount[:, None] * np.nan_to_num(lamp['color'])
    return light


def png_texture(texture):
    """A texture as save_png wants it."""
    data = np.frombuffer(texture['data'], '>u2').astype('<u2').tobytes()
    return dict(width=texture['width'], height=texture['height'], dxt=5 if texture['encoding'] == 0x18 else 1, data=data)


def save_picture(image, path, fade=1):
    image[..., 3] = np.rint((image[..., 3] / 255) ** fade * 255)
    height, width = image.shape[:2]
    chunk = lambda kind, data: struct.pack('>I', len(data)) + kind + data + struct.pack('>I', zlib.crc32(kind + data))
    rows = np.concatenate([np.zeros((height, 1), np.uint8), image.reshape(height, -1)], 1).tobytes()
    with open(path, 'wb') as f:
        f.write(b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>2I5B', width, height, 8, 6, 0, 0, 0))
                + chunk(b'IDAT', zlib.compress(rows)) + chunk(b'IEND', b''))


FAINT = '_faint'  # ends the names of textures whose opacity is lowered
FADE = 'fade'  # a white texture, clear on the left and solid on the right, for the opacity of vertices


class Venue:
    brightest = HEADROOM

    def __init__(self, archive, name, out):
        path = f'world/{name}/ng/gen/{name}_'
        self.scenes = dict(g=archive.scene(path + 'geom.milo_xbox'), l=archive.scene(path + 'lighting.milo_xbox'))
        self.people = archive.scene(f'world/{name}/gen/{name}_chars.milo_xbox')
        self.world = archive.scene(f'world/{name}/gen/{name}.milo_xbox')
        self.name, self.out = name, out
        self.materials, self.used, self.meshes, self.blob, self.textures = [], {}, [], bytearray(), {}
        self.beams = []
        self.starts = {}
        for role, member in MEMBERS.items():
            waypoint = next(o for n, o in self.people.items()
                            if o['type'] == 'Waypoint' and n in (f'start_{member}.way', f'{member}_start.way')
                            or member == 'guitarist0' and name == 'arena' and n == 'walk_right.way')
            self.starts[role] = waypoint['transform']['world'][3]
        self.origin = np.mean(list(self.starts.values()), 0)
        self.origin[2] = np.median([p[2] for p in self.starts.values()])

    def drawn(self, scene):
        return drawn(scene)

    def crowds(self):
        return [o for n, o in self.people.items() if o['type'] == 'WorldCrowd' and (self.name not in CROWDS or n in CROWDS[self.name])]

    def lamps(self):
        """The lights on the band."""
        return [self.people[n] for n in self.people.get('band.env', {}).get('lights', []) if n in self.people]

    def save_texture(self, texture, path, fade):
        save_png(png_texture(texture), path, fade=fade)

    def place(self, points):
        return ((points - self.origin) * [-1, -1, 1] * METRES)[..., [0, 2, 1]]

    def turn(self, vectors):
        return (vectors * [-1, -1, 1])[..., [0, 2, 1]]

    def texture(self, key, name):
        t = self.scenes[key].get(name)
        if not name or t is None or 'data' not in t or t['encoding'] == 0x20:
            return '', None
        file = key + '_' + re.sub(r'\W', '_', name.rsplit('.', 1)[0])
        self.textures[file] = t
        return file, t

    @staticmethod
    def see_through(texture):
        return texture['encoding'] == 0x18

    @staticmethod
    def has_solid_parts(texture):
        return np.frombuffer(png_texture(texture)['data'], np.uint8).reshape(-1, 16)[:, :2].max() > 234  # DXT5's ends of the opacity

    def material(self, key, name, billboard, fades):
        used = key, name, billboard, fades
        if used in self.used:
            return self.used[used]
        m = self.scenes[key][name]
        base, texture = self.texture(key, m['texture'])
        see_through = texture is not None and self.see_through(texture)
        faint = self.faint(m, see_through)
        if faint and see_through:
            base += FAINT
            self.textures[base] = texture
        blend = {SOURCE: 0, 0: 0, ADD: 1, ALPHA_ADD: 1}.get(m['blend'], 3)
        cutoff = 0
        if blend == 3 and m['depth'] == 1 and m['color'][3] > 0.99 and (not see_through or self.has_solid_parts(texture)):
            # Also writes depth: solid, or with holes.
            blend, cutoff = 0, 0.4 if see_through else 0
        if m['cut'] and see_through and not blend:
            cutoff = 0.4
        fades = fades and blend > 0
        glow = (2 if m['double'] else 1) ** 2.2 * HEADROOM ** 2.2 - 1
        self.used[used] = len(self.materials)
        self.materials.append(dict(
            name=f'{key}_{name}', lit=bool(m['lit']) and (blend == 0 or blend == 3 and base != ''),  # no glows and shadows
            billboard=int(billboard), sky=False, baseMap=base, lightMap='',
            multiply=fades, layers=int(fades), layerMap=FADE if fades else '', layerMask='', layerMap2='', layerMask2='',
            color=[1, 1, 1, m['color'][3] ** (2.2 if faint else 1)], layerColor=[1] * 4, layerColor2=[1] * 4,
            cutoff=cutoff, blend=blend, order=0, glow=glow, doubleSided=not m['cull'], tiles=[1, 1, 0, 0], scroll=[0] * 4))
        return self.used[used]

    @staticmethod
    def faint(m, see_through):
        """Whether it is glow or fog. The game adds those up in gamma space, where they are weaker than in linear light."""
        return m['blend'] in (ADD, ALPHA_ADD) or see_through and m['depth'] == 2 and m['color'][3] < 0.99

    def add_mesh(self, name, material, position, normal, colour, uv, triangles):
        self.meshes.append(dict(name=name, material=material, offset=len(self.blob), vertexCount=len(position),
                                indexCount=int(triangles.size)))
        floats = lambda a: np.ascontiguousarray(a, '<f4').view(np.uint8).reshape(len(position), -1)
        fade = np.clip(colour[:, 3:], 0.01, 0.99) * [1, 0] + [0, 0.5]
        colour = np.rint(np.clip(colour, 0, 1) * 255).astype(np.uint8)
        self.blob += np.concatenate([floats(np.concatenate([position, normal], 1)), colour,
                                     floats(np.concatenate([uv, 0 * uv, fade] + [0 * uv] * 3, 1))], 1).tobytes()
        self.blob += triangles.astype('<i4').tobytes()

    def add(self, key, name, mesh, environment, world=None):
        scene = self.scenes[key]
        source = mesh if len(mesh['vertices']) else scene.get(mesh['geometry'], mesh)
        vertices, faces = source['vertices'].astype(float), source['faces']
        if mesh['material'] not in scene or not len(faces):
            return
        world = mesh['transform']['world'] if world is None else world
        billboard = mesh['transform']['constraint'] in BILLBOARDS
        material = mesh['material']
        lamps = environment and environment['lights'] and scene[material]['lit']
        if lamps and not billboard:
            vertices, faces = split_edges(vertices, faces)
        while material in scene:
            m = scene[material]
            texture = scene.get(m['texture'], {})
            # Things that the game only shows at times, and those that show a film.
            if m['blend'] not in (0, SOURCE) and m['color'][3] < 0.01 or m['blend'] in (ADD, ALPHA_ADD) and 'data' not in texture:
                material = m['next']
                continue
            position = vertices[:, :3] @ world[:3] + world[3]
            normal = vertices[:, 3:6] @ np.linalg.pinv(world[:3]).T
            normal /= np.maximum(np.linalg.norm(normal, axis=1, keepdims=True), 1e-6)
            colour = np.ones((len(vertices), 4))
            if m['prelit']:
                colour = vertices[:, 6:10].copy()
            elif m['lit'] and environment:
                colour[:, :3] = environment['ambient']
            light = lamp_light(scene, environment, position, normal) if m['lit'] else 0
            # The colours of a prelit mesh take the place of its material's, which then only counts for the lamps.
            tint = np.array(m['color'][:3])
            colour[:, :3] = np.clip(colour[:, :3] * (1 if m['prelit'] else tint) + light * tint, 0, self.brightest) / HEADROOM
            if self.faint(m, 'data' in texture and self.see_through(texture)):
                colour[:, 3] **= 2.2
            index = self.material(key, material, billboard, bool(colour[:, 3].min() < 0.99))
            uv = vertices[:, 10:12]
            if m['uv_from'] == 1:
                uv = uv @ m['uv_matrix'][:2, :2] + m['uv_matrix'][3, :2]
            a, b, c = (position[faces[:, i]] for i in range(3))
            backwards = (np.cross(b - a, c - a) * normal[faces].sum(1)).sum(1) < 0
            # The other way round than here, as place() mirrors the triangles.
            triangles = np.where(backwards[:, None], faces, faces[:, ::-1])
            position = self.place(position)
            if billboard:
                middle = np.tile(self.place(world[3]), (len(vertices), 1))
                size = np.linalg.norm(world[:3], axis=1)
                flat = vertices[:, :3] * size * METRES
                across = flat[:, 0] if np.ptp(flat[:, 0]) > np.ptp(flat[:, 1]) else flat[:, 1]
                position, normal = middle + np.stack([across, flat[:, 2], 0 * across], 1), middle
            else:
                normal = self.turn(normal)
            self.add_mesh(name, index, position, normal, colour, uv, triangles)
            material = m['next']

    def add_crowd(self):
        material = len(self.materials)
        self.materials.append(dict(
            name='crowd', lit=True, billboard=2, sky=False, baseMap='crowd', lightMap='', multiply=False, layers=0,
            layerMap='', layerMask='', layerMap2='', layerMask2='', color=[1] * 4, layerColor=[1] * 4, layerColor2=[1] * 4,
            cutoff=0.39, blend=0, order=0, glow=0, doubleSided=False, tiles=CROWD_TILES, scroll=[0] * 4))
        corners = np.array([[0, 0], [0, 1], [1, 1], [1, 0]], float)
        height, feet = CROWD_CELL
        quads = []
        for crowd in self.crowds():
            order = sorted(set(crowd['people']))
            for person, places in zip(crowd['people'], crowd['places']):
                for middle in self.place(places[:, 3].astype(float)) + [0, height / 2 - feet - CARD / 2, 0]:
                    position = middle + np.stack([height * (0.25 - corners[:, 0] / 2), height * (0.5 - corners[:, 1]), 0 * corners[:, 0]], 1)
                    cell = order.index(person) + (len(order) * (len(quads) % 2) if len(order) <= 4 else 0)
                    colour = np.where(corners[:, 1:] > 0, [0.12, 0.12, 0.12, 1], [0.5, 0.5, 0.5, 1])
                    quads.append((position, np.tile(middle, (4, 1)), colour, (corners + [cell % 4, cell // 4]) / [4, 2]))
        first = np.arange(0, 4 * len(quads), 4)[:, None]
        triangles = np.concatenate([first + [0, 1, 2], first + [0, 2, 3]])
        self.add_mesh('crowd', material, *(np.concatenate(q) for q in zip(*quads)), triangles)
        return len(quads)

    def shots(self, markers):
        """The game's camera shots that are not fixed to a performer, as in export_zone.py."""
        shots = []
        for name, shot in self.world.items():
            if shot['type'] != 'CamShot' or OTHER_SHOTS.search(name) or any(any(k['parent']) for k in shot['keys']):
                continue
            keys, time, target = [], 0, ''
            for k in shot['keys']:
                (person, bone), *_ = k['targets'] or [('', '')]
                target = next((role for role, member in MEMBERS.items() if member == person), '')
                key = dict(position=self.place(k['place'][3]).tolist(), forward=self.turn(k['place'][1]).tolist(),
                           up=self.turn(k['place'][2]).tolist(), fov=math.degrees(k['fov']), height=HEIGHTS.get(bone, 1.2), offset=k['offset'])
                keys.append(dict(key, time=time))
                hold, move = (min(k[part] / 30, 10) for part in ('hold', 'move'))
                if hold and k is not shot['keys'][-1]:
                    keys.append(dict(key, time=time + hold))
                time += hold + move
            if keys:
                shots.append(dict(name=name, target=target, subject=subject(target, markers, keys[0]), keys=keys))
        return shots

    def export(self, crowd_image):
        os.makedirs(os.path.join(self.out, 'textures'), exist_ok=True)
        scene = self.scenes['l']
        spots = [o for o in scene.values() if o['type'] == 'Spotlight' and o['showing']]
        cans = {o['can'] for o in spots}
        for key, meshes in self.scenes.items():
            for name, mesh, environment in self.drawn(meshes):
                if name not in cans:
                    self.add(key, name, mesh, environment)

        rooms = {key: next((o for o in s.values() if o['type'] == 'Environ'), None) for key, s in self.scenes.items()}
        for spot in spots:
            world = spot['transform']['world']
            can = scene.get(spot['can']) or self.scenes['g'].get(spot['can'])
            if can:
                key = 'l' if can['material'] in scene else 'g'
                self.add(key, spot['can'], can, rooms[key], world)
            if not spot['length']:
                continue
            direction = world[1] / np.linalg.norm(world[1])
            self.beams.append(dict(position=self.place(world[3] + direction * spot['lens']).tolist(),
                              direction=(self.turn(direction) * spot['length'] * METRES).tolist(),
                              radius=spot['top_radius'] * METRES, endRadius=spot['bottom_radius'] * METRES))
        people = self.add_crowd()

        lights = []
        for lamp in self.lamps():
            world = lamp['transform']['world']
            where = world[3] if lamp['kind'] != 1 else self.origin - world[1] * 250
            colour = np.nan_to_num(lamp['color'])
            lights.append(dict(position=self.place(where).tolist(), color=(colour / max(colour.max(), 1e-3)).tolist() + [1],
                               intensity=float(colour.max())))
        for name, texture in self.textures.items():
            self.save_texture(texture, os.path.join(self.out, 'textures', name + '.png'), 2.2 if name.endswith(FAINT) else 1)
        save_picture(np.stack([np.full((4, 256), 255)] * 3 + [np.tile(np.arange(256), (4, 1))], 2).astype(np.uint8),
                     os.path.join(self.out, 'textures', FADE + '.png'))
        shutil.copyfile(crowd_image, os.path.join(self.out, 'textures', 'crowd.png'))
        with open(os.path.join(self.out, 'meshes.bytes'), 'wb') as f:
            f.write(self.blob)
        markers = [dict(name=f'Z_{self.name}_TRG_Waypoint_{role}_Start', position=self.place(p).tolist())
                   for role, p in self.starts.items()]
        shots = self.shots(markers)
        with open(os.path.join(self.out, 'venue.json'), 'w') as f:
            json.dump(dict(materials=self.materials, meshes=self.meshes, markers=markers, lights=lights, beams=self.beams,
                           shots=shots), f, indent=1)
        print(f'{self.name}: {len(self.meshes)} meshes, {len(self.materials)} materials, {len(lights)} lights, '
              f'{len(self.beams)} beams, {len(shots)} shots, {people} people')


def main(folder, venue, out, crowd_image):
    Venue(Archive(folder), venue, out).export(crowd_image)


if __name__ == '__main__':
    main(*sys.argv[sys.argv.index('--') + 1:])
