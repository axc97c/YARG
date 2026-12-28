"""Turns the pictures in raw/ into the set's pictures in Data/sets, with the same sizes and darkening as the original games' sets.

    uv run --with pillow --with numpy python finish_lego.py [output folder]

Pictures that aren't there yet are listed and skipped, so it can be run after every batch. Any 16:9 or 3:2 size works.
"""
import sys
from pathlib import Path

HERE = Path('D:/Projects/RockHero/Content/sets/Rock Band LEGO')
sys.path.append(str(Path(__file__).parent.parent))
from PIL import Image, ImageOps
import make_pictures as mp

RAW = HERE / 'raw'
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else Path('D:/Projects/RockHero/Data/sets') / HERE.name


def raw(name):
    found = [RAW / f'{name}{e}' for e in ('.png', '.jpg', '.jpeg', '.webp') if (RAW / f'{name}{e}').exists()]
    if not found:
        print('missing', name)
        return None
    return Image.open(found[0]).convert('RGBA')


def save(name, image):
    path = OUT / name
    path.parent.mkdir(parents=True, exist_ok=True)
    image.save(path) if path.suffix == '.png' else image.convert('RGB').save(path, quality=92)
    print('made', name)


def full(image, size=(mp.W, mp.H)):
    return mp.on_black(ImageOps.fit(image, size, Image.LANCZOS))


def cut_out(image, what):
    """Trims a see-through picture, and refuses one with a painted background."""
    if image.getchannel('A').getextrema()[0] > 10:
        raise SystemExit(f'{what} has no transparent background: ask ChatGPT for a real transparent PNG')
    return image.crop(image.getchannel('A').point(lambda a: a > 10 and 255).getbbox())


def place(under, image, box, x, y):
    """Puts a cut-out with its middle at x and y, as large as fits in the box."""
    image = ImageOps.contain(image, box, Image.LANCZOS)
    under.alpha_composite(image, (int(x - image.width / 2), int(y - image.height / 2)))
    return under


logo = raw('logo')
if logo:
    logo = cut_out(logo, 'logo')
if image := raw('background'):
    image = full(image, (1920, 1080))
    # This one is so bright that the entries of the main menu on the left are hard to read without this
    shade = Image.new('L', (1920, 1))
    shade.putdata([int(255 * min(1, .38 + 1.15 * x / 1920)) for x in range(1920)])
    save('background.jpg', Image.composite(image, Image.new('RGBA', image.size, 'black'), shade.resize(image.size)))
if image := raw('menu'):
    save('menu.jpg', mp.light(full(image), mp.menu_light))
if image := raw('results'):
    save('results.jpg', mp.light(full(image), mp.results_light))
if image := raw('pause'):
    save('pause.png', place(mp.dimmed_right(), cut_out(image, 'pause'), (560, 600), 960, 400))
for i in range(1, 15):
    if image := raw(f'loading/{i:02}'):
        image = full(image)
        if i == 1:  # the title card
            if not logo:
                continue
            place(image, logo, (760, 300), mp.W / 2, 150)
        save(f'loading/{i:02}.jpg', image)
for i in range(1, 10):
    if image := raw(f'career/{i:02}'):
        save(f'career/{i:02}.jpg', mp.light(full(image), mp.career_light))
