"""Exports a venue of a Rock Band game (PS3) for NeversoftVenueImporter, in the format of neversoft-venues/export_zone.py.

  python export_venue.py <game: RB1 RB2 RB3 LRB GDRB> <venue> <output folder> [crowd .png from crowd_sheet.py]

Coordinates are converted to Unity's (left-handed, metres) with the band around the origin, facing +z. The games light
their venues per pixel, in the colours of their light presets; that light is worked out here for each vertex, as the
average of the presets, on top of the baked light in the vertex colours.
"""
import json
import os
import re
import shutil
import struct
import sys
import zlib

import numpy as np

import ark
import milo
import objects

METRES = 0.0254
HEADROOM = 2        # the light is stored divided by this, as vertex colours end at 1
LONGEST_EDGE = 40   # inches; longer ones are split where lamps shine on them
MOST_BEAMS = 60
EXPOSURE = .75     # light on the brighter quarter of what is around the stage
VERTEX = 76         # bytes
SOURCE, ADD, ALPHA, ALPHA_ADD, SUBTRACT, MULTIPLY = 1, 2, 3, 4, 5, 6
BILLBOARDS = (5, 6, 7, 8)  # transform constraints that turn a mesh to the camera
MEMBERS = dict(Guitarist='guitar|billiejoe', Bassist='bass|mikedirnt', Drummer='drum|trecool', Vocalist='vocal')
# Green Day's cameras do not say where the band is in these; next to the microphones and on the drum riser.
STARTS = dict(dookie=dict(Guitarist=(-72, 20, 0), Bassist=(72, 20, 0), Drummer=(0, 139, 12), Vocalist=(-72, 20, 0)),
              twentyfirst=dict(Guitarist=(-78, 90, 0), Bassist=(78, 90, 0), Drummer=(0, 190, 33), Vocalist=(-78, 90, 0)))
SHOTS = re.compile(r'^(normal$|coop_(?!.*(closeup|_k|k_)))', re.I)  # the shots for playing, but not of the hands or the keyboard
SUBJECTS = dict(Guitarist='Guitar', Bassist='Bass', Drummer='Drums', Vocalist='Vocals')
MOST_SHOTS = dict(Stage=24)  # and 8 of each performer
CROWD_TILES = [8, 4, 11, 0]
LEGO_SCALE = 1.5        # how much larger minifigures are drawn on their sprites
CROWD_CELL = 2.5, 0.15  # metres: height of a sprite, part of it below the feet
CROWD_SPACE = 14        # inches; the crowds of a venue overlap, as cameras choose between them
FADE = 'fade'  # a white texture, clear on the left and solid on the right: the shader has no opacity of vertices
SKIP = re.compile(r'(_bank\.|sfx|(?<!sound)mixer|crowdsounds|mocams|/chars|world_chars|save_fail|post_process|_cameras|_cams|procs_sk)')


def dxt(data, w, h, alpha):
    """Decodes DXT1 or (alpha) DXT5 pixels."""
    across, down = max(1, (w + 3) // 4), max(1, (h + 3) // 4)
    size = 16 if alpha else 8
    blocks = np.frombuffer(data, np.uint8, across * down * size).reshape(-1, size)
    c = blocks[:, size - 8:]
    ends = c[:, :4].copy().view('<u2').astype(int)
    rgb = np.stack([(ends >> 11) * 255 // 31, (ends >> 5 & 63) * 255 // 63, (ends & 31) * 255 // 31], 2).astype(float)
    a, b = rgb[:, 0], rgb[:, 1]
    four = (ends[:, 0] > ends[:, 1])[:, None] | alpha
    palette = np.stack([a, b, np.where(four, (2 * a + b) / 3, (a + b) / 2), np.where(four, (a + 2 * b) / 3, 0)], 1)
    palette = np.concatenate([palette, np.full((len(a), 4, 1), 255.0)], 2)
    palette[:, 3, 3] = np.where(four[:, 0], 255, 0)
    index = (c[:, 4:].copy().view('<u4') >> np.arange(0, 32, 2)) & 3
    pixels = np.take_along_axis(palette, index[..., None].astype(int), 1)
    if alpha:
        a, b = blocks[:, :1].astype(float), blocks[:, 1:2].astype(float)
        k = np.arange(1, 7)
        eight = np.concatenate([a, b, ((7 - k) * a + k * b) / 7], 1)
        six = np.concatenate([a, b, ((5 - k[:4]) * a + k[:4] * b) / 5, 0 * a, 0 * a + 255], 1)
        table = np.where(a > b, eight, six)
        bits = np.concatenate([blocks[:, 2:8], np.zeros((len(a), 2), np.uint8)], 1).copy().view('<u8')
        pixels[..., 3] = np.take_along_axis(table, ((bits >> np.arange(0, 48, 3, dtype=np.uint64)) & np.uint64(7)).astype(int), 1)
    image = pixels.reshape(down, across, 4, 4, 4).transpose(0, 2, 1, 3, 4).reshape(down * 4, across * 4, 4)
    return image[:h, :w].astype(np.uint8)


def decode(bitmap):
    form, w, h, bits, data = bitmap['enc'] & 255, bitmap['w'], bitmap['h'], bitmap['bpp'], bitmap['data']
    if form in (8, 24): return dxt(data, w, h, form == 24)
    if form == 3 and bits in (4, 8):
        colours = np.frombuffer(data, np.uint8, 4 << bits).reshape(-1, 4)
        pixels = np.frombuffer(data, np.uint8, w * h * bits // 8, 4 << bits)
        if bits == 4: pixels = np.stack([pixels & 15, pixels >> 4], 1).reshape(-1)
        return colours[pixels].reshape(h, w, 4)
    if form == 3 and bits == 32: return np.frombuffer(data, np.uint8, w * h * 4).reshape(h, w, 4)
    if form == 3 and bits == 24: return np.pad(np.frombuffer(data, np.uint8, w * h * 3).reshape(h, w, 3), ((0, 0), (0, 0), (0, 1)), constant_values=255)
    return None


def write_png(path, image):
    h, w = image.shape[:2]
    chunk = lambda kind, body: struct.pack('>I', len(body)) + kind + body + struct.pack('>I', zlib.crc32(kind + body))
    rows = np.pad(image.reshape(h, -1), ((0, 0), (1, 0))).tobytes()
    with open(path, 'wb') as f:
        f.write(b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>2I5B', w, h, 8, 6, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(rows, 6)) + chunk(b'IEND', b''))


def three(raw):
    """The three signed fractions packed in 11, 11 and 10 bits."""
    packed = raw.copy().view('>u4')[:, 0].astype(np.int64)
    signed = lambda shift, bits: ((packed >> shift & (1 << bits) - 1) ^ (1 << bits - 1)) - (1 << bits - 1)
    return np.stack([signed(0, 11) / 1023, signed(11, 11) / 1023, signed(22, 10) / 511], 1)


def unpack_vertices(mesh):
    """position (3), normal (3), colour (4), texture coordinates (2) of each vertex."""
    raw, stride, n = mesh['raw'], mesh['stride'], len(mesh['raw'])
    if mesh['packed']:
        half = raw[:, 12:16].copy().view('>f2').astype(float)
        normal = three(raw[:, 16:20])
        at = 24 if stride == 36 else 28
        return np.concatenate([raw[:, :12].copy().view('>f4').astype(float), normal, raw[:, at:at + 4] / 255, half], 1)
    f = raw.copy().view('>f4').astype(float)
    order = {80: (0, 4, 8, 12), 72: (0, 3, 6, 10), 88: (0, 3, 6, 10)}[stride]
    p, q, c, t = order
    return np.nan_to_num(np.concatenate([f[:, p:p + 3], f[:, q:q + 3], f[:, c:c + 4], f[:, t:t + 2]], 1))


def bones_of(mesh):
    """Weight and bone of the four bones of each vertex."""
    raw, stride = mesh['raw'], mesh['stride']
    if mesh['packed']:
        weights, at = three(raw[:, 24:28]).clip(0, 1), 28 if stride == 36 else 32
        weights = np.column_stack([weights, (1 - weights.sum(1)).clip(0, 1) * (weights.sum(1) < .99)])
    else:
        first, at = {80: (32, 56), 72: (24, 48), 88: (48, 64)}[stride]
        weights = np.nan_to_num(raw[:, first:first + 16].copy().view('>f4').astype(float))
    return weights / np.maximum(weights.sum(1, keepdims=True), 1e-6), raw[:, at:at + 8].copy().view('>u2').astype(int)


class Scope:
    """The objects of one scene file, which can use those of the scenes it includes."""
    def __init__(self, d, path, up, files):
        self.dir, self.path, self.up, self.files = d, path, up, files
        self.raw = {name: (kind, o) for kind, name, o in d.objects}
        self.cache, self.subs = {}, []
        for _, _, o in d.objects:  # a prop that is used more than once is only in the first of its instances
            if isinstance(o, milo.Dir) and o.inlined and o.inlined[1]: files.keep(path, o.inlined)
        for sub, loaded in d.subdirs:
            if SKIP.search('/' + sub): continue
            where, scene = (path, loaded) if loaded else files.load(path, sub)
            if scene: self.subs.append(Scope(scene, where, self, files))

    def all(self):
        yield self
        for s in self.subs: yield from s.all()

    def own(self, name):
        if name not in self.raw: return None
        if name not in self.cache:
            kind, o = self.raw[name]
            if isinstance(o, milo.Dir):
                o = dict(type=kind, dir=o, trans=getattr(o, 'trans', None), draw=getattr(o, 'draw', None))
            elif kind in objects.READERS:
                try: o = objects.parse(kind, o, self.dir.version)
                except Exception as e: print('unreadable', kind, name, repr(e)[:80]); o = {}
                o['type'] = kind
            else: o = dict(type=kind)
            self.cache[name] = o
        return self.cache[name]

    def down(self, name):
        for s in self.all():
            o = s.own(name)
            if o is not None: return o, s
        return None, None

    def find(self, name, kind=None):
        s = self
        while s and name:
            o, where = s.down(name)
            if o is not None and (kind is None or o['type'] == kind): return o, where
            s = s.up
        return None, None

    def of(self, kind):
        for name, (k, _) in self.raw.items():
            if k == kind: yield name, self.own(name)

    def world(self, o, depth=0):
        """Transform of an object within the scene file."""
        t = o['trans']; m = np.asarray(t['local'], float)
        parent = t['parent']
        if parent and parent != self.dir.name and depth < 30:
            p, where = self.find(parent)
            if p and p.get('trans'): return join(m, where.world(p, depth + 1))
        return m


def join(a, b): return np.concatenate([a[:3] @ b[:3], a[3:] @ b[:3] + b[3]])
STILL = np.concatenate([np.eye(3), np.zeros((1, 3))])


class Files:
    def __init__(self, archive): self.archive, self.cache, self.inlined = archive, {}, {}
    def keep(self, path, inlined):
        where, name = self.resolve(path, inlined[0]); self.inlined[name] = where, inlined[1]

    def resolve(self, path, relative):
        parts = (path + '/' + relative.replace('\\', '/')).split('/')
        full = []
        for p in parts:
            if p == '..' and full: full.pop()
            elif p not in ('.', '', '..'): full.append(p)
        return '/'.join(full[:-1]), full[-1]

    def load(self, path, relative):
        """A scene, by its path relative to the folder of the scene that names it: (folder, scene)."""
        folder, name = self.resolve(path, relative)
        if name in self.inlined: return self.inlined[name]
        others = sorted({f.split('/gen/')[0] for f in self.archive.files if f.endswith(f'/gen/{name}_ps3') and '/shared/' in f})
        for where in (folder, folder.replace('fusion/', '', 1), re.sub(r'/ps3\b', '', folder), folder + '/ps3', *others[:1]):
            file = f'{where}/gen/{name}_ps3'
            if file in self.archive.files:
                if file not in self.cache:
                    data = self.archive.read(file)
                    self.cache[file] = milo.load(data) if len(data) > 100 else None
                return where, self.cache[file]
        self.missing = getattr(self, 'missing', set()) | {folder + '/' + name}
        return folder, None


def split_edges(vertices, faces, places, origin):
    """Splits the triangles with long edges in four, near the stage more than far away, so that lamp light shows on them."""
    done, places = [], places.copy()
    while len(faces) and len(vertices) < 20000:
        p = places[faces]
        allowed = LONGEST_EDGE * np.maximum(1, np.linalg.norm(p.mean(1) - origin, axis=1) / 400)
        long = np.linalg.norm(p - np.roll(p, 1, 1), axis=2).max(1) > allowed
        done.append(faces[~long]); faces = faces[long]
        if not len(faces): break
        edges = np.sort(np.stack([faces, np.roll(faces, -1, 1)], 2).reshape(-1, 2), 1)
        edges, index = np.unique(edges, axis=0, return_inverse=True)
        middle = len(vertices) + index.reshape(-1, 3)
        vertices, places = (np.concatenate([v, v[edges].mean(1)]) for v in (vertices, places))
        (a, b, c), (ab, bc, ca) = faces.T, middle.T
        faces = np.concatenate([np.stack(t, 1) for t in ((a, ab, ca), (ab, b, bc), (ca, bc, c), (ab, bc, ca))])
    return vertices, np.concatenate(done + [faces])


# Lego venues whose scene has another name than its folder
LEGO = dict(constructionsite=('big_club/constructionsite', 'construction_site01'), train_station=('small_club/train_station', 'train_station'),
            rooftop=('small_club/rooftop', 'roof_top 01'), pirateship=('big_club/pirateship', 'pirate_ship'),
            abyssclub=('big_club/abyssclub', 'abyss_club'), skatepark=('small_club/skatepark', 'skate_park'))

def roots(archive, game, venue):
    """The scene files that make up a venue."""
    if game == 'LRB' and venue in LEGO: return [('fusion/world/' + LEGO[venue][0], LEGO[venue][1] + '.milo')]
    kind = next(f for f in archive.files if re.search(rf'world/.*/{venue}/(ps3/)?gen/{venue}(_lighting)?\.milo_ps3$', f) or f.endswith(f'world/{venue}/gen/{venue}.milo_ps3'))
    folder = kind.split('/gen/')[0].replace('/ps3', '')
    if game == 'GDRB': return [(folder + '/ps3', venue + '_lighting.milo'), (folder, venue + '.milo')]
    if game in ('RB1', 'RB2'):
        shared = folder.rsplit('/', 1)[0]
        return [(folder, venue + '.milo'), (shared, shared.rsplit('/', 1)[1] + '.milo')]
    return [(folder, venue + '.milo')]


class Venue:
    def __init__(self, game, name, out):
        archive = ark.Archive(ark.GAMES[game])
        self.game, self.name, self.out = game, name, out
        self.files = Files(archive)
        self.scopes = []
        for folder, file in roots(archive, game, name):
            where, scene = self.files.load(folder, file)
            self.scopes.append(Scope(scene, where, None, self.files))
        for a, b in zip(self.scopes, self.scopes[1:]): a.up = b  # the venue uses what its type of venue shares
        if len(self.scopes) > 1: self.scopes[-1].last = True
        self.materials, self.used, self.meshes, self.blob, self.textures = [], {}, [], bytearray(), {}
        self.lit = []
        self.hidden = {n for s in self.all() for n in getattr(s.dir, 'hides', []) + getattr(s.dir, 'ps3_hides', [])}
        self.shown = {n for s in self.all() for n in getattr(s.dir, 'ps3_shows', [])}  # hidden in the file, but not on this console
        # A hidden lamp takes along the meshes that glow with it
        self.hidden |= {n.decode() for s in self.all() for k, name, o in s.dir.objects if k == 'Spotlight' and name in self.hidden
                        for n in re.findall(rb'[\w. -]+\.mesh', o)} - {spot.get('can') for s in self.all() for _, spot in s.of('Spotlight')}
        self.hidden.add('water_bottle.mesh')  # thrown from the crowd, and waits in the air above it
        # What a texture renderer draws goes into a texture, not into the venue
        self.hidden |= {n.decode() for s in self.all() for k, _, o in s.dir.objects if k == 'TexRenderer' for n in re.findall(rb'[\w. -]{4,}', o)}
        # Meshes of the shared stage that this venue gives a material of its own; without one they are not used.
        self.bitmaps = {old: new for s in self.scopes for old, new in getattr(s.dir, 'bitmaps', []) if old and new}
        self.swaps = {mesh: (s, mat) for s in reversed(self.scopes) for mesh, mat in getattr(s.dir, 'mats', [])}
        self.read_presets()
        self.starts = self.band()
        self.origin = np.mean(np.unique(np.array(list(self.starts.values())), axis=0), 0)
        self.origin[2] = np.median([p[2] for p in self.starts.values()])

    def all(self):
        done = set()
        for s in self.scopes:
            for t in s.all():
                if id(t.dir) not in done: done.add(id(t.dir)); yield t

    def read_presets(self):
        """Average colour that the light presets give each lamp and environment, and how often each spotlight is on."""
        lamps, environments, spots = {}, {}, {}
        self.presets = 0
        for s in self.all():
            for name, p in s.of('LightPreset'):
                for k in p.get('keys', [])[:1]:
                    self.presets += 1
                    for n, e in zip(p['lights'], k['lights']): lamps.setdefault(n, []).append(e['color'][:3])
                    for n, e in zip(p['envs'], k['envs']): environments.setdefault(n, []).append(e['ambient'][:3])
                    for n, e in zip(p['spots'], k['spots']):
                        if e['on'] and e['intensity'] > 0 and max(e['color'][:3]) > .05: spots.setdefault(n, []).append(e['quat'])
        def mean(d):
            # Without the presets where it is (nearly) off, and paler, as the average of the presets' colours is.
            result = {}
            for n, v in d.items():
                v = np.nan_to_num(np.array(v)).clip(0, 4)
                v = v[v.max(1) > .15] if (v.max(1) > .15).any() else v
                v = v.mean(0); result[n] = .7 * v + .3 * v.max()
            return result
        self.lamp_colours, self.ambients, self.spots = mean(lamps), mean(environments), spots

    def cue_colours(self):
        """The colours of the light presets for YARG's kinds of lighting cue: red, green, blue of each. Rock Band 3 has presets
        for them; the other games pick from general ones, which are sorted by how warm they are here."""
        seen = {}
        for s in self.all():
            for _, p in s.of('LightPreset'):
                for k in p.get('keys', []):
                    for e in k['spots']:
                        c = np.nan_to_num(np.array(e['color'][:3])).clip(0)
                        if not e['on'] or e['intensity'] <= 0 or c.max() < .05 or c.min() > .7 * c.max(): continue  # off, or white
                        counts = seen.setdefault(p['category'].lower(), {})
                        c = tuple((c / c.max()).round(1).tolist()); counts[c] = counts.get(c, 0) + 1
        def top(n, category, fits=lambda c: True):
            totals = {}
            for counts in [seen[category]] if any(map(fits, seen.get(category, {}))) else seen.values():
                for c, count in counts.items():
                    if fits(c): totals[c] = totals.get(c, 0) + count
            chosen = []
            for c in sorted(totals, key=lambda c: -totals[c]):
                if all(sum(abs(a - b) for a, b in zip(c, other)) > .35 for other in chosen): chosen.append(c)
            return [v for c in chosen[:n] for v in c]
        warm = lambda c: c[0] > c[2] and c[0] >= c[1]
        return dict(warm=top(3, 'loop_warm', warm), cool=top(3, 'loop_cool', lambda c: not warm(c)), dissonant=top(4, 'dischord'),
                    harmonious=top(4, 'harmony'), silhouette=top(1, 'silhouettes', lambda c: not warm(c)))

    def band(self):
        """Where the band stands: the middle of the places around the one that the camera shots put them in most."""
        places = {}
        if self.name in STARTS: return {role: np.array(p, float) for role, p in STARTS[self.name].items()}
        for s in self.all():
            for name, shot in s.of('BandCamShot'):
                for target, matrix in shot.get('stand', []):
                    for role, part in MEMBERS.items():
                        if re.search(part, target.lower()): places.setdefault(role, []).append(matrix[3])
        for role, p in places.items():
            p = np.array(p)
            near = np.linalg.norm(p[:, None] - p[None], axis=2) < 30
            places[role] = np.median(p[near[near.sum(1).argmax()]], 0)
        if 'Vocalist' not in places and 'Guitarist' in places: places['Vocalist'] = (places['Guitarist'] + places['Bassist']) / 2 - [0, 30, 0]  # Green Day's guitarist sings; here in between, in front
        return places

    def place(self, points): return ((points - self.origin) * [-1, -1, 1] * METRES)[..., [0, 2, 1]]
    def turn(self, vectors): return (vectors * [-1, -1, 1])[..., [0, 2, 1]]

    def texture(self, scope, name, change=''):
        t, where = scope.find(self.bitmaps.get(name, name), 'Tex')
        if not t: return '', None
        image = t.get('image')
        if image is None:
            image = t['image'] = decode(t['bmp']) if t.get('bmp') else None
        if image is None: return '', None
        key = (id(t), change)
        if key not in self.textures:
            self.textures[key] = f'{len(self.textures):03d}_' + re.sub(r'\W', '_', name.rsplit('.', 1)[0]) + change, image
        return self.textures[key][0], image

    def material(self, scope, name, billboard):
        m, where = scope.find(name, 'Mat')
        if not m or 'blend' not in m: return None
        key = id(m), billboard
        if key in self.used: return self.used[key]
        dark = m['blend'] == MULTIPLY
        base, image = self.texture(where, m['tex'], '_shade' if dark else '')
        see_through = image is not None and (image[..., 3] < 250).any()
        blend = {SOURCE: 0, 0: 0, ADD: 1, ALPHA_ADD: 1}.get(m['blend'], 3)
        cutoff = 0
        if blend == 3 and m['zmode'] == 1 and m['color'][3] > .99 and not dark: blend, cutoff = 0, .4 if see_through else 0
        if m['cut'] and see_through and not blend: cutoff = .4
        color = [min(1, max(0, x)) if x == x else 1 for x in m['color']]
        glow = (2 if m['intensify'] else 1) ** 2.2 * HEADROOM ** 2.2 - 1
        if m['tex'] and image is None: color[:3] = [.04, .04, .05]  # a picture of a camera or video on a screen
        self.used[key] = m, where, len(self.materials)
        self.materials.append(dict(
            name=name, lit=bool(m['use_env']) and blend != 1 and not m['intensify'], billboard=int(billboard), sky=False, baseMap=base, lightMap='', multiply=False,
            layers=0, layerMap='', layerMask='', layerMap2='', layerMask2='', color=color, layerColor=[1] * 4, layerColor2=[1] * 4,
            cutoff=cutoff, blend=blend, order=0, glow=glow, doubleSided=not m['cull'], tiles=[1, 1, 0, 0], scroll=[0] * 4))
        glowing, _ = self.texture(where, m['emissive']) if m['emissive'] and not blend else ('', None)
        m['glow_pass'] = None
        if glowing:
            m['glow_pass'] = len(self.materials)
            self.materials.append(dict(self.materials[-1], name=name + '_glow', lit=False, baseMap=glowing, color=[1] * 4, cutoff=0, blend=1))
        return self.used[key]

    def add_mesh(self, name, material, position, normal, colour, uv, triangles):
        self.meshes.append(dict(name=re.sub(r'[^\w.-]', '_', name), material=material, offset=len(self.blob), vertexCount=len(position), indexCount=int(triangles.size)))
        floats = lambda a: np.ascontiguousarray(a, '<f4').view(np.uint8).reshape(len(position), -1)
        fade = np.clip(colour[:, 3:], .01, .99) * [1, 0] + [0, .5]
        if self.materials[material]['blend'] and colour[:, 3].min() < .98: self.materials[material].update(multiply=True, layers=1, layerMap=FADE)
        colour = np.rint(np.clip(np.nan_to_num(colour), 0, 1) * 255).astype(np.uint8)
        self.blob += np.concatenate([floats(np.concatenate([position, normal], 1)), colour,
                                     floats(np.concatenate([uv, 0 * uv, fade] + [0 * uv] * 3, 1))], 1).tobytes()
        self.blob += triangles.astype('<i4').tobytes()

    def lamp_light(self, environment, position, normal):
        light = np.zeros((len(position), 3))
        if not environment: return light
        e, scope, at = environment
        for name in e['lights']:
            lamp, where = scope.find(name, 'Light')
            if not lamp or 'color' not in lamp: continue
            colour = self.lamp_colours.get(name)
            if colour is None or not lamp['anim_color']:
                owner = lamp['owner'] or name
                colour = self.lamp_colours.get(owner)
                if colour is None: colour = np.nan_to_num(np.array(lamp['color'][:3])).clip(0, 4)
            colour = colour / max(1, colour.max() / 1.5)
            if colour.max() <= 0: continue
            world = join(where.world(lamp), at)
            reach = max(lamp['range'], 1)
            if lamp['kind'] == 1:
                amount = np.maximum(0, normal @ -world[1])
            else:
                towards = world[3] - position
                distance = np.linalg.norm(towards, axis=1)
                amount = np.maximum(0, (normal * towards).sum(1) / np.maximum(distance, 1e-3))
                start = min(lamp.get('falloff', 0), reach - 1)
                amount *= np.clip((reach - distance) / (reach - start), 0, 1)
                if lamp['kind'] >= 2:  # a cone with a picture of a spot
                    along = -(towards @ world[1]) / np.linalg.norm(world[1])
                    aside = np.sqrt(np.maximum(0, distance ** 2 - along ** 2))
                    radius = lamp['top'] + (lamp['bottom'] - lamp['top']) * along / reach
                    amount *= (along > 0) * np.clip(1.5 - 1.5 * aside / np.maximum(radius, 1), 0, 1)
            light += amount[:, None] * colour
        return light

    def add(self, scope, name, mesh, environment, at):
        if 'raw' not in mesh or mesh['bones']: return
        source = mesh
        if not len(mesh['raw']) or mesh['geom'] not in ('', name):
            source, _ = scope.find(mesh['geom'], 'Mesh')
        if not source or not len(source.get('raw', ())) or not len(source['faces']): return
        look, mat = self.swaps.get(name, (scope, mesh['mat']))
        if mat == 'temp.mat': return
        entry = self.material(look, mat, mesh['trans']['constraint'] in BILLBOARDS)
        if not entry: return
        world = join(scope.world(mesh), at)
        if abs(np.linalg.det(world[:3])) < 1e-9: return
        vertices, faces = unpack_vertices(source), source['faces']
        billboard = mesh['trans']['constraint'] in BILLBOARDS
        if entry[0]['use_env'] and environment and environment[0]['lights'] and not billboard:
            vertices, faces = split_edges(vertices, faces, vertices[:, :3] @ world[:3] + world[3], self.origin)
        position = vertices[:, :3] @ world[:3] + world[3]
        normal = vertices[:, 3:6] @ np.linalg.inv(world[:3]).T
        normal /= np.maximum(np.linalg.norm(normal, axis=1, keepdims=True), 1e-6)
        a, b, c = (position[faces[:, i]] for i in range(3))
        backwards = (np.cross(b - a, c - a) * normal[faces].sum(1)).sum(1) < 0
        triangles = np.where(backwards[:, None], faces, faces[:, ::-1])  # clockwise is the front in Unity, whose axes are mirrored too
        placed, turned = self.place(position), self.turn(normal)
        if billboard:
            middle = np.tile(self.place(world[3]), (len(vertices), 1))
            flat = vertices[:, :3] * np.linalg.norm(world[:3], axis=1) * METRES
            across = flat[:, 0] if np.ptp(flat[:, 0]) > np.ptp(flat[:, 1]) else flat[:, 1]
            placed, turned = middle + np.stack([across, flat[:, 2], 0 * across], 1), middle
        for step in range(4):
            m, where, index = entry
            colour = np.ones((len(vertices), 4))
            if m['prelit']: colour = vertices[:, 6:10].copy()
            elif m['use_env'] and environment: colour[:, :3] = environment[3]
            if m['use_env']:
                colour[:, :3] += self.lamp_light(environment and environment[:3], position, normal)
                self.lit.append((len(self.meshes), np.concatenate([position, colour[:, :3]], 1)))
            else: colour[:, :3] /= HEADROOM
            uv = vertices[:, 10:12]
            if m['texgen'] == 1: uv = uv @ m['xfm'][:2, :2] + m['xfm'][3, :2]
            self.add_mesh(name, index, placed, turned, colour, uv, triangles)
            if m['glow_pass'] is not None: self.add_mesh(name + '_glow', m['glow_pass'], placed, turned, np.full((len(vertices), 4), [1 / HEADROOM] * 3 + [1]), uv, triangles)
            entry = m['next'] and self.material(where, m['next'], billboard)
            if not entry: break

    def draw(self, scope, at, environment=None, only=None, depth=0):
        """Adds every visible mesh of a scene, with the environment (lamps) it is drawn in."""
        def env(name):
            e, where = scope.find(name, 'Environ')
            if not e or 'lights' not in e: return environment
            ambient = self.ambients.get(name if e['animate'] or not e['owner'] else e['owner'])
            return e, where, at, np.array(e['ambient'][:3]) if ambient is None else ambient
        environment = env(getattr(scope.dir, 'env', '')) if getattr(scope.dir, 'env', '') else environment
        groups = {n: g for n, g in scope.of('Group') if 'objects' in g}
        members = {c for g in groups.values() for c in g['objects']} | {g['lod'] for g in groups.values()}
        self.seen = getattr(self, 'seen', set())
        def visit(name, where, environment):
            o, where = where.find(name)
            if not o or not o.get('draw') or not (o['draw']['showing'] or name in self.shown) or name in self.hidden: return
            key = id(o), at.tobytes()
            if key in self.seen: return
            self.seen.add(key)
            if o['type'] == 'Group':
                e = o['env'] and scope_env(where, o['env'], environment) or environment
                for child in o['objects']: visit(child, where, e)
            elif o['type'] == 'Mesh': self.add(where, name, o, environment, at)
            elif o['type'] == 'Spotlight':
                can, there = where.find(o['can'], 'Mesh')
                if can: self.add(there, o['can'], dict(can, trans=dict(can['trans'], local=where.world(o), parent='', constraint=0)), environment, at)
            elif 'dir' in o and depth < 4: self.instance(where, name, o, environment, at, depth)
        def scope_env(where, name, before):
            e, there = where.find(name, 'Environ')
            if not e or 'lights' not in e: return before
            ambient = self.ambients.get(name)
            if ambient is None: ambient = self.ambients.get(e['owner'])
            return e, there, at, np.array(e['ambient'][:3]) if ambient is None else ambient
        if only: return visit(only, scope, environment)
        names = [n for n, (k, _) in scope.raw.items() if n not in members and k in ('Group', 'Mesh', 'Spotlight', 'WorldInstance', 'RndDir')]
        for name in names: visit(name, scope, environment)

    def instance(self, scope, name, o, environment, at, depth):
        d = o['dir']
        if getattr(d, 'env', ''):
            e, there = scope.find(d.env, 'Environ')
            if e and 'lights' in e:
                ambient = self.ambients.get(d.env, self.ambients.get(e['owner']))
                environment = e, there, at, np.array(e['ambient'][:3]) if ambient is None else ambient
        world = join(scope.world(o), at) if o['trans'] else at
        file = getattr(d, 'file', '') or getattr(d, 'proxy', '')
        inside, where = d.inlined[1] if d.inlined else None, scope.path
        if not inside:
            if not file or SKIP.search('/' + file): return
            where, inside = self.files.load(scope.path, file)
        if not inside: return
        if not hasattr(inside, 'scope'): inside.scope = Scope(inside, where, None, self.files)
        group = os.path.basename(file).rsplit('.', 1)[0] + '.grp'
        self.draw(inside.scope, world, environment, group if o['type'] == 'WorldInstance' and (inside.scope.own(group) or {}).get('objects') else None, depth + 1)

    def expose(self):
        """Brings the lit surfaces around the stage to the brightness of other venues."""
        around = np.concatenate([c[np.linalg.norm(c[:, :3] - self.origin, axis=1) < 400, 3:].max(1) for _, c in self.lit] + [np.ones(1)])
        gain = np.clip(EXPOSURE / max(np.percentile(around, 75), .01), 1, 6)
        for index, c in self.lit:
            mesh = self.meshes[index]
            light = c[:, 3:] * gain
            light /= np.maximum(1, light.max(1, keepdims=True) / HEADROOM)
            at = mesh['offset'] + VERTEX * np.arange(mesh['vertexCount'])[:, None] + [24, 25, 26]
            np.frombuffer(self.blob, np.uint8)[at] = np.rint(light / HEADROOM * 255).astype(np.uint8)
        print(f'exposure {gain:.1f}')

    def beams(self):
        found = []
        for s in self.all():
            for name, spot in s.of('Spotlight'):
                if name in self.hidden or 'beam' not in spot or not spot['draw']['showing'] or spot['beam']['length'] <= 0 or self.presets and name not in self.spots: continue
                world, beam = s.world(spot), spot['beam']
                target, where = s.find(spot['target'])
                direction = world[1] / np.linalg.norm(world[1])
                if target and target.get('trans'):
                    direction = where.world(target)[3] - world[3]; direction /= max(np.linalg.norm(direction), 1e-6)
                found.append((-len(self.spots.get(name, [])), len(found), dict(
                    position=self.place(world[3]).tolist(), direction=(self.turn(direction) * beam['length'] * METRES).tolist(),
                    radius=beam['top'] * METRES, endRadius=beam['bottom'] * METRES)))
        found.sort(key=lambda f: f[:2])
        return [f[2] for f in found[:MOST_BEAMS]]

    def crowd(self):
        corners = np.array([[0, 0], [0, 1], [1, 1], [1, 0]], float)
        height, feet = np.array(CROWD_CELL) / (LEGO_SCALE if self.game == 'LRB' else 1)
        people, taken = [], set()
        for s in self.all():
            for name, crowd in s.of('WorldCrowd'):
                for kind, c in enumerate(crowd.get('chars', [])):
                    for m in c['places']:
                        cell = tuple(np.floor(m[3] / CROWD_SPACE).astype(int))
                        if any((cell[0] + i, cell[1] + j, cell[2] + k) in taken for i in (-1, 0, 1) for j in (-1, 0, 1) for k in (-1, 0, 1)) and cell in taken: continue
                        taken.add(cell); people.append((m[3] - [0, 0, c['height'] / 2], c['name']))
        self.people = sorted({n for _, n in people})
        self.models = [self.model_of(n) for n in self.people]
        material = len(self.materials)
        self.materials.append(dict(
            name='crowd', lit=True, billboard=2, sky=False, baseMap='crowd', lightMap='', multiply=False, layers=0, layerMap='', layerMask='', layerMap2='',
            layerMask2='', color=[1] * 4, layerColor=[1] * 4, layerColor2=[1] * 4, cutoff=.39, blend=0, order=0, glow=.8 if 'club_' in self.name else 0, doubleSided=False, tiles=CROWD_TILES, scroll=[0] * 4))
        quads = []
        for place, name in people:
            middle = self.place(np.array(place, float)) + [0, height / 2 - feet, 0]
            position = middle + np.stack([height * (.25 - corners[:, 0] / 2), height * (.5 - corners[:, 1]), 0 * corners[:, 0]], 1)
            count = len(self.people)
            cell = (self.people.index(name) + (count * (len(quads) % 2) if count <= 4 else 0)) % 8
            colour = np.where(corners[:, 1:] > 0, *([.3, .3, .3, 1], [.8, .8, .8, 1]) if 'club_' in self.name else ([.12, .12, .12, 1], [.5, .5, .5, 1]))  # the stage lights reach less of a club
            quads.append((position, np.tile(middle, (4, 1)), colour, (corners + [cell % 4, cell // 4]) / [4, 2]))
        if quads:
            first = np.arange(0, 4 * len(quads), 4)[:, None]
            self.add_mesh('crowd', material, *(np.concatenate(q) for q in zip(*quads)), np.concatenate([first + [0, 1, 2], first + [0, 2, 3]]))
        else: self.materials.pop()
        return len(quads)

    def model_of(self, name):
        """The file of a crowd character, which stands in the scene under another name."""
        for s in self.all():
            for _, n, o in s.dir.objects:
                if n == name and isinstance(o, milo.Dir):
                    path = getattr(o, 'proxy', '') or (re.search(rb'[\w/. -]+\.milo', o.rest) or [b''])[0].decode()
                    return path.split('/')[-1].replace('.milo', '')
        return name.replace('male_', 'male')

    def band_lights(self):
        lights = []
        for s in self.all():
            for name, e in s.of('Environ'):
                if name != 'band.env' and not re.search(r'(player|band|char|guitar|vocal).*\.env', name): continue
                for lamp_name in e.get('lights', []):
                    lamp, where = s.find(lamp_name, 'Light')
                    if not lamp or 'color' not in lamp: continue
                    world = where.world(lamp)
                    colour = self.lamp_colours.get(lamp_name, np.nan_to_num(np.array(lamp['color'][:3])).clip(0, 2))
                    if colour.max() < .1: continue
                    at = world[3] if lamp['kind'] != 1 else self.origin - world[1] * 250
                    # Lamps just above one performer would burn that one out and leave the others dark: same direction, further away.
                    middle = np.mean([self.place(p) for p in self.starts.values()], axis=0)
                    away = self.place(at) - middle
                    light = dict(position=(middle + away * max(1, 6 / np.linalg.norm(away))).tolist(), color=(colour / colour.max()).tolist() + [1], intensity=float(min(colour.max(), 1)))
                    if light not in lights: lights.append(light)
            if lights: break
        return lights[:8]

    def shots(self):
        """The game's camera shots in which the band is where it is here, spread over all of them. Each key has the camera's place,
        direction and vertical field of view; and where in the picture (from the middle, in half pictures) the performer is."""
        found, seen = {}, set()
        role_of = lambda name: next((role for role, part in MEMBERS.items() if re.search(part, name.lower())), None)
        for s in self.all():
            for name, shot in s.of('BandCamShot'):
                frames = shot['keys']
                if not SHOTS.search(shot['category']) or not frames or shot['path'] or any(any(f['parent']) for f in frames): continue
                if any(n.endswith(('.mesh', '.grp')) for n in shot['hide']): continue  # it looks through a wall
                stand = {role_of(n): m[3] for n, m in shot.get('stand', []) if role_of(n)}
                if any(np.linalg.norm((stand[r] - p)[:2]) > 40 for r, p in self.starts.items() if r in stand): continue
                letters = re.search(r'coop_(?:bk_(?=[bf]s)|(?:[bf]s|arena|bigclub|ps3)_)*([gbdv])(?=_|\d)', name.lower())  # coop_g_...: the guitarist
                looked = {role_of(' '.join(t)) for f in frames for t in f['targets'] + [f.get('focus', ('', ''))] if any(t)} - {None}
                role = dict(g='Guitarist', b='Bassist', d='Drummer', v='Vocalist')[letters[1]] if letters else \
                    looked.pop() if self.game == 'GDRB' and len(looked) == 1 else None
                keys, time, inside = [], 0, True
                for f in frames:
                    x, forward, up, eye = (np.asarray(v, float) for v in f['xfm'])
                    key = dict(position=self.place(eye).tolist(), forward=self.turn(forward).tolist(), up=self.turn(up).tolist(),
                               fov=float(np.degrees(f['fov'])), height=1.2, offset=[0, 0])
                    size = 1.6 if self.game == 'LRB' and role else 1  # the band here is that much taller than minifigures
                    key['fov'] = float(np.degrees(2 * np.arctan(np.tan(f['fov'] / 2) * size)))
                    if role:
                        ray = stand.get(role, self.starts[role]) + [0, 0, key['height'] / size / METRES] - eye
                        half = np.tan(f['fov'] / 2) * max(ray @ forward, 1e-3)
                        key['offset'] = [float(ray @ x / half * 9 / 16), float(ray @ up / half)]
                        inside &= ray @ forward > 0 and max(map(abs, key['offset'])) < 1
                    keys.append(dict(key, time=time))
                    hold, move = (min(f[part] / 30, 10) for part in ('duration', 'blend'))
                    if hold and f is not frames[-1]: keys.append(dict(key, time=time + hold))
                    time += hold + move
                place = tuple(np.round(keys[0]['position'] + keys[0]['forward'], 1))
                if not inside or place in seen: continue
                seen.add(place)
                subject = SUBJECTS.get(role, 'Stage')
                found.setdefault(subject, []).append(dict(name=name.rsplit('.', 1)[0], target=role or '', subject=subject, keys=keys))
        return [shots[i] for subject, shots in found.items() for i in
                sorted({round(i) for i in np.linspace(0, len(shots) - 1, min(len(shots), MOST_SHOTS.get(subject, 8)))})]

    def export(self, crowd_image):
        os.makedirs(os.path.join(self.out, 'textures'), exist_ok=True)
        for s in self.all(): self.draw(s, STILL)
        self.expose()
        shots = self.shots()
        beams, people, lights = self.beams(), self.crowd(), self.band_lights()
        for name, image in self.textures.values():
            if name.endswith('_shade'):
                shade = 255 - image[..., :3].mean(2)
                image = np.stack([0 * shade] * 3 + [shade], 2).astype(np.uint8)
            write_png(os.path.join(self.out, 'textures', name + '.png'), np.ascontiguousarray(image))
        write_png(os.path.join(self.out, 'textures', FADE + '.png'), np.ascontiguousarray(np.stack([np.full((4, 256), 255)] * 3 + [np.tile(np.arange(256), (4, 1))], 2).astype(np.uint8)))
        if crowd_image: shutil.copyfile(crowd_image, os.path.join(self.out, 'textures', 'crowd.png'))
        with open(os.path.join(self.out, 'meshes.bytes'), 'wb') as f: f.write(self.blob)
        markers = [dict(name=f'Z_{self.name}_TRG_Waypoint_{role}_Start', position=self.place(p).tolist()) for role, p in self.starts.items()]
        with open(os.path.join(self.out, 'venue.json'), 'w') as f:
            json.dump(dict(materials=self.materials, meshes=self.meshes, markers=markers, lights=lights, beams=beams, people=self.models, shots=shots, cues=self.cue_colours()), f, indent=1)
        print(f'{self.game} {self.name}: {len(self.meshes)} meshes, {len(self.materials)} materials, {len(self.textures)} textures, {len(self.blob) >> 20} MB, '
              f'{len(lights)} lights, {len(beams)} beams, {len(shots)} shots, {people} people of {self.people}, band {[(r[0], (self.place(p)).round(1).tolist()) for r, p in self.starts.items()]}, {self.presets} presets'
              + (f', missing {sorted(self.files.missing)[:6]}' if hasattr(self.files, 'missing') else ''))


if __name__ == '__main__':
    Venue(*sys.argv[1:4]).export(sys.argv[4] if len(sys.argv) > 4 else None)
