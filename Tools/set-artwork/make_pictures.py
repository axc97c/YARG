"""Makes the pictures of each set (loading screens, menus, career, pause, results) from the original games' own pictures.

    uv run --with pillow --with numpy python Tools/set-artwork/make_pictures.py <Data/sets> [set ...]

Reads them from venues/GameImages in the content folder of Tools/venues/paths.json, and writes the pictures into
Data/sets/<set>, replacing the ones there. All are
1280x720. The menu, career and results pictures come out darkened where the game writes text, and pause is see-through.
"""
import json
import shutil
import sys
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import numpy as np
from PIL import Image, ImageEnhance, ImageFilter, ImageOps

W, H = 1280, 720
IMAGES = Path(json.loads((Path(__file__).parent / '../venues/paths.json').read_text())['content']) / 'venues/GameImages'


class Art:
    """Draws with the pictures of one game."""

    def __init__(self, game):
        self.folder = IMAGES / game

    def load(self, name):
        found = [f for f in self.folder.glob(f'*/{name}.png') if not f.parent.name.startswith('_')]
        if not found:
            raise SystemExit(f'{self.folder.name} has no {name}')
        return Image.open(found[0]).convert('RGBA')

    def full(self, name, brightness=1):
        """A whole screen. The games squashed theirs into 1024x512 or 1024x1024."""
        return bright(on_black(self.load(name).resize((W, H), Image.LANCZOS)), brightness)

    def fill(self, name, box=None):
        """A photo or drawing with other proportions, cut to fill the screen. The box is a part of it, from 0 to 1."""
        image = self.load(name)
        image = image.crop(image.getchannel('A').point(lambda a: a > 200 and 255).getbbox())
        if box:
            image = image.crop([int(part * size) for part, size in zip(box, image.size * 2)])
        return on_black(ImageOps.fit(image, (W, H), Image.LANCZOS))

    def wall(self, name, size=300, brightness=.75):
        """A small picture repeated, lighter in the middle."""
        tile, wall = self.load(name).resize((size, size)), Image.new('RGBA', (W, H))
        for x in range(0, W, size):
            for y in range(0, H, size):
                wall.paste(tile, (x, y))
        return light(wall, lambda x, y: brightness * (1 - np.clip(np.hypot(x - .6, y - .4) * 1.1, 0, .75)))

    def put(self, under, name, size, x, y, turn=0, flip=False, crop=False):
        """Puts a poster or cut-out on a picture: its longest side, the place of its middle, and how it is turned."""
        image = self.load(name)
        if crop:
            image = image.crop(image.getbbox())
        if flip:
            image = ImageOps.mirror(image)
        scale = size / max(image.size)
        image = image.resize((int(image.width * scale), int(image.height * scale)), Image.LANCZOS) \
            .rotate(turn, expand=True, resample=Image.BICUBIC)
        place = (int(x - image.width / 2), int(y - image.height / 2))
        shadow = Image.new('RGBA', (W, H))
        shadow.paste((0, 0, 0, 190), (place[0] + 8, place[1] + 12), image.getchannel('A').point(lambda a: a * 190 // 255))
        under.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(12)))
        layer = Image.new('RGBA', (W, H))
        layer.paste(image, place)
        under.alpha_composite(layer)
        return under


def on_black(image):
    under = Image.new('RGBA', image.size, (0, 0, 0, 255))
    under.alpha_composite(image)
    return under


def bright(image, factor):
    return ImageEnhance.Brightness(image).enhance(factor)


def light(image, amount):
    """Darkens a picture: amount says how much light stays at x and y, from 0 to 1."""
    y, x = np.mgrid[0:H, 0:W]
    pixels = np.asarray(image.convert('RGB')).astype(float) * (amount(x / W, y / H) + 0 * x)[..., None]
    return Image.fromarray(np.clip(pixels, 0, 255).astype('uint8')).convert('RGBA')


def menu_light(x, y):
    """Dark behind the entries on the left, the description at the top right and the bar at the bottom."""
    description = np.clip((x - .5) / .08, 0, 1) * np.clip((.3 - y) / .08, 0, 1)
    return np.clip(.22 + x * 1.15, 0, .92) * (1 - .35 * np.clip((y - .75) / .15, 0, 1)) * (1 - .7 * description)


def career_light(x, y):
    """Dark behind the song list, lighter in the sidebar."""
    return .24 + .31 * np.clip((x - .72) / .03, 0, 1)


def results_light(x, y):
    """Dark behind the header and the bar at the bottom."""
    return .75 * (.35 + .65 * np.clip((y - .05) / .12, 0, 1)) * (1 - .8 * np.clip((y - .9) / .04, 0, 1))


def dimmed_right():
    """What goes over the paused song before the artwork."""
    # The game mixes colours linearly, which makes black weaker than in an image editor
    alpha = (1 - (1 - .72 * np.clip((np.mgrid[0:H, 0:W][1] / W - .35) / .3, 0, 1)) ** 2.2) * 255
    return Image.merge('RGBA', [Image.new('L', (W, H))] * 3 + [Image.fromarray(alpha.astype('uint8'))])


# Each game: the set's folder, the folder in GameImages, and what draws its pictures
def guitar_hero_1(a):
    wall = lambda: a.wall('brick01', brightness=.5)
    poster = lambda name, x=.5, turn=-3: a.put(wall(), name, 640, W * x, 320, turn)
    return dict(
        loading=[poster(n) for n in ('eng_loading', 'career_diff', 'difficulty', 'venue', 'data_settings', 'mediaposter', 'career')],
        menu=poster('career_diff', .74),
        career=[a.fill(n, (.08, y, .92, y + .48)) for n in ('map1', 'map2', 'map3') for y in (.05 if n != 'map3' else .25, .47)]
            + [poster('career'), poster('mediaposter')],
        pause=lambda p: a.put(p, 'venue', 540, 960, 420, -4),
        results=a.put(a.put(wall(), 'eng_newspaper', 640, 250, 370, 4), 'difficulty', 560, 1040, 370, -4))


def guitar_hero_2(a):
    wall = lambda: a.wall('brick_dark')
    poster = lambda name, x=.5, turn=-3: a.put(wall(), name, 640, W * x, 320, turn)
    places = zip(('ng_map1', 'ng_map1', 'ng_map2', 'ng_map2', 'ng_map3', 'ng_map3', 'map4', 'map5'),
                 (.05, .45) * 3 + (.2, .4),
                 ('battle', 'small1', 'small2', 'bigclub', 'theater', 'fest', 'arena', 'stonehenge'))
    return dict(
        loading=[poster(n) for n in ('loading', 'career_diff', 'multiplayer', 'paul', 'options', 'audiovideo', 'venue',
                                     'controller', 'difficulty_multi', 'part_kimura')],
        menu=poster('career_diff', .72),
        career=[a.put(a.fill(m, (.08, y, .92, y + .5)), 'venue_' + v, 520, W * .5, 380) for m, y, v in places]
            + [poster('bonusvideos'), poster('multiplayer')],
        pause=lambda p: a.put(p, 'career', 560, 960, 420, -4),
        results=a.put(a.put(wall(), 'ng_newspaper', 640, 250, 370, 4), 'multiplayer', 560, 1040, 370, -4))


def guitar_hero_3(a):
    poster = lambda name: a.put(a.full('menu_venue_bg', .8), name, 700, W * .5, 350, -3)
    return dict(
        loading=[a.full(n) for n in ('loading_flying', 'controller_2p_bg', '2p_instrument_bg', 'mode_2p_bg', 'menu_main_bg',
                                     'battle_help_boss_bg_morello', 'battle_help_boss_bg_satan', 'battle_help_boss_bg_slash')]
            + [poster('menu_venue_poster_' + n) for n in ('backyard', 'desert', 'hell', 'megadome', 'moose', 'odeon', 'prison',
                                                          'videoshoot')],
        menu=a.put(a.full('menu_main_bg', 1.3), 'toprockers_poster', 640, W * .76, 340, -4),
        career=[poster('menu_venue_poster_' + n) for n in ('backyard', 'moose', 'videoshoot', 'odeon', 'prison', 'desert',
                                                           'megadome', 'hell')]
            + [poster('practice_poster_3'), a.full('controller_2p_bg')],
        pause=lambda p: a.put(p, 'menu_pause_bunny', 620, 960, 420),
        results=a.full('controller_2p_bg'))


def aerosmith(a):
    poster = lambda name: a.put(a.full('menu_venue_bg', .8), name, 700, W * .5, 350, -3)
    return dict(
        loading=[a.full(n) for n in ('loading_flying', 'controller_2p_bg', 'battle_help_boss_bg_jperry',
                                     'boot_copyright_bg_(no_type)', 'autosave_poster')]
            + [poster('menu_venue_poster_' + n) for n in ('highschool', 'max', 'fenway', 'moscow', 'halftime', 'hallfame')],
        menu=a.put(a.full('menu_main_bg'), 'menu_main_illustrations', 720, W * .76, 360),
        career=[poster('menu_venue_poster_' + n) for n in ('highschool', 'max', 'fenway', 'moscow', 'halftime', 'hallfame')]
            + [poster('toprockers_poster'), a.full('controller_2p_bg')],
        pause=lambda p: a.put(p, 'menu_pause_bunny', 620, 960, 420),
        results=a.full('controller_2p_bg'))


def world_tour(a):
    poster = lambda name: a.put(a.full('menu_venue_bg', .8), name + '_poster', 680, W * .5, 350, -3)
    career = ['frat', 'goth', 'bone', 'hongkong', 'amobea', 'tool', 'bayou', 'aircraft', 'statefair', 'hob', 'tiki', 'castle',
              'studio_01', 'sf_ballpark', 'voltage', 'ozzfest', 'times', 'wow']
    return dict(
        loading=[a.full(n) for n in ('loading_flipbook', 'boot_copyright_bg_1', 'toprockers_tattoo', 'menu_bg_1',
                                     'battle_help_boss_bg_nugent', 'battle_help_boss_bg_zakk')]
            + [a.fill(n, (0, .1, 1, .8)) for n in ('magazine_cover_hongkong', 'magazine_cover_newyork')]
            + [poster(n) for n in ('bayou', 'tiki', 'hob', 'times', 'castle', 'voltage')],
        menu=a.put(a.full('pic1', 1.4), 'tool_poster', 600, W * .76, 340, -4),
        career=[poster(n) for n in career],
        pause=lambda p: a.put(p, 'resume_dude', 560, 960, 430),
        results=a.full('toprockers_tattoo'))


def metallica(a):
    # The flames run off the right side
    skull = lambda: a.put(a.full('stone_bg002', .75), 'burning_skull', 700, W - 350, 350)
    return dict(
        loading=[a.full(n) for n in ('loading_flipbook', 'boot_copyright_bg_1', 'stone_intro',
                                     'toprockers_polaroid_bkgd')]
            + [a.fill('venue_' + n) for n in ('forum', 'tushino', 'mop', 'justice', 'meadowlands', 'donnington', 'icecave', 'stone')]
            + [skull()],
        menu=skull(),
        career=[a.fill('venue_' + n) for n in ('forum', 'tushino', 'tushino', 'mop', 'justice', 'meadowlands', 'donnington',
                                               'icecave', 'stone')],
        pause=lambda p: a.put(p, 'resume_dude', 560, 960, 430),
        results=a.full('toprockers_polaroid_bkgd', .85))


def smash_hits(a):
    rays = lambda: a.full('main_menu_bg_h_1')
    venue = lambda name: a.put(rays(), 'venue_' + name, 900, W * .5, 340)
    career = ('amazon', 'canyon', 'icecap', 'london', 'sphinx', 'greatwall', 'atlantis', 'quebec')
    objects = lambda: a.put(rays(), 'object_bg', W, W * .5, 340)
    return dict(
        loading=[a.full('loading_gh'), a.full('boot_copyright_bg_1'), objects()] + [venue(n) for n in career],
        menu=a.put(rays(), 'object_right', 700, W * .76, 350),
        career=[venue(n) for n in career] + [objects()],
        pause=lambda p: a.put(p, 'wings_yourock', 620, 960, 420),
        results=objects())


def van_halen(a):
    stripes = lambda: a.full('pic1')
    venues = ('frankenstrat', 'lablockparty', 'starwood', 'rome', 's_stage', 'berlin', 'drumkit', 'london')
    return dict(
        loading=[a.full(n) for n in ('loading_flipbook', 'boot_copyright_bg_1', 'pic1', 'main_menu_bg')]
            + [a.fill('venue_' + n, (0, .15, 1, .75)) for n in venues],
        menu=a.put(stripes(), 'letter_strip', 640, W * .76, 350),
        career=[a.fill('venue_' + n, (0, .15, 1, .75)) for n in ('s_stage',) + venues[1:] + ('frankenstrat', 'starwood')],
        pause=lambda p: a.put(p, 'pause_left', 600, 960, 420),
        results=a.put(a.put(stripes(), 'letter_strip', 560, 1050, 380), 'pause_left', 600, 230, 380))


def guitar_hero_5(a):
    career = ('subway', 'boson', 'sideshow', 'angels', 'oconnell', 'aqueduct', 'guitarhenge', 'neon', 'electrichonkey',
              'calavera', 'cairo', 'goldengate', 'fjord', 'hypersphere')
    stone = a.full('bkgd_stone', 1.5)
    results = a.full('song_summary_bg', 1.6)
    results.alpha_composite(a.load('gig_summary_bg').resize((W, H), Image.LANCZOS))

    def pause(_):  # Its own picture has the darkening
        picture = Image.new('RGBA', (W, H))
        picture.alpha_composite(a.load('menu_pause_bg').resize((W, H), Image.LANCZOS))
        return picture
    return dict(
        loading=[a.full('venue_load_' + n) for n in career + ('wormhole',)] + [a.full('generic_load')],
        menu=a.put(stone, 'dragon2', 760, W - 360, 350),
        career=[a.full('venue_load_' + n) for n in career],
        pause=pause,
        results=results)


def warriors_of_rock(a):
    illustration = lambda name: a.full('gigselect_illo_' + name)
    return dict(
        loading=[a.full(n) for n in ('boot_legal', 'careermap_bg', 'cheats_poster_bg', 'pic1')]
            + [illustration(n) for n in ('johnny_2', 'nikkitesla_2', 'judy_2', 'newmale_2', 'pandora_2', 'lars_2', 'casey_2',
                                         'axel_2', 'final', 'demigod')]
            + [a.full('venue_gh6_' + n) for n in ('barbarian_stage', 'cbgb', 'dark_forest', 'demon_club', 'egypt', 'mansion',
                                                  'medieval_stage', 'rooftop')],
        menu=illustration('final_2'),
        career=[illustration(n) for n in ('johnny', 'nikkitesla', 'judy', 'newmale', 'guitar', 'pandora', 'lars', 'casey', 'axel',
                                          'final', 'demigod')] + [a.full('careermap_bg')],
        pause=lambda p: a.put(p, 'demigod_illo', 620, 980, 430),
        results=a.full('cheats_poster_bg'))


def rock_band_1(a):
    return dict(
        loading=[a.full(n) for n in ('pic_amsterdam1', 'pic_berlin2', 'pic_boston2', 'pic_chicago02_full', 'pic_la1', 'pic_la4',
                                     'pic_london4', 'pic_nyc2', 'pic_plane_sunset05', 'pic_reykjavik3', 'pic_sanfran2',
                                     'pic_seattle1', 'pic_snowyroad', 'pic_stockholm1', 'pic_train_tracks', 'ls_wall_berlin01',
                                     'unlock_van', 'unlock_bus', 'unlock_plane')],
        background=a.full('pic1'),
        menu=a.full('pic_train_tracks'),
        career=[a.full(n) for n in ('unlock_van', 'pic_la1', 'pic_boston2', 'pic_seattle1', 'pic_chicago02_full', 'pic_nyc2',
                                    'unlock_bus', 'pic_sanfran2', 'unlock_plane', 'pic_plane_sunset05', 'ls_wall_berlin01')],
        pause=lambda p: a.put(p, 'rock_topus', 620, 960, 420),
        results=a.full('loading_5', 1.6))


def rock_band_2(a):
    return dict(
        loading=[a.full(n) for n in ('rb2_rm_airplane_won', 'rb2_rm_bus', 'rb2_rm_endless_setlist', 'rb2_rm_roadies',
                                     'rb2_rm_security', 'rb2_rm_soundguy', 'rb2_manager', 'rb2_hot_topic', 'tattoo_shop', 'train',
                                     'first_venue', 'loading_5b', 'border_cross_rock', 'arrest_backdrop', 'rs01',
                                     'jean_jacket')],
        menu=a.full('loading_5b'),
        career=[a.full(n) for n in ('bar', 'first_venue', 'rb2_rm_bus', 'tattoo_shop', 'train', 'rb2_rm_roadies',
                                    'rb2_rm_soundguy', 'rb2_rm_security', 'rb2_hot_topic', 'rb2_manager', 'border_cross_rock',
                                    'rb2_rm_airplane_won', 'rs01', 'rb2_rm_endless_setlist')],
        pause=lambda p: a.put(p, 'octorod', 760, 960, 420),
        results=a.full('tour_am_video3_keep'))


def rock_band_3(a):
    maps = ('local1', 'local2', 'regional1', 'regional2', 'continental1', 'continental2', 'continental3', 'global2', 'global3')
    route = lambda name: a.full(f'tour_{name}_keep')
    return dict(
        loading=[a.full('pic1')] + [route(n) for n in maps],
        menu=route('global3'),
        career=[route(n) for n in ('local1', 'local2', 'regional2', 'continental1', 'continental3', 'global2', 'global3')],
        pause=lambda p: a.put(p, 'difficulty_button_devil', 420, 980, 420),
        results=route('continental1'))


def green_day(a):
    photo = lambda name: a.fill(f'memo_{name}_keep')
    return dict(
        loading=[photo(n) for n in ('chapter1', 'chapter5', 'chapter9', 'complete_21guns', 'complete_christiansinferno',
                                    'complete_jesusofsuburbia', 'complete_lastnightonearth', 'complete_letterbomb',
                                    'complete_littlegirl', 'complete_homecoming', 'complete_vivalagloria', 'complete_boulevardof',
                                    'master_21stcenturybreakdown', 'master_boulevardof', 'master_eastjesusnowhere',
                                    'master_murdercity', 'master_seethelight', 'master_knowyourenemy')],
        menu=a.full('blue03_diff_story'),
        career=[photo(n) for n in ('chapter1', 'complete_burnout', 'complete_emeniussleepus', 'chapter5', 'complete_jesusofsuburbia',
                                   'complete_letterbomb', 'complete_boulevardof', 'complete_lastnightonearth', 'complete_21guns',
                                   'master_21guns', 'master_21stcenturybreakdown')],
        pause=lambda p: a.put(p, 'pause_gun', 560, 960, 430),
        results=a.full('skullbackground', 1.4))


def lego(a):
    return dict(
        loading=[a.full(n) for n in ('ui_loading_bg01_nomip', 'ui_loading_bg02_nomip_keep', 'ui_loading_bg03_nomip')]
            + [a.full(f'office_loader_{n}_nomip_keep') for n in ('entourage', 'manager', 'vehicle')]
            + [a.full(f'ui_loadchal_{n}_nomip_keep') for n in ('asteriod', 'castlebattle', 'demolition', 'dinochase', 'farmrain',
                                                              'ghostbusters', 'icebreaker', 'octoattack', 'ufobreakdown')]
            + [a.full(f'ui_loading_vehicle_{n}_nomip_keep') for n in ('boat', 'campervan', 'jet', 'sub', 'tourbus')],
        menu=a.full('ui_loading_bg02_nomip_keep'),
        career=[a.full(n) for n in ('ui_loading_bg03_nomip', 'office_loader_entourage_nomip_keep',
                                    'office_loader_vehicle_nomip_keep', 'ui_loading_bg01_nomip',
                                    'ui_loadchal_dinochase_nomip_keep', 'ui_loadchal_castlebattle_nomip_keep',
                                    'ui_loadchal_asteriod_nomip_keep')],
        pause=lambda p: a.put(p, 'pause_octopus_nomip', 800, 930, 430),
        results=a.full('ui_postperform_bg_nomip'))


GAMES = {
    'Guitar Hero': ('Guitar Hero 1', guitar_hero_1),
    'Guitar Hero 2': ('Guitar Hero 2', guitar_hero_2),
    'Guitar Hero Encore Rocks the 80s': ('Guitar Hero 2', guitar_hero_2),
    'Guitar Hero 3': ('Guitar Hero 3', guitar_hero_3),
    'Guitar Hero Aerosmith': ('Guitar Hero Aerosmith', aerosmith),
    'Guitar Hero 4 World Tour': ('Guitar Hero World Tour', world_tour),
    'Guitar Hero Metallica': ('Guitar Hero Metallica', metallica),
    'Guitar Hero Smash Hits': ('Guitar Hero Smash Hits', smash_hits),
    'Guitar Hero Van Halen': ('Guitar Hero Van Halen', van_halen),
    'Guitar Hero 5': ('Guitar Hero 5', guitar_hero_5),
    'Guitar Hero 6 Warriors of Rock': ('Guitar Hero Warriors of Rock', warriors_of_rock),
    'Rock Band 1': ('Rock Band', rock_band_1),
    'Rock Band 2': ('Rock Band 2', rock_band_2),
    'Rock Band 3': ('Rock Band 3', rock_band_3),
    'Rock Band Green Day': ('Green Day Rock Band', green_day),
    'Rock Band LEGO': ('Lego Rock Band', lego),
}


def make(game, out):
    images, draw = GAMES[game]
    pictures = draw(Art(images))
    folder = out / game

    def save(image, name):
        image.convert('RGB').save(folder / f'{name}.jpg', quality=90)
    for name in ('loading', 'career'):
        shutil.rmtree(folder / name, ignore_errors=True)
        (folder / name).mkdir(parents=True)
        for i, picture in enumerate(pictures[name], 1):
            save(light(picture, career_light) if name == 'career' else picture, f'{name}/{i:02}')
    if 'background' in pictures:
        save(pictures['background'], 'background')
    save(light(pictures['menu'], menu_light), 'menu')
    save(light(pictures['results'], results_light), 'results')
    pictures['pause'](dimmed_right()).save(folder / 'pause.png', optimize=True)
    return f'{game}: {len(pictures["loading"])} loading, {len(pictures["career"])} career'


if __name__ == '__main__':
    out, games = Path(sys.argv[1]), sys.argv[2:] or list(GAMES)
    with ProcessPoolExecutor(6) as pool:
        for line in pool.map(make, games, [out] * len(games)):
            print(line)
