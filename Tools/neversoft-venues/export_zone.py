"""Exports a Guitar Hero (PS3, World Tour to Warriors of Rock) venue zone for NeversoftVenueImporter.

Run with Blender's Python, which is only used to turn DDS textures into PNG:
  blender -b --factory-startup -P export_zone.py -- <DATA/COMPRESSED/PS3/ZONES> <zone, e.g. vegas> <output folder>
      <crowd .png from render_crowd.py>

Writes venue.json, meshes.bytes and textures/*.png. Coordinates are converted to Unity's (left-handed, metres).
The file layout follows the scene and texture readers of NXTools (gitgud.io/fretworks/nxtools).
"""
import json
import math
import os
import shutil
import struct
import sys
import tempfile
import zlib

import bpy
import numpy as np


def crc(name):
    return zlib.crc32(name.lower().encode()) ^ 0xFFFFFFFF


def u32(b, o):
    return struct.unpack_from('>I', b, o)[0]


def u16(b, o):
    return struct.unpack_from('>H', b, o)[0]


SCN, TEX, NQB = crc('.scn'), crc('.tex'), crc('.nqb')
# The matching data in the _VRAM pak.
SCN_DATA, TEX_DATA = 0x3F57C28A, 0xEA151F1C

# How each material template (shader checksum) uses its textures and colours, by index: tint colour, lightmap,
# layers painted over the base as (texture, mask, colour), a texture multiplied with the base, one that cuts holes in
# it (opaque surfaces without a cutoff multiply that one), and which numbers animate it. Specular, normal and reflection maps are not used. Without a lightmap the surface glows by itself.
TEMPLATES = {
    0xE0AB9772: dict(light=1),
    0x84903F93: dict(light=1),
    0xE742C741: dict(light=1),
    0x67AA2AE2: dict(tint=1, light=2),
    0x97ACA7E4: dict(holes=1, light=2),
    0x1F7A935A: dict(tint=1, light=3),
    0x954BF282: dict(tint=1, light=3),
    0x27BDC317: dict(tint=1, light=3),
    0x078B2497: dict(tint=1, light=4),
    0xF4E6DB51: dict(tint=1, light=5),
    0xFCC5667F: dict(tint=1, light=7),
    0xF7541074: dict(light=1),
    0x199FDEE5: dict(tint=1, light=2),
    0x4D7335F8: dict(base=1, tint=2, light=3),
    0x976C6B62: dict(tint=1, light=3),
    0xB229C136: dict(tint=1, light=3),
    0x10AD1A74: dict(tint=1, holes=2, light=3),
    0x31FC100D: dict(holes=2, light=3),
    0x7E1AE48A: dict(multiply=1, light=3),
    0x67F46102: dict(tint=1, light=4),
    0x72EDF169: dict(tint=1, light=4),
    0xBDD39A88: dict(tint=1, light=4),
    0x8FDEBE0D: dict(tint=1, light=8),
    0x6C12D228: dict(tint=1, light=9),
    0x92AF2FE3: dict(layers=[(1, 2, 1)], light=3),
    0x7DEC6CE6: dict(layers=[(1, 2, 1)], light=3),
    0x0BA67E59: dict(layers=[(1, 2, 1)], light=3),
    0xADD175ED: dict(layers=[(2, 3, 1)], light=4),
    0x3B589F65: dict(tint=1, layers=[(2, 4, 4)], light=5),
    0xACA0E469: dict(tint=1, layers=[(3, 4, 4)], light=5),
    0xA699384E: dict(tint=1, layers=[(3, 6, 5)], light=7),
    0xA251CEDF: dict(tint=1, layers=[(2, 3, 4)], light=4),
    0x35A9B5D3: dict(tint=1, layers=[(3, 4, 4)], light=5),
    0x3F9069F4: dict(tint=1, layers=[(3, 4, 5)], light=5),
    0x16D7EFB7: dict(tint=1, layers=[(4, 5, 9)], light=6),
    0x253CD303: dict(layers=[(1, 2, 1), (3, 4, 2)], light=5),
    0xBE2D372F: dict(layers=[(1, 2, 1), (3, 4, 2)], light=5),
    0x0543D52D: dict(tint=1, layers=[(3, 4, 4), (5, 6, 6)], light=7),
    0xB9DF8FEC: dict(tint=1, layers=[(3, 4, 4), (5, 6, 6)], light=9),  # has a third layer
    0x7244E5BB: dict(tint=1, layers=[(3, 4, 4), (5, 6, 6)], light=7),
    0x300A6423: dict(tint=1, layers=[(2, 4, 4), (5, 6, 6)], light=7),
    0xA45C7090: dict(tint=1, layers=[(3, 6, 5), (7, 8, 7)], light=9),
    0xF5C05494: dict(tint=1, light=5, scroll=True),
    0x64774237: dict(tint=1, light=5, scroll=True),
    0x93991FCE: dict(layers=[(1, 2, 1)]),
    0x295D9C09: dict(),
    0x2FBF581B: dict(),
    0x50EE84C2: dict(),
    0xDA387F6D: dict(),
    0x2C9189EB: dict(),
    0x0A904E74: dict(),
    0x379BED00: dict(),
    0x5265EA12: dict(),
    0xB24EA1E3: dict(),
    0xD2C507F5: dict(),
    0xDDD3B624: dict(),
    0xF9D98B10: dict(),
    0x4FAFF820: dict(tint=1),
    0xE2D4E7A3: dict(tint=1),
    0x96A8D9B5: dict(base=1),  # lit by the game's lights only, like its characters
    0xF650E1A3: dict(base=1),
    0xD825B71C: dict(scroll=True),
    0x29359206: dict(scroll=True),
    0x9893D156: dict(flipbook=True),
    0xF76185AD: dict(flipbook=True),
    0x7F0F7388: dict(flipbook=True, holes=1),
    0x64F42BB4: dict(base=None, tint=2),  # water: only its colour
    0x55B125FC: dict(sky=True),
    # Billboards: crowd, trees, flares and flames.
    0xDD6D5659: dict(),
    0x0993CC09: dict(),
    0x12453F7E: dict(),
    0xA17D40ED: dict(),
    0x9224D2A1: dict(flipbook=True),
    0xF6364F2A: dict(flipbook=True),
}
BLENDS = {0: 0, 1: 1, 3: 3, 5: 1}  # opaque, additive, alpha, brighten; the rest are screen distortions and shading
BILLBOARDS = 8  # mesh type: upright quads that turn to the camera about their middle
CROWD = 0x55EDFCF4  # placeholder for the texture the game draws its crowd into
CROWD_TILES = [8, 4, 11, 0]  # columns, rows, steps per second and first step of the sheets from render_crowd.py
TEST_CARDS = {0xA3BA10C0, 0x678E073B}  # placeholders on screens that the game shows videos on
# Stage floors that are not there from the start, in Warriors of Rock's Egypt and final battle.
SHOWN = {0x0C937F5A, 0xA24B2C9C}
CROWD_PERSON = 0xD6219980  # node class of Warriors of Rock's 3D crowd
HIDDEN = {0x3905CC30, 0xA00C9D8A, 0xD70BAD1C, 0x2442BA8C}  # logos that Van Halen's S Stage shows in turn, in one place
SCREENS = {0xF2BCECC6, 0x6ACE1B5A}  # New York's video screens, which have no placeholder
# Tints of surfaces that the games' scripts colour: Rome's light wall, Barbarian's waterfalls.
TINTS = {0xA6293FEE: [0.05, 0.2, 0.6, 1], 0x1DDE6D22: [0.13, 0.68, 0.44, 0.3], 0x0A1ED451: [0.12, 0.6, 0.59, 0.3]}
DIMMED = {'MILITARY': 0.4, 'ICECAVE': 0.5}  # venues whose baked light is far brighter than the rest


def decompress(path):
    data, offset, out = open(path, 'rb').read(), 0, b''
    while data[offset:offset + 4] == b'CHNK':
        header, size, following = struct.unpack_from('>3I', data, offset + 4)
        out += zlib.decompress(data[offset + header:offset + header + size], -15)
        if following in (0, 0xFFFFFFFF):
            break
        offset += following
    return out


def entries(pak):
    """(type, name, bytes) of each file in a pak."""
    offset, end = 0, len(pak)
    while offset + 32 <= end:
        kind, start, size, _, _, name, _, flags = struct.unpack_from('>8I', pak, offset)
        if kind in (crc('.last'), crc('last')):
            break
        end = min(end, offset + start)  # not every list has a last entry
        yield kind, name, pak[offset + start:offset + start + size]
        offset += 32 + (160 if flags & 0x20 else 0)


# --- Scene nodes: which objects exist at the start, where they are, and the band's start markers

def struct_items(b, offset):
    items, item = [], u32(b, offset + 4)
    while item:
        kind, key, value = (u32(b, item) >> 8) & 0x3F, u32(b, item + 4), u32(b, item + 8)
        if kind == 2:
            value = struct.unpack_from('>f', b, item + 8)[0]
        elif kind == 6:
            value = struct.unpack_from('>3f', b, value + 4)
        items.append((key, value))
        item = u32(b, item + 12)
    return items


def read_nodes(b):
    nodes = []
    for o in range(0x1C, len(b) - 20, 4):
        # A top-level array whose data follows it directly and holds structs.
        if u32(b, o) == 0x00200C00 and u32(b, o + 12) == o + 20 and u32(b, o + 20) == 0x00010A00:
            count, first = u32(b, o + 24), u32(b, o + 28)
            for i in range(count):
                nodes.append(struct_items(b, first if count == 1 else u32(b, first + 4 * i)))
    return nodes


# --- Geometry and materials

def header_start(s):
    """Where a scene's material table starts; the games before Guitar Hero 5 have a shorter file header."""
    return 0x80 if u32(s, 0x80) else 0x20


def scene_start(s):
    start = header_start(s)
    end = start + u32(s, start + 4)
    return end + 8 + u32(s, end + 4) if u32(s, end) == 0xBABEFACE else (end + 127) & ~127


def read_materials(s):
    materials, o = {}, header_start(s) + 0x10
    for _ in range(u16(s, header_start(s) + 2)):
        n_ps, o_ps, n_tex, o_tex = u32(s, o + 0x80), u32(s, o + 0x84), u32(s, o + 0x88), u32(s, o + 0x8C)
        n_vs, o_vs = u32(s, o + 0x78), u32(s, o + 0x7C)
        materials[u32(s, o)] = dict(
            template=u32(s, o + 0x70),
            textures=[u32(s, o + o_tex + 4 * i) for i in range(n_tex)],
            pixel=[struct.unpack_from('>4f', s, o + o_ps + 16 * i) for i in range(n_ps)],
            vertex=[struct.unpack_from('>f', s, o + o_vs + 16 * i)[0] for i in range(n_vs)],
            flags=u32(s, o + 0x9C), order=struct.unpack_from('>i', s, o + 0xA4)[0],
            blend=u32(s, o + 0xA8), glow=u32(s, o + 0xAC), cutoff=s[o + 0xB8])
        o += u32(s, o + 0x94)
    return materials


# Where the games keep the parts of a mesh record that moved.
WORLD_TOUR = dict(indices=0x54, material=0x34, index_count=0x44, vertex_count=0x46, primitive=0x60, bones=0x58)
METALLICA = dict(indices=0x2C, material=0x4C, index_count=0x5C, vertex_count=0x5E, primitive=0x78, bones=0x70)  # to Van Halen
GUITAR_HERO_5 = dict(indices=0x30, material=0x50, index_count=0x60, vertex_count=0x62, primitive=0x78, bones=0x70)
WARRIORS_OF_ROCK = dict(indices=0x30, material=0x50, index_count=0x7A, vertex_count=0x7C, primitive=0x67, bones=0x68)


def read_meshes(s):
    scene = scene_start(s)
    mesh_size = (u32(s, scene + 0x8C) - u32(s, scene + 0x80)) // u32(s, scene + 0x4C)
    layout = (WORLD_TOUR if mesh_size == 112 else METALLICA if header_start(s) == 0x20
              else WARRIORS_OF_ROCK if u16(s, scene + 0x30) == 0xE else GUITAR_HERO_5)
    sectors, geoms, meshes = (scene + u32(s, scene + o) for o in (0x70, 0x74, 0x80))
    geom = 0
    for i in range(u32(s, scene + 0x6C)):
        sector = sectors + 96 * i
        if u32(s, sector + 8) & 0x20:  # no geometry
            continue
        g = geoms + 96 * geom
        geom += 1
        for j in range(u32(s, g + 0x48), u32(s, g + 0x48) + u32(s, g + 0x4C)):
            m = meshes + mesh_size * j
            vertex_count = u16(s, m + layout['vertex_count'])
            yield dict(sector=u32(s, sector + 4), vertices=u32(s, m + 0x10), vertex_count=vertex_count,
                       vertex_bytes=s[m + 0x14] * vertex_count if layout is WARRIORS_OF_ROCK else u32(s, m + 0x1C),
                       flags=u32(s, m + 0x24), indices=u32(s, m + layout['indices']),
                       material=u32(s, m + layout['material']), index_count=u16(s, m + layout['index_count']),
                       primitive=s[m + layout['primitive']], bones=u32(s, m + layout['bones']))


def unpack_normals(packed):
    def part(shift, bits):
        v = ((packed >> shift) & ((1 << bits) - 1)).astype('f4') / (1 << (bits - 1))
        return np.where(v > 1, v - 2, v)
    n = np.stack([part(0, 11), part(11, 11), part(22, 10)], 1)
    return n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-6)


def rotation(node):
    """Matrix for a node's rotation: the x, y and z of a unit quaternion, or angles in World Tour."""
    if 0xC97F3AA9 not in node:
        (sx, cx), (sy, cy), (sz, cz) = ((math.sin(a), math.cos(a)) for a in node[crc('angles')])
        return (np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]]) @ np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]])
                @ np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]]))
    x, y, z = node[0xC97F3AA9]
    w = math.sqrt(max(0.0, 1 - x * x - y * y - z * z))
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def read_mesh(m, data):
    count = m['vertex_count']
    stride = m['vertex_bytes'] // count
    raw = np.frombuffer(data, np.uint8, m['vertex_bytes'], m['vertices']).reshape(count, stride)
    floats = lambda o, n, t: raw[:, o:o + n].copy().view(t).astype('f4')
    position = floats(0, 12, '>f4')
    normal = unpack_normals(raw[:, 12:16].copy().view('>u4')[:, 0].astype('u4'))
    # Each bit of the upper half is one UV set; they end the vertex, right after its colour.
    uv_count = bin(m['flags'] >> 16).count('1')
    uv_start = stride - 4 * uv_count
    uvs = [np.nan_to_num(floats(uv_start + 4 * i, 4, '>f2')) for i in range(uv_count)]
    colour = raw[:, uv_start - 4:uv_start] if uv_start >= 20 else np.full((count, 4), 255, np.uint8)

    index = np.frombuffer(data, '>u2', m['index_count'], m['indices']).astype('i4')
    if index.max() < count:
        triangles = index[:len(index) // 3 * 3].reshape(-1, 3)
    else:  # strips, separated by an index past the end
        found, strip = [], []
        for i in index.tolist() + [0xFFFF]:
            if i >= count:
                found += [strip[k - 2:k + 1] for k in range(2, len(strip))]
                strip = []
            else:
                strip.append(i)
        triangles = np.array([t for t in found if len(set(t)) == 3], 'i4').reshape(-1, 3)
    return position, normal, colour, uvs, triangles


def read_billboards(m, scene):
    """Like read_mesh; the middle of each quad takes the place of its normals."""
    start = scene_start(scene) + m['vertices']
    raw = np.frombuffer(scene, np.uint8, m['vertex_bytes'], start).reshape(m['vertex_count'], -1)
    uv = raw.shape[1] - 4 * bin(m['flags'] >> 16).count('1')
    floats = lambda o, n, t: raw[:, o:o + n].copy().view(t).astype('f4')
    first = np.arange(0, m['vertex_count'], 4, 'i4')[:, None]
    triangles = np.concatenate([first + [0, 1, 2], first + [0, 2, 3]])
    return floats(0, 12, '>f4'), floats(12, 12, '>f4'), raw[:, uv - 4:uv], [floats(uv, 4, '>f2')], triangles


def layer_uvs(layers, base, uvs):
    """
    Picks the UV set of each layer's texture and mask: [texture, mask, texture, mask]. The material does not say
    which sets are its own, so the ones that need no set of their own (a mask that is its layer's texture or plain
    white, a layer that repeats the base texture) share, and the rest get the sets between the base and lightmap.
    """
    owns = []  # (priority, slot), lowest priority shares first
    for i, (texture, mask) in enumerate(layers):
        owns.append((1 if texture == base else 4, 2 * i))
        owns.append((0 if mask in ('', texture) else 3, 2 * i + 1))
    chosen = sorted(slot for _, slot in sorted(owns, reverse=True)[:max(0, len(uvs) - 2)])
    result = [uvs[0]] * 4
    for slot in range(2 * len(layers)):
        if slot in chosen:
            result[slot] = uvs[1 + chosen.index(slot)]
        elif slot % 2:
            result[slot] = result[slot - 1]
    return result


# --- Textures

def read_textures(header, data):
    textures = {}
    for i in range(u16(header, 6)):
        e = u32(header, 8) + 48 * i
        textures[u32(header, e + 4)] = dict(width=u16(header, e + 8), height=u16(header, e + 10),
                                            dxt=header[e + 22], data=data[u32(header, e + 28):])
    return textures


def save_png(texture, path, holes=False):
    """With holes, the texture's brightness becomes the opacity of a white image."""
    w, h, dxt5 = texture['width'], texture['height'], texture['dxt'] >= 5
    if texture['dxt'] == 0:  # uncompressed ARGB
        argb = np.frombuffer(texture['data'], np.uint8, w * h * 4).reshape(h, w, 4)
        image = bpy.data.images.new('t', w, h, alpha=True)
        image.pixels.foreach_set((argb[::-1, :, [1, 2, 3, 0]] / 255).astype('f4').ravel())
        image.file_format = 'PNG'
        image.save(filepath=path)
        bpy.data.images.remove(image)
        return
    size = max(1, (w + 3) // 4) * max(1, (h + 3) // 4) * (16 if dxt5 else 8)
    dds = (b'DDS ' + struct.pack('<7I', 124, 0x81007, h, w, size, 0, 1) + bytes(44)
           + struct.pack('<2I4s5I', 32, 4, b'DXT5' if dxt5 else b'DXT1', 0, 0, 0, 0, 0)
           + struct.pack('<5I', 0x1000, 0, 0, 0, 0) + texture['data'][:size])
    with tempfile.TemporaryDirectory() as folder:
        source = os.path.join(folder, 't.dds')
        with open(source, 'wb') as f:
            f.write(dds)
        image = bpy.data.images.load(source)
        image.alpha_mode = 'CHANNEL_PACKED'
        pixels = np.array(image.pixels, 'f4').reshape(-1, 4)  # also loads the image before the file goes
        if holes:
            pixels[:, 3], pixels[:, :3] = pixels[:, 0], 1
            image.pixels.foreach_set(pixels.ravel())
        image.file_format = 'PNG'
        image.save(filepath=path)
        bpy.data.images.remove(image)


def stands_on(points, position, triangles):
    """Whether one of the points is on (within 0.15 m of) a triangle, seen from above."""
    a, b, c = (position[triangles[:, i]] for i in range(3))
    area = (b[:, 2] - c[:, 2]) * (a[:, 0] - c[:, 0]) + (c[:, 0] - b[:, 0]) * (a[:, 2] - c[:, 2])
    a, b, c, area = (v[abs(area) > 1e-6] for v in (a, b, c, area))
    for x, y, z in points:
        u = ((b[:, 2] - c[:, 2]) * (x - c[:, 0]) + (c[:, 0] - b[:, 0]) * (z - c[:, 2])) / area
        v = ((c[:, 2] - a[:, 2]) * (x - c[:, 0]) + (a[:, 0] - c[:, 0]) * (z - c[:, 2])) / area
        height = u * a[:, 1] + v * b[:, 1] + (1 - u - v) * c[:, 1]
        if ((u >= 0) & (v >= 0) & (u + v <= 1) & (abs(height - y) < 0.15)).any():
            return True
    return False


def main(zones, zone, out, crowd_image):
    pak = list(entries(decompress(os.path.join(zones, f'Z_{zone.upper()}.PAK.PS3'))))
    vram = list(entries(decompress(os.path.join(zones, f'Z_{zone.upper()}_VRAM.PAK.PS3'))))
    os.makedirs(os.path.join(out, 'textures'), exist_ok=True)

    # The zone also holds a tiny second scene (effects); the venue is the big one.
    _, scene_name, scene = max((e for e in pak if e[0] == SCN), key=lambda e: len(e[2]))
    data = next(d for k, n, d in vram if k == SCN_DATA and n == scene_name)
    textures = read_textures(next(d for k, n, d in pak if k == TEX and n == scene_name),
                             next(d for k, n, d in vram if k == TEX_DATA and n == scene_name))

    nodes = {}
    for _, _, nqb in (e for e in pak if e[0] == NQB):
        for items in read_nodes(nqb):
            node = dict((k, v) for k, v in items if k)
            node['start'] = any(not k and v == crc('CreatedAtStart') for k, v in items)
            nodes[node[crc('name')]] = node

    markers = []
    for role in ('Guitarist', 'Bassist', 'Drummer', 'Vocalist'):
        name = f'Z_{zone.capitalize()}_TRG_Waypoint_{role}_Start'
        x, y, z = nodes[crc(name)][crc('pos')]
        markers.append(dict(name=name, position=[-x, y, z]))

    materials = read_materials(scene)
    out_materials, out_meshes, used, blob = [], [], {}, bytearray()
    skipped = 0
    for m in read_meshes(scene):
        mat = materials[m['material']]
        node = nodes.get(m['sector'])
        if not m['vertex_count'] or not mat['textures'] or mat['blend'] not in BLENDS \
                or m['sector'] in HIDDEN \
                or (node and not node['start'] and m['sector'] not in SHOWN):
            skipped += 1
            continue

        billboard = m['primitive'] == BILLBOARDS
        position, normal, colour, uvs, triangles = read_billboards(m, scene) if billboard else read_mesh(m, data)
        if node and node[crc('class')] == crc('LevelObject'):  # stored around its own origin
            turn = rotation(node)
            position = position @ turn.T + node[crc('pos')]
            normal = normal @ turn.T + (node[crc('pos')] if billboard else 0)

        # Mirror into Unity's handedness and make every face point the way its normals do.
        mirror = np.array([-1, 1, 1])
        position, normal = position * mirror, normal * mirror
        a, b, c = (position[triangles[:, i]] for i in range(3))
        backwards = (np.cross(b - a, c - a) * normal[triangles].sum(1)).sum(1) < 0
        if not billboard:
            triangles = np.where(backwards[:, None], triangles[:, ::-1], triangles)

        template = TEMPLATES.get(mat['template'])
        if template is None:
            print(f"unknown template {mat['template']:08x}: drawn unlit")
            template = {}

        def texture(slot):
            """The texture in one of the material's slots; '' if there is none (shared ones are plain white)."""
            if slot is None or slot >= len(mat['textures']) or mat['textures'][slot] not in textures:
                return ''
            return f"{mat['textures'][slot]:08x}"

        def colour_of(index):
            return list(mat['pixel'][index]) if index < len(mat['pixel']) else [1, 1, 1, 1]

        crowd = billboard and mat['textures'][0] == CROWD
        screen = mat['textures'][0] in TEST_CARDS or m['material'] in SCREENS
        base_map = 'crowd' if crowd else '' if screen else texture(template.get('base', 0))
        layers = [(texture(l[0]), texture(l[1])) for l in template.get('layers', [])]
        blank = np.zeros((len(position), 2), 'f4')
        uvs = uvs or [blank]
        multiply = 'multiply' in template or 'holes' in template
        cuts = mat['blend'] or mat['cutoff']
        if multiply and (len(uvs) > 2 or 'light' not in template):
            layer_sets = [uvs[1] if len(uvs) > 1 else uvs[0]] * 4
        elif multiply:
            layer_sets = [uvs[0]] * 4
        else:
            # Unlit materials have no lightmap UVs at the end.
            layer_sets = layer_uvs(layers, base_map, uvs if 'light' in template else uvs + [blank])
        light = uvs[-1] if 'light' in template and len(uvs) > 1 else blank

        if m['material'] not in used:
            used[m['material']] = len(out_materials)
            if 'multiply' in template:
                layers = [(texture(template['multiply']), '')]
            elif 'holes' in template:
                holes = texture(template['holes'])
                layers = [(holes + '_holes' if holes and cuts else holes, '')]
            vertex = mat['vertex'] + [0.0] * 11
            colours = [colour_of(l[2]) for l in template.get('layers', [])]
            tint = TINTS.get(m['material'], [0.01, 0.01, 0.015, 1] if screen else colour_of(template.get('tint', 0)))
            if texture(template.get('light')):
                tint = [c * DIMMED.get(zone.upper(), 1) for c in tint[:3]] + tint[3:]
            out_materials.append(dict(
                name=f"{m['material']:08x}", lit=crowd or 'light' in template, billboard=2 if crowd else 1 if billboard else 0,
                sky='sky' in template,
                baseMap=base_map, lightMap=texture(template.get('light')),
                multiply='multiply' in template or 'holes' in template, layers=len(layers),
                layerMap=layers[0][0] if layers else '', layerMask=layers[0][1] if layers else '',
                layerMap2=layers[1][0] if len(layers) > 1 else '', layerMask2=layers[1][1] if len(layers) > 1 else '',
                color=tint,
                layerColor=colours[0] if colours else [1, 1, 1, 1],
                layerColor2=colours[1] if len(colours) > 1 else [1, 1, 1, 1],
                cutoff=mat['cutoff'] / 255, blend=BLENDS[mat['blend']], order=mat['order'], glow=mat['glow'] / 255,
                doubleSided=bool(mat['flags'] & 8),
                tiles=CROWD_TILES if crowd else vertex[:4] if 'flipbook' in template else [1, 1, 0, 0],
                scroll=[vertex[0], vertex[4], vertex[8], 0] if 'scroll' in template else [0, 0, 0, 0]))

        if BLENDS[mat['blend']] and not billboard and stands_on([k['position'] for k in markers], position, triangles):
            out_materials[used[m['material']]]['order'] = -1  # the importer takes it as solid then

        out_meshes.append(dict(name=f"{m['sector']:08x}", material=used[m['material']], offset=len(blob),
                               vertexCount=len(position), indexCount=triangles.size))
        as_bytes = lambda *parts: np.ascontiguousarray(np.concatenate(parts, 1), '<f4').view(np.uint8).reshape(len(position), -1)
        blob += np.concatenate([as_bytes(position, normal), colour, as_bytes(uvs[0], light, *layer_sets)], 1).tobytes()
        blob += triangles.astype('<i4').tobytes()

    # The six in the 2112 cave (modular) are monks, which are not in the sprites.
    people = [n for n in nodes.values() if n[crc('class')] == CROWD_PERSON and zone.upper() != 'MODULAR']
    if people:  # drawn with the same sprites as the crowd further back
        material = next((i for i, m in enumerate(out_materials) if m['baseMap'] == 'crowd'), len(out_materials))
        if material == len(out_materials):
            white = [1, 1, 1, 1]
            out_materials.append(dict(
                name='crowd', lit=True, billboard=2, sky=False, baseMap='crowd', lightMap='', multiply=False, layers=0,
                layerMap='', layerMask='', layerMap2='', layerMask2='', color=white, layerColor=white, layerColor2=white,
                cutoff=0.39, blend=0, order=0, glow=0, doubleSided=False, tiles=CROWD_TILES, scroll=[0, 0, 0, 0]))
        corners = np.array([[0, 0], [0, 1], [1, 1], [1, 0]], 'f4')
        quads = []
        for i, person in enumerate(people):
            x, y, z = person[crc('pos')]
            middle = np.array([-x, y + 1.1, z])  # the sprites are 2.5 m high and have 0.15 m below the feet
            position = middle + np.stack([0.625 - 1.25 * corners[:, 0], 1.25 - 2.5 * corners[:, 1], np.zeros(4)], 1)
            uv = (corners + [i * 5 % 8 % 4, i * 5 % 8 // 4]) / [4, 2]
            colour = np.where(corners[:, 1:] > 0, [45, 45, 45, 255], [150, 150, 150, 255]).astype(np.uint8)
            quads.append((position, np.tile(middle, (4, 1)), colour, uv))
        position, middle, colour, uv = (np.concatenate(q) for q in zip(*quads))
        first = np.arange(0, len(position), 4)[:, None]
        triangles = np.concatenate([first + [0, 1, 2], first + [0, 2, 3]])
        out_meshes.append(dict(name='crowd', material=material, offset=len(blob), vertexCount=len(position),
                               indexCount=triangles.size))
        as_bytes = lambda *parts: np.ascontiguousarray(np.concatenate(parts, 1), '<f4').view(np.uint8).reshape(len(position), -1)
        blob += np.concatenate([as_bytes(position, middle), colour, as_bytes(uv, 0 * uv, uv, uv, uv, uv)], 1).tobytes()
        blob += triangles.astype('<i4').tobytes()

    lights = []
    for node in nodes.values():
        if (node[crc('class')] == crc('LevelLight') and node.get(crc('lightgroup')) == crc('Band')
                and node[crc('intensity')] > 0 and node.get(crc('type')) != crc('Ambient')):
            x, y, z = node[crc('pos')]
            lights.append(dict(position=[-x, y, z], color=list(node[0x75DE1F8B]) + [1], intensity=node[crc('intensity')]))

    # Unity lights each mesh with 8 lights at most.
    lights = sorted(lights, key=lambda l: -l['intensity'])[:8]
    total = sum(l['intensity'] for l in lights)
    if total < 1:  # the game's light shows turn them on: two lights from the front and one from behind instead
        x, y, z = np.mean([m['position'] for m in markers], 0).tolist()
        lights = [dict(position=[x - 4, y + 5, z + 6], color=[1, 0.93, 0.85, 1], intensity=1.0),
                  dict(position=[x + 4, y + 5, z + 6], color=[0.85, 0.93, 1, 1], intensity=1.0),
                  dict(position=[x, y + 5, z - 4], color=[1, 1, 1, 1], intensity=0.7)]
    elif total > 5:  # bright ones are dimmed by those shows
        for light in lights:
            light['intensity'] *= 5 / total

    for name in sorted({m[k] for m in out_materials for k in ('baseMap', 'lightMap', 'layerMap', 'layerMask', 'layerMap2', 'layerMask2')} - {'', 'crowd'}):
        save_png(textures[int(name[:8], 16)], os.path.join(out, 'textures', name + '.png'), name.endswith('_holes'))
    shutil.copyfile(crowd_image, os.path.join(out, 'textures', 'crowd.png'))
    with open(os.path.join(out, 'meshes.bytes'), 'wb') as f:
        f.write(blob)
    beams = []
    for node in nodes.values():
        # Lamps shine along their -z; those far below the ground are spares.
        if node.get(crc('lightvolumetype'), crc('none')) != crc('none') and node[crc('pos')][1] > -10:
            x, y, z = node[crc('pos')]
            dx, dy, dz = -rotation(node)[:, 2] * (node[crc('range')] or 6)
            beams.append(dict(position=[-x, y, z], direction=[-dx, dy, dz], radius=node[crc('startradius')] or 0.1,
                              endRadius=node[crc('endradius')] or 1.2))

    with open(os.path.join(out, 'venue.json'), 'w') as f:
        json.dump(dict(materials=out_materials, meshes=out_meshes, markers=markers, lights=lights, beams=beams), f, indent=1)
    print(f'{zone}: {len(out_meshes)} meshes, {len(out_materials)} materials, {len(lights)} lights, {len(beams)} beams; '
          f'{skipped} meshes left out')


if __name__ == '__main__':
    main(*sys.argv[sys.argv.index('--') + 1:])
