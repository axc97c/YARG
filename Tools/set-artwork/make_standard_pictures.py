"""Makes the standard pictures of the game, for screens where the selected set has none, from the pictures in artwork/raw-photorealistic.

    uv run --with pillow --with numpy python Tools/set-artwork/make_standard_pictures.py [output folder]

Reads background, menu, pause, results, loading and career/*.png (or jpg, jpeg, webp) from artwork/raw-photorealistic in the content
folder of Tools/venues/paths.json, and writes them to Assets/StreamingAssets/artwork, sized and darkened like the pictures of the sets.
Any 16:9 or 3:2 size works. It can be run again whenever there are new drawings, and says which kinds have none yet.
"""
import sys
from pathlib import Path

from PIL import Image, ImageOps

import make_pictures as mp

RAW = mp.IMAGES.parents[1] / 'artwork/raw-photorealistic'
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parents[2] / 'Assets/StreamingAssets/artwork'


def full(image, size=(mp.W, mp.H)):
    return mp.on_black(ImageOps.fit(image, size, Image.LANCZOS))


def pause(image, name):
    """Puts the cut-out on the right, over the shade that dims the song."""
    alpha = image.getchannel('A')
    if alpha.getextrema()[0] > 10:
        raise SystemExit(f'{name} has no transparent background: ask ChatGPT for a real transparent PNG')
    image = ImageOps.contain(image.crop(alpha.point(lambda a: a > 10 and 255).getbbox()), (560, 600), Image.LANCZOS)
    under = mp.dimmed_right()
    under.alpha_composite(image, (960 - image.width // 2, 400 - image.height // 2))
    return under


# The drawings are darker than the pictures of the games, so careers and results are darkened less
KINDS = dict(
    background=lambda image, name: full(image, (1920, 1080)),
    menu=lambda image, name: mp.light(full(image), mp.menu_light),
    pause=pause,
    results=lambda image, name: mp.light(full(image), lambda x, y: mp.results_light(x, y) / .75),
    loading=lambda image, name: full(image),
    career=lambda image, name: mp.light(full(image), lambda x, y: mp.career_light(x, y) / .55))

for kind, make in KINDS.items():
    drawings = sorted(f for f in (RAW / kind).glob('*') if f.suffix.lower() in ('.png', '.jpg', '.jpeg', '.webp'))
    for file in drawings:
        picture = make(Image.open(file).convert('RGBA'), f'{kind}/{file.name}')
        path = OUT / kind / (file.stem + ('.png' if kind == 'pause' else '.jpg'))
        path.parent.mkdir(parents=True, exist_ok=True)
        picture.save(path) if kind == 'pause' else picture.convert('RGB').save(path, quality=92)
    print(f'{kind}: {len(drawings) or "none yet"}')
