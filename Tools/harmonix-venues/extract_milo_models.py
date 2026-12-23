"""Exports characters and instruments of Guitar Hero 1 (PlayStation 2) and 2 (Xbox 360) as rigged, textured .glb files, like extract_models.py.

  python extract_milo_models.py <folder with main.hdr> list                      names of all models
  python extract_milo_models.py <folder with main.hdr> export <output folder> <name>...   or "all"

Needs Python with numpy (Blender's own python.exe has it). The glb has metres, Y up, facing +Z, the character's left
at +X; the game has inches, z up, facing +y.
"""
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, '..', 'neversoft-characters')]
from extract_models import Glb, decode_dxt
from milo import Archive, picture

METRES = 0.0254
TO_GLTF = np.array([[-1, 0, 0], [0, 0, 1], [0, 1, 0]], float)  # for row vectors
ADD, ALPHA, ALPHA_ADD = 2, 3, 4
DXT5, NORMALS = 0x18, 0x20


def models(archive):
    found = {}
    for path in archive.files:
        m = (re.fullmatch(r'char/(?:(\w+)/ng|ng/(?:guitars|drums))/gen/(\w+)\.milo_xbox', path)
             or re.fullmatch(r'charsys/(?=(\w+)/gen/(?:\1|guitar_\w+)\.)\w+/gen/(\w+)\.rnd_ps2', path))
        if m and m[1] != 'shared' and not m[2].endswith('_ui'):
            found[m[2]] = path
    return found


def square(matrix):
    return np.column_stack([matrix, [0, 0, 0, 1]])


def quaternion(m):
    """x, y, z, w of a rotation matrix for column vectors."""
    values = np.array([1 + m[0, 0] - m[1, 1] - m[2, 2], 1 - m[0, 0] + m[1, 1] - m[2, 2],
                       1 - m[0, 0] - m[1, 1] + m[2, 2], 1 + np.trace(m)])
    a, b, c = m[2, 1] - m[1, 2], m[0, 2] - m[2, 0], m[1, 0] - m[0, 1]
    d, e, f = m[0, 1] + m[1, 0], m[0, 2] + m[2, 0], m[1, 2] + m[2, 1]
    q = np.array([[values[0], d, e, a], [d, values[1], f, b], [e, f, values[2], c], [a, b, c, values[3]]])[values.argmax()]
    return q / np.linalg.norm(q)


class Model:
    def __init__(self, archive, path):
        self.scene, self.glb, self.materials, self.textures = archive.scene(path), Glb(), {}, {}
        self.joints, self.rest, self.see_through, self.old = {}, {}, {}, path.endswith('_ps2')
        for mesh in self.scene.values() if self.old else ():  # some do not have the place that their bones give them
            for bone, bind in mesh.get('bones', [])[:1]:
                mesh['transform']['world'] = (square(bind) @ square(self.scene[bone]['transform']['world']))[:, :3]

    def world(self, name):
        """The place of an object at rest, as a matrix for row vectors in glTF's space."""
        m = self.rest[name] if name in self.rest else self.scene[name]['transform']['world']
        out = np.eye(4)
        out[:3, :3] = TO_GLTF.T @ m[:3] @ TO_GLTF
        out[3, :3] = m[3] @ TO_GLTF * METRES
        return out

    def parent(self, name):
        parent = self.scene[name]['transform']['parent']  # Guitar Hero 1 has things that name themselves
        return parent if parent != name and 'transform' in self.scene.get(parent, {}) else None

    def add_skeleton(self, meshes):
        """The bones that move the meshes, and those between them."""
        used = []
        for mesh in meshes:
            for name, bind in mesh.get('bones', []):  # a few bones are stored in another pose than the mesh was made for
                self.rest.setdefault(name, (np.linalg.inv(square(bind)) @ square(mesh['transform']['world']))[:, :3])
                while name in self.scene and name not in used:
                    used.append(name)
                    name = self.parent(name)
        if not used:
            return
        for name in used:
            if name not in self.rest and self.parent(name) in self.rest:
                self.rest[name] = (square(self.scene[name]['transform']['local']) @ square(self.rest[self.parent(name)]))[:, :3]
        children, nodes = {}, {}
        for name in used:
            children.setdefault(self.parent(name), []).append(name)
        for name in used:
            parent, place = self.parent(name), self.world(name)
            local = place @ np.linalg.inv(self.world(parent)) if parent else place
            axes = local[:3, :3] / np.linalg.norm(local[:3, :3], axis=1, keepdims=True)
            nodes[name] = self.glb.node(name=name.rsplit('.', 1)[0], translation=local[3, :3].tolist(), rotation=quaternion(axes.T).tolist())
        for name in used:
            if name in children:
                self.glb.json['nodes'][nodes[name]]['children'] = [nodes[c] for c in children[name]]
        self.glb.json['scenes'][0]['nodes'] += [nodes[name] for name in children[None]]
        self.joints = {name: i for i, name in enumerate(used)}
        inverse = np.stack([np.linalg.inv(self.world(name)) for name in used]).reshape(-1, 16).astype('f4')
        self.glb.json['skins'] = [dict(name='skeleton', joints=[nodes[n] for n in used], skeleton=nodes[children[None][0]],
                                       inverseBindMatrices=self.glb.accessor(inverse, 'MAT4'))]

    def texture(self, name):
        t = self.scene.get(name)
        if not t or not t.get('data'):
            return None, False
        if name not in self.textures:
            data = np.frombuffer(t['data'], '>u2').astype('<u2').tobytes()
            size = t['width'], t['height']
            if self.old:
                pixels = picture(t)
                self.see_through[name] = pixels[:, :, 3].min() < 128
            elif t['encoding'] == NORMALS:  # two blocks like DXT5's for opacity: x and y
                blocks = np.frombuffer(data[:size[0] * size[1]], np.uint8).reshape(-1, 2, 8)
                x, y = (decode_dxt(np.concatenate([blocks[:, i], blocks[:, i] * 0], 1).tobytes(), *size, 5)[:, :, 3] / 127.5 - 1
                        for i in (0, 1))
                pixels = np.stack([x, y, np.sqrt(np.clip(1 - x * x - y * y, 0, 1))], 2) * 127.5 + 127.5
                pixels = pixels.clip(0, 255).astype('u1')
            else:
                pixels = decode_dxt(data, *size, 5 if t['encoding'] == DXT5 else 1)
            self.textures[name] = self.glb.texture(pixels, name.rsplit('.', 1)[0].strip())
        return self.textures[name], self.see_through.get(name, t['encoding'] == DXT5)

    def material(self, name):
        if name in self.materials:
            return self.materials[name]
        m = self.scene[name]
        index, see_through = self.texture(m['texture'])
        colour = dict(baseColorFactor=[*(np.clip(m['color'][:3], 0, 1) ** 2.2).tolist(), m['color'][3]], metallicFactor=0, roughnessFactor=0.7)
        result = dict(name=name.rsplit('.', 1)[0], doubleSided=not m['cull'], pbrMetallicRoughness=colour)
        if index is not None:
            colour['baseColorTexture'] = dict(index=index)
        if m['blend'] in (ADD, ALPHA_ADD) or m['blend'] == ALPHA and (m['depth'] != 1 or m['color'][3] < 0.99):
            result['alphaMode'] = 'BLEND'
        elif see_through and (m['blend'] == ALPHA or m['cut']):
            result.update(alphaMode='MASK', alphaCutoff=0.4)
        bumps, _ = self.texture(m.get('normal_map'))
        if bumps is not None:
            result['normalTexture'] = dict(index=bumps)
        self.glb.json['materials'].append(result)
        self.materials[name] = len(self.glb.json['materials']) - 1
        return self.materials[name]

    def shown(self, name):
        """Whether a mesh is drawn close by; hidden groups have the copies for far away."""
        if self.old:  # what is in no view helps to place things; 'lod1' has the copies for far away
            views = [n for n, o in self.scene.items() if o['type'] == 'View' and name in o['children']]
            return self.scene[name]['showing'] and any('lod1' not in v.lower() for v in views)
        groups = [o['showing'] for n, o in self.scene.items() if o['type'] == 'Group' and name in o['children']]
        return self.scene[name]['showing'] and 'shadow' not in name and (not groups or any(groups))

    def export(self, path):
        chosen = {n: o for n, o in self.scene.items() if o['type'] == 'Mesh' and self.shown(n) and o['material'] in self.scene
                  and len(o['faces'] if len(o['vertices']) else self.scene.get(o['geometry'], o)['faces'])}
        if not chosen:
            return
        self.add_skeleton(chosen.values())
        primitives, off = [], 0
        for name, mesh in chosen.items():
            source = mesh if len(mesh['vertices']) else self.scene[mesh['geometry']]
            place, vertices = self.world(name), source['vertices'].astype(float)
            position = vertices[:, :3] @ TO_GLTF * METRES @ place[:3, :3] + place[3, :3]
            normal = vertices[:, 3:6] @ TO_GLTF @ np.linalg.pinv(place[:3, :3]).T
            normal /= np.maximum(np.linalg.norm(normal, axis=1, keepdims=True), 1e-6)
            attributes = dict(POSITION=self.glb.accessor(position.astype('f4'), 'VEC3', bounds=True),
                              NORMAL=self.glb.accessor(normal.astype('f4'), 'VEC3'),
                              TEXCOORD_0=self.glb.accessor(vertices[:, 10:12].astype('f4'), 'VEC2'))
            if self.joints:
                bones, weights = np.zeros((len(vertices), 4), 'u1'), np.zeros((len(vertices), 4), 'f4')
                if mesh.get('bones'):
                    for i, (bone, bind) in enumerate(mesh['bones']):
                        bones[:, i], weights[:, i] = self.joints[bone], vertices[:, 6 + i]
                        rest = np.linalg.inv(square(self.rest[bone]))
                        off = max(off, np.abs(square(mesh['transform']['world']) @ rest - square(bind))[3].max() * METRES)
                    weights = np.maximum(weights, 0)
                    bones[weights == 0] = 0
                    weights /= np.maximum(weights.sum(1, keepdims=True), 1e-6)
                else:  # moves with the bone it hangs on
                    bone = self.parent(name)
                    while bone and bone not in self.joints:
                        bone = self.parent(bone)
                    bones[:, 0], weights[:, 0] = self.joints.get(bone, 0), 1
                attributes.update(JOINTS_0=self.glb.accessor(bones, 'VEC4'), WEIGHTS_0=self.glb.accessor(weights, 'VEC4'))
            a, b, c = (position[source['faces'][:, i]] for i in range(3))
            backwards = (np.cross(b - a, c - a) * normal[source['faces']].sum(1)).sum(1) < 0
            faces = np.where(backwards[:, None], source['faces'][:, ::-1], source['faces'])
            primitives.append(dict(attributes=attributes, material=self.material(mesh['material']),
                                   indices=self.glb.accessor(faces.astype('u4').ravel(), 'SCALAR')))
        name = os.path.basename(path)[:-4]
        self.glb.json['meshes'].append(dict(name=name, primitives=primitives))
        node = dict(name=name, mesh=0, **(dict(skin=0) if self.joints else {}))
        self.glb.json['scenes'][0]['nodes'].append(self.glb.node(**node))
        self.glb.save(path)
        print(f'{name}: {len(primitives)} meshes, {len(self.joints)} bones, {len(self.textures)} textures, rest pose off by {off * 100:.1f} cm')


def main(folder, command, *arguments):
    archive = Archive(folder)
    known = models(archive)
    if command == 'list':
        print('\n'.join(sorted(known)))
        return
    out, *names = arguments
    os.makedirs(out, exist_ok=True)
    for name in sorted(known) if names == ['all'] else names:
        Model(archive, known[name]).export(os.path.join(out, f'GH{1 if known[name].endswith("_ps2") else 2}_{name}.glb'))


if __name__ == '__main__':
    main(*sys.argv[1:])
