"""Contact sheet of exported .glb files, to check them by eye. Characters: front, back, posed; instruments: 2 sides.

  blender -b --factory-startup -P preview.py -- <output .png> <columns> <.glb>...
"""
import math
import os
import sys

import bpy
from mathutils import Quaternion, Vector

CELL = 460


def bend(rig, bone, degrees, axis):
    """Turns a bone about a world axis, as Blender gives imported bones other axes than the games."""
    pose = rig.pose.bones[bone]
    about = pose.bone.matrix_local.to_3x3().inverted() @ Vector(axis)
    pose.rotation_mode = 'QUATERNION'
    pose.rotation_quaternion = Quaternion(about, math.radians(degrees))


def main(output, columns, *paths):
    columns = int(columns)
    views, column, row = [], 0, 0
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    for path in paths:
        before = set(bpy.data.objects)
        bpy.ops.import_scene.gltf(filepath=path)
        new = [o for o in bpy.data.objects if o not in before]
        rig = next((o for o in new if o.type == 'ARMATURE'), None)
        if rig:
            turns = (0, 180, 35)
        else:
            turns = (0, 180)
        meshes = [o for o in new if o.type == 'MESH' and o.data.materials]
        for o in new:
            if o not in meshes:
                o.hide_render = True
        for i, turn in enumerate(turns):
            if i:  # a copy, posed by hand for the last one
                bpy.ops.object.select_all(action='DESELECT')
                for o in new:
                    o.hide_set(False)
                    o.select_set(True)
                bpy.ops.object.duplicate()
                copies = list(bpy.context.selected_objects)
            else:
                copies = new
            rigs = [o for o in copies if o.type == 'ARMATURE']
            if rigs and i == 2:
                for name, degrees, axis in (('bone_bicep_l', -70, (0, 1, 0)), ('bone_forearm_l', -60, (0, 1, 0)),
                                            ('bone_forearm_r', 80, (1, 0, 0)), ('bone_knee_r', 60, (1, 0, 0)),
                                            ('bone_thigh_r', -50, (1, 0, 0)), ('bone_head', 25, (0, 0, 1)),
                                            ('bone_hand_index_base_l', 50, (0, 1, 0))):
                    names = {b.name.lower(): b.name for b in rigs[0].pose.bones}
                    bend(rigs[0], names[name], degrees, axis)
            corners = [o.matrix_world @ Vector(c) for o in copies if o.type == 'MESH' and o.data.materials for c in o.bound_box]
            low, high = (Vector(f(c[k] for c in corners) for k in range(3)) for f in (min, max))
            views.append((copies, low, high, turn))

    # Each view gets a cell: characters keep their size, instruments fill it.
    size = 2.45
    rows = math.ceil(len(views) / columns)
    for n, (objects, low, high, turn) in enumerate(views):
        rig = any(o.type == 'ARMATURE' for o in objects)
        middle = (low + high) / 2
        scale = 1 if rig else size * 0.92 / max((high - low).x, (high - low).z, (high - low).y)
        holder = bpy.data.objects.new('holder', None)
        scene.collection.objects.link(holder)
        for o in objects:
            if o.parent is None:
                o.parent = holder
        holder.rotation_euler = (0, 0, math.radians(turn))
        holder.scale = (scale,) * 3
        target = Vector((((n % columns) + 0.5) * size, 0, (rows - n // columns - 0.5) * size))
        holder.location = target - (holder.rotation_euler.to_matrix() @ (Vector((0, 0, 1.1)) if rig else middle)) * scale

    scene.world = bpy.data.worlds.new('world')
    scene.world.use_nodes = True
    scene.world.node_tree.nodes['Background'].inputs[0].default_value = (0.42, 0.45, 0.5, 1)
    for energy, tilt, turn in ((3, 50, 35), (1.5, 60, -50)):
        sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN'))
        sun.data.energy, sun.data.use_shadow = energy, False
        sun.rotation_euler = (math.radians(tilt), 0, math.radians(turn))
        scene.collection.objects.link(sun)
    camera = bpy.data.objects.new('camera', bpy.data.cameras.new('camera'))
    camera.data.type, camera.data.ortho_scale = 'ORTHO', size * max(columns, rows)
    camera.location, camera.rotation_euler = (columns * size / 2, -20, rows * size / 2), (math.pi / 2, 0, 0)
    scene.collection.objects.link(camera)
    scene.camera = camera
    scene.render.engine = 'BLENDER_EEVEE'
    scene.eevee.taa_render_samples = 8
    scene.render.resolution_x, scene.render.resolution_y = CELL * columns, CELL * rows
    scene.view_settings.view_transform = 'Standard'
    scene.render.filepath = os.path.abspath(output)
    bpy.ops.render.render(write_still=True)


main(*sys.argv[sys.argv.index('--') + 1:])
