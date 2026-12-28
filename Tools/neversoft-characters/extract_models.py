"""Exports characters and instruments of Neversoft's Guitar Hero games (PS3, and Aerosmith on the Xbox 360) as rigged, textured .glb files.

  python extract_models.py <DATA folder> characters                       characters, and what each is made of
  python extract_models.py <DATA folder> list [text]                      all models whose name contains the text
  python extract_models.py <DATA folder> export <character> <.glb>        character/guitar, /bass, /drums or /mic: theirs
  python extract_models.py <DATA folder> export <model+model> <.glb> [skeleton]

<DATA folder> is PS3_GAME/USRDIR/DATA of World Tour, Metallica, Smash Hits, Van Halen, Guitar Hero 5 or Warriors of
Rock. In Guitar Hero 3 and Aerosmith each character and instrument has a file of its own, by whose name it is listed and
exported; Aerosmith's folder is DATA/COMPRESSED. Needs Python with numpy (Blender's own python.exe has it). names.txt,
next to this file, holds the file names that belong to the checksums (QB keys) in the archives.

The glb uses the games' own space, which is glTF's: metres, Y up, facing +Z, the character's left at +X.
"""
import heapq
import json
import os
import re
import struct
import sys
import zlib

import numpy as np


def crc(name):
    """The checksum (QB key) the games use in place of names."""
    return zlib.crc32(name.lower().replace('/', '\\').encode()) ^ 0xFFFFFFFF


def u16(b, o):
    return struct.unpack_from('>H', b, o)[0]


def u32(b, o):
    return struct.unpack_from('>I', b, o)[0]


# --- Archives

def unpack_lzss(data):
    """Okumura's LZSS, with a window of 4096 bytes: flag bits (1: a plain byte, 0: a copy of 3 to 18 earlier bytes)."""
    size, offset, out = u32(data, 4), 8, bytearray(4078)
    while len(out) < size + 4078:
        flags, offset = data[offset], offset + 1
        for bit in range(8):
            if len(out) == size + 4078:
                break
            if flags >> bit & 1:
                out.append(data[offset])
                offset += 1
            else:
                place, more = data[offset], data[offset + 1]
                back = (len(out) - (place | (more & 0xF0) << 4)) % 4096 or 4096
                for _ in range((more & 15) + 3):
                    out.append(out[-back])
                offset += 2
    return bytes(out[4078:])


def inflate(data):
    """Undoes the games' wrappings of files: LZSS, and deflate in chunks (CHNK) or with the size before it (GZ)."""
    if data[:4] == b'LZSS':
        return unpack_lzss(data)
    if data[:4] == b'GZ\0\0':
        return zlib.decompress(data[16:], -15)
    out, offset = [], 0
    while data[offset:offset + 4] == b'CHNK':
        header, size, following = struct.unpack_from('>3I', data, offset + 4)
        out.append(zlib.decompress(data[offset + header:offset + header + size], -15))
        if following in (0, 0xFFFFFFFF):
            break
        offset += following
    return b''.join(out) if out else data


def pak_entries(pak, data_apart=False):
    """(type, path key, short name key, start, size) of each file; with data_apart, starts count from the .pab."""
    offset = 0
    while offset + 32 <= len(pak):
        kind, start, size, _, path, short, _, flags = struct.unpack_from('>8I', pak, offset)
        if kind in (crc('.last'), crc('last'), 0):
            break
        yield kind, path, short, start if data_apart else offset + start, size
        offset += 32 + (160 if flags & 0x20 else 0)


def load_names():
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'names.txt')
    if not os.path.exists(path):
        return {}
    with open(path) as f:
        return {crc(name): name for name in f.read().split('\n')}


# File types that come in two halves: the header, and the bulk data that the game keeps in video memory.
HALVES = {'.skin': '.skiv', '.tex': '.tvx', '.img': '.imv'}


class Game:
    """Finds the models, textures and skeletons of one game. files: (type, name) to functions that return bytes."""

    def __init__(self, root):
        self.root, self.files = root, {}
        self.names = load_names()
        compressed, archive, paks = (os.path.join(root, *p) for p in (('COMPRESSED', 'PS3'), ('PAK', 'ARCHIVE'), ('PAK', 'CAS')))
        if os.path.exists(paks):  # the other three games are built like Metallica
            self.kind = 'WT' if os.path.exists(os.path.join(compressed, 'MODELS')) else 'GHM'
            for name in sorted(os.listdir(paks)):
                if '_VRAM' not in name:
                    self.add_pak(os.path.join(paks, name))
            for sex in ('male', 'female') if self.kind == 'WT' else ():  # World Tour has these two as loose files
                self.add_loose(compressed, f'models/car/{sex}/car_{sex}_body')
        else:
            self.kind = 'WOR' if os.path.exists(os.path.join(archive, 'ANIM_LOOPS.PAK.PS3')) else 'GH5'
            for name in ('CAS_GLOBALARCHIVE', 'CAS_PIECES'):
                self.add_archive(os.path.join(archive, name))
        for name in ('GLOBAL_RAG_SKEL_BOOT', 'GLOBAL_RAG_SKEL'):
            path = os.path.join(compressed, 'PAK', name + '.PAK.PS3')
            if os.path.exists(path):
                self.add_pak(path)
        known = set(self.files)
        self.add_pak(os.path.join(compressed, 'PAK', 'GLOBAL_MODEL_TEX.PAK.PS3'))
        self.shared = [self.load(*key) for key in set(self.files) - known if key[0] == '.tex' and isinstance(key[1], str)]

    def add(self, kind, path, short, halves):
        """Registers a file under its bare name, its checksums, and its name as a checksum."""
        full = self.names.get(path, f'{path:08x}').lower()
        name = full.split('/')[-1].split('.')[0]
        self.names.setdefault(crc(full.split('.')[0]), full.split('.')[0])
        for key in (name, crc(name), path, crc(full.split('.')[0]), short):
            self.files.setdefault((kind, key), halves)

    def add_loose(self, folder, path):
        def load(kind):
            with open(os.path.join(folder, f'{path}{kind}.PS3'.upper()), 'rb') as f:
                return inflate(f.read())
        for kind in ('.skin', '.tex'):
            self.add(kind, crc(path + kind), crc(path), [lambda kind=kind: load(kind), lambda kind=kind: load(HALVES[kind])])

    def add_pak(self, path):
        """The bulk halves are in the _VRAM pak, under the same short name."""
        paks = {}
        for name in (path, path.replace('.PAK', '_VRAM.PAK')):
            if os.path.exists(name):
                with open(name, 'rb') as f:
                    pak = inflate(f.read())
                for kind, key, short, start, size in pak_entries(pak):
                    paks[kind, short] = key, lambda pak=pak, start=start, size=size: inflate(pak[start:start + size])
        for name in ('.skin', '.tex', '.img', '.ske', '.mqb'):
            for kind, short in list(paks):
                if kind == crc(name):
                    key, header = paks[kind, short]
                    bulk = paks.get((crc(HALVES.get(name, name)), short)) if name in HALVES else None
                    self.add(name, key, short, [header] + ([bulk[1]] if bulk else []))

    def add_archive(self, path):
        """Files are in the .pab; a bulk half comes right before its header."""
        with open(path + '.PAK.PS3', 'rb') as f:
            listed = list(pak_entries(inflate(f.read()), data_apart=True))
        load = lambda e: (lambda: inflate(self.read(path + '.PAB.PS3', *e[3:])))
        for i, e in enumerate(listed):
            for name in ('.skin', '.tex', '.img', '.ske', '.mqb', '.clt'):
                if e[0] == crc(name):
                    self.add(name, e[1], e[1], [load(e)] + ([load(listed[i - 1])] if name in HALVES else []))

    @staticmethod
    def read(path, start, size):
        with open(path, 'rb') as f:
            f.seek(start)
            return f.read(size)

    def load(self, kind, name):
        """name: in lower case, or the checksum of the name or path."""
        return [half() for half in self.files[kind, name]]

    def all(self, kind):
        return sorted(n for k, n in self.files if k == kind and isinstance(n, str))


class GuitarHero3(Game):
    """Has every character and instrument in its own .pak, and all the skeletons in another. Aerosmith (Xbox 360) is the
    same, with each file compressed and in one half."""

    def __init__(self, root):
        self.root, self.files, self.kind, self.names, self.shared = root, {}, 'GH3', load_names(), []
        self.xbox = os.path.exists(os.path.join(root, 'PAK', 'qb.pak.xen'))
        data = self.pak('ZONES', 'GLOBAL') + self.pak('ZONES', 'GLOBAL', 'PAB')
        for kind, _, short, start, size in pak_entries(data):
            if kind == crc('.ske'):
                self.files['.ske', short] = [lambda ske=data[start:start + size]: ske]
        data = self.pak('PAK', 'QB') + self.pak('PAK', 'QB', 'PAB')
        # By the start of the .pak's name. The first is not listed and fits best; Aerosmith does not list the other two.
        self.skeletons = {'skeleton': 0x4AB3992F, 'satan': 0x2D27CC8D, 'aero_guitar': 0x31FAB7D0}
        for kind, _, _, start, size in pak_entries(data):
            if kind == crc('.qb') and struct.pack('>I', PROFILES) in data[start:start + size]:
                for row in read_script(data[start:start + size]).get(PROFILES, []):
                    name = row[crc('name')].lower().replace('bret', 'brett')
                    self.skeletons[name], self.skeletons[name + '_2'] = row[crc('skeleton')], row.get(SECOND_OUTFIT, row[crc('skeleton')])

    def path(self, folder, name, end='PAK'):
        return os.path.join(self.root, folder, f'{name.lower()}.{end.lower()}.xen' if self.xbox else f'{name.upper()}.{end}.PS3')

    def pak(self, *path):
        with open(self.path(*path), 'rb') as f:
            return zlib.decompress(f.read(), -15) if self.xbox else f.read()

    def list(self):
        found = []
        for file in sorted(os.listdir(os.path.join(self.root, 'PAK'))):
            name, _, end = file.lower().partition('.')
            if end in ('pak.ps3', 'pak.xen') and '_vram' not in name and not re.match('qb|crowd' if self.xbox else 'qb', name):
                pak = self.pak('PAK', name)
                if (self.xbox or pak[:4] == struct.pack('>I', crc('.qb'))) and any(e[0] == crc('.skin') for e in pak_entries(pak)):
                    found.append(name)
        return found

    def export(self, name, path):
        before = set(self.files)
        if self.xbox:
            pak = self.pak('PAK', name)
            for kind, key, short, start, size in pak_entries(pak):
                if kind in (crc('.skin'), crc('.tex')):
                    self.add('.skin' if kind == crc('.skin') else '.tex', key, short,
                             [lambda start=start, size=size: pak[start:start + size], lambda: b''])
        else:
            self.add_pak(self.path('PAK', name))
        exporter = Exporter(self)
        # Some guitars are called like the player, whose own files have a number after the name then.
        numbered = os.path.exists(self.path('PAK', name + '_1'))
        matches = [n for n in self.skeletons if name.startswith(n + '_') or name == n and not numbered]
        if matches:
            exporter.add_skeleton(self.skeletons[max(matches, key=len)])
        for kind, key in sorted(set(self.files) - before, key=str):
            if kind == '.skin' and ('.tex', key) in self.files:  # its short name, which the two have in common
                exporter.add_model(key)
        exporter.glb.save(path)


# --- Scripts

PROFILES, SECOND_OUTFIT = 0xDC911D21, 0x3E4C508D  # Guitar Hero 3's list of characters, and the skeleton for their other clothes

def read_value(b, kind, o):
    """A value in a script file (.qb): numbers, texts, names as checksums, lists, and structs as dicts by checksum."""
    v = u32(b, o)
    if kind in (1, 2):
        return struct.unpack_from('>i' if kind == 1 else '>f', b, o)[0]
    if kind == 3:
        return b[v:b.index(b'\0', v)].decode('latin1')
    if kind in (5, 6):
        return struct.unpack_from(f'>{kind - 3}f', b, v + 4)
    if kind == 0xA:
        return read_struct(b, v)
    if kind == 0xC:
        kind, count, first = b[v + 2], u32(b, v + 4), u32(b, v + 8)
        if count == 1:
            return [read_value(b, kind, v + 8)]
        return [read_value(b, kind, first + 4 * i) for i in range(count)] if kind else []
    return v


def read_struct(b, o):
    """Fields without a name are gathered in a list under 0; they are flags, or structs to take more fields from."""
    fields, item = {0: []}, u32(b, o + 4)
    while item:
        kind = b[item + 1] & 0x3F if b[item + 1] & 0x80 else b[item + 2]  # Guitar Hero 3 has it one byte earlier
        key, value = u32(b, item + 4), read_value(b, kind, item + 8)
        if key:
            fields.setdefault(key, value)
        else:
            fields[0].append(value)
        item = u32(b, item + 12)
    return fields


def read_script(b):
    """{checksum of the name: value} of the global lists and structs in a .qb file."""
    found = {}
    for o in range(0x1C, len(b) - 19, 4):
        if b[o:o + 2] == b'\0\x20' and b[o + 2] in (0xA, 0xC) and u32(b, o + 8) == u32(b, 0x24) and not u32(b, o + 16):
            found[u32(b, o + 4)] = read_value(b, b[o + 2], o + 12)
    return found


class Characters:
    """The scripts' tables of characters, and of the parts they are made of.

    An appearance has a part, chosen by its desc_id, for each slot, such as CAS_Male_Hair or CAS_Guitar_Body. The parts
    of a slot are in the table with the slot's name. CAS_Full_Body holds the rockers and stars that are one model.
    """

    def __init__(self, game):
        self.game, self.names, self.tables = game, game.names, {}
        folder = os.path.join(game.root, 'COMPRESSED', 'PS3', 'PAK', 'QB')
        with open(folder + '.PAK.PS3', 'rb') as f:
            pak = inflate(f.read())
        with open(folder + '.PAB.PS3', 'rb') as f:
            pab = inflate(f.read())
        # The .pab starts where the first file does, wherever the starts are counted from.
        entries = list(pak_entries(pak, data_apart=u32(pak, 4) == 0))
        for kind, _, _, start, size in entries:
            data = pab[start - entries[0][3]:][:size]
            if any(struct.pack('>I', crc(name)) in data for name in ('desc_id', 'color_lookup_table')):
                self.tables.update(read_script(data))
        self.all = {}
        for table in self.tables.values():
            for row in table if isinstance(table, list) else ():
                if isinstance(row, dict) and isinstance(row.get(crc('appearance')), dict):
                    self.all[row.get(crc('name'), 0)] = row[crc('appearance')]
        for row in self.tables.get(crc('CAS_Full_Body'), []):
            self.all.setdefault(row[crc('desc_id')], {crc('CAS_Full_Body'): row})

    def get(self, struct, name, default=None):
        """A field of a struct, or of the shared structs that it refers to."""
        if crc(name) in struct:
            return struct[crc(name)]
        for other in struct.get(0, []):
            if isinstance(other := self.tables.get(other) if isinstance(other, int) else other, dict):
                if (value := self.get(other, name)) is not None:
                    return value
        return default

    def model(self, part):
        """The checksum of the path of a part's model; the older scripts have the path itself."""
        path = self.get(part, 'mesh')
        key = crc(path.split('.')[0]) if isinstance(path, str) else path
        return key if ('.skin', key) in self.game.files else None  # a few parts were left out of the games

    def key(self, name):
        return next((k for k in (crc(name), int(name, 16) if len(name) == 8 and set(name) <= set('0123456789abcdef') else 0)
                     if k in self.all), None)

    def part(self, slot, desc_id):
        return next((row for row in self.tables.get(slot, []) if isinstance(row, dict)
                     and row.get(crc('desc_id')) == desc_id), {0: []})

    def parts(self, name, group):
        """[(slot name, choice, part)] of a character: the body, or their guitar, bass, drums or mic."""
        found = {}
        for slot, choice in self.all[self.key(name)].items():
            slot_name = self.names.get(slot, '').lower()
            kind = next((g for g in ('guitar', 'bass', 'drums', 'mic') if g in slot_name), 'body')
            if kind == group and isinstance(choice, dict) and crc('desc_id') in choice:
                found[slot_name] = choice, self.part(slot, choice[crc('desc_id')])
        for slot_name in [n for n in found if n.endswith('_hat_hair')]:
            del found[slot_name]
        for sex in ('male', 'female'):  # a hat goes with a version of the hair that fits under it
            hair, hat = (found.get(f'cas_{sex}_{n}', ({}, {0: []})) for n in ('hair', 'hat'))
            if self.model(hat[1]) and (under := self.get(hair[1], 'hat_hair')):
                found[f'cas_{sex}_hair'] = hair[0], self.part(crc(f'cas_{sex}_hat_hair'), under)
        return [(slot_name, *value) for slot_name, value in found.items()]

    def colour(self, key):
        row = self.tables[crc('color_lookup_table')].get(key)
        return np.array(row[crc('diffuse')], 'f4') / 255 if row else None


# --- Models

NONE = 0xFFFFFFFF

# Where the mesh records keep each field. bulk: the byte that says which of the two halves holds the triangles.
MESH = {
    'GH3': dict(size=128, uvs=0x40, flags=0x18, material=0x14, counts=0x24, indices=0x5C, skin=0x60),
    'WT': dict(size=112, uvs=0x10, flags=0x24, stride=0x2B, bulk=0x2D, material=0x34, counts=0x44, indices=0x54, skin=0x58),
    'GHM': dict(size=144, uvs=0x10, flags=0x24, stride=0x2B, bulk=0x45, material=0x4C, counts=0x5C, indices=0x2C, skin=0x70),
    'GH5': dict(size=144, uvs=0x10, flags=0x24, stride=0x2F, bulk=0x49, material=0x50, counts=0x60, indices=0x30, skin=0x70),
    'WOR': dict(size=144, uvs=0x18, flags=0x24, stride=0x1C, bulk=0x49, material=0x50, counts=0x7A, indices=0x30, skin=0x68),
}


def header_size(s):
    return 0x80 if u32(s, 0x80) and not u32(s, 0x20) else 0x20


def scene_start(s, header):
    """Where the scene, which the offsets below count from, starts: after the materials and some padding."""
    end = header + u32(s, header + 4)
    if u32(s, end) == 0xBABEFACE:
        return end + 8 + u32(s, end + 4)
    return header + ((u32(s, header + 4) + 127) & ~127)


def read_materials(s, header, names=0):
    """names: bytes that the records have more near their start."""
    materials, o = {}, header + 0x10
    for _ in range(u16(s, header + 2)):
        at = o + names
        colours, textures = u32(s, at + 0x84), u32(s, at + 0x8C)
        materials[u32(s, o)] = dict(
            textures=[u32(s, o + textures + 4 * i) for i in range(u32(s, at + 0x88))],
            colours=[struct.unpack_from('>4f', s, o + colours + 16 * i) for i in range(u32(s, at + 0x80))],
            flags=u32(s, at + 0x9C), blend=u32(s, at + 0xA8), cutoff=s[at + 0xB8])
        o += u32(s, at + 0x94)
    return materials


def unpack_normals(packed):
    def part(shift, bits):
        v = ((packed >> shift) & ((1 << bits) - 1)).astype('f4') / (1 << (bits - 1))
        return np.where(v > 1, v - 2, v)
    n = np.stack([part(0, 11), part(11, 11), part(22, 10)], 1)
    return n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-6)


def read_skin(s, offset, count):
    """Positions, normals, and up to 3 bones and weights per vertex; stored in groups that share their bones."""
    position, normal = np.zeros((count, 3), 'f4'), np.zeros((count, 3), 'f4')
    bones, weights = np.zeros((count, 4), 'u1'), np.zeros((count, 4), 'f4')
    blocks, offset, before = u32(s, offset + 16), offset + 32, 0
    if not blocks:  # there is one, on the Xbox 360
        blocks, offset = 1, offset - 16
    for _ in range(blocks):  # each block numbers its vertices from 0
        groups, offset, last = sum(struct.unpack_from('>3I', s, offset + 4)), offset + 16, before
        for _ in range(groups):
            n = u32(s, offset)
            raw = np.frombuffer(s, np.uint8, 32 * n, offset + 16).reshape(n, 32)
            vertex = before + raw[:, 28:30].copy().view('>u2')[:, 0].astype(int)
            if raw[0, 28:].tobytes() == b'\xba\xad\xf0\x0d':  # the Xbox 360 has them in order
                vertex = last + np.arange(n)
            second, first = raw[:, 12:16].copy().view('>u2').T / 65535
            position[vertex] = raw[:, :12].copy().view('>f4')
            normal[vertex] = unpack_normals(raw[:, 16:20].copy().view('>u4')[:, 0].astype('u4'))
            bones[vertex] = np.frombuffer(s, np.uint8, 4, offset + 4)
            weights[vertex, :3] = np.stack([first, second, np.maximum(0, 1 - first - second)], 1)
            offset, last = offset + 16 + 32 * n, last + n
        before = last
    for i, j in ((0, 1), (0, 2), (1, 2)):  # the same bone twice is not allowed in glTF
        same = bones[:, i] == bones[:, j]
        weights[same, i] += weights[same, j]
        weights[same, j] = 0
    bones[weights == 0] = 0
    return position, normal, bones, weights / np.maximum(weights.sum(1, keepdims=True), 1e-6)


def read_triangles(index, count):
    """Lists stay as they are; strips are separated by an index past the end."""
    if not len(index) or index.max() < count:
        return index[:len(index) // 3 * 3].reshape(-1, 3)
    found, strip = [], []
    for i in index.tolist() + [0xFFFF]:
        if i >= count:
            found += [strip[k - 2:k + 1] if k % 2 == 0 else strip[k - 2:k + 1][::-1] for k in range(2, len(strip))]
            strip = []
        else:
            strip.append(i)
    return np.array([t for t in found if len(set(t)) == 3], 'i4').reshape(-1, 3)


def read_model(kind, s, bulk):
    """Meshes of a .skin: dicts with positions, normals, uvs, triangles, bones, weights and a material."""
    header = header_size(s)
    materials, scene, at = read_materials(s, header, 0x30 if kind == 'GH3' else 0), scene_start(s, header), MESH[kind]
    records, meshes = scene + u32(s, scene + 0x80), []
    xbox = 32 if kind == 'GH3' and not bulk else 0  # bytes in front of each block there
    bulk = s[scene:] if xbox else bulk
    for i in range(u32(s, scene + 0x4C)):
        m = records + at['size'] * i
        index_count, count = u16(s, m + at['counts']), u16(s, m + at['counts'] + 2)
        if not count or not index_count:
            continue
        skin, uv_sets = u32(s, m + at['skin']), bin(u16(s, m + at['flags'])).count('1')
        rigid = 8 if kind == 'WOR' and skin == NONE else 0  # Warriors of Rock lists rigid vertices just before
        stride = u32(s, m + 0x4C) // count if kind == 'GH3' else s[m + at['stride'] - rigid]
        raw = np.frombuffer(bulk, np.uint8, stride * count, u32(s, m + at['uvs'] - rigid) + xbox).reshape(count, stride)
        first_uv = stride - 4 * uv_sets
        if xbox:
            uv_sets, first_uv = 1, s[m + 0x1A] - (0 if skin == NONE else 32)
        uvs = np.nan_to_num(raw[:, first_uv:first_uv + 4].copy().view('>f2').astype('f4')) if uv_sets else np.zeros((count, 2), 'f4')
        in_bulk = kind == 'GH3' or not s[m + at['bulk']] & 0xC0
        index = np.frombuffer(bulk if in_bulk else s, '>u2', index_count,
                              u32(s, m + at['indices']) + (xbox if in_bulk else scene)).astype('i4')
        if skin != NONE:
            position, normal, bones, weights = read_skin(s, scene + skin, count)
        else:
            size = 6 if rigid else 12  # half or whole floats
            position = raw[:, :size].copy().view('>f2' if rigid else '>f4').astype('f4')
            normal = unpack_normals(raw[:, size:size + 4].copy().view('>u4')[:, 0].astype('u4'))
            bones = weights = None
        meshes.append(dict(position=position, normal=normal, uvs=uvs, bones=bones, weights=weights,
                           triangles=read_triangles(index, count), record=i,
                           material=dict(materials[u32(s, m + at['material'])], key=u32(s, m + at['material']))))
    return meshes


def read_hiding(s):
    """What a part hides of a character's other parts: its own two flag words, and the flags that remove each of its
    triangles, as rows of (word 0, word 1, mesh record, first index)."""
    o = u32(s, 0) + header_size(s)
    if not u32(s, 0) or o > len(s) - 20:  # Guitar Hero 3 has nothing there
        return (0, 0), np.zeros((0, 4), 'i8')
    count, first = u32(s, o + 4), u32(s, o + 8)
    rows = np.frombuffer(s, np.uint8, 20 * count, o + first).reshape(count, 20)
    words, places = rows.copy().view('>u4').astype('i8'), rows.copy().view('>u2')
    return struct.unpack_from('>2I', s, o + 12), np.stack([words[:, 0], words[:, 1], places[:, 4], words[:, 4]], 1)


def read_skeleton(b):
    """[(name key, parent index or None, position, rotation xyzw, inverse bind matrix)], relative to the parent."""
    count = u16(b, 6)
    position, rotation, inverse, names, parents = (u32(b, o) for o in (0x28, 0x2C, 0x24, 0x10, 0x14))
    keys = [u32(b, names + 4 * i) for i in range(count)]
    floats = lambda o, *shape: np.frombuffer(b, '>f4', int(np.prod(shape)), o).reshape(shape).astype('f4')
    # Matrices have row vectors, whose memory layout is that of glTF's column vectors. Rotations turn the other way.
    return [(keys[i], keys.index(p) if (p := u32(b, parents + 4 * i)) in keys else None, t[:3], q * [-1, -1, -1, 1], m)
            for i, t, q, m in zip(range(count), floats(position, count, 4), floats(rotation, count, 4),
                                  floats(inverse, count, 16))]


CLOTH_SPACING = 0.06  # metres between the bones of simulated cloth, as each costs the game time


def read_cloth(b):
    """The cloths of a .clt, which are the hair and loose clothes that Warriors of Rock simulates: (positions of the
    particles, whether each can move, pairs that are tied together, meshes). meshes: by checksum of the material, the
    vertices that follow the cloth, the three particles that each follows, and their shares in it."""
    cloths, base = [], 16
    for _ in range(u32(b, 0)):
        head = struct.unpack_from('>16I', b, base)
        particles = np.frombuffer(b, '>f4', 24 * head[5], base + head[6]).reshape(-1, 24).astype('f4')
        ties = np.frombuffer(b, '>u4', 4 * head[9], base + head[10]).reshape(-1, 4)[:, :2].tolist()
        base, meshes = base + head[15], {}
        for i in range(u32(b, base + 4)):
            start, count, material = struct.unpack_from('>3I', b, base + 32 + 16 * i)
            if count:
                rows = np.frombuffer(b, np.uint8, 64 * count, base + start).reshape(count, 64)
                numbers = rows[:, 32:40].copy().view('>u2').astype(int)
                meshes[material] = numbers[:, 0], numbers[:, 1:], rows[:, 40:52].copy().view('>f4').astype('f4')
        cloths.append((particles[:, :3], particles[:, 20] > 0, ties, meshes))
        base += u32(b, base + 20)
    return cloths


def walk(positions, free, ties, starts, length):
    """The particles by their way from the starts along the ties, nearest first: {particle: (way, the one before it)}."""
    near = {i: [] for i in range(len(positions))}
    for a, b in ties:
        step = length(float(np.linalg.norm(positions[a] - positions[b])))
        near[a].append((step, b))
        near[b].append((step, a))
    ways, queue = {}, [(0, i, i) for i in starts]
    while queue:
        way, i, before = heapq.heappop(queue)
        if i not in ways:
            ways[i] = way, before
            for step, other in near[i]:
                if free[other]:
                    heapq.heappush(queue, (way + step, other, i))
    return ways


def hang_up(positions, free, ties):
    """Thins the cloth out and turns it into strands: ({free particle: the one that stands for it}, {of those, each: the
    one it hangs from}). The latter are ordered from the fixed ones on."""
    fixed = np.flatnonzero(~free).tolist()
    stands = {i: i for i in fixed}
    for i in reversed(walk(positions, free, ties, fixed, float)):  # the tips first, to keep the length
        if i not in stands:
            for other, (way, _) in walk(positions, free, ties, [i], float).items():
                if way < CLOTH_SPACING:
                    stands.setdefault(other, i)
    ties = {(stands[a], stands[b]) for a, b in ties if a in stands and b in stands}
    ways = walk(positions, free, ties, fixed, lambda step: step * step)  # squared, or they would skip particles
    parents = {i: before for i, (_, before) in ways.items() if i != before}
    return {i: stand for i, stand in stands.items() if stand in parents}, parents


# --- Textures

def decode_dxt(data, width, height, form):
    """RGBA pixels of a DXT1 (form 1, or 2 with see-through pixels) or DXT5 (5, or 6 for normal maps) image."""
    alpha = form >= 5
    across, down = (width + 3) // 4, (height + 3) // 4
    block = np.frombuffer(data, np.uint8, across * down * (16 if alpha else 8)).reshape(across * down, -1)
    colour = block[:, -8:]
    ends = colour[:, :4].copy().view('<u2').astype(int)
    rgb = np.stack([(ends >> 11) * 255 // 31, (ends >> 5 & 63) * 255 // 63, (ends & 31) * 255 // 31], 2)
    a, b = rgb[:, 0], rgb[:, 1]
    thirds = (alpha | (ends[:, 0] > ends[:, 1]))[:, None]
    palette = np.stack([a, b, np.where(thirds, (2 * a + b) // 3, (a + b) // 2), np.where(thirds, (a + 2 * b) // 3, 0)], 1)
    opaque = np.full((len(block), 4), 255)
    opaque[~thirds[:, 0], 3] = 0
    palette = np.concatenate([palette, opaque[:, :, None]], 2)
    codes = colour[:, 4:].copy().view('<u4').astype('u8') >> np.arange(0, 32, 2, 'u8') & 3
    pixels = np.take_along_axis(palette, codes[:, :, None].astype(int), 1)
    if alpha:
        first, last = (block[:, i:i + 1].astype(int) for i in (0, 1))
        step = np.arange(1, 7)
        long = ((7 - step) * first + step * last) // 7
        short = np.concatenate([((5 - step[:4]) * first + step[:4] * last) // 5, first * 0, first * 0 + 255], 1)
        levels = np.concatenate([first, last, np.where(first > last, long, short)], 1)
        bits = np.concatenate([block[:, 2:8], np.zeros((len(block), 2), 'u1')], 1).copy().view('<u8')
        pixels[:, :, 3] = np.take_along_axis(levels, (bits >> np.arange(0, 48, 3, 'u8') & 7).astype(int), 1)
    image = pixels.reshape(down, across, 4, 4, 4).swapaxes(1, 2).reshape(down * 4, across * 4, 4)
    return image[:height, :width].astype('u1')


def untile(data, width, height, dxt):
    """An Xbox 360 texture's largest picture in the usual order of its rows and bytes."""
    block, size = (4, 16 if dxt >= 5 else 8) if dxt else (1, 4)
    across, down = -(-width // block), -(-height // block)
    x, y = np.meshgrid(np.arange(across), np.arange(down))
    if min(width, height) <= 16:  # kept among its smaller versions
        x, y = (x, y + 16 // block) if width > height else (x + 16 // block, y)
    pitch, log = (across + 31) // 32, size.bit_length() - 1
    macro = (x // 32 + y // 32 * pitch) << (log + 7)
    micro = ((x & 7) + ((y & 14) << 2)) << log
    offset = macro + ((micro & ~15) << 1) + (micro & 15) + ((y & 1) << 4)
    place = ((offset & ~511) << 3) + ((y & 16) << 7) + ((offset & 448) << 2) + ((((y & 8) >> 2) + (x >> 3) & 3) << 6) + (offset & 63)
    raw = np.frombuffer(data, np.uint8)[place[..., None] + np.arange(size)]
    return raw.tobytes() if not dxt else raw.reshape(-1, 2)[:, ::-1].tobytes()


def swizzled(width, height):
    """Where each pixel is in an uncompressed texture: the bits of x and y take turns, up to the shorter side."""
    x, y = np.meshgrid(np.arange(width), np.arange(height))
    place, bit = np.zeros_like(x), 0
    for i in range(12):
        for value, size in ((x, width), (y, height)):
            if 1 << i < size:
                place |= (value >> i & 1) << bit
                bit += 1
    return place


def read_image(header, entry, data):
    if header[entry + 1] == 40:  # Xbox 360
        width, height, form = u16(header, entry + 8), u16(header, entry + 10), header[entry + 22]
        data = untile(header[u32(header, entry + 36):], width, height, form)
        if form == 6:  # normal maps: two pictures of one channel, which the PlayStation 3 has in alpha and green
            halves = np.frombuffer(data, np.uint8).reshape(-1, 2, 8)
            x, y = (decode_dxt(np.concatenate([halves[:, i], halves[:, i] * 0], 1).tobytes(), width, height, 5)[:, :, 3] for i in (0, 1))
            return np.stack([y, y, y, x], 2)
        return decode_dxt(data, width, height, form) if form else np.frombuffer(data, np.uint8).reshape(height, width, 4)[:, :, [1, 2, 3, 0]]
    width, height, bits, form = u16(header, entry + 8), u16(header, entry + 10), header[entry + 21], header[entry + 22]
    data = data[u32(header, entry + 28):]
    if form:
        return decode_dxt(data, width, height, form)
    if bits == 16:
        value = np.frombuffer(data, '>u2', width * height)[swizzled(width, height)].astype(int)
        return np.stack([*((value >> shift & 31) * 255 // 31 for shift in (10, 5, 0)), value * 0 + 255], 2).astype('u1')
    return np.frombuffer(data, np.uint8, width * height * 4).reshape(-1, 4)[swizzled(width, height)][:, :, [1, 2, 3, 0]]


def png(pixels):
    height, width, channels = pixels.shape
    rows = np.concatenate([np.zeros((height, 1), 'u1'), pixels.reshape(height, -1)], 1).tobytes()
    chunk = lambda kind, d: struct.pack('>I', len(d)) + kind + d + struct.pack('>I', zlib.crc32(kind + d))
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>2I5B', width, height, 8, 6 if channels == 4 else 2, 0, 0, 0))
            + chunk(b'IDAT', zlib.compress(rows, 6)) + chunk(b'IEND', b''))


# --- glTF

class Glb:
    """Collects the parts of one .glb file."""

    def __init__(self):
        self.blob = bytearray()
        self.json = dict(asset=dict(version='2.0', generator='extract_models.py'), scene=0, scenes=[dict(nodes=[])],
                         nodes=[], meshes=[], accessors=[], bufferViews=[], materials=[], textures=[], images=[],
                         samplers=[dict(magFilter=9729, minFilter=9987)])

    def view(self, data):
        self.blob += bytes(-len(self.blob) % 4)
        self.json['bufferViews'].append(dict(buffer=0, byteOffset=len(self.blob), byteLength=len(data)))
        self.blob += data
        return len(self.json['bufferViews']) - 1

    def accessor(self, values, kind, bounds=False):
        types = {'f4': 5126, 'u4': 5125, 'u2': 5123, 'u1': 5121}
        values = np.ascontiguousarray(values)
        entry = dict(bufferView=self.view(values.astype('<' + values.dtype.str[1:]).tobytes()), type=kind,
                     componentType=types[values.dtype.str[1:]], count=len(values))
        if bounds:
            entry.update(min=values.min(0).tolist(), max=values.max(0).tolist())
        self.json['accessors'].append(entry)
        return len(self.json['accessors']) - 1

    def texture(self, pixels, name):
        self.json['images'].append(dict(bufferView=self.view(png(pixels)), mimeType='image/png', name=name))
        self.json['textures'].append(dict(sampler=0, source=len(self.json['images']) - 1))
        return len(self.json['textures']) - 1

    def node(self, **values):
        self.json['nodes'].append(values)
        return len(self.json['nodes']) - 1

    def save(self, path):
        self.json['buffers'] = [dict(byteLength=len(self.blob))]
        text = json.dumps({k: v for k, v in self.json.items() if v != []}, separators=(',', ':')).encode()
        text += b' ' * (-len(text) % 4)
        self.blob += bytes(-len(self.blob) % 4)
        with open(path, 'wb') as f:
            f.write(struct.pack('<4s2I', b'glTF', 2, 28 + len(text) + len(self.blob)))
            f.write(struct.pack('<I4s', len(text), b'JSON') + text + struct.pack('<I4s', len(self.blob), b'BIN\0') + self.blob)


NORMAL_MAP = 1


class Exporter:
    def __init__(self, game):
        self.game, self.glb, self.textures = game, Glb(), {}
        self.swaps, self.tints, self.paint = {}, {}, {}  # by checksum of the texture, or of the material

    def find_texture(self, key, own):
        """(header, entry offset, data, is a normal map) of a texture in the model's own .tex, or a shared file."""
        for header, data in (own, *self.game.shared):
            for i in range(u16(header, 6)):
                entry = u32(header, 8) + header[u32(header, 8) + 1] * i
                if u32(header, entry + 4) == key:
                    return header, entry, data, header[entry + 3] == NORMAL_MAP
        if ('.img', key) in self.game.files:
            header, data = self.game.load('.img', key)
            return header, 0, data, header[3] == NORMAL_MAP
        return None

    def add_material(self, material, own):
        """Uses the first colour texture and the first normal map; specular and reflection maps are left out."""
        found = {}
        for key in material['textures']:
            key = self.swaps.get(key, key)
            if texture := self.find_texture(key, own):
                found.setdefault(texture[3], (key, texture))
        # The shader's numbers are listed as colours too, with zeros after them.
        colour = next((c for c in material['colours'] if (c[3] == 1 if self.game.kind == 'GH3' else c[3])), (1, 1, 1))[:3]
        colour = self.tints.get(material['key'], colour)
        base, layers = self.paint.get(material['key'], (None, []))
        if base and (texture := self.find_texture(base, own)):
            found[False] = base, texture
        result = dict(name=self.game.names.get(material['key'], self.name), doubleSided=bool(material['flags'] & 8),
                      pbrMetallicRoughness=dict(metallicFactor=0, roughnessFactor=0.7,  # glTF's factor is linear
                                                baseColorFactor=[*(np.clip(colour, 0, 1) ** 2.2).tolist(), 1]))
        if material['cutoff']:
            result.update(alphaMode='MASK', alphaCutoff=material['cutoff'] / 255)
        elif material['blend']:
            result.update(alphaMode='BLEND')
        for normal_map, (key, texture) in found.items():
            name = (key, material['key']) if layers and not normal_map else key
            if name not in self.textures:
                pixels = read_image(*texture[:3])
                if normal_map:
                    x, y = pixels[:, :, 3] / 127.5 - 1, pixels[:, :, 1] / 127.5 - 1
                    z = np.sqrt(np.clip(1 - x * x - y * y, 0, 1))
                    pixels = np.clip((np.stack([x, y, z], 2) + 1) * 127.5, 0, 255).astype('u1')
                else:
                    for layer in layers:
                        pixels = self.paint_over(pixels, *layer)
                self.textures[name] = self.glb.texture(pixels, self.game.names.get(key, f'{key:08x}').split('/')[-1])
            index = dict(index=self.textures[name])
            if normal_map:
                result['normalTexture'] = index
            else:
                result['pbrMetallicRoughness']['baseColorTexture'] = index
        self.glb.json['materials'].append(result)
        return len(self.glb.json['materials']) - 1

    def paint_over(self, pixels, key, colour, strength):
        """Lays a (tinted) finish, picture or inlay over a texture; repeats or skips pixels where the sizes differ."""
        if ('.img', key) not in self.game.files:
            return pixels
        header, data = self.game.load('.img', key)
        layer = read_image(header, 0, data)
        height, width = pixels.shape[:2]
        layer = layer[np.arange(height) * len(layer) // height][:, np.arange(width) * layer.shape[1] // width]
        alpha = layer[:, :, 3:] / 255 * strength
        rgb = pixels[:, :, :3] * (1 - alpha) + layer[:, :, :3] * colour * alpha
        return np.concatenate([rgb.astype('u1'), pixels[:, :, 3:]], 2)

    def add_skeleton(self, name, extra=()):
        """extra: (skeleton, bones) of parts such as long hair, which bring their own places for some spare bones."""
        bones = read_skeleton(self.game.load('.ske', name)[0])
        for other, keys in extra:
            for i, bone in enumerate(read_skeleton(self.game.load('.ske', other)[0])):
                if bone[0] in keys and bones[i][0] == bone[0]:
                    bones[i] = bone
        self.bones = bones
        nodes = [self.glb.node(name=self.game.names.get(key, f'{key:08x}'), translation=t.tolist(), rotation=q.tolist())
                 for key, _, t, q, _ in bones]
        for node, (_, parent, *_) in zip(nodes, bones):
            if parent is None:
                self.glb.json['scenes'][0]['nodes'].append(node)
            else:
                self.add_child(nodes[parent], node)
        self.glb.json['skins'] = []
        self.add_skin(nodes, [m for *_, m in bones])

    def add_child(self, parent, node):
        self.glb.json['nodes'][parent].setdefault('children', []).append(node)

    def add_skin(self, joints, inverses):
        self.glb.json['skins'].append(dict(name='skeleton', joints=joints, skeleton=joints[0],
                                           inverseBindMatrices=self.glb.accessor(np.stack(inverses), 'MAT4')))
        return len(self.glb.json['skins']) - 1

    def add_cloth(self, meshes, cloths):
        """Makes bones out of the cloth simulation, which HairPhysics in our game then moves: one for each free particle,
        that starts at the particle it hangs from and points at it. Changes the meshes to match and returns their skin."""
        meshes = {mesh['material']['key']: mesh for mesh in meshes}
        joints, inverses, holders = list(self.glb.json['skins'][0]['joints']), [m for *_, m in self.bones], {}
        nodes = self.glb.json['nodes']

        def body(bone):  # the spare bones are hair themselves
            while self.game.names.get(self.bones[bone][0], '').lower().startswith('bone_acc'):
                bone = self.bones[bone][1]
            return bone

        for positions, free, ties, followers in cloths:
            (stands, parents), roots = hang_up(positions, free, ties), {}
            for i, parent in parents.items():
                roots[i] = roots.get(parent, i)
            # Each strand is on the part of the body that its vertices moved with so far.
            votes = {root: np.zeros(len(self.bones)) for root in roots.values()}
            for material, (vertices, corners, shares) in followers.items():
                for vertex, corner, share in zip(vertices, corners.tolist(), shares):
                    for i, part in zip(corner, share):
                        if i in stands:
                            np.add.at(votes[roots[stands[i]]], meshes[material]['bones'][vertex], meshes[material]['weights'][vertex] * part)
            own, places = {}, {}
            for i, parent in parents.items():
                bone = body(int(votes[roots[i]].argmax()))
                inverse = inverses[bone].reshape(4, 4).copy()  # transposed: the last row is the translation
                places[i] = positions[parent] @ inverse[:3, :3] + inverse[3, :3]
                if parent in own:
                    holder, place = joints[own[parent]], places[i] - places[parent]
                else:
                    if bone not in holders:
                        # HairPhysics lets long strands right on the head hang freely, but these have a shape to keep.
                        holders[bone] = self.glb.node(name=f'Bone_Cloth_{len(nodes)}')
                        self.add_child(joints[bone], holders[bone])
                    holder, place = holders[bone], places[i]
                own[i] = len(joints)
                joints.append(self.glb.node(name=f'Bone_ACC_Cloth_{len(nodes)}', translation=place.tolist()))
                self.add_child(holder, joints[-1])
                if i not in parents.values():  # marks the tip, as HairPhysics wants to know where the last bone points
                    tip = positions[i] @ inverse[:3, :3] + inverse[3, :3] - places[i]
                    self.add_child(joints[-1], self.glb.node(name=f'Bone_ACC_Cloth_{len(nodes)}', translation=tip.tolist()))
                inverse[3, :3] -= places[i]
                inverses.append(inverse.ravel())

            for material, (vertices, corners, shares) in followers.items():
                mesh = meshes[material]
                bones, weights = mesh['bones'].astype('u2'), mesh['weights'].copy()
                for vertex, corner, share in zip(vertices, corners.tolist(), shares):
                    total = {}
                    for i, part in zip(corner, share.tolist()):
                        for bone, weight in [(own[stands[i]], 1)] if i in stands else zip(mesh['bones'][vertex].tolist(), mesh['weights'][vertex].tolist()):
                            total[bone] = total.get(bone, 0) + part * weight
                    most = sorted(((w, b) for b, w in total.items() if w > 0), reverse=True)[:4]
                    bones[vertex], weights[vertex] = 0, 0
                    for n, (weight, bone) in enumerate(most):
                        bones[vertex, n], weights[vertex, n] = bone, weight / sum(w for w, _ in most)
                mesh['bones'], mesh['weights'] = bones, weights
        return self.add_skin(joints, inverses)

    def add_model(self, key, hide=(0, 0), **place):
        """hide: the flags of the triangles to leave out. place: translation and rotation of the node."""
        header, bulk = self.game.load('.skin', key)
        path = key if isinstance(key, str) else self.game.names.get(key, f'{key:08x}')
        self.name = path.split('/')[-1].split('.')[0].lower()
        own = self.game.load('.tex', key) if ('.tex', key) in self.game.files else (bytes(8), b'')
        rows = read_hiding(header)[1]
        rows = rows[(rows[:, 0] & hide[0] | rows[:, 1] & hide[1]) > 0]
        meshes, primitives, skin = read_model(self.game.kind, header, bulk), [], 0
        cloth = '.clt', zlib.crc32(b'.clt', key ^ NONE) ^ NONE if isinstance(key, int) else None  # of the path with this end
        if cloth in self.game.files and 'skins' in self.glb.json:
            skin = self.add_cloth(meshes, read_cloth(self.game.load(*cloth)[0]))
        for mesh in meshes:
            triangles = np.delete(mesh['triangles'], np.unique(rows[rows[:, 2] == mesh['record'], 3] // 3), 0)
            if not len(triangles):
                continue
            attributes = dict(POSITION=self.glb.accessor(mesh['position'], 'VEC3', bounds=True),
                              NORMAL=self.glb.accessor(mesh['normal'], 'VEC3'),
                              TEXCOORD_0=self.glb.accessor(mesh['uvs'], 'VEC2'))
            if mesh['bones'] is not None and 'skins' in self.glb.json:
                attributes.update(JOINTS_0=self.glb.accessor(mesh['bones'], 'VEC4'),
                                  WEIGHTS_0=self.glb.accessor(mesh['weights'], 'VEC4'))
            primitives.append(dict(attributes=attributes, material=self.add_material(mesh['material'], own),
                                   indices=self.glb.accessor(triangles.astype('u4').ravel(), 'SCALAR')))
        if not primitives:
            return
        self.glb.json['meshes'].append(dict(name=self.name, primitives=primitives))
        node = dict(name=self.name, mesh=len(self.glb.json['meshes']) - 1, **place)
        if 'JOINTS_0' in primitives[0]['attributes']:
            node['skin'] = skin
        self.glb.json['scenes'][0]['nodes'].append(self.glb.node(**node))

    def add_character(self, characters, name, group='body'):
        """Puts a character, or one of their instruments, together from the parts that the scripts list."""
        get, parts = characters.get, characters.parts(name, group)
        for _, choice, part in parts:
            if get(part, 'replace'):
                self.swaps[get(part, 'replace')] = get(part, 'with')
            for n, material in enumerate(get(part, 'materials', []), 1):
                colour = characters.colour(get(get(choice, 'chosen_materials', {}), f'material{n}'))
                if colour is not None:
                    self.tints[material] = colour
            for materials in get(part, 'material_groups', []):  # such as skin, by the group's name
                colour = characters.colour(get(choice, 'chosen_materials', {}).get(get(materials, 'desc_id')))
                if colour is not None:
                    self.tints.update(dict.fromkeys(get(materials, 'materials', []), colour))
            for cap in get(choice, 'cap') or get(part, 'default_cap') or []:
                layers = []
                for layer in [*get(cap, 'pre_layer', []), *get(cap, 'post_layer', [])]:
                    colour = characters.colour(get(layer, 'color'))
                    layers.append((get(layer, 'texture'), 1 if colour is None else colour, get(layer, 'a', 100) / 100))
                on_top = crc('cas_1') in cap[0]  # make-up and prints, which the games keep in a texture of their own
                # Warriors of Rock names the material only in the part's own list
                painted = get(cap, 'material') or next((get(c, 'material') for c in get(part, 'cap_textures', [])
                                                        if get(c, 'base_tex') == get(cap, 'base_tex')), None)
                self.paint[painted] = None if on_top else get(cap, 'base_tex'), layers

        skeletons = [get(part, 'skeleton_id') or get(part, 'skeleton') for _, _, part in parts]
        if skeleton := next(filter(None, skeletons), None):
            self.add_skeleton(skeleton, [(get(part, 'acc_skeleton'), get(part, 'acc_bones')) for _, _, part in parts
                                         if ('.ske', get(part, 'acc_skeleton')) in self.game.files])
        models, nodes = [mesh for _, _, part in parts if (mesh := characters.model(part))], []
        for mesh in models:
            if ('.mqb', mesh) in self.game.files:
                nodes = next(iter(read_script(self.game.load('.mqb', mesh)[0]).values()))
        flags = [read_hiding(self.game.load('.skin', mesh)[0])[0] for mesh in models]
        for mesh in models:
            self.add_model(mesh, [int(np.bitwise_or.reduce([f[i] for f in flags])) for i in (0, 1)])

        # Pickups, knobs and such sit on nodes of the instrument's body.
        body = {choice[crc('desc_id')] for _, choice, _ in parts}
        for _, _, part in parts:
            for placement in get(small := get(part, 'node_meshes', {}), 'placements', []):
                if body & set(get(placement, 'parents', [])):
                    for node in nodes:
                        for mesh in get(placement, 'meshes', []):
                            if (get(node, 'attachtype') == get(small, 'node_type') and get(node, 'set') == get(
                                    placement, 'node_set') and get(node, 'attachindex') in get(mesh, 'attach_indices', [])):
                                self.add_model(characters.model(mesh), translation=get(node, 'pos'),
                                               rotation=quaternion(get(node, 'orientation')))


def quaternion(angles):
    x, y, z = (np.array([np.sin(a / 2), np.cos(a / 2)]) for a in angles)
    return [float(v) for v in (x[0] * y[1] * z[1] - x[1] * y[0] * z[0], x[1] * y[0] * z[1] + x[0] * y[1] * z[0],
                               x[1] * y[1] * z[0] - x[0] * y[0] * z[1], x[1] * y[1] * z[1] + x[0] * y[0] * z[0])]


def main(root, command, *arguments):
    if any(os.path.exists(os.path.join(root, 'PAK', name)) for name in ('AXEL_1.PAK.PS3', 'qb.pak.xen')):
        game = GuitarHero3(root)
        if command == 'export':
            game.export(arguments[0].lower(), arguments[1])
        else:
            print('\n'.join(n for n in game.list() if not arguments or arguments[0].lower() in n))
        return
    game = Game(root)
    if command == 'list':
        print('\n'.join(n for n in game.all('.skin') if not arguments or arguments[0].lower() in n))
        return
    characters = Characters(game)
    if command == 'characters':
        for key in characters.all:
            name = game.names.get(key, f'{key:08x}')
            groups = {g: [game.names.get(m, str(m)).split('/')[-1] for _, _, part in characters.parts(name, g)
                          if (m := characters.model(part))] for g in ('body', 'guitar', 'bass', 'drums', 'mic')}
            if any(groups.values()):
                print(name, *(f'{g}: {", ".join(models)}' for g, models in groups.items() if models), sep='  ')
        return
    name, path, *skeleton = arguments
    exporter = Exporter(game)
    character, _, group = name.partition('/')
    if characters.key(character) and not skeleton:
        exporter.add_character(characters, character, group or 'body')
    else:
        if skeleton:
            exporter.add_skeleton(skeleton[0])
        for model in name.split('+'):
            exporter.add_model(model)
    exporter.glb.save(path)


if __name__ == '__main__':
    main(*sys.argv[1:])
