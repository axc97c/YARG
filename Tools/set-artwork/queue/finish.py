"""Turns a set's raw pictures into its game pictures, with the same sizes and darkening as the other sets.

    uv run --no-project --with pillow --with numpy python finish.py "<set>" [output folder]

Without an output folder it installs them in Data/sets, after keeping the pictures that were there in sets/<set>/original pictures.
Pictures that aren't there yet are listed and skipped. style.json can have: "menu_shade": how much light is left at the left edge of
the main menu picture, 0 to 1 (default .4); "pixels": true for real pixel art of 320x180 in few colours.
"""
import json, shutil, sys, time
from pathlib import Path

sys.path.append(str(Path(__file__).parent.parent))
from PIL import Image, ImageOps
import make_pictures as mp

name = sys.argv[1]
SET = Path('D:/Projects/RockHero/Content/sets') / name
LIVE = Path('D:/Projects/RockHero/Data/sets') / name
OUT = Path(sys.argv[2]) if len(sys.argv) > 2 else LIVE
style = json.loads((SET / 'style.json').read_text('utf8'))
if not LIVE.is_dir():
    raise SystemExit(f'{LIVE} is not a set')
if OUT == LIVE and (Path('D:/Projects/RockHero/Content/artwork/queue') / 'hold').exists():
    print('Installing is on hold until a publish is done. This waits for it by itself.', flush=True)
    while (Path('D:/Projects/RockHero/Content/artwork/queue') / 'hold').exists():
        time.sleep(5)
if OUT == LIVE and not (SET / 'original pictures').exists():
    (SET / 'original pictures').mkdir()
    for f in LIVE.rglob('*'):
        if f.suffix.lower() in ('.jpg', '.jpeg', '.png'):
            to = SET / 'original pictures' / f.relative_to(LIVE)
            to.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(f, to)


def raw(name):
    f = SET / 'raw' / f'{name}.png'
    if not f.exists():
        print('missing', name)
        return None
    image = Image.open(f).convert('RGBA')
    if style.get('pixels'):
        small = image.resize((320, round(320 * image.height / image.width)) if name != 'pause' else
                             (round(image.width / 5), round(image.height / 5)), Image.BOX)
        alpha = small.getchannel('A').point(lambda a: 255 if a > 127 else 0)
        small = small.convert('RGB').quantize(48, Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE).convert('RGBA')
        small.putalpha(alpha)
        image = small
    return image


def fit(image, size=(mp.W, mp.H)):
    if style.get('pixels'):   # Whole steps, so that every pixel stays a clean square
        n = -(-size[0] // image.width)
        image = image.resize((image.width * n, image.height * n), Image.NEAREST)
        x, y = (image.width - size[0]) // 2, (image.height - size[1]) // 2
        canvas = Image.new('RGBA', size, 'black')
        canvas.alpha_composite(image, (max(0, -x), max(0, -y)), (max(0, x), max(0, y)))
        return canvas
    return mp.on_black(ImageOps.fit(image, size, Image.LANCZOS))


def save(name, image):
    path = OUT / name
    path.parent.mkdir(parents=True, exist_ok=True)
    for old in path.parent.glob(path.stem + '.*'):   # The old one can have another extension
        if old.suffix.lower() in ('.jpg', '.jpeg', '.png'):
            old.unlink()
    image.save(path) if path.suffix == '.png' else image.convert('RGB').save(path, quality=92)


if image := raw('background'):
    image, left = fit(image, (1920, 1080)), style.get('menu_shade', .4)
    shade = Image.new('L', (1920, 1))
    shade.putdata([int(255 * min(1, left + 1.15 * x / 1920)) for x in range(1920)])
    save('background.jpg', Image.composite(image, Image.new('RGBA', image.size, 'black'), shade.resize(image.size)))
if image := raw('menu'):
    save('menu.jpg', mp.light(fit(image), mp.menu_light))
if image := raw('results'):
    save('results.jpg', mp.light(fit(image), mp.results_light))
if image := raw('pause'):
    if image.getchannel('A').getextrema()[0] > 10:
        print('PROBLEM: pause has no transparent background')
    else:
        image = image.crop(image.getchannel('A').point(lambda a: a > 10 and 255).getbbox())
        if style.get('pixels'):
            n = max(1, min(560 // image.width, 600 // image.height))
            image = image.resize((image.width * n, image.height * n), Image.NEAREST)
        else:
            image = ImageOps.contain(image, (560, 600), Image.LANCZOS)
        under = mp.dimmed_right()
        under.alpha_composite(image, (int(960 - image.width / 2), int(400 - image.height / 2)))
        save('pause.png', under)
tiers = len(json.loads((LIVE / 'career.json').read_text('utf8'))['tiers'])
for i in range(1, 11):
    if image := raw(f'loading/{i:02}'):
        save(f'loading/{i:02}.jpg', fit(image))
for i in range(1, tiers + 1):
    if image := raw(f'career/{i:02}'):
        save(f'career/{i:02}.jpg', mp.light(fit(image), mp.career_light))
print('finished', name, 'in', OUT)
