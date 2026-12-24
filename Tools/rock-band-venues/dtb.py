"""Reads the scripts (.dtb) of Harmonix games: a seed, then a tree of nodes hidden with a random sequence."""
import struct

def load(data):
    seed, = struct.unpack_from('<i', data); out = bytearray(data[4:])
    for i in range(len(out)):
        seed = (seed % 0x1F31D) * 0x41A7 - (seed // 0x1F31D) * 0xB14
        if seed <= 0: seed += 0x7FFFFFFF
        out[i] ^= seed & 255
    at = 1
    def array():
        nonlocal at
        count, _ = struct.unpack_from('<HI', out, at); at += 6
        nodes = []
        for _ in range(count):
            kind, = struct.unpack_from('<I', out, at); at += 4
            if kind in (16, 17, 19): nodes.append(array())
            elif kind == 1: nodes.append(struct.unpack_from('<f', out, at)[0]); at += 4
            elif kind in (0, 6, 8, 9): nodes.append(struct.unpack_from('<i', out, at)[0]); at += 4
            else:
                size, = struct.unpack_from('<I', out, at); at += 4
                nodes.append(out[at:at + size].decode('latin-1')); at += size
        return nodes
    return array()

def dump(node, depth=0):
    return '(' + ' '.join(dump(n, depth + 1) if isinstance(n, list) else repr(n) if isinstance(n, str) and ' ' in n else str(n) for n in node) + ')' + ('\n' if depth < 3 else '')
