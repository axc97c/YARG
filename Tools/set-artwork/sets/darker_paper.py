"""Prints the paper greyer in the pictures that have white game text on them, so finish.py leaves enough contrast.

    uv run --no-project --with pillow python darker_paper.py

Reads raw-light (the pictures as generated, copied there the first time) and writes raw. Shadows stay as they are.
"""
import shutil
from pathlib import Path
from PIL import Image

S = Path('D:/Projects/RockHero/Content/sets/Rock Band 4')
for name in ['background', 'menu', 'results'] + [f'career/{i:02}' for i in range(1, 8)]:
    light, raw = S / 'raw-light' / f'{name}.png', S / 'raw' / f'{name}.png'
    if not light.exists():
        light.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(raw, light)
    # Up to 80 unchanged, above that smaller steps: paper of 210 becomes 151, or 184 for the career, which finish.py darkens more
    step = {"c": .8, "b": .7}.get(name[0], .55)
    Image.open(light).convert('RGB').point([v if v < 80 else round(80 + (v - 80) * step) for v in range(256)] * 3).save(raw)
