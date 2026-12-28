"""Puts pictures on one sheet to look at: raw ones, or finished ones.   uv run --no-project --with pillow python sheet.py <folder> <output.jpg> [columns]"""
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageOps
r, cols = Path(sys.argv[1]), int(sys.argv[3]) if len(sys.argv) > 3 else 4
fs = [f for f in sorted(r.rglob('*')) if f.suffix in ('.png', '.jpg') and 'replaced' not in f.parts]
W, H = 480, 288
im = Image.new('RGB', (cols * W, -(-len(fs) // cols) * H)); d = ImageDraw.Draw(im)
for i, f in enumerate(fs):
    a = Image.open(f).convert('RGBA'); size, clear = a.size, a.getchannel('A').getextrema()[0] < 10
    a = ImageOps.contain(a, (W - 2, H - 18)); b = Image.new('RGBA', a.size, (90, 110, 90, 255)); b.alpha_composite(a)
    x, y = i % cols * W, i // cols * H
    im.paste(b.convert('RGB'), (x, y + 18)); d.text((x + 3, y + 3), f'{f.relative_to(r).as_posix()} {size[0]}x{size[1]}' + (' transparent' if clear else ''))
im.save(sys.argv[2], quality=88)
