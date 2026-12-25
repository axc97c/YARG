"""Exports characters and instruments of the Rock Band games (PS3) as rigged, textured .glb files.

  python export_character.py <RB1|RB2|RB3|LRB|GDRB> list                      the ready-made characters
  python export_character.py <game> character <name> <folder>                 one of them, and their instruments
  python export_character.py <game> instruments <folder> [part of the name]   one of each shape, in the first colour a character has it in
  python export_character.py <game> model <file+file> <.glb> [colour,colour]  models, by (a part of) their path

The glb has the character in glTF's own space: metres, Y up, facing +Z, in the pose the games keep the skeleton in.
"""
import os
import re
import struct
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, '../neversoft-characters')]
import dtb
import milo
import objects
from ark import GAMES, Archive
from export_venue import METRES, Files, Scope, bones_of, decode, unpack_vertices
from extract_models import Glb

AXES = np.array([[-1, 0, 0], [0, 0, 1], [0, 1, 0]], float)  # rows: where the games' x, y and z go
SKIN = {'torso_naked.mat': 'torso', 'legs_skin.mat': 'legs', 'feet_skin.mat': 'legs', 'feet_socks_skin.mat': 'legs', 'head_naked.mat': 'head'}


def resized(image, like):
    rows, columns = (np.arange(n) * m // n for n, m in zip(like.shape[:2], image.shape[:2]))
    return image[rows][:, columns]


def outfit_config(data):
    """The dyed materials of a piece: material, resource material, two times (palette, which of the colours, colour when
    none is chosen), and the pictures, when named."""
    r = milo.Reader(data)
    rev = r.rev(); r.obj()
    found = []
    if rev > 4:
        usual = [r.int() for _ in range(3 if rev > 10 else 2)]
        for _ in range(r.count(50)):
            mat, resource, diffuse, mix, keep = (r.name() for _ in range(5))
            dyes = [(name, n, usual[n] if n < len(usual) else 0) for name, n in ((r.name(), r.int()) for _ in range(2))]
            for _ in range(r.count(50)): r.name()
            found.append((mat, resource, *dyes, diffuse, mix, keep))
    else:
        for i in range(r.count(50)):
            usual = r.int()
            for _ in range(r.count(50)):
                mat = r.name()
                found.append((mat, '', (r.name(), i, usual), (r.name(), i, usual), '', '', ''))
                for _ in range(r.count(50)): r.name()
    return found


def palette(data):
    r = milo.Reader(data); r.rev(); r.obj()
    return [np.array([r.float() for _ in range(4)][:3]) for _ in range(r.count(500))]


def drawn(tex): return bool(tex and tex.get('bmp') and tex['bmp']['w'])  # the games paint the others themselves


def screen_mask(data):
    """Where on the picture a layer goes: x, y, width, height."""
    r = milo.Reader(data); r.rev(); r.obj(); r.draw(); r.name(); r.take('4f')
    return r.take('4f')


class Model:
    def __init__(self, game):
        self.game, self.archive = game, Archive(GAMES[game])
        self.files, self.glb, self.scopes, self.nodes, self.made, self.rest = Files(self.archive), Glb(), [], {}, {}, {}
        self.colours, self.skin, self.eyes, self.brows, self.makeup = {}, 0, 0, 0, []

    def path(self, text):
        """The file whose path ends most like the text."""
        ends = [f for f in self.archive.files if f.lower().endswith(f'{text.lower()}.milo_ps3')]
        return min(ends or [f for f in self.archive.files if text.lower() in f.lower() and f.endswith('.milo_ps3')] or [None], key=lambda f: len(f or ''))

    def open(self, path, colours=()):
        folder, name = path.split('/gen/')
        where, scene = self.files.load(folder, name.replace('_ps3', ''))
        if not scene: return None
        scope = Scope(scene, where, None, self.files)
        scope.name = name.split('.')[0].lower()
        for s in scope.all(): self.colours[id(s)] = colours; s.top = scope
        self.scopes.append(scope)
        return scope

    def every(self, kind):
        for scope in self.scopes:
            for s in scope.all():
                for name, o in s.of(kind): yield s, name, o

    def lookup(self, scope, name, kind):
        found = scope.find(name, kind) if name else (None, None)
        if found[0] or not name: return found
        for s in self.scopes:
            found = s.find(name, kind)
            if found[0]: return found
        return None, None

    # --- Bones

    def bone(self, name):
        """The node of a bone, with those above it."""
        if name in self.nodes: return self.nodes[name][0]
        o, where = self.lookup(self.scopes[0], name, 'Trans')
        if not o: o, where = next(((o, s) for s in self.scopes for o, s in [s.down(name)] if o and o.get('trans')), (None, None))
        local = np.eye(4)[:, :3] if not o else np.asarray(o['trans']['local'], float)
        parent = o and o['trans']['parent']
        above = self.nodes[parent][1] if parent in self.nodes else None
        if o and above is None and parent and parent != name and self.lookup(where, parent, 'Trans')[0]:
            self.bone(parent); above = self.nodes[parent][1]
        if name in self.rest:  # the pose that the meshes were made in, which the shared skeleton is not for everyone
            world = self.rest[name]
            local = world if above is None else (np.pad(world, ((0, 0), (0, 1))) + np.diag([0, 0, 0, 1.])) @ np.linalg.inv(np.pad(above, ((0, 0), (0, 1))) + np.diag([0, 0, 0, 1.]))
            local = local[:, :3]
        else: world = np.concatenate([local[:3] @ above[:3], local[3:] @ above[:3] + above[3]]) if above is not None else local
        node = self.glb.node(name=name.rsplit('.', 1)[0], matrix=self.to_glb(local).ravel().tolist())
        self.nodes[name] = node, world
        if above is not None: self.glb.json['nodes'][self.nodes[parent][0]].setdefault('children', []).append(node)
        else: self.glb.json['scenes'][0]['nodes'].append(node)
        return node

    @staticmethod
    def to_glb(m):
        """A transform of the games (axes in rows) as glTF's columns, which come in the same order."""
        out = np.eye(4)
        out[:3, :3] = AXES.T @ m[:3] @ AXES
        out[3, :3] = m[3] @ AXES * METRES
        return out

    # --- Materials

    def picture(self, scope, name):
        t, _ = self.lookup(scope, name, 'Tex')
        return decode(t['bmp']) if drawn(t) else None

    def colour(self, scope, name, index):
        if self.game == 'RB3': index = self.skin if name == 'skin.pal' else self.eyes if name.startswith('eyes') else index
        if name.endswith('.pal') and index is not None:
            if not hasattr(self, 'palettes'): self.palettes = next((self.open(f) for f in ('char/gen/colorpalettes.milo_ps3', 'char/main/shared/gen/colorpalettes.milo_ps3') if f in self.archive.files), self.scopes[0])
            for s in [scope, self.palettes] + self.scopes:
                for part in s.top.all():
                    if name in part.raw and part.raw[name][0] == 'ColorPalette':
                        colours = palette(part.raw[name][1])
                        return colours[min(index, len(colours) - 1)] if colours else np.ones(3)
        return np.ones(3)

    def dyes(self, scope, mat):
        """The two colours of a material, and the names of its pictures."""
        colours, one, two, names = self.colours.get(id(scope), ()), None, None, ('', '', '')
        for s in [p for t in ([scope.top] + (self.scopes if self.game == 'RB3' else [])) for p in t.all()]:
            if one is not None or two is not None: break
            for name, (kind, data) in s.raw.items():
                if kind != 'OutfitConfig': continue
                for m, resource, first, second, *pictures in outfit_config(data):
                    if mat not in (m, resource) and (m or resource): continue
                    pick = lambda n, usual: colours[min(n, len(colours) - 1)] if colours else usual
                    if first[0]: one = self.colour(s, first[0], pick(*first[1:]))
                    if second[0]: two = self.colour(s, second[0], pick(*second[1:]))
                    if any(pictures): names = pictures
        return one, two, names

    def painted(self, scope, name, m):
        """The picture of a material in the colours that were chosen: rgba, and the name of its normal map."""
        one, two, (diffuse, mix, keep) = self.dyes(scope, name)
        lego = re.match(r'dummy_(face|head|glasses|hands|torso|legs)', m['tex'])
        if self.game == 'LRB' and lego:  # the piece brings the pictures, by the names of the placeholders; its alpha is what to dye
            part, own = lego[1], {n: o for n, o in scope.top.of('Tex') if drawn(o)}
            fits = lambda n: re.search(part.rstrip('s') + r'(?!.*_face)', n, re.I) if part in ('face', 'head', 'glasses', 'hands') else not re.search('comp|shine|hands|glow', n, re.I)
            image = next((decode(o['bmp']) for n, o in own.items() if fits(n)), None)
            if image is None and part == 'glasses': return None, '', False
            if image is None and part in ('hands', 'head'): image = next((decode(o['bmp']) for s, n, o in self.every('Tex') if drawn(o) and re.search('_head', n, re.I)), None)
            if image is None: image = self.picture(scope, m['tex'])
            if image is None: image = np.full((4, 4, 4), 255, np.uint8)
            rgb, alpha = image[..., :3] / 255, image[..., 3:] / 255
            if part in ('face', 'glasses'): return image / 255, '', False  # drawn over the head
            dye = two if one is None else one  # clothes have it in the second place
            if dye is not None: rgb = rgb * (dye * alpha + 1 - alpha)
            return np.concatenate([rgb, np.ones_like(alpha)], 2), '', True
        if self.game in ('RB1', 'RB2') and name in ('eyes.mat', 'eyebrows.mat'): one = self.colour(self.scopes[0], *(('eyes.pal', self.eyes) if name == 'eyes.mat' else ('hair.pal', self.brows)))
        own = {n: s for s in [scope.top] for n in s.raw if s.raw[n][0] == 'Tex'}
        base, normal = diffuse or m['tex'], m['normal']
        if not diffuse and (not base or 'dummy' in base or self.picture(scope, base) is None):
            # The resource has a placeholder, and the piece brings the pictures: <piece>[_<part>]_diffuse.tex
            choices = [n for n in own if re.search(r'_diff(use)? ?\.tex$', n) and self.picture(scope, n) is not None]
            part = lambda n: (lambda stem: stem[len(os.path.commonprefix([stem, scope.top.name])):].strip('_'))(re.sub(r'_diff(use)? ?\.tex$', '', n))
            base = max(choices, key=lambda n: (len(part(n)) if part(n) and part(n) in name else 0 if part(n) else .5), default=base)
        stem = re.sub(r'_diff(use)?( ?\.tex)?$', '', base)
        if not normal or self.picture(scope, normal) is None: normal = next((n for n in own if n.startswith(stem + '_norm')), normal)
        if name == 'drum_logo.mat': base = next((n for n in own if n.endswith('logo.tex')), '')
        if 'dummy' in base or name == 'drum_logo.mat' and not base: return None, '', False  # nothing to put there
        image = self.picture(scope, base)
        if image is None and re.search(r'(^|_)patch(_|\.)', name): return None, '', False  # patches that a player would sew on
        if image is None: image = np.full((4, 4, 4), 255, np.uint8)
        rgb, alpha = image[..., :3] / 255, image[..., 3:] / 255
        if one is None and two is None: return np.concatenate([rgb * np.clip(m['color'][:3], 0, 1), alpha], 2), normal, False
        one = np.ones(3) if one is None else one
        two = (np.ones(3) if diffuse else one) if two is None else two
        if diffuse: keep_image = self.picture(scope, keep); alpha = alpha * 0 if keep_image is None else resized(keep_image, image)[..., 3:] / 255
        if self.game == 'LRB': alpha = 1 - alpha
        mixing = self.picture(scope, mix or next((n for n in own if n.startswith(stem + '_mask')), ''))
        amount = 0 if mixing is None else resized(mixing, image)[..., 3 if mix else 0][..., None] / 255
        dye = one * (1 - amount) + two * amount
        return np.concatenate([rgb * (dye * (1 - alpha) + alpha), np.ones_like(alpha)], 2), normal, True

    def skinned(self, part):
        """Bare skin, which the games paint while they load a character: tinted, the untinted parts over it, and make-up."""
        base = next((decode(o['bmp']) for s, n, o in self.every('Tex') if drawn(o) and (
            'head' in s.top.name and s.top.name.endswith('_proxy') and n.endswith('_diffuse.tex') if part == 'head' else
            re.search(rf'(^|_){part}_(naked_diffuse|diff\.|skin_diff)', n))), None)
        if base is None: return None
        image, keep = base[..., :3] / 255, base[..., 3:] / 255
        rgb = image * self.colour(self.scopes[0], 'skin.pal', self.skin) * (1 - keep) + image * keep
        for slot, picture in self.makeup if part == 'head' else ():
            place = next((screen_mask(data) for s in self.scopes for n, (kind, data) in s.raw.items() if kind == 'ScreenMask' and n == f'makeup_{slot}.mask'), None)
            if place is None: continue
            x, y, w, h = np.rint(np.array(place) * np.tile(base.shape[1::-1], 2)).astype(int)
            layer = resized(picture, np.empty((h, w)))[:base.shape[0] - y, :base.shape[1] - x]
            spot = rgb[y:y + h, x:x + w]
            for strength in (.7, .5): spot[:] = spot * (1 - layer[..., 3:] / 255 * strength) + layer[..., :3] / 255 * (layer[..., 3:] / 255 * strength)
        return np.concatenate([rgb, np.ones_like(keep)], 2)

    def material(self, scope, name):
        m, where = self.lookup(scope, name, 'Mat')
        key = id(m), id(scope.top)
        if key in self.made: return self.made[key]
        if not m or 'tex' not in m: m, where = dict(tex='', normal='', color=[.6] * 4, blend=1, cut=0, cull=1), scope
        image, dyed = self.skinned(SKIN[name]) if name in SKIN and self.game != 'RB3' else None, True
        normal = m['normal']
        if image is None: image, normal, dyed = self.painted(where, name, m)
        if image is None: self.made[key] = None; return None
        pixels = np.rint(image.clip(0, 1) * 255).astype(np.uint8)
        see = not dyed and (m['blend'] not in (0, 1) or m['cut']) and (pixels[..., 3] < 250).any()
        entry = dict(name=name.rsplit('.', 1)[0], doubleSided=not m['cull'],
                     pbrMetallicRoughness=dict(metallicFactor=0, roughnessFactor=.7,
                                               baseColorTexture=dict(index=self.glb.texture(np.ascontiguousarray(pixels if see else pixels[..., :3]), name))))
        if see: entry.update(alphaMode='BLEND' if m['blend'] not in (0, 1) and not m['cut'] else 'MASK')
        bumps = self.picture(where, normal) if normal else None
        if bumps is not None and min(bumps.shape[:2]) > 4:
            xy = bumps[..., [3, 1]] / 127.5 - 1 if bumps[..., 3].std() > 1 else bumps[..., :2] / 127.5 - 1
            z = np.sqrt((1 - (xy ** 2).sum(-1, keepdims=True)).clip(0, 1))
            entry['normalTexture'] = dict(index=self.glb.texture(np.ascontiguousarray(np.rint((np.concatenate([xy, z], -1) + 1) * 127.5).astype(np.uint8)), normal))
        self.glb.json['materials'].append(entry)
        self.made[key] = len(self.glb.json['materials']) - 1
        return self.made[key]

    # --- Meshes

    def hidden(self):
        """What the pieces of an outfit hide of each other, such as skin under a sleeve; and the far-away versions."""
        rows, flags, names = [], 0, set()
        for scope in self.scopes:
            for s in scope.all():
                for name, (kind, data) in s.raw.items():
                    if kind != 'CharMeshHide': continue
                    r = milo.Reader(data); rev = r.rev(); r.obj(); flags |= r.int()
                    rows += [(id(s.top), r.name(), r.int(), bool(rev > 1 and r.byte())) for _ in range(r.count(100))]
        hide = {(top, name) for top, name, f, show in rows if bool(f & flags) != show}
        for s, name, group in self.every('Group'):
            if re.search(r'lod0?[1-9]|shadow', name, re.I): names |= {(id(s.top), n) for n in group.get('objects', [])}
            if re.search(r'lod0?0', name, re.I): names -= {(id(s.top), n) for n in group.get('objects', [])}
        return hide | names

    def add_meshes(self):
        hidden, seen = self.hidden(), set()
        for _, _, mesh in self.every('Mesh') if self.game == 'RB3' else ():
            for bone, bind in mesh.get('bones') or ():
                bind = np.pad(np.asarray(bind, float), ((0, 0), (0, 1))) + np.diag([0, 0, 0, 1.])
                if bone not in self.rest and abs(np.linalg.det(bind)) > 1e-6: self.rest[bone] = np.linalg.inv(bind)[:, :3]
        for scope, name, mesh in list(self.every('Mesh')):
            if 'raw' not in mesh or not len(mesh['raw']) or not len(mesh['faces']) or not mesh['mat']: continue
            if (id(scope.top), name) in hidden or not mesh['draw']['showing'] or id(mesh) in seen: continue
            if re.search(r'lod\.|lod0?[1-9]|shadow|_patch|^guitar_pick|_tattoo_|_deform', name, re.I): continue
            seen.add(id(mesh))
            self.add_mesh(scope, name, mesh)

    def add_mesh(self, scope, name, mesh):
        material = self.material(scope, mesh['mat'])
        if material is None: return
        v = unpack_vertices(mesh)
        faces = mesh['faces'].astype('u4')
        place, normal = v[:, :3], v[:, 3:6]
        if mesh['bones']:
            # Pieces were made in different poses. They are all put in the skeleton's here, as many programs know just one.
            weights, index = bones_of(mesh)
            index = np.where(weights > 0, index, 0).clip(0, len(mesh['bones']) - 1)
            square = lambda m: np.pad(np.asarray(m, float), ((0, 0), (0, 1))) + np.diag([0, 0, 0, 1.])
            joints = [self.bone(b) for b, _ in mesh['bones']]
            rest = [square(self.nodes[b][1]) for b, _ in mesh['bones']]
            moves = np.stack([square(bind) @ r for (_, bind), r in zip(mesh['bones'], rest)])
            # A hair bone can be out of place, until its simulation starts; it follows the piece's other bones here.
            ends = (np.append(place.mean(0), 1) @ moves)[:, :3]
            off = np.linalg.norm(ends - np.median(ends, 0), axis=1)
            for i, (bone, _) in enumerate(mesh['bones']):
                if bone.startswith('bone_hair') and off[i] > 2: moves[i] = moves[off.argmin()]
            moves = np.einsum('vk,vkij->vij', weights, moves[index])
            place = np.einsum('vi,vij->vj', np.pad(place, ((0, 0), (0, 1)), constant_values=1), moves)[:, :3]
            normal = np.einsum('vi,vij->vj', normal, moves[:, :3, :3])
        attributes = dict(POSITION=self.glb.accessor((place @ AXES * METRES).astype('f4'), 'VEC3', bounds=True),
                          NORMAL=self.glb.accessor((lambda n: n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-6))(normal @ AXES).astype('f4'), 'VEC3'),
                          TEXCOORD_0=self.glb.accessor(v[:, 10:12].astype('f4'), 'VEC2'))
        node = dict(name=name.rsplit('.', 1)[0])
        if mesh['bones']:
            skins = self.glb.json.setdefault('skins', [])
            skins.append(dict(joints=joints, inverseBindMatrices=self.glb.accessor(np.stack([self.to_glb(np.linalg.inv(r)[:, :3]) for r in rest]).astype('f4'), 'MAT4')))
            node['skin'] = len(skins) - 1
            attributes.update(JOINTS_0=self.glb.accessor(index.astype('u1'), 'VEC4'), WEIGHTS_0=self.glb.accessor(weights.astype('f4'), 'VEC4'))
        self.glb.json['meshes'].append(dict(name=node['name'], primitives=[dict(
            attributes=attributes, material=material, indices=self.glb.accessor(faces.ravel(), 'SCALAR'))]))
        node['mesh'] = len(self.glb.json['meshes']) - 1
        parent = mesh['trans']['parent']
        placed = self.glb.node(**node) if mesh['bones'] else self.glb.node(**node, matrix=self.to_glb(np.asarray(mesh['trans']['local'], float)).ravel().tolist())
        # The parent is a bone or another piece, such as the saw that has these teeth
        if not mesh['bones'] and parent and any(o and o.get('trans') for s in self.scopes for o, _ in [s.down(parent)]):
            self.glb.json['nodes'][self.bone(parent)].setdefault('children', []).append(placed)
        else: self.glb.json['scenes'][0]['nodes'].append(placed)

    def save(self, path):
        self.add_meshes()
        if not self.glb.json['meshes']: return print(os.path.basename(path), 'has no meshes')
        self.glb.save(path)
        print(os.path.basename(path), len(self.glb.json['meshes']), 'meshes', len(self.nodes), 'bones', os.path.getsize(path) >> 10, 'KB',
              'missing ' + ', '.join(sorted(self.files.missing)) if getattr(self.files, 'missing', None) else '')


def fields(node): return {n[0]: n[1:] for n in node if isinstance(n, list) and n}


def rb3_prefabs(archive):
    found = {}
    for kind, name, data in milo.load(archive.read('char/main/shared/gen/prefabs.milo_ps3')).objects:
        if kind != 'BandCharDesc' or not name.startswith('prefab_'): continue
        r = milo.Reader(data); r.rev(); r.obj(); r.name(); sex, skin = r.name(), r.int()
        r.byte(); eyes = r.int(); r.bytes(80 - 8)
        outfit = {}
        for slot in ('eyebrows', 'earrings', 'facehair', 'glasses', 'hair', 'piercings', 'feet', 'hands', 'legs', 'rings', 'torso', 'wrist', None, 'guitar', 'bass', 'drum', 'mic', 'keyboard'):
            if not slot: r.take('3f'); continue
            piece, colours = r.name(), r.take('3B')
            if piece: outfit[slot] = piece, list(colours)
        found[name.removeprefix('prefab_')] = sex, [skin, eyes, 0], outfit
    return found


def prefabs(game, archive):
    """The ready-made characters: name -> (sex, skin, {slot: (piece, colours)})."""
    found = {}
    if game == 'RB3': return rb3_prefabs(archive)
    if game == 'GDRB': return {f'{member}_{look}': (member, [0, 0, 0], {'outfit': (look, None), 'head': (head, None)}) for member in ('billiejoe', 'mikedirnt', 'trecool')
                               for look, head in (('dookie', 'dookie'), ('americanidiot', 'idiot'), ('21st', '21'))}
    file = {'RB1': 'config/gen/characters.dtb', 'RB2': 'config/gen/prefabs.dtb', 'LRB': 'config/gen/prefabs.dtb'}[game]
    def walk(node, name):
        if not isinstance(node, list): return
        f = fields(node)
        if 'outfit' in f and 'gender' in f:
            outfit = {n[0]: (n[1], fields(n).get('colors')) for n in f['outfit'] if isinstance(n, list) and len(n) > 1}
            found.setdefault(name if name not in found else name + '_2', (f['gender'][0], [f.get(k + '_color_index', [0])[0] for k in ('skin', 'eye', 'eyebrow')], outfit))
            return
        for i, n in enumerate(node):
            if isinstance(n, list): walk(n, n[0].replace(' ', '_') if n and isinstance(n[0], str) else name)
    walk(dtb.load(archive.read(file)), '')
    return found


INSTRUMENTS = 'guitar', 'bass', 'drum', 'mic', 'keyboard'
FOLDERS = dict(RB1='char/instruments/', RB2='char/instruments/', RB3='char/main/', LRB='fusion/char/outfits/', GDRB='char/instrument')


def instruments(game, folder, wanted=''):
    archive, shapes = Archive(GAMES[game]), {}
    try: worn = {(slot, *choice[:1]): choice[1] for _, _, outfit in prefabs(game, archive).values() for slot, choice in outfit.items() if slot in INSTRUMENTS}
    except KeyError: worn = {}
    for f in sorted(archive.files):
        found = re.fullmatch(FOLDERS[game] + (r'()/gen/(\w+)' if game == 'GDRB' else r'(guitar|bass|drum|mic|keyboard)/gen/([\w ]+)') + r'\.milo_ps3', f)
        if not found or wanted not in f: continue
        slot, name = found.groups()
        scene = milo.load(archive.read(f))
        shape = next((sub.split('/')[-1].split('.')[0] for sub, _ in scene.subdirs if '_resource' in sub), name).replace('_resource', '')
        used = next((c for (s, n), c in worn.items() if s == slot and name.startswith(n)), None)
        better = (used is not None, 'paint' in name)
        if (slot, shape) not in shapes or better > shapes[slot, shape][0]: shapes[slot, shape] = better, f, used
    for (slot, shape), (_, f, colours) in shapes.items():
        model = Model(game)
        try:
            model.open(f, colours)
            model.save(os.path.join(folder, '_'.join(filter(None, (game, slot, shape))) + '.glb'))
        except Exception as e: print('FAILED', f, repr(e)[:200])


def character(game, name, folder):
    body = Model(game); archive = body.archive
    sex, (body.skin, body.eyes, body.brows), outfit = prefabs(game, archive)[name]
    if game == 'RB3':
        first = ['char/main/gen/skeleton', f'char/main/head/{sex}/gen/head', f'char/main/shared/gen/head_{sex}', 'char/main/shared/gen/char_shared']
        place = lambda slot, piece: f'char/main/{slot}/{sex}/gen/{piece}'
    elif game == 'GDRB':
        first = [f'char/{sex}/gen/{sex}_skeleton']
        place = lambda slot, piece: f'char/{sex}/gen/{sex}_head_{piece}' if slot == 'head' else f'char/{sex}/outfit/gen/{piece}'
    elif game == 'LRB':
        first = []
        outfit = {slot: outfit[slot] for slot in ('torso', *(s for s in outfit if s != 'torso')) if slot in outfit}
        place = lambda slot, piece: f'fusion/char/outfits/{slot}/gen/{piece.lower()}'
    else:
        root = f'char/{sex}'
        first = [f'{root}/gen/{sex}_guitar', f'{root}/outfits/gen/static_naked_textures', f'{root}/outfits/gen/static_skin_textures', f'{root}/outfits/torso/naked/gen/torso_skin_proxy']
        place = lambda slot, piece: f'{root}/outfits/{slot}/gen/{piece}'
    for path in first:
        if path + '.milo_ps3' in archive.files: body.open(path + '.milo_ps3')
    for slot, (piece, colours) in outfit.items():
        path = place(slot, piece) + '.milo_ps3'
        if slot in INSTRUMENTS or piece == 'none': continue
        if path not in archive.files: print('no', path); continue
        scope = body.open(path, colours)
        if slot == 'heads' and path.replace(piece, piece + '_proxy') in archive.files: body.open(path.replace(piece, piece + '_proxy'))
        if slot in ('eyes', 'lips') and game in ('RB1', 'RB2'): body.makeup += [(slot, decode(o['bmp'])) for _, o in scope.of('Tex') if drawn(o)]
    body.save(os.path.join(folder, f'{game}_{name}.glb'))


if __name__ == '__main__':
    game, command, *rest = sys.argv[1:]
    if command == 'list': print('\n'.join(prefabs(game, Archive(GAMES[game]))))
    elif command == 'character': character(game, *rest)
    elif command == 'instruments': instruments(game, *rest)
    else:
        model = Model(game)
        for part in rest[0].split('+'): model.open(model.path(part), [int(c) for c in rest[2].split(',')] if len(rest) > 2 else None)
        model.save(rest[1])
