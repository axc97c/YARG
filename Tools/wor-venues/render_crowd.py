"""Draws the crowd sprites of the Guitar Hero: Warriors of Rock venues for export_zone.py.

Run with Blender:
  blender -b --factory-startup -P render_crowd.py -- <DATA/COMPRESSED/PS3/ZONES> <output .png>

The game draws its six 3D crowd characters into a texture of 4 x 2 people while playing; the one in the zones is a
placeholder. This makes the same texture, 4 times across (steps of an arm-pumping loop) and twice down (top: seen from
the front, bottom: from behind). The characters come without their skeleton, so the arms are posed from joint
positions measured on the models. They also end at the wrists, so simple hands are added.
"""
import math
import os
import struct
import sys
import tempfile

import bpy
import numpy as np
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from export_zone import SCN_DATA, TEX, TEX_DATA, crc, decompress, entries, read_materials, read_textures, save_png, u16, u32

CELL_W, CELL_H = 256, 512
CELL_METRES = 2.5  # height of a cell
FEET = 0.15  # metres below the feet
STEPS = 4

# Skin file names. All six are in every venue zone.
PEOPLE = [0x4F766048, 0x87DEDCE3, 0x9EC5EDA2, 0xD1847B65, 0x625BB416, 0x4976E7D5]
SKIN_UVS = 0x777DB6D3

# Left side (+x); the right side mirrors it. Fraction of the shoulder's turn each upper arm bone takes.
SHOULDER, ELBOW = Vector((0.17, 1.44, -0.03)), Vector((0.37, 1.21, -0.03))
UPPER = [{7: 0.2, 21: 0.75, 23: 1, 8: 1}, {11: 0.2, 22: 0.75, 24: 1, 12: 1}]
FOREARM = [{9, 10}, {13, 14}]

# Person, then for each arm (up angle of the upper arm, bend of the elbow) at the bottom and top of the pump; the
# angles are in degrees above horizontal. None leaves the arm hanging. Last: where in the loop the person starts.
DOWN = (-62, 0), (-62, 0)
CELLS = [
    (0, ((20, 75), (62, 20)), DOWN, 0),
    (4, ((35, 60), (70, 15)), ((35, 60), (70, 15)), 1),
    (2, ((25, 80), (55, 40)), ((25, 80), (55, 40)), 2),
    (5, DOWN, ((25, 70), (68, 15)), 3),
    (3, ((40, 45), (66, 15)), ((40, 45), (66, 15)), 3),
    (1, DOWN, ((15, 80), (60, 25)), 1),
    (5, ((40, 70), (60, 45)), ((40, 70), (60, 45)), 0),
    (1, ((30, 65), (70, 10)), ((30, 65), (70, 10)), 2),
]


def read_person(files, vram, name):
    skin = files[crc('.skin'), name]
    scene = (0x80 + u32(skin, 0x84) + 127) & ~127
    mesh = scene + u32(skin, scene + 0x80)
    count, index_count = u16(skin, mesh + 0x62), u16(skin, mesh + 0x60)
    triangles = np.frombuffer(skin, '>u2', index_count, scene + u32(skin, mesh + 0x30)).astype(int).reshape(-1, 3)

    # Vertices are grouped by the (up to four) bones that move them.
    position, weights = np.zeros((count, 3)), np.zeros((count, 256))
    offset, found = scene + u32(skin, mesh + 0x70), 0
    while found < count:
        n, bones, n2, tag = struct.unpack_from('>I4sII', skin, offset)
        offset += 16
        if tag != 0xFACEF000 or n != n2:
            continue
        for _ in range(n):
            x, y, z, a, b = struct.unpack_from('>3f2H', skin, offset)
            v = u16(skin, offset + 28)
            position[v] = x, y, z
            for bone, weight in zip(bones, (b / 65535, a / 65535, max(0, 1 - (a + b) / 65535))):
                weights[v, bone] += weight
            offset += 32
        found += n

    uvs = np.frombuffer(vram[SKIN_UVS, name], np.uint8).reshape(count, -1)[:, -4:].copy().view('>f2').astype('f4')
    diffuse = next(iter(read_materials(skin).values()))['textures'][1]
    return position, weights, uvs, triangles, read_textures(files[TEX, name], vram[TEX_DATA, name])[diffuse]


def add_hands(position, weights, uvs, triangles, image):
    """Puts an open hand on each wrist, in the colour of the person's face."""
    width, height = image.size
    texture = np.array(image.pixels).reshape(height, width, 4)[::-1]
    face = np.flatnonzero((position[:, 1] > 1.55) & (position[:, 1] < 1.68) & (position[:, 2] > 0.05))
    colours = texture[(uvs[face, 1] * height).astype(int) % height, (uvs[face, 0] * width).astype(int) % width, :3]
    skin = uvs[face[np.abs(colours - np.median(colours, 0)).sum(1).argmin()]]

    for side, bones in enumerate(FOREARM):
        # The arms hang straight.
        up = np.array((ELBOW - SHOULDER).normalized()) * ((-1 if side else 1), 1, 1)
        thumb = np.array([up[1], -up[0], 0]) * (1 if side else -1)
        arm = position[weights[:, list(bones)].sum(1) > 0.5]
        along = arm @ up
        wrist = arm[along > along.max() - 0.03].mean(0)
        # Metres towards the thumb and the fingertips: start, end, half width at each, half thickness.
        parts = [((0, -0.03), (0, 0.095), 0.028, 0.042, 0.014), ((0.02, 0.02), (0.07, 0.075), 0.014, 0.009, 0.011)]
        parts += [((x, 0.085), (x * 1.5, tip), 0.0095, 0.007, 0.009)
                  for x, tip in ((0.032, 0.165), (0.011, 0.18), (-0.011, 0.172), (-0.031, 0.15))]
        for start, end, start_width, end_width, thickness in parts:
            start, end = (wrist + thumb * p[0] + up * p[1] for p in (start, end))
            across = np.cross(end - start, (0, 0, 1))
            across /= np.linalg.norm(across)
            first, turns = len(position), np.arange(6) * math.pi / 3
            rings = [centre + np.outer(np.cos(turns), across) * w + np.outer(np.sin(turns), (0, 0, thickness))
                     for centre, w in ((start, start_width), (end, end_width))]
            position = np.concatenate([position, *rings])
            faces = [f for i in range(6) for j in [(i + 1) % 6] for f in ((i, j, j + 6), (i, j + 6, i + 6))]
            faces += [(6, 6 + i, 7 + i) for i in range(1, 5)]
            triangles = np.concatenate([triangles, np.array(faces) + first])
            bone = np.zeros((12, 256))
            bone[:, max(bones)] = 1
            weights = np.concatenate([weights, bone])
            uvs = np.concatenate([uvs, np.tile(skin, (12, 1))])
    return position, weights, uvs, triangles


def pose(position, weights, arms, lift):
    """Turns the arms: ((shoulder, elbow) left, (shoulder, elbow) right) in degrees, see CELLS."""
    result = position.copy()
    for side, (up, bend) in enumerate(arms):
        flip = -1 if side else 1
        shoulder, elbow = (Vector((p.x * flip, p.y, p.z)) for p in (SHOULDER, ELBOW))
        rest = math.degrees(math.atan2(ELBOW.y - SHOULDER.y, ELBOW.x - SHOULDER.x))

        def turn(degrees, about):
            return Matrix.Translation(about) @ Matrix.Rotation(math.radians(degrees * flip), 4, 'Z') @ Matrix.Translation(-about)

        moves = {bone: turn((up - rest) * share, shoulder) for bone, share in UPPER[side].items()}
        for bone in FOREARM[side]:
            moves[bone] = turn(up - rest, shoulder) @ turn(bend, elbow)
        points = np.concatenate([position, np.ones((len(position), 1))], 1)
        for bone, matrix in moves.items():
            result += weights[:, bone:bone + 1] * ((points @ np.array(matrix).T)[:, :3] - position)
    # Bouncing at the knees: the body goes up and down, the feet stay.
    result[:, 1] += lift * np.clip(position[:, 1] / 0.9, 0, 1)
    return result


def main(zones, output):
    folder = os.path.join(zones, 'Z_VISUALIZER')
    files = {(k, n): d for k, n, d in entries(decompress(folder + '.PAK.PS3'))}
    vram = {(k, n): d for k, n, d in entries(decompress(folder + '_VRAM.PAK.PS3'))}
    # The visualizer names the first person differently.
    carhenge = os.path.join(zones, 'Z_CARHENGE')
    files.update({(k, n): d for k, n, d in entries(decompress(carhenge + '.PAK.PS3')) if (k, n) not in files or n == PEOPLE[0]})
    for k, n, d in entries(decompress(carhenge + '_VRAM.PAK.PS3')):
        vram.setdefault((k, n), d)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    width = CELL_METRES * CELL_W / CELL_H
    with tempfile.TemporaryDirectory() as folder:
        people = []
        for name in PEOPLE:
            *data, texture = read_person(files, vram, name)
            path = os.path.join(folder, f'{name:08x}.png')
            save_png(texture, path)
            material = bpy.data.materials.new('person')
            material.use_nodes = True
            nodes = material.node_tree.nodes
            image = nodes.new('ShaderNodeTexImage')
            image.image = bpy.data.images.load(path)
            image.image.pack()
            shader = nodes['Principled BSDF']
            shader.inputs['Roughness'].default_value = 1
            material.node_tree.links.new(image.outputs[0], shader.inputs['Base Color'])
            people.append((add_hands(*data, image.image), material))

    for step in range(STEPS):
        for cell, (person, left, right, start) in enumerate(CELLS):
            (position, weights, uvs, triangles), material = people[person]
            t = 0.5 - 0.5 * math.cos(2 * math.pi * (step + start) / STEPS)
            arms = [tuple(a + (b - a) * t for a, b in zip(*arm)) for arm in (left, right)]
            points = pose(position, weights, arms, 0.05 * t - 0.04)
            for back in (False, True):
                mesh = bpy.data.meshes.new('person')
                # To Blender's axes, facing the camera (-y) or away from it.
                facing = np.array([-1, 1, 1]) if back else np.array([1, -1, 1])
                centre = np.array([(step * 4 + cell % 4 + 0.5) * width, 0,
                                   (3 - cell // 4 - (2 if back else 0)) * CELL_METRES + FEET])
                mesh.from_pydata((points[:, [0, 2, 1]] * facing + centre).tolist(), [], triangles.tolist())
                corners = uvs[triangles.ravel()].copy()
                corners[:, 1] = 1 - corners[:, 1]
                mesh.uv_layers.new().data.foreach_set('uv', corners.ravel())
                mesh.shade_smooth()
                mesh.materials.append(material)
                scene.collection.objects.link(bpy.data.objects.new('person', mesh))

    # Soft light from the stage side and above; the venue's own light on each person comes on top of this.
    scene.world = bpy.data.worlds.new('world')
    scene.world.use_nodes = True
    scene.world.node_tree.nodes['Background'].inputs[0].default_value = (0.75, 0.75, 0.75, 1)
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
    sun.data.energy = 2.5
    sun.data.use_shadow = False
    sun.rotation_euler = (math.radians(45), 0, math.radians(20))
    scene.collection.objects.link(sun)

    camera = bpy.data.objects.new('camera', bpy.data.cameras.new('camera'))
    camera.data.type = 'ORTHO'
    camera.data.ortho_scale = STEPS * 4 * width
    camera.location = (STEPS * 2 * width, -10, 2 * CELL_METRES)
    camera.rotation_euler = (math.pi / 2, 0, 0)
    scene.collection.objects.link(camera)
    scene.camera = camera
    scene.render.engine = 'BLENDER_EEVEE'
    scene.eevee.taa_render_samples = 16
    scene.render.film_transparent = True
    scene.render.resolution_x, scene.render.resolution_y = CELL_W * 4 * STEPS, CELL_H * 4
    scene.view_settings.view_transform = 'Standard'
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGBA'
    scene.render.filepath = output
    bpy.ops.render.render(write_still=True)


if __name__ == '__main__':
    main(*sys.argv[sys.argv.index('--') + 1:])
