"""Sorts extracted images into categories, skips duplicates, and draws contact sheets. Used by the other scripts.

  python sorting.py sheets <game folder> [category]     draws the contact sheets again
"""
import collections
import csv
import glob
import hashlib
import json
import os
import re
import sys

from PIL import Image, ImageDraw

# Where the images go when no output folder is given, see docs/converted-venues.md for paths.json
with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '../venues/paths.json')) as f:
    OUT = json.load(f)['content'] + '/venues/GameImages'

# The first pattern that is found in the image's path in the game (without the part before data/) wins.
CATEGORIES = [
    ('Posters and signs', r'^movies/posters'),
    ('Loading screens', r'^movies/loading'),
    ('Venues and career', r'^movies/venue'),
    ('Highways', r'models/highway|models/gem|highways?/'),
    ('Console menu', r'^console/'),
    ('Loading screens', r'loading|loadscrn|boot_legal|boot_copyright'),
    ('Pause and results', r'/pause/|you_rock|song_complete|songcomplete|fail_song|songsummary|song_summary|song_statistic|gig_summary'
                          r'|vs_summary|songsummarydetailed|encore'),
    ('Posters and signs', r'poster'),
    ('Art gallery', r'/gallery|pushead_art|metallifacts|magphotos'),
    ('Album covers and setlist', r'album_cover|setlist|songlist|store/albums|store_song'),
    ('Characters', r'character_selection|characterselect|character_bio|celeb_intros|photo_'),
    ('Venues and career', r'/venue|gig_select|/career|menuscreens/hub|backstage|menuscreens/boss'),
    ('Rewards', r'rewards_screen|cash_milestones|cash_reward|award_case|/unlock|unlockables'),
    ('Highways', r'highway_menu|images/highway'),
    ('Decals', r'/decals/|cag_proto|car/female|characters/global|material_textures'),
    ('Effects', r'tex/particles|tex/lightvolumes|tex/sfx|^(ph|jow|ta|tb|hj)_|lightning|electric|confetti'),
    ('HUD', r'/hud/|images/battle|images/vocals|rockout'),
    ('Tutorials', r'/training|usingguitar'),
    ('Music studio', r'jammode|/studio|line6|music_studio|songwriter'),
    ('Logos and sponsors', r'logo|sponsor|store|att_ad|masthead'),
    ('Online and multiplayer', r'online|facebook|lobby|multiplayer|leaderboard|band_mode|band_battle|vs_vote|toprockers|game_rules'
                               r'|matchmaking'),
    ('Options and editors', r'/options|color_wheel|string_options|layers_options|images/cas|create/cas|controllerselect'
                            r'|instrumentselect|guitar_select|swatch'),
    ('Credits', r'credits'),
    ('Menus', r''),
]


def categorize(path):
    return next(name for name, pattern in CATEGORIES if re.search(pattern, path))


class Output:
    """Saves the images of one game, and a list of where each came from (images.csv)."""

    def __init__(self, folder, game):
        self.folder = os.path.join(folder, game)
        self.seen, self.taken, self.rows, self.failed = {}, {}, [], []
        self.duplicates = 0

    def attempt(self, path, source, load, category=None):
        try:
            image = load()
        except Exception as error:
            self.fail(path, source, error)
            return
        self.save(path, image, source, category)

    def fail(self, path, source, error):
        self.failed.append((path, source, str(error)))

    def save(self, path, image, source, category=None):
        path = re.sub(r'^[a-z]:/.*?/data/', '', path.replace('\\', '/').lower())
        digest = hashlib.md5(repr(image.size).encode() + image.tobytes()).digest()
        if digest in self.seen:
            self.duplicates += 1
            return
        self.seen[digest] = path
        category = category or categorize(path)
        folder, name = os.path.split(path)
        name = re.sub(r'[<>:"|?*]', '_', re.sub(r'\.(img|dds|png|bmp|tga|tex|ps3|xen|ps2).*$', '', name))
        for candidate in (name, f'{os.path.basename(folder)}_{name}', *(f'{name}_{i}' for i in range(2, 1000))):
            if (category, candidate) not in self.taken:
                break
        self.taken[category, candidate] = path
        target = os.path.join(self.folder, category, candidate + '.png')
        os.makedirs(os.path.dirname(target), exist_ok=True)
        # Opaque images need no alpha channel.
        if image.mode == 'RGBA' and image.getextrema()[3][0] == 255:
            image = image.convert('RGB')
        image.save(target)
        self.rows.append((category, candidate, *image.size, path, source))

    def finish(self):
        os.makedirs(self.folder, exist_ok=True)
        with open(os.path.join(self.folder, 'images.csv'), 'w', newline='', encoding='utf-8') as f:
            writer = csv.writer(f)
            writer.writerow(('category', 'name', 'width', 'height', 'path in the game', 'archive'))
            writer.writerows(sorted(self.rows))
        print(os.path.basename(self.folder), len(self.rows), 'images,', self.duplicates, 'duplicates,', len(self.failed), 'failed')
        for name, count in collections.Counter(r[0] for r in self.rows).most_common():
            print(f'  {name}: {count}')
        for row in self.failed[:20]:
            print('  failed', *row)


def sheets(folder, category=None, cell=(150, 140), columns=12, rows=9):
    """Contact sheets on a checkerboard, largest images first, in <game folder>/_contact sheets."""
    target = os.path.join(folder, '_contact sheets')
    os.makedirs(target, exist_ok=True)
    for path in sorted(os.listdir(folder)):
        if path.startswith('_') or not os.path.isdir(os.path.join(folder, path)) or category not in (None, path):
            continue
        for old in glob.glob(os.path.join(target, glob.escape(path) + ' [0-9]*.jpg')):
            os.remove(old)
        images = []
        for name in sorted(os.listdir(os.path.join(folder, path))):
            with Image.open(os.path.join(folder, path, name)) as image:
                images.append((-image.width * image.height, name))
        images.sort()
        per = columns * rows
        for page in range(0, len(images), per):
            part = images[page:page + per]
            sheet = Image.new('RGB', (columns * cell[0], -(-len(part) // columns) * cell[1]), (40, 40, 40))
            draw = ImageDraw.Draw(sheet)
            for i, (_, name) in enumerate(part):
                x, y = i % columns * cell[0], i // columns * cell[1]
                image = Image.open(os.path.join(folder, path, name)).convert('RGBA')
                size = f'{image.width}x{image.height}'
                image.thumbnail((cell[0] - 8, cell[1] - 34))
                back = Image.new('RGBA', image.size, (90, 90, 90, 255))
                pen = ImageDraw.Draw(back)
                for cy in range(0, image.height, 8):
                    for cx in range(cy // 8 % 2 * 8, image.width, 16):
                        pen.rectangle((cx, cy, cx + 7, cy + 7), fill=(130, 130, 130, 255))
                back.alpha_composite(image)
                sheet.paste(back.convert('RGB'), (x + 4, y + 4))
                draw.text((x + 4, y + cell[1] - 28), f'{name[:-4][:24]}\n{size}', fill=(230, 230, 230))
            sheet.save(os.path.join(target, f'{path} {page // per + 1}.jpg'), quality=88)


if __name__ == '__main__':
    if sys.argv[1] == 'sheets':
        sheets(*sys.argv[2:])
