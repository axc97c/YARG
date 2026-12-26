"""Reads the ARK archives of Harmonix games (header versions 3 to 7: Guitar Hero 2 to Rock Band 3) and splits milo scenes.

  ark = Ark('E:/Temp/Rock Band 3 BLUS30463/PS3_GAME/USRDIR/gen/main_ps3.hdr')
  for path, entry in ark.files.items(): data = ark.read(path)
  scene = inflate_milo(ark.read('...milo_ps3'))     # the uncompressed bytes of the whole scene

  python harmonix_ark.py <hdr>                      # lists "size path"
"""
import glob
import re
import struct
import sys
import zlib


def decrypt(data):
    """The 'new style' cipher (Xbox 360 and PS3): a Lehmer random generator, whose low byte is XORed with each byte."""
    key = struct.unpack_from('<i', data)[0]
    out = bytearray(data[4:])
    for i in range(len(out)):
        q = int(key / 0x1F31D)  # rounds to zero, as in C
        key = (key - q * 0x1F31D) * 0x41A7 - q * 0xB14
        if key <= 0:
            key += 0x7FFFFFFF
        out[i] ^= key & 0xFF
    return bytes(out)


class Ark:
    def __init__(self, hdr):
        with open(hdr, 'rb') as f:
            data = f.read()
        if struct.unpack_from('<I', data)[0] > 10:
            data = decrypt(data)
        self.at, self.data = 0, data
        version = self.version = self.int()
        if version > 7 or version < 3:
            raise ValueError(f'header version {version}')
        if version >= 6:
            skip = self.int()
            self.at += skip * 16
        self.int()
        count = self.int()
        sizes = [self.int(8 if version == 4 else 4) for _ in range(count)]
        if version >= 5:
            for _ in range(self.int()):
                self.string()
        if version >= 6:
            skip = self.int()
            self.at += skip * 4
        if version >= 7:
            for _ in range(self.int()):
                for _ in range(self.int()):
                    self.string()
        size = self.int()
        blob = data[self.at:self.at + size]
        self.at += size
        offsets = [self.int() for _ in range(self.int())]
        name = lambda i: blob[offsets[i]:blob.index(b'\0', offsets[i])].decode('latin1')
        self.parts = [re.sub(r'\.hdr$', f'_{i}.ark', hdr, flags=re.I) for i in range(count)]
        self.files = {}  # path: (archive, offset, size, inflated size or 0)
        for _ in range(self.int()):
            offset = self.int(8 if version >= 4 else 4)
            file, folder, size, inflated = (self.int() for _ in range(4))
            part = 0
            while part < count - 1 and offset >= sizes[part]:
                offset -= sizes[part]
                part += 1
            self.files[f'{name(folder)}/{name(file)}'] = part, offset, size, inflated

    def int(self, size=4):
        self.at += size
        return int.from_bytes(self.data[self.at - size:self.at], 'little')

    def string(self):
        size = self.int()
        self.at += size
        return self.data[self.at - size:self.at]

    def read(self, path):
        part, offset, size, inflated = self.files[path]
        with open(self.parts[part], 'rb') as f:
            f.seek(offset)
            data = f.read(size)
        return zlib.decompress(data, 31 if data[:2] == b'\x1f\x8b' else -15) if inflated and inflated != size else data


def inflate_milo(data):
    """The scene without its block structure. Objects in it end with AD DE AD DE."""
    kind, start, count, _ = struct.unpack_from('<4I', data)
    if kind not in (0xCABEDEAF, 0xCBBEDEAF, 0xCCBEDEAF, 0xCDBEDEAF):
        raise ValueError(f'not a milo: {kind:08x}')
    out = []
    for size in struct.unpack_from(f'<{count}I', data, 16):
        plain = kind == 0xCDBEDEAF and size & 0x1000000 or kind == 0xCABEDEAF
        size &= 0xFFFFFF
        block = data[start:start + size]
        start += size
        if not plain:
            if kind == 0xCDBEDEAF:
                block = zlib.decompress(block[4:], -15)
            else:
                block = zlib.decompress(block, -15 if kind == 0xCBBEDEAF else 31)
        out.append(block)
    return b''.join(out)


if __name__ == '__main__':
    for path, entry in Ark(sys.argv[1]).files.items():
        print(entry[2], path)
