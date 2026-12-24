"""Readers for the objects in Rock Band scenes. Each gets a milo.Reader and returns a dictionary."""
import numpy as np

def color(r): return r.take('4f')

def mesh(r):
    v = r.rev(); alt = r.alt; r.obj()
    m = dict(rev=v, trans=r.trans(), draw=r.draw(), mat=r.name(), geom=r.name(), mutable=r.int(), volume=r.int())
    assert r.byte() == 0, 'bsp'
    n = r.int(); packed = v > 35 and r.byte()
    if packed:
        size, ver = r.int(), r.int(); m['stride'], m['packed'] = size, ver
        m['raw'] = np.frombuffer(r.bytes(n * size), np.uint8).reshape(n, size)
    else:
        size = {34: 96 if False else 80 + 0}.get(v, 0)
        if v == 34: size = 4*(4+4+4+2+4) + 8
        elif v < 38: size = 4*(3+3+4+2+4) + 8
        else: size = 4*(3+4+3+2+4+4) + 8
        m['stride'], m['packed'] = size, 0
        m['raw'] = np.frombuffer(r.bytes(n * size), np.uint8).reshape(n, size)
    f = r.int(); m['faces'] = np.frombuffer(r.bytes(6 * f), '>u2').reshape(f, 3).astype(int)
    m['groups'] = list(r.bytes(r.int()))
    m['bones'] = [(r.name(), r.matrix()) for _ in range(r.count(1000))]
    if v > 35: m['keep'] = r.byte()
    if v == 37: r.byte()
    if v > 37: r.byte()
    if alt > 1: r.byte()
    if alt > 3: r.byte()
    return m

def mat(r):
    v = r.rev(); r.obj()
    m = dict(rev=v, blend=r.int(), color=color(r), use_env=r.byte(), prelit=r.byte(), zmode=r.int(), cut=r.byte(), thresh=r.int(), awrite=r.byte(),
             texgen=r.int(), wrap=r.int(), xfm=r.matrix(), tex=r.name(), next=r.name(), intensify=r.byte(), cull=r.byte(), emul=r.float(), spec=color(r),
             normal=r.name(), emissive=r.name(), specmap=r.name())
    if v < 51: r.name()
    m['env'] = r.name()
    if v > 60: r.byte()
    if v > 66: r.byte()
    m['ppl'] = r.int() if v in (56,) else r.byte()
    if 27 <= v < 50: r.byte()
    m['stencil'] = r.int()
    if 29 <= v < 41: r.name()
    m['fur'] = r.name()
    if 34 <= v < 49:
        r.byte(); color(r); r.name()
    r.take('2f')
    if v < 42: r.byte()
    r.take('2f')
    if v < 42: r.take('5f')
    m['detail'] = r.name()
    if v < 42: r.name()
    if v > 42:
        r.byte() if v > 44 else r.int()
        if v < 63: r.byte()
        m['fog'] = r.byte(); m['fade'] = r.byte()
        if v in (44, 45): r.byte()
        if v > 46: r.byte()
    if v > 47: m['rim'] = color(r); m['rimmap'] = r.name(); r.byte()
    if v > 48: m['screen'] = r.byte()
    if v == 50: r.byte()
    if v > 50: m['variation'] = r.int(); m['spec2'] = color(r)
    if 52 <= v <= 67:
        r.byte() if v < 53 else r.int()
        if 53 <= v <= 59: color(r)
        if v >= 60: [color(r) for _ in range(r.int())]
    if 54 <= v <= 61: m['alphamask'] = r.name()
    if 55 <= v <= 62: r.byte()
    if v == 56 and r.left() >= 8 and False: r.take('2I')
    if v > 62: r.byte(); r.byte(); v > 65 and r.byte()
    if v > 63: m['refract'] = r.byte(); r.float(); r.name()
    return m

def bitmap(r):
    b = dict(ver=r.byte(), bpp=r.byte(), enc=r.int(), mips=r.byte(), w=r.take('H'), h=r.take('H'), bpl=r.take('H')); r.bytes(19)
    b['data'] = r.bytes(r.left()); return b

def tex(r, scene):
    v = r.rev(); r.obj(); t = dict(rev=v); lego = False
    if v > 10 and scene <= 25:
        p = r.at; r.byte(); r.take('2I')
        lego = r.int() not in (4, 8, 16, 24, 32); r.at = p if lego else p + 1
    t.update(w=r.int(), h=r.int(), bpp=r.int())
    if lego: r.int()
    t.update(path=r.name(), mipk=r.float(), kind=r.int())
    if v > 10 and scene > 25: r.byte()
    t['ext'] = r.byte()
    if r.left() >= 32: t['bmp'] = bitmap(r)
    return t

def group(r):
    v = r.rev(); r.obj(); g = dict(rev=v, anim=r.anim(), trans=r.trans(), draw=r.draw(), objects=r.names(), env=r.name(), only=r.name() if v > 12 else '', lod=r.name(), lodsize=r.float())
    if v > 13: g['sort'] = r.byte()
    return g

def trans(r):
    p = r.at; v = r.rev(); r.obj(); q = r.at; r.data = r.data[:4] + r.data[q:]; r.at = 0
    return dict(trans=r.trans())

def light(r):
    v = r.rev(); alt = r.alt; r.obj(); l = dict(rev=v, trans=r.trans(), color=color(r), range=r.float(), kind=r.int())
    if v < 14 and l['kind'] > 1: l['kind'] -= 1
    if v > 11: l['falloff'] = r.float()
    l['anim_color'], l['anim_pos'] = r.byte(), r.byte()
    l['top'], l['bottom'] = r.float(), r.float()
    if v < 14: r.take('2f')
    l['tex'] = r.name(); l['owner'] = r.name()
    if v > 12: r.matrix()
    if v > 13: r.name()
    if alt: r.byte()
    if v > 14: r.names(); r.int()
    if v > 15: r.byte()
    return l

def environ(r):
    v = r.rev(); r.obj(); e = dict(rev=v)
    if v < 15: e['lights'] = r.names()
    else: e['lights'] = r.names(); e['approx'] = r.names()
    e.update(ambient=color(r), fog_start=r.float(), fog_end=r.float(), fog_color=color(r), fog=r.byte(), animate=r.byte(), fade=r.byte(), fade_range=r.take('2f'), fade_max=r.float())
    e['fade_ref'] = r.name(); r.take('4f')
    e['owner'] = r.name(); r.byte(); colorxfm(r)
    if v > 9:
        if v < 13: r.int()
        r.float()
    if v > 10: r.take('3f'); r.byte()
    if v in (11, 12, 13): r.int()
    return e

def colorxfm(r):
    r.int(); r.matrix(); r.take('5f'); [color(r) for _ in range(4)]

def spotlight(r):
    p = r.at; v = r.rev()
    if v != 33: return spot(r, v, v < 33)
    try:
        s = spot(r, v, True)
        if not r.left(): return s
    except Exception: pass
    r.at = p; return spot(r, r.rev(), False)

def spot(r, v, symbol):
    r.obj(); s = dict(rev=v, draw=r.draw(), trans=r.trans(), spot_scale=r.float(), spot_height=r.float())
    b = dict(cone=r.byte(), length=r.float(), bottom=r.float(), top=r.float(), borders=r.take('3f'), mat=r.name(), offset=r.float(), target_offset=r.take('2f'), brighten=r.float())
    b['xsection'] = r.name(); b['expand'] = r.float(); b['shape'] = r.int(); b['cutouts'] = r.names()
    if v > 31: r.take('2I')
    s['beam'] = b; s['can'] = r.name(); s['target'] = r.name()
    if v > 28: s['spot_target'] = r.name()
    s['can_offset'] = r.float()
    if v > 30: r.byte()
    s['color'] = color(r); s['intensity'] = r.float(); s['disc'] = r.name(); r.float()
    if symbol: r.name()
    s['flare'] = r.name(); s['flare_size'] = r.take('2f'); s['flare_range'] = r.take('2f'); r.int(); s['flare_offset'] = r.float()
    s['flare_on'] = r.byte(); r.byte()
    s['lens'] = r.float(); s['lens_offset'] = r.float(); s['lens_mat'] = r.name()
    s['extra'] = r.names(); s['slaves'] = r.names()
    r.byte()
    s['anim_color'], s['anim_dir'] = r.byte(), r.byte(); s['owner'] = r.name()
    if v == 33 and symbol: r.float()
    return s

def drawer(r):
    v = r.int(); d = dict(rev=v, draw=r.draw() if v else r.obj(), intensity=r.float())
    if v > 3: d['smoke'], d['half'], d['influence'] = r.take('3f')
    else: d['old'] = r.take('4f')
    d['color'] = color(r)
    if v < 4: r.take('5I')
    d['tex'], d['proxy'] = r.name(), r.name()
    if v < 3: r.byte()
    if v > 4: d['influence'] = r.float()
    return d

def spotlight_entry(r, v):
    e = dict(intensity=r.float(), quat=r.take('4f'), color=color(r), target=r.name())
    if v < 19: r.name()
    e['on'] = r.byte()
    if 16 < v < 19: r.float()
    return e

def preset(r):
    p = r.at
    for keys in range(1, 9):  # Lego Rock Band does not say how many keys follow
        r.at = p
        try:
            o = preset_keys(r, keys)
            if not r.left() or o['count'] >= 0: return o
        except (ValueError, AssertionError) as e: error = e
        if keys == 1 and r.lego == 0: break
    raise error

def preset_keys(r, keys):
    v = r.rev(); r.obj(); r.anim(); p = dict(rev=v, keys=[]); n = r.sint(); p['count'] = n; r.lego = n < 0
    if n < 0: r.int(); n = keys
    for _ in range(n):
        k = dict(duration=r.float(), fade=r.float())
        k['spots'] = [spotlight_entry(r, v) for _ in range(r.count(5000))]
        k['envs'] = [dict(ambient=color(r), fog=r.byte(), start=r.float(), end=r.float(), fog_color=color(r)) for _ in range(r.count(5000))]
        k['lights'] = [dict(quat=r.take('4f'), pos=r.take('3f'), color=color(r), range=r.float(), kind=r.int()) for _ in range(r.count(5000))]
        r.name(); k['drawers'] = [r.take('4f' if v > 18 else '3f') for _ in range(r.count(100))]
        if v > 18: k['post'] = r.name()
        if v > 19: k['triggers'] = r.names()
        r.take('9I'); p['keys'].append(k)
    p['spots'], p['envs'], p['lights'] = r.names(), r.names(), r.names()
    p['loop'] = r.byte(); p['category'] = r.name()
    if v < 17: p['categories'] = r.names()
    p['trigger'] = r.name() if v < 21 else r.names()
    p['fade_in'] = r.float()
    if v < 17: r.take('2I')
    p['manual'], p['locked'], p['platform'] = r.byte(), r.byte(), r.int()
    p['drawers'] = r.names()
    return p

def crowd(r):
    v = r.rev(); c = dict(rev=v, draw=r.draw(), mesh=r.name(), num=r.int())
    if v < 8: r.byte()
    c['chars'] = [dict(name=r.name(), height=r.float(), density=r.float(), radius=r.float(), random=r.byte() if v > 8 else 0) for _ in range(r.count(100))]
    for x in c['chars']:
        x['mats'] = None
    c['env'] = r.name()
    if v > 9: c['env3d'] = r.name()
    for x in c['chars']:
        n = r.count(20000)
        if v < 9 or v >= 14: x['places'] = [r.matrix() for _ in range(n)]
        elif v < 11: x['places'] = [(r.matrix(), color(r))[0] for _ in range(n)]
        else: x['places'] = [(r.matrix(), color(r))[0] for _ in range(n)]
    c['stamp'] = r.int()
    if v > 12: r.byte()
    c['only3d'] = r.byte()
    if v > 11: r.name()
    r.obj()
    return c

def multimesh(r):
    v = r.rev(); r.obj(); return dict(rev=v, draw=r.draw(), mesh=r.name(), n=r.int(), rest=r.bytes(r.left()))
def flare(r):
    v = r.rev(); r.obj(); f = dict(trans=r.trans(), draw=r.draw(), mat=r.name(), sizes=r.take('2f'), range=r.take('2f'), steps=r.int())
    if v > 4: r.byte()
    if v > 6: r.float()
    return f
def cam(r):
    r.rev(); r.obj(); return dict(trans=r.trans(), near=r.float(), far=r.float(), fov=r.float(), rect=r.take('4f'), z=r.take('2f'), tex=r.name())
def particles(r):
    v = r.rev(); r.obj(); r.bytes(13)  # RndPollable's own object header
    p = dict(rev=v)
    p.update(anim=r.anim(), trans=r.trans(), draw=r.draw(), life=r.take('2f'))
    if v > 35: p['aspect'] = r.float()
    p.update(box1=r.take('3f'), box2=r.take('3f'), speed=r.take('2f'), pitch=r.take('2f'), yaw=r.take('2f'), rate=r.take('2f'))
    if v > 32: p['burst'] = r.int(), r.take('2f'), r.take('2f'), r.take('2f')
    p.update(size=r.take('2f'), dsize=r.take('2f'), start=(color(r), color(r)), end=(color(r), color(r)), bounce=r.name(), force=r.take('3f'), mat=r.name(),
             kind=r.int(), grow=r.float(), shrink=r.float(), mid=r.float(), midc=(color(r), color(r)), max=r.int(), rest=r.bytes(r.left()))
    return p

def part(r, v):
    if v > 49: return '', r.name()
    r.int(); return r.name(), r.name()

def shot_frame(r, v):
    f = dict(duration=r.float(), blend=r.float(), ease=r.float())
    if v > 49: r.int()
    f['fov'] = r.float(); f['xfm'] = r.matrix(); f['offset'] = r.take('2f'); f['blur'] = r.float()
    if v < 23: r.int()
    if v > 23: r.float()
    if v > 28: r.float()
    if v > 20: r.float()
    if v < 23: r.int()
    f['targets'] = [part(r, v) for _ in range(r.count(50))]
    if v > 26: f['focus'] = part(r, v)
    f['parent'] = part(r, v); f['parent_rot'] = r.byte()
    if v > 17: f['shake'] = r.take('4f')
    if v > 21: r.float()
    if v > 40: r.byte()
    return f

def camshot(r, green_day=False):
    """Camera shot of the world library, up to its list of hidden objects."""
    v = r.rev(); r.obj(); r.anim(); s = dict(rev=v)
    s['keys'] = [shot_frame(r, v) for _ in range(r.count(500))]
    s['loop'] = r.byte()
    if v > 30: r.int()
    if v < 40: r.float()
    s['near'], s['far'] = r.float(), r.float(); r.byte(); s['filter'], s['clamp'] = r.float(), r.float(); s['path'] = r.name()
    if green_day: r.name(); r.names(); r.names(); r.names()
    if v < 45: r.float()
    s['category'] = r.name()
    if v < 38: r.float()
    if green_day: r.byte()
    if v > 33: s['platform'] = r.int()
    if v < 42: r.bytes(8 * r.count(100000)); r.int()
    s['hide'] = r.names()
    return s

def bandshot(r):
    v = r.rev(); s = camshot(r, v == 28); s['band_rev'] = v; w = s['rev']; s['stand'] = []; at = r.at
    try:
        if w > 47: s['show'] = r.names()
        if w > 27: r.names()
        if w < 42: r.name()
        if 33 <= w <= 41: r.int()
        if w > 19: r.name()
        if w > 29: r.names()
        if w > 31: r.names()
        if w > 35 and not 47 <= w <= 48: r.byte()
        if w > 36: r.int()
        if 40 <= w <= 42: r.name()
        if w >= 42:
            for _ in range(r.count(50)): r.name(); r.int(); r.bytes(8 * r.count(100000)); r.int()
        if w > 42: r.names()
        if v == 28: r.byte()
        for _ in range(r.count(50)):
            name = r.name()
            if v > 10: r.byte()
            s['stand'].append((name, r.matrix())); r.name(); r.byte()
            if 2 < v < 29: r.byte(); r.int()
            if 2 < v < 12: r.int()
            if v > 3: r.float()
            if v > 10: r.name()
            if v > 5: r.byte()
            if v > 6: r.byte(); r.byte()
            if v > 31: r.byte()
            if 8 <= v <= 28: r.name(); r.name(); r.name(); r.name()
            if v > 9: r.name()
            if 17 <= v <= 28: r.byte()
            if v == 21: r.byte()
            if v > 20: r.int() if v < 30 else r.byte()
            if 22 <= v <= 28:
                r.name(); r.name(); r.take('2I')
                if v > 23: r.take('3I')
    except Exception as e: s['bad'] = repr(e)
    s['rest'] = r.bytes(r.left()); return s

READERS = dict(Mesh=mesh, Mat=mat, Tex=tex, Group=group, Trans=trans, Light=light, Environ=environ, Spotlight=spotlight, SpotlightDrawer=drawer,
               LightPreset=preset, WorldCrowd=crowd, MultiMesh=multimesh, Flare=flare, Cam=cam, ParticleSys=particles, BandCamShot=bandshot)
def parse(kind, data, scene=25):
    import milo
    r = milo.Reader(data); o = tex(r, scene) if kind == 'Tex' else READERS[kind](r); o['_left'] = r.left(); return o
