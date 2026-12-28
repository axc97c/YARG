"""Turns the generated pictures into real 320x180 pixel art of 48 colours, before queue/finish.py.

    uv run --no-project --with pillow --with numpy python clean_pixels.py

The generator only imitates a pixel grid, and averaging it gives soft edges and loses small strong colours. So this picks a palette that
keeps rare colours, and gives every pixel the colour that is most common in its square. The generated picture moves to generated/, the
clean one takes its place in raw/. Pictures that are clean already are skipped.
"""
from multiprocessing import Pool
from pathlib import Path
import numpy as np
from PIL import Image

HERE = Path('D:/Projects/RockHero/Content/sets/Guitar Hero On Tour')
COLOURS, STEP = 48, 5   # finish.py divides the pause picture by 5, so a clean pixel is 5 x 5


def lab(rgb):
    c = np.asarray(rgb, float) / 255
    c = np.where(c > .04045, ((c + .055) / 1.055) ** 2.4, c / 12.92)
    xyz = c @ np.array([[.4124, .2126, .0193], [.3576, .7152, .1192], [.1805, .0722, .9505]]) / [.9505, 1, 1.089]
    f = np.where(xyz > .008856, np.cbrt(xyz), 7.787 * xyz + 16 / 116)
    return np.stack([116 * f[..., 1] - 16, 500 * (f[..., 0] - f[..., 1]), 200 * (f[..., 1] - f[..., 2])], -1)


def palette(a, solid):
    """48 colours: k-means over the colours of flat areas, where a rare colour counts for more than its size."""
    bins, inverse, count = np.unique((a[solid] >> 2).astype(np.int64) @ [4096, 64, 1], return_inverse=True, return_counts=True)
    mean = np.stack([np.bincount(inverse, a[solid][:, i]) / count for i in range(3)], -1)
    keep = count >= 25
    mean, w = mean[keep], count[keep] ** .5
    p = lab(mean)
    centres = [p[w.argmax()]]
    d = ((p - centres[0]) ** 2).sum(1)
    while len(centres) < COLOURS:
        centres.append(p[(d * w).argmax()])
        d = np.minimum(d, ((p - centres[-1]) ** 2).sum(1))
    centres = np.array(centres)
    for _ in range(25):
        near = ((p[:, None] - centres[None]) ** 2).sum(2).argmin(1)
        for i in range(COLOURS):
            if (near == i).any():
                centres[i] = np.average(p[near == i], axis=0, weights=w[near == i])
    near = ((p[:, None] - centres[None]) ** 2).sum(2).argmin(1)
    return np.array([np.average(mean[near == i], axis=0, weights=w[near == i]) for i in range(COLOURS) if (near == i).any()]).round().astype(np.uint8)


def clean(image, w, h):
    big = image.resize((w * 8, h * 8), Image.LANCZOS if image.width < w * 8 else Image.BOX)
    a, alpha = np.asarray(big.convert('RGB')), np.asarray(big.getchannel('A'))
    near = np.abs(np.diff(a.astype(int), axis=0, append=a[-1:])).sum(2) + np.abs(np.diff(a.astype(int), axis=1, append=a[:, -1:])).sum(2)
    colours = palette(a, (near < 12) & (alpha > 200))
    c = lab(colours)
    codes, where = np.unique((a >> 1).astype(np.int64) @ [16384, 128, 1], return_inverse=True)
    shades = lab(np.stack([codes >> 14, codes >> 7 & 127, codes & 127], -1) * 2 + .5)
    index = np.concatenate([((x[:, None] - c[None]) ** 2).sum(2).argmin(1) for x in np.array_split(shades, 20)])[where].reshape(h * 8, w * 8)
    votes = np.zeros((h, w, len(c)))
    y, x = np.mgrid[0:h * 8, 0:w * 8]
    middle = 1 + ((x % 8 > 1) & (x % 8 < 6) & (y % 8 > 1) & (y % 8 < 6))   # Edges between two squares count for less
    np.add.at(votes, (y // 8, x // 8, index), middle * (alpha > 127))
    out = np.dstack([colours[votes.argmax(2)], np.where(votes.sum(2) > 48, 255, 0)]).astype(np.uint8)
    return Image.fromarray(out)


def one(f):
    image = Image.open(f).convert('RGBA')
    if 'replaced' in f.parts or image.width == 320 * STEP and image.height == 180 * STEP or f.stem == 'pause' and image.width < 900:
        return
    keep = HERE / 'generated' / f.relative_to(HERE / 'raw')
    keep.parent.mkdir(parents=True, exist_ok=True)
    f.replace(keep)
    w, h = 320, 180
    if f.stem == 'pause':   # Its pixels get about the same size as in the other pictures
        image = image.crop(image.getchannel('A').point(lambda v: 255 if v > 127 else 0).getbbox())
        k = min(112 / image.width, 118 / image.height)
        w, h = round(image.width * k), round(image.height * k)
    small = clean(image, w, h)
    small.resize((w * STEP, h * STEP), Image.NEAREST).save(f)
    print('clean', f.relative_to(HERE / 'raw').as_posix(), image.size, len(small.convert('RGB').getcolors()), 'colours')


if __name__ == '__main__':
    with Pool(4) as pool:
        pool.map(one, sorted((HERE / 'raw').rglob('*.png')), 1)
