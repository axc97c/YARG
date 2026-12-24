"""Reads scenes (.milo files) of the Rock Band games (PS3): a tree of directories that hold named objects."""
import struct, zlib
import numpy as np

DEAD = b'\xAD\xDE\xAD\xDE'

def unpack(data):
    magic, offset, count, _ = struct.unpack_from('<4I', data)
    sizes = struct.unpack_from(f'<{count}I', data, 16)
    out = []
    for size in sizes:
        raw = size & 0x01000000 and magic == 0xCDBEDEAF
        size &= 0xFFFFFF
        block = data[offset:offset + size]; offset += size
        if magic == 0xCABEDEAF or raw: out.append(block)
        elif magic == 0xCBBEDEAF: out.append(zlib.decompress(block, -15))
        elif magic == 0xCCBEDEAF: out.append(zlib.decompress(block, 31))
        elif magic == 0xCDBEDEAF: out.append(zlib.decompress(block[4:], -15))
        else: raise ValueError(hex(magic))
    return b''.join(out)

class Reader:
    def __init__(self, data, end='>', at=0):
        self.data, self.end, self.at = data, end, at
    def take(self, kind):
        v = struct.unpack_from(self.end + kind, self.data, self.at); self.at += struct.calcsize(self.end + kind)
        return v if len(v) > 1 else v[0]
    def int(self): return self.take('I')
    def sint(self): return self.take('i')
    def byte(self): return self.take('B')
    def float(self): return self.take('f')
    def bytes(self, n): self.at += n; return self.data[self.at - n:self.at]
    def name(self):
        n = self.int()
        if n > 2000: raise ValueError(f'string of {n} at {self.at:#x}')
        return self.bytes(n).decode('latin1')
    def names(self): return [self.name() for _ in range(self.count())]
    def count(self, most=2000000):
        n = self.int()
        if n > most: raise ValueError(f'count {n} at {self.at:#x}')
        return n
    def matrix(self): return np.array(self.take('12f')).reshape(4, 3)
    def left(self): return len(self.data) - self.at
    def script(self):
        n = self.take('HI')[0]
        for _ in range(n):
            kind = self.int()
            if kind in (0x10, 0x11, 0x13): self.script()
            elif kind in (0, 1, 6, 8, 9): self.int()
            else: self.name()
    def rev(self):
        v = self.int(); self.alt = v >> 16
        return v & 0xFFFF
    def obj_type(self): return self.rev(), self.name()
    def obj_rest(self, rev):
        if self.byte(): self.script()
        return self.name() if rev else ''
    def obj(self):
        rev, kind = self.obj_type(); self.obj_rest(rev); return kind
    def trans(self):
        rev = self.rev(); assert rev == 9, f'trans {rev}'
        return dict(local=self.matrix(), world=self.matrix(), constraint=self.int(), target=self.name(), keep=self.byte(), parent=self.name())
    def draw(self):
        rev = self.rev(); assert rev in (3, 4), f'draw {rev}'
        d = dict(showing=self.byte(), sphere=self.take('4f'), order=self.float())
        if rev > 3: self.int()
        return d
    def anim(self):
        rev = self.rev(); assert rev == 4, f'anim {rev}'
        return self.take('fI')

class Dir:
    """kind, name, properties, objects: list of (kind, name, bytes or Dir), subdirs: list of (path, Dir or None)."""
    def __init__(self): self.subdirs, self.objects, self.props, self.inlined, self.error = [], [], {}, None, None

DIRS = {'ObjectDir', 'RndDir', 'PanelDir', 'WorldDir', 'WorldInstance', 'Character', 'BandCharacter', 'CharClipSet', 'CompositeCharacter'}

def object_dir_pre(r, d, inlines):
    rev = d.rev_obj = r.rev()
    d.type_rev = None
    if rev > 21: d.type_rev, d.type = r.obj_type()
    elif 2 <= rev <= 16: d.type = r.obj()
    if rev < 3: r.take('2I')
    if rev > 25:
        r.int() if rev > 26 else r.byte()
        r.bytes(r.int())
    if rev > 1:
        for _ in range(r.count(50)): r.matrix(); rev < 18 and r.int()
        r.int()
    d.inline_proxy, d.proxy = 0, ''
    if rev > 12:
        if rev > 19: d.inline_proxy = r.byte()
        d.proxy = r.name()
    assert rev > 10
    subs = r.names(); 
    if rev == 23: r.take(f'{r.int()}I')
    more = []
    if rev > 20:
        r.byte(); more = r.names()
    if rev > 24: kinds = [r.byte() for _ in more]
    if rev < 19:
        if rev > 15: r.int()
        elif rev > 14: r.byte()
    d.subdirs = [(s, None) for s in subs]
    todo = list(inlines)
    if rev > 23: todo += more
    flags = [r.byte() for _ in todo]
    loaded = [None if f else read_dir(r) for f in flags]
    if inlines: d.inlined = (inlines[0], loaded[0])
    if rev > 23: d.subdirs += list(zip(more, loaded[len(inlines):]))
    elif rev > 20: d.subdirs += [(m, read_dir(r)) for m in more]

def object_dir_post(r, d):
    if d.rev_obj > 10: d.sub_a, d.cam = r.name(), r.name()
    if d.rev_obj > 21: r.obj_rest(d.type_rev)
    elif d.rev_obj > 16: d.type = r.obj()

def rnd_pre(r, d, inlines): d.rev_rnd = r.rev(); object_dir_pre(r, d, inlines)
def rnd_post(r, d):
    object_dir_post(r, d); r.anim(); d.draw = r.draw(); d.trans = r.trans(); d.env = r.name()
    if d.rev_rnd not in (9,): r.name()
    if 4 <= d.rev_rnd <= 8: r.name(); r.name()
    assert d.rev_rnd > 7

def dir_object(r, d, kind, entry):
    if kind == 'ObjectDir': object_dir_pre(r, d, []); object_dir_post(r, d)
    elif kind == 'RndDir': rnd_pre(r, d, []); rnd_post(r, d)
    elif kind == 'WorldInstance':
        rev = d.rev_inst = r.rev(); d.file = r.name(); rnd_pre(r, d, [d.file] if rev else []); rnd_post(r, d)
        d.persistent = []
        if rev > 1 and entry:
            if rev > 2: r.take('2I')
            items = [(r.name(), r.name()) for _ in range(r.count())]
            # these follow each other without end markers
            d.persistent = items; d.persistent_at = r.at
    elif kind == 'PanelDir':
        rev = r.rev(); rnd_pre(r, d, []); rnd_post(r, d)
        if not entry: d.cam = r.name()
        if rev == 2: r.name()
        if rev > 3: r.byte()
        if rev > 4: r.names(); r.names()
        if rev > 5: r.byte()
        if rev > 7: r.byte()
    elif kind == 'WorldDir':
        rev = r.rev()
        if 2 <= rev <= 20: r.take('2I')
        if rev > 9: d.hud = r.name()
        dir_object(r, d, 'PanelDir', entry)
        if 10 < rev < 25: r.matrix()
        if rev > 11: d.hides = r.names(); d.bitmaps = [(r.name(), r.name()) for _ in range(r.count())]
        if rev > 13: d.mats = [(r.name(), r.name()) for _ in range(r.count())]
        if rev > 14: [(r.name(), r.name()) for _ in range(r.count())]
        if rev > 15: r.names()
        if rev > 16 and rev != 23: d.ps3_hides, d.ps3_shows = r.names(), r.names()
        if 18 <= rev <= 21: r.name()
        if rev > 18: r.name(); r.name(); r.float()
        if rev > 19: r.name()
    elif kind == 'CharClipSet': r.rev(); object_dir_pre(r, d, []); object_dir_post(r, d)
    elif kind in ('Character', 'BandCharacter', 'CompositeCharacter'):
        d.rev_char = r.rev(); assert d.rev_char < 100
        if kind != 'Character': raise ValueError('band character')
        rnd_pre(r, d, []); rnd_post(r, d)
    else: raise ValueError(kind)

def follows(r):
    n = int.from_bytes(r.data[r.at + 4:r.at + 8], 'big')
    return r.data[r.at:r.at + 4] in (b'\0\0\0\x19', b'\0\0\0\x1c') and r.data[r.at + 8:r.at + 8 + n].decode('latin1') in DIRS if n < 40 else False

def read_dir(r):
    d = Dir(); d.version = r.int(); d.kind, d.name = r.name(), r.name(); r.take('2I')
    if d.version >= 32: r.byte()
    entries = [(r.name(), r.name()) for _ in range(r.count())]
    start = r.at
    try: dir_object(r, d, d.kind, False)
    except Exception as e: d.error = f'{d.kind}: {e!r}'[:60]
    end = r.data.index(DEAD, r.at); d.rest = r.data[r.at:end]; r.at = end + 4
    for kind, name in entries:
        start = r.at
        if kind in DIRS:
            sub = Dir(); sub.kind, sub.name = kind, name
            try: dir_object(r, sub, kind, True)
            except Exception as e: sub.error = f'{kind}: {e!r}'[:60]
            end = r.data.index(DEAD, r.at); sub.rest = r.data[r.at:end]; r.at = end + 4
            if follows(r): sub.inlined = (getattr(sub, 'proxy', ''), read_dir(r))
            d.objects.append((kind, name, sub))
        else:
            end = r.data.index(DEAD, start); d.objects.append((kind, name, r.data[start:end])); r.at = end + 4
    return d

def load(data):
    data = unpack(data); r = Reader(data); d = read_dir(r); d.trailing = r.left(); return d
