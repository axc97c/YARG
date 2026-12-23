"""Reads the archive and scene files of Guitar Hero 1 (PlayStation 2) and 2 (Xbox 360).

The archive is gen/main.hdr (a list of files, encrypted in Guitar Hero 2) with gen/main_0.ark; scenes are .rnd_ps2 and
.milo_xbox files, which hold named objects. Coordinates are in inches, right-handed with z up. The layout follows
Mackiloha and Onyx; the older objects of Guitar Hero 1 were worked out from its files.
"""
import struct
import zlib

import numpy as np


def decrypt(data):
    """Harmonix's stream cipher; the first four bytes are the key."""
    key, out = struct.unpack_from('<i', data)[0], bytearray(data[4:])
    for i in range(len(out)):
        q = int(key / 0x1F31D)
        key = (key - q * 0x1F31D) * 0x41A7 - q * 0xB14
        if key <= 0:
            key += 0x7FFFFFFF
        out[i] ^= key & 0xFF
    return bytes(out)


class Reader:
    def __init__(self, data):
        self.data, self.at = data, 0

    def take(self, kind):
        values = struct.unpack_from('<' + kind, self.data, self.at)
        self.at += struct.calcsize('<' + kind)
        return values if len(values) > 1 else values[0]

    def int(self): return self.take('I')
    def byte(self): return self.take('B')
    def float(self): return self.take('f')
    def bytes(self, n): self.at += n; return self.data[self.at - n:self.at]
    def name(self): return self.bytes(self.int()).decode('latin1')
    def names(self): return [self.name() for _ in range(self.int())]
    def matrix(self): return np.array(self.take('12f')).reshape(4, 3)  # x, y and z axes, position

    def array(self, kind, width):
        size = np.dtype(kind).itemsize * width
        return np.frombuffer(self.bytes(size * self.int()), kind).reshape(-1, width)

    def script(self):
        count = self.take('HI')[0]
        for _ in range(count):
            kind = self.int()
            if kind in (0x10, 0x11, 0x13):
                self.script()
            elif kind in (2, 5, 7, 0x12, 0x20, 0x21, 0x22, 0x23):
                self.name()
            else:
                self.int()

    def start(self, version):
        """What every object starts with: its version, type, properties and note."""
        found = self.int()
        assert found == version, f'version {found} instead of {version}'
        self.int()
        self.name()
        if self.byte():
            self.script()
        self.name()

    def transform(self):
        assert self.int() == 9
        local, world = self.matrix(), self.matrix()
        return dict(local=local, world=world, constraint=self.int(), target=self.name(), keep=self.byte(), parent=self.name())

    def draw(self):
        assert self.int() == 3
        return dict(showing=self.byte(), sphere=self.take('4f'), order=self.float())


def mesh(r):
    r.start(28)
    m = dict(transform=r.transform(), **r.draw(), material=r.name(), geometry=r.name(), unused=r.take('2I'))
    assert r.byte() == 0  # collision tree
    # Position, normal, colour (or bone weights), UV.
    m.update(vertices=r.array('<f4', 12), faces=r.array('<u2', 3).astype(int))
    r.bytes(r.int())  # sizes of the groups that the faces are drawn in
    bones = r.int() if len(r.data) - r.at >= 4 and r.data[r.at:r.at + 4] != bytes(4) else 0
    if bones:
        r.at -= 4
        names = [r.name() for _ in range(4)]
        m['bones'] = [(name, matrix) for name, matrix in zip(names, [r.matrix() for _ in range(4)]) if name]
    return m


def material(r):
    r.start(28)
    return dict(blend=r.int(), color=r.take('4f'), lit=r.byte(), prelit=r.byte(), depth=r.int(), cut=r.byte(),
                write_alpha=r.byte(), uv_from=r.int(), wrap=r.int(), uv_matrix=r.matrix(), texture=r.name(), next=r.name(),
                double=r.byte(), cull=r.byte(), emission=r.float(), specular=r.take('4f'), normal_map=r.name(),
                emission_map=r.name(), specular_map=r.name())


def texture(r):
    r.start(10)
    t = dict(size=r.take('3I'), path=r.name(), mip_bias=r.float(), kind=r.int(), external=r.byte())
    if len(r.data) - r.at >= 32:
        _, bits, encoding, _, width, height, _ = r.take('BBIBHHH')
        r.bytes(19)
        t.update(width=width, height=height, encoding=encoding, bits=bits, data=r.data[r.at:])
    return t


def group(r):
    r.start(12)
    assert r.int() == 4  # animation
    r.take('fI')
    return dict(transform=r.transform(), **r.draw(), children=r.names(), environment=r.name())


def transform(r):
    r.start(9)
    r.at = 0
    r.start(9)
    local, world = r.matrix(), r.matrix()
    return dict(transform=dict(local=local, world=world, constraint=r.int(), target=r.name(), keep=r.byte(), parent=r.name()))


def light(r):
    r.start(9)
    return dict(transform=r.transform(), color=r.take('4f')[:3], range=r.float(), kind=r.int())


def environment(r):
    r.start(5)
    return dict(lights=r.names(), ambient=r.take('4f')[:3])


def spotlight(r):
    r.start(25)
    s = dict(**r.draw(), transform=r.transform(), spot_scale=r.float(), spot_height=r.float(), cone=r.byte())
    s.update(zip(('length', 'bottom_radius', 'top_radius'), r.take('3f')), borders=r.take('3f'), material=r.name())
    s.update(lens=r.take('7f')[0], can=r.name())  # the lens is this far from the middle of its housing, the 'can'
    return s


def waypoint(r):
    r.start(3)
    r.draw()
    return dict(transform=r.transform())


def crowd(r):
    assert r.int() == 6
    r.at = r.data.index(b'.mesh') + 5
    r.take('IB')
    people = [(r.name(), r.take('3f')) for _ in range(r.int())]
    return dict(people=[name for name, _ in people], places=[r.array('<f4', 12).reshape(-1, 4, 3) for _ in people])


def shot(r):
    """A camera shot. Its keys follow properties that differ, so they are looked for."""
    assert r.int() == 27
    for start in range(0x80, len(r.data) - 80):
        r.at = start
        count, keys = r.int(), []
        if not 1 <= count <= 12:
            continue
        try:
            for _ in range(count):
                hold, move, _, fov = r.take('4f')
                place = r.matrix()
                if not 0.05 < fov < 2.6 or not np.allclose(np.linalg.norm(place[:3], axis=1), 1, atol=0.02):
                    break
                offset = r.take('5f')[:2]
                targets, _, parent = [[(r.int(), r.name(), r.name())[1:] for _ in range(n)] for n in (r.int(), 1, 1)]
                r.take('B5f')
                keys.append(dict(hold=hold, move=move, fov=fov, place=place, offset=offset, targets=targets, parent=parent[0]))
        except (struct.error, UnicodeDecodeError, IndexError):
            continue
        if len(keys) == count:
            return dict(keys=keys)
    return dict(keys=[])


# ---- Guitar Hero 1: the same objects in an older layout, returned with the same names. ----

def decrypt_old(data):
    """The stream cipher of the scripts of Guitar Hero 1; the first four bytes are the key."""
    key, table = struct.unpack_from('<I', data)[0], []
    for _ in range(249):
        low = (key * 0x41C64E6D + 0x3039) & 0xFFFFFFFF
        key = (low * 0x41C64E6D + 0x3039) & 0xFFFFFFFF
        table.append(key & 0x7FFF0000 | low >> 16)
    out, i, j = bytearray(data[4:]), 0, 103
    for n in range(len(out)):
        table[i] ^= table[j]
        out[n] ^= table[i] & 0xFF
        i, j = (i + 1) % 249, (j + 1) % 249
    return bytes(out)


def script(data):
    """A script as nested lists of names and numbers. Definitions and included files start with '#'."""
    r = Reader(decrypt_old(data))
    assert r.byte() == 1

    def items():
        out = []
        for _ in range(r.take('HI')[0]):
            kind = r.int()
            if kind in (0x10, 0x11, 0x13):
                out.append(items())
            elif kind in (2, 5, 7, 0x12) or 0x20 <= kind <= 0x23:
                out.append(('$' if kind == 2 else '#' if kind >= 0x20 else '') + r.name())
            else:
                out.append(r.float() if kind == 1 else r.take('i'))
        return out
    return items()


def old_version(r, version):
    found = r.int()
    assert found == version, f'version {found} instead of {version}'


def old_animation(r):
    """The names of the animations that this one also plays."""
    old_version(r, 0)
    for _ in range(r.int()):
        r.name(), r.take('2f')
    return r.names()


def old_transform(r):
    old_version(r, 8)
    local, world, holds = r.matrix(), r.matrix(), r.names()
    return dict(holds=holds, local=local, world=world, constraint=r.int(), target=r.name(), keep=r.byte(), parent=r.name())


def find_parents(objects):
    """Things mostly name themselves as their parent; the real one lists what it holds. The parts of a mesh are in no list,
    name it as their parent, and have its place."""
    held = {name: parent for parent, o in objects.items() for name in o.get('transform', {}).get('holds', []) if name != parent}
    for name, o in objects.items():
        whole = objects.get(o['transform']['parent']) if 'transform' in o else None
        if name in held:
            if 'transform' in o:
                o['transform']['parent'] = held[name]
        elif whole and whole is not o and np.allclose(o['transform']['world'], np.eye(4, 3)):
            o['transform']['world'] = whole['transform']['world']


def old_draw(r):
    old_version(r, 1)
    return dict(showing=r.byte(), children=r.names(), sphere=r.take('4f'), order=0)


def old_mesh(r):
    old_version(r, 25)
    m = dict(transform=old_transform(r), **old_draw(r), material=r.name(), geometry=r.name(), unused=r.take('2I'))
    assert r.byte() == 0
    m.update(vertices=r.array('<f4', 12), faces=r.array('<u2', 3).astype(int))
    r.bytes(r.int())
    if len(r.data) - r.at > 4 and r.data[r.at:r.at + 4] != bytes(4):
        names = [r.name() for _ in range(4)]
        m['bones'] = [(name, matrix) for name, matrix in zip(names, [r.matrix() for _ in range(4)]) if name]
    return m


def old_view(r):
    old_version(r, 7)
    return dict(plays=old_animation(r), transform=old_transform(r), **old_draw(r), environment='')


def old_material(r):
    """Its 'layers' are textures that are drawn over the first one, each with its own blend."""
    old_version(r, 21)
    layers = [dict(blend=r.int(), uv_from=r.int(), uv_matrix=r.matrix(), wrap=r.int(), texture=r.name()) for _ in range(r.int())]
    first = layers.pop(0) if layers else dict(uv_from=0, uv_matrix=np.eye(4, 3), wrap=0, texture='')
    return dict(first, layers=layers, blend=r.int(), color=r.take('4f'), lit=r.byte(), prelit=r.byte(), cull=r.byte(),
                depth=r.take('BBH')[0], cut=r.byte(), write_alpha=r.byte(), next='', double=0)


def old_texture(r):
    old_version(r, 8)
    t = dict(size=r.take('3I'), path=r.name(), mip_bias=r.float(), kind=r.int(), external=r.byte())
    if len(r.data) - r.at >= 32:
        _, bits, encoding, _, width, height, _ = r.take('BBIBHHH')
        r.bytes(19)
        t.update(width=width, height=height, encoding=encoding, bits=bits, data=r.data[r.at:])
    return t


def picture(t):
    """The colours of a texture of Guitar Hero 1, height x width x 4 bytes."""
    if t['bits'] == 24:  # without a palette
        colours = np.frombuffer(t['data'], np.uint8, t['width'] * t['height'] * 3).reshape(t['height'], t['width'], 3)
        return np.dstack([colours, np.full(colours.shape[:2], 255, np.uint8)])
    count = 1 << t['bits']
    palette = np.frombuffer(t['data'], np.uint8, 4 * count).reshape(count, 4).copy()
    palette[:, 3] = np.minimum(palette[:, 3] * 2.0, 255)
    index = np.frombuffer(t['data'], np.uint8, t['width'] * t['height'] * t['bits'] // 8, 4 * count)
    if t['bits'] == 4:
        index = np.stack([index & 15, index >> 4], 1).ravel()
    else:  # the console keeps its palettes in blocks
        index = index & 0xE7 | (index & 8) << 1 | (index & 16) >> 1
    return palette[index].reshape(t['height'], t['width'], 4)


def old_light(r):
    old_version(r, 3)
    return dict(transform=old_transform(r), color=np.array(r.take('4f')[:3]), range=r.float(), kind=r.int())


def old_environment(r):
    old_version(r, 1)
    return dict(**old_draw(r), lights=r.names(), ambient=np.array(r.take('4f')[:3]))


def old_places(r):
    """Copies of a mesh; the crowd is made of these."""
    old_version(r, 0)
    return dict(**old_draw(r), mesh=r.name(), places=r.array('<f4', 12).reshape(-1, 4, 3))


def old_moves(r):
    """The places of a thing, each with its frame at the end."""
    old_version(r, 4)
    old_animation(r), old_draw(r)
    return dict(target=r.name(), turns=r.array('<f4', 5), places=r.array('<f4', 4))


def old_colours(version):
    def read(r):
        """The colours of a light, environment or material, each with its frame at the end."""
        old_version(r, version)
        o = dict(plays=old_animation(r), target=r.name())
        if version == 5:
            for _ in range(r.int()):
                for _ in range(3):
                    r.array('<f4', 4)
                for _ in range(r.int()):
                    r.name(), r.float()
            r.name()
        return dict(o, colours=r.array('<f4', 5))
    return read


OLD_READERS = dict(Mesh=old_mesh, Mat=old_material, Tex=old_texture, View=old_view, Light=old_light, Environ=old_environment,
                   MultiMesh=old_places, TransAnim=old_moves, LightAnim=old_colours(1), EnvAnim=old_colours(3),
                   MatAnim=old_colours(5))

READERS = dict(CamShot=shot, Mesh=mesh, Mat=material, Tex=texture, Group=group, Trans=transform, Light=light, Environ=environment,
               Spotlight=spotlight, Waypoint=waypoint, WorldCrowd=crowd)


class Archive:
    def __init__(self, folder):
        self.folder = folder
        with open(folder + '/main.hdr', 'rb') as f:
            data = f.read()
        r = Reader(data if data[:4] == bytes([3, 0, 0, 0]) else decrypt(data))
        assert r.take('2I') == (3, 1)
        for _ in range(r.int()):
            r.int()
        text = r.bytes(r.int())
        starts = [r.int() for _ in range(r.int())]
        name = lambda i: text[starts[i]:text.index(b'\0', starts[i])].decode('latin1')
        self.files = {}
        for _ in range(r.int()):
            offset, file, folder, size, _ = r.take('5I')
            self.files[f'{name(folder)}/{name(file)}'] = offset, size

    def read(self, path):
        offset, size = self.files[path]
        with open(self.folder + '/main_0.ark', 'rb') as f:
            f.seek(offset)
            return f.read(size)

    def objects(self, path):
        """(type, name, bytes) of each object in a scene; in Guitar Hero 2 the scene itself comes first."""
        data = self.read(path)
        magic, offset, count, _ = struct.unpack_from('<4I', data)
        out = b''
        for size in struct.unpack_from(f'<{count}I', data, 16):
            out += zlib.decompress(data[offset:offset + size], -15) if magic == 0xCBBEDEAF else data[offset:offset + size]
            offset += size
        r = Reader(out)
        version = r.int()
        assert version in (10, 25)
        entries = []
        if version == 25:
            entries.append((r.name(), r.name()))
            r.take('2I')
        entries += [(r.name(), r.name()) for _ in range(r.int())]
        if version == 10:
            r.names()
        parts = out[r.at:].split(b'\xAD\xDE\xAD\xDE')
        assert len(parts) == len(entries) + 1 or len(parts) > len(entries)
        return [(kind, name, part) for (kind, name), part in zip(entries, parts)]

    def scene(self, path):
        """The objects of a scene that there is a reader for, by name."""
        old = path.endswith('_ps2')
        readers = OLD_READERS if old else READERS
        objects = {name: dict(readers[kind](Reader(data)), type=kind) for kind, name, data in self.objects(path) if kind in readers}
        if old:
            find_parents(objects)
        return objects
