"""Draws the crowd sprites of a Guitar Hero (PS3, 3 to Warriors of Rock, and Aerosmith on the Xbox 360) venue for export_zone.py.

Run with Blender:
  blender -b --factory-startup -P render_crowd.py -- <DATA/COMPRESSED/PS3/ZONES> <zone> <output .png>
      <DATA/COMPRESSED/PS3 of Guitar Hero 5>

The game draws the zone's 3D crowd characters into a texture of 4 x 2 people while playing; the one in the zones is a
placeholder. This makes the same texture for each of 16 steps of a loop, 8 across and 2 down, and again below that for
the people seen from behind. All the games' crowds share a skeleton, whose animations are taken from Guitar Hero 5.
The characters' arms end at the wrists, so simple hands are added.
"""
import math
import os
import struct
import sys
import tempfile

import bpy
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from export_zone import (TEX, TEX_DATA, crc, decompress, entries, is_guitar_hero_3, read_materials, read_meshes, read_textures,
                         read_triangles, save_png, scene_start, u16, u32)

CELL_W, CELL_H = 256, 512
CELL_METRES = 2.5  # height of a cell
FEET = 0.15  # metres below the feet
STEPS, STEPS_ACROSS = 16, 8

# Skin file names. The b and c ones wear other clothes.
PEOPLE = [f'crowd_{name}{clothes}' for name in ('ped_01', 'ped_02', 'ped_03', 'ped_04', 'pedf_1', 'pedf_2')
          for clothes in ('', 'b', 'c')] + [f'icecap_crowd_{name}' for name in ('m01', 'm02', 'm03', 'm04', 'f02')]
PEOPLE = [crc(name) for name in PEOPLE] + [0x6B27E5A6, 0xF22EB41C, 0x0580E78C, 0x9C89B636]  # Guitar Hero 3's hell and prison
SKIN_UVS = 0x777DB6D3

SKELETON, GUITAR_HERO_3_SKELETON = 0xCF40F9B9, 0xBB6E508C
FOREARMS, PALMS = ({9, 10}, {13, 14}), (10, 14)

# Person, animation, first frame and length of a part of it that loops (in 30ths of a second), hands. Fingers: how far
# each is stretched out, from the thumb.
OPEN, FIST, HORNS = (1, 1, 1, 1, 1), (0, 0.35, 0.35, 0.35, 0.35), (0, 1, 0.35, 0.35, 1)
CELLS = [
    (0, 0xFF6A02AE, 368, 46, FIST),  # one arm
    (4, 0x71B2B03B, 50, 51, OPEN),  # jumping, both arms up
    (2, 0x5C724782, 120, 50, OPEN),  # clapping
    (5, 0x35BA4665, 32, 46, HORNS),  # jumping, one arm up
    (3, 0x9AE24127, 90, 46, FIST),
    (1, 0x4A37BC9C, 72, 50, HORNS),
    (5, 0x3499042A, 114, 50, OPEN),  # waving
    (1, 0xCBB39B07, 2, 37, OPEN),  # clapping overhead
]


def rotations(q):
    """Matrices of an array of quaternions (x, y, z, w), which the games store inverted."""
    x, y, z, w = np.moveaxis(q * [-1, -1, -1, 1], -1, 0)
    return np.stack([1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w),
                     2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w),
                     2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], -1).reshape(*q.shape[:-1], 3, 3)


class Skeleton:
    """Guitar Hero 5's crowd animations, for its own skeleton or Guitar Hero 3's, whose bones have the same names."""

    def __init__(self, ps3, guitar_hero_3_zones=None):
        ske = next(d for k, n, d in entries(decompress(os.path.join(ps3, 'ZONES', 'GLOBAL.PAK.PS3')))
                   if k == crc('.ske') and n == SKELETON)
        self.animations = {n: d for k, n, d in entries(decompress(os.path.join(ps3, 'PAK', 'PERM_ANIMS.PAK.PS3')))
                           if k == crc('.ska')}
        count = 25
        numbers = lambda slot, size, kind='>f4': np.frombuffer(ske, kind, count * size, u32(ske, 4 * slot)).reshape(count, size)
        self.animated = names = numbers(4, 1, '>u4')[:, 0].tolist()
        if guitar_hero_3_zones:
            xbox = os.path.exists(os.path.join(guitar_hero_3_zones, 'global.pak.xen'))  # Aerosmith
            pak = b''.join(decompress(os.path.join(guitar_hero_3_zones, f'GLOBAL.{end}.{"xen" if xbox else "PS3"}')) for end in ('PAK', 'PAB'))
            ske = next(d for k, n, d in entries(pak) if k == crc('.ske') and n == GUITAR_HERO_3_SKELETON)
            count = u16(ske, 6)
            names = numbers(4, 1, '>u4')[:, 0].tolist()
        self.names = names
        self.parents = [names.index(p) if p in names else -1 for p in numbers(5, 1, '>u4')[:, 0].tolist()]
        self.inverse_rest = numbers(9, 16).reshape(count, 4, 4).transpose(0, 2, 1).astype(float)
        self.offsets, self.turns = numbers(10, 4)[:, :3].astype(float), numbers(11, 4).astype(float)

    def loop(self, name, first, length):
        """What each step of an animation does to points moved by each bone: matrices, by step and bone."""
        ska = self.animations[name]
        turn_keys, move_keys, turn_sizes, move_sizes = struct.unpack_from('>4I', ska, 0x78)
        frames = 2 * (first + length * np.arange(STEPS) / STEPS)  # keys are in 60ths
        turns = [np.tile(turn, (STEPS, 1)) for turn in self.turns]
        moves = [np.tile(offset, (STEPS, 1)) for offset in self.offsets]
        for i, name in enumerate(self.animated):
            bone = self.names.index(name)
            turn, move = turns[bone], moves[bone]
            size = u16(ska, turn_sizes + 2 * i)
            if size:
                keys = np.frombuffer(ska, '>i2', size // 8 * 4, turn_keys).reshape(-1, 4)
                xyz = keys[:, 1:] / 32768
                q = np.column_stack([xyz, np.sqrt(np.maximum(0, 1 - (xyz ** 2).sum(1)))])
                # The sign of w is not stored: it is the one closest to the key before.
                last = self.turns[bone]
                for j, key in enumerate(q):
                    q[j] = last = max((key, key * [1, 1, 1, -1]), key=lambda k: abs(k @ last))
                    if j and q[j] @ q[j - 1] < 0:
                        q[j] = last = -last
                turn = np.stack([np.interp(frames, keys[:, 0], c) for c in q.T], 1)
            turn_keys += size
            if u16(ska, turn_keys) == 0xDEAD:  # padding
                turn_keys += 8
            size = u16(ska, move_sizes + 2 * i)
            if size:
                keys = np.frombuffer(ska, '>f4', size // 16 * 4, move_keys).reshape(-1, 4)
                move = move + np.stack([np.interp(frames, keys[:, 0], c) for c in keys[:, 1:].T], 1)
            move_keys += size
            turns[bone], moves[bone] = turn, move
        world = np.zeros((STEPS, len(self.names), 4, 4))
        for bone, (parent, turn, move) in enumerate(zip(self.parents, turns, moves)):
            local = np.tile(np.eye(4), (STEPS, 1, 1))
            local[:, :3, :3] = rotations(turn / np.linalg.norm(turn, axis=1, keepdims=True))
            local[:, :3, 3] = move
            world[:, bone] = local if parent < 0 else world[:, parent] @ local
        return world @ self.inverse_rest


def read_person(files, vram, name):
    """Position, bone weights and UVs of each vertex; triangles; the part of each triangle; the texture of each part."""
    skin = files[crc('.skin'), name]
    uv_data = vram[SKIN_UVS, name] if vram else skin[scene_start(skin):]
    meshes = list(read_meshes(skin, not vram))
    parts, first = [], 0
    for m in meshes:
        count = m['vertex_count']
        if is_guitar_hero_3(skin):
            triangles = read_triangles(m, uv_data)
        else:
            triangles = np.frombuffer(skin, '>u2', m['index_count'], scene_start(skin) + m['indices']).astype(int).reshape(-1, 3)

        # Vertices are grouped by the (up to four) bones that move them.
        position, weights = np.zeros((count, 3)), np.zeros((count, 256))
        offset, found = scene_start(skin) + m['bones'], 0
        while found < count:
            n, bones, n2, tag = struct.unpack_from('>I4sII', skin, offset)
            offset += 16
            if (n2, tag) not in ((n, 0xFACEF000), (0xFACEF000, 0xFACEF001)):  # the second is Guitar Hero 3's
                continue
            for i in range(n):
                x, y, z, a, b = struct.unpack_from('>3f2H', skin, offset)
                v = u16(skin, offset + 28) if vram else found + i  # in order on the Xbox 360
                position[v] = x, y, z
                for bone, weight in zip(bones, (b / 65535, a / 65535, max(0, 1 - (a + b) / 65535))):
                    weights[v, bone] += weight
                offset += 32
            found += n

        # A colour comes first in most.
        start, size = (m['vertices'], m['vertex_bytes']) if m['vertex_bytes'] else (0, len(uv_data) // count * count)
        uvs = np.frombuffer(uv_data, np.uint8, size, start).reshape(count, -1)
        uvs = uvs[:, min(4, uvs.shape[1] - 4):][:, :4].copy().view('>f2').astype('f4')
        parts.append((position, weights, uvs, triangles + first, np.full(len(triangles), len(parts))))
        first += count
    textures = read_textures(files[TEX, name], *([vram[TEX_DATA, name]] if vram else []))
    slots = [read_materials(skin)[m['material']]['textures'] for m in meshes]
    # The normal map is second in Guitar Hero 3 and the games between World Tour and Guitar Hero 5, first in the others.
    diffuse = [s[0 if is_guitar_hero_3(skin) or u32(skin, 0x80) == 0 and len(s) == 4 else 1] for s in slots]
    if not vram:  # Xbox 360, whose normal maps have a format of their own
        diffuse = [next(t for t in s if t in textures and textures[t]['dxt'] != 6) for s in slots]
    return (*(np.concatenate(p) for p in zip(*parts)), [textures[d] for d in diffuse])


def add_hands(position, weights, uvs, triangles, parts, images, stretched, bone_of):
    """Puts a hand on each wrist, in the colour of the person's face."""
    # Skin: neither grey nor as red as hair can be. The face may be in any part.
    skins = []
    for part, path in enumerate(images):
        image = bpy.data.images.load(path)
        width, height = image.size
        texture = np.array(image.pixels).reshape(height, width, 4)[::-1]
        face = np.isin(np.arange(len(position)), triangles[parts == part])
        face = np.flatnonzero(face & (position[:, 1] > 1.55) & (position[:, 1] < 1.68) & (position[:, 2] > 0.05))
        colours = texture[(uvs[face, 1] * height).astype(int) % height, (uvs[face, 0] * width).astype(int) % width, :3]
        blue = colours[:, 2] / np.maximum(colours[:, 0], 0.01)
        skins.append((face, colours, (blue > 0.35) & (blue < 0.85) & (colours[:, 0] > 0.25)))
    skin_part = max(range(len(images)), key=lambda part: skins[part][2].sum())
    face, colours, usable = skins[skin_part]
    if not usable.any():
        usable[:] = True
    face, colours = face[usable], colours[usable]
    skin = uvs[face[np.abs(colours - np.median(colours, 0)).sum(1).argmin()]]

    for side, bones in enumerate(FOREARMS):
        up = np.array([-0.656 if side else 0.656, -0.755, 0])  # the arms hang straight
        thumb = np.array([up[1], -up[0], 0]) * (1 if side else -1)
        arm = position[weights[:, [bone_of[b] for b in bones]].sum(1) > 0.5]
        along = arm @ up
        wrist = arm[along > along.max() - 0.03].mean(0)
        # Metres towards the thumb and the fingertips: start, end, half width at each, half thickness.
        fingers = [((0, -0.03), (0, 0.09), 0.026, 0.038, 0.014)]
        for (start, end, start_width, end_width, thickness), stretch in zip(
                [((0.02, 0.02), (0.058, 0.078), 0.013, 0.009, 0.011)]
                + [((x, 0.08), (x * 1.25, tip), 0.0095, 0.007, 0.009)
                   for x, tip in ((0.028, 0.155), (0.0095, 0.168), (-0.0095, 0.16), (-0.027, 0.14))], stretched):
            fingers.append((start, tuple(a + (b - a) * stretch for a, b in zip(start, end)), start_width, end_width, thickness))
        for start, end, start_width, end_width, thickness in fingers:
            start, end = (wrist + thumb * p[0] + up * p[1] for p in (start, end))
            across = np.cross(up, (0, 0, 1))
            first, turns = len(position), np.arange(6) * math.pi / 3
            rings = [centre + np.outer(np.cos(turns), across) * w + np.outer(np.sin(turns), (0, 0, thickness))
                     for centre, w in ((start, start_width), (end, end_width))]
            position = np.concatenate([position, *rings])
            faces = [f for i in range(6) for j in [(i + 1) % 6] for f in ((i, j, j + 6), (i, j + 6, i + 6))]
            faces += [(6, 6 + i, 7 + i) for i in range(1, 5)]
            triangles = np.concatenate([triangles, np.array(faces) + first])
            parts = np.concatenate([parts, np.full(len(faces), skin_part)])
            bone = np.zeros((12, 256))
            bone[:, bone_of[PALMS[side]]] = 1
            weights = np.concatenate([weights, bone])
            uvs = np.concatenate([uvs, np.tile(skin, (12, 1))])
    return position, weights, uvs, triangles, parts


def main(zones, zone, output, guitar_hero_5):
    folder = os.path.join(zones, f'Z_{zone.upper()}')
    xbox = os.path.exists(folder + '.pak.xen')
    files = {(k, n): d for k, n, d in entries(decompress(folder + ('.pak.xen' if xbox else '.PAK.PS3')))}
    vram = {} if xbox else {(k, n): d for k, n, d in entries(decompress(folder + '_VRAM.PAK.PS3'))}
    # The first person of most zones has no data of its own there.
    names = [name for name in PEOPLE if (crc('.skin'), name) in files and (xbox or (SKIN_UVS, name) in vram)]
    print(f'{zone}: {len(names)} people')

    with tempfile.TemporaryDirectory() as folder:
        people = []
        for name in names:
            *data, textures = read_person(files, vram, name)
            images = []
            for i, texture in enumerate(textures):
                images.append(os.path.join(folder, f'{name:08x}_{i}.png'))
                save_png(texture, images[-1])
            people.append((data, images))

        older = is_guitar_hero_3(files[crc('.skin'), names[0]])
        skeleton = Skeleton(guitar_hero_5, zones if older else None)
        bone_of = [skeleton.names.index(name) for name in skeleton.animated]
        cells = []
        for person, animation, first, length, hands in CELLS:
            data, images = people[person % len(people)]
            position, weights, uvs, triangles, parts = add_hands(*data, images, hands, bone_of)
            points = np.concatenate([position, np.ones((len(position), 1))], 1)
            posed = [np.einsum('vb,bij,vj->vi', weights[:, :len(skeleton.names)], bones, points, optimize=True)[:, [0, 2, 1]] * [1, -1, 1]
                     for bones in skeleton.loop(animation, first, length)]
            # the parts after the body are hair with see-through ends
            cells.append((posed, triangles, uvs, parts, [(image, i > 0) for i, image in enumerate(images)]))
        draw(cells, output)


def draw(cells, output):
    """Draws the sheet. Each of the 8 cells: the points at each step (metres, z up, facing -y), triangles, UV of each
    point, the part of each triangle, and the image of each part with whether it is see-through."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    width = CELL_METRES * CELL_W / CELL_H
    made = {}
    for cell, (posed, triangles, uvs, parts, looks) in enumerate(cells):
        for look in looks:
            if look in made:
                continue
            path, see_through = look
            made[look] = material = bpy.data.materials.new('person')
            material.use_nodes = True
            nodes, links = material.node_tree.nodes, material.node_tree.links
            image = nodes.new('ShaderNodeTexImage')
            image.image = bpy.data.images.load(path)
            image.image.pack()
            shader = nodes['Principled BSDF']
            shader.inputs['Roughness'].default_value = 1
            links.new(image.outputs[0], shader.inputs['Base Color'])
            if see_through:
                links.new(image.outputs[1], shader.inputs['Alpha'])
        reach = np.concatenate(posed)[:, 0]
        middle = (reach.min() + reach.max()) / 2
        for step, points in enumerate(posed):
            mesh = bpy.data.meshes.new('person')
            centre = np.array([(step % STEPS_ACROSS * 4 + cell % 4 + 0.5) * width - middle, 0,
                               (3 - cell // 4 - step // STEPS_ACROSS * 2) * CELL_METRES + FEET])
            mesh.from_pydata((points + centre).tolist(), [], triangles.tolist())
            corners = uvs[triangles.ravel()].copy()
            corners[:, 1] = 1 - corners[:, 1]
            mesh.uv_layers.new().data.foreach_set('uv', corners.ravel())
            mesh.shade_smooth()
            for look in looks:
                mesh.materials.append(made[look])
            mesh.polygons.foreach_set('material_index', parts.astype('i4'))
            scene.collection.objects.link(bpy.data.objects.new('person', mesh))

    # They are lit from the stage in front of them, which leaves their backs dark with bright edges.
    scene.world = bpy.data.worlds.new('world')
    scene.world.use_nodes = True
    scene.world.node_tree.nodes['Background'].inputs[0].default_value = (0.1, 0.1, 0.1, 1)
    for energy, height, side in ((3.5, 50, 25), (2, 25, -50)):
        sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
        sun.data.energy = energy
        sun.data.use_shadow = False
        sun.rotation_euler = (math.radians(90 - height), 0, math.radians(side))
        scene.collection.objects.link(sun)

    camera = bpy.data.objects.new('camera', bpy.data.cameras.new('camera'))
    camera.data.type = 'ORTHO'
    camera.data.ortho_scale = STEPS_ACROSS * 4 * width
    scene.collection.objects.link(camera)
    scene.camera = camera
    scene.render.engine = 'BLENDER_EEVEE'
    scene.eevee.taa_render_samples = 16
    scene.render.film_transparent = True
    rows = STEPS // STEPS_ACROSS * 2
    scene.render.resolution_x, scene.render.resolution_y = CELL_W * 4 * STEPS_ACROSS, CELL_H * rows
    scene.view_settings.view_transform = 'Standard'
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGBA'
    views = []
    with tempfile.TemporaryDirectory() as folder:
        for back in (False, True):
            camera.location = (STEPS_ACROSS * 2 * width, 10 if back else -10, rows / 2 * CELL_METRES)
            camera.rotation_euler = (math.pi / 2, 0, math.pi if back else 0)
            scene.render.filepath = os.path.join(folder, f'{back}.png')
            bpy.ops.render.render(write_still=True)
            image = bpy.data.images.load(scene.render.filepath)
            pixels = np.array(image.pixels, 'f4').reshape(CELL_H * rows, -1, CELL_W, 4)
            views.append(pixels[:, ::-1] if back else pixels)  # from behind, the cells are in reverse
    sheet = np.concatenate(views[::-1])
    image = bpy.data.images.new('sheet', sheet.shape[1] * CELL_W, sheet.shape[0], alpha=True)
    image.pixels.foreach_set(sheet.ravel())
    image.file_format = 'PNG'
    image.save(filepath=output)


if __name__ == '__main__':
    main(*sys.argv[sys.argv.index('--') + 1:])
