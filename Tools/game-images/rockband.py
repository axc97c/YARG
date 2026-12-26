"""Extracts the interface images of the PS3 Rock Band games as PNG files.

  python -I rockband.py <game> [output folder]     game: a key of GAMES below

Images are loose files (.png_ps3, .bmp_ps3) in the ARK archives, and Tex objects in milo scenes. Sorting is by the
scene's path and by the name that the makers gave the image. Readers: harmonix_ark.py and harmonix_tex.py.
"""
import glob
import hashlib
import os
import re
import site
import sys

sys.dont_write_bytecode = True
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path += [HERE, site.getusersitepackages()]
from PIL import Image

from harmonix_ark import Ark, inflate_milo
from harmonix_tex import decode_file, textures
from sorting import OUT, Output

DISC = 'E:/Temp/{}/PS3_GAME'
GAMES = {
    'Rock Band': DISC.format('Rock Band BLUS30050'),
    'Rock Band 2': DISC.format('Rock Band 2 BLES00385'),
    'Rock Band 3': DISC.format('Rock Band 3 BLUS30463'),
    'Lego Rock Band': DISC.format('Lego Rock Band BLES00636'),
    'Green Day Rock Band': DISC.format('Green Day Rock Band BLUS30350'),
}

# Surfaces of 3D models: relief, shine and mask maps, and the instruments shown behind the loading tips.
SKIP = re.compile(r'_(norm|normal|spec|disp|lum|nrm|bump|diffmask)(_?\w?\d*)?$|_norm_|_spec_|/tips/(bass|drum|guitar|mic)\d'
                  r'|template_drummer|practice_luddrums|/test/|_shadow$|_silver$|/movie_\d'
                  r'|_bob(_top|_bottom)?$|_colours(_alpha|_dark)?$|/roctopus_diffuse', re.I)
# In these folders only pictures of their own are of interest: those with a telling name, and those chosen by eye.
MODELS = re.compile(r'^(fusion/)?(world|char|cutscenes)/|tutorial_background|practice_space|/shop/space|drum_trainer_space'
                    r'|^ui/stores/store/')
PICTURES = re.compile(r'poster|flyer|flier|billboard|banner|marquee|mural|graff?iti|graphitti|album|magazine|newspaper|postcard'
                      r'|painting|backdrop|logo|portrait|sticker|_matte|wall_photo|vcr_tape|advert|tattoo_|videoleader|/sign_'
                      r'|_keep$|[a-z]_nomip$|_graf$| graf', re.I)
CHOSEN = re.compile(r"""/(
    # Rock Band 1 to 3
    ad_(drink|noodles|watch|banda).* | al'?italia_menu | alitalia_menu | background_(photo|rider|[abc])\w* | band_?ad_\w+ | bandlist2 | barbackground
    | beersigns | big_sign_drugs | bigben | bigclub_\w*solarsystem | bricks_alice\d+ | bullseye_sign2? | bus_schedule
    | cardboardsign | caution | clown | coat_of_arms | crest | crud_gas_sign | dart_?board | drink_umbrella | dub_sky | eyeball
    | exterior_sign | flag_(projector|usa|new2?) | garage_?sign(01)? | gas_sign | gasolina(_mast)? | harp_sign | hotel_sign
    | hypnosis_spiral | indiandesign2?_emissive | knife_thrower | landscape | lion_(guard|king) | lostheadline | menu
    | monkey_nest\d+ | neonsign_\w+ | night_city | no_finer_diner | no_parking | nowreakage | paper_(gossip|headline|riot)
    | parking_sign | parliment | photo_0\d | pictures_\w+ | pizzaboxexterior | projection_\w+ | pub_sign | raf | rb1_wall_art
    | record_(covers|neon) | reggae_tent | reporter\w*screen_01 | roadsign_\d+ | rocketship | salon_pictures | searchcalledoff
    | setlist | side_brand_pane | signs_\w+ | skate0\d | skies | skyline | smc4_(flags|lamp|license_plate|mexico_flag|neon_metal|sign02|tile_skull)
    | stage_door | star | storyboard | subway_(sign|entrance_sign) | sunset | swayze | tag_art\d | target | tarpsign_01 | tiger_tattoo_sign
    | topscoreres | transit_sign | wallart_ornate | wallsrainbow | xray
    # Green Day
    | barsign | dookie_bombs_diff | ludwig_bass\d_diff | vivalajunkyard\w*
    # Lego
    | 7470stk01 | arcadecabinetdecal\w* | asteroid_impact | (blue|green|red|yellow)\ team\ car | blueprint | castle_matt_a | castlegdn_\w*castle
    | city_map | contract\w* | emeraldnight | garage_image | general_decals | hawk\ tires | hub_(city_map|djgraphitie|grap\w+|heliphew|helisign
    | minibussign|o2|office\w*advert|officeearth|picture|postgrafitie|rocitfule|sign\w+|watersign) | info_sign | jacks_mega_amp | lego_decals
    | legorock\w*phonebook | managers_badge | moon | moon_(americanflag|earth_d|planet\d) | new_rockcity_map | newdrac\w+ | no-octopus1 | no_busking
    | oval_track_graphics | pirate_(bay1|flag\d|\w*window2) | pirateship_jollyroger\d+ | pirateship_sunset\d+ | queen | ramp_advert\w* | rockcity_central
    | rolling_\w*elvis | screen | securit-rex_sign | shop_sign | sign(demo|under)\w+ | skyface | stadium_(screen_c|setlist) | thegang | train_information
    | trainstation_nobusking | troll_war_skullflag | ufo_monthly | videoscreen | zkate | zoo_(giftshop|lizard)sign
    )$""", re.I | re.X)

# The first pattern that is found in "<folder of the scene>/<scene>/<image>" wins.
CATEGORIES = [
    ('Console menu', r'^console/'),
    ('Achievements and rewards', r'rewards_images'),
    ('Band logos', r'bandlogo_|/band_logos/'),
    ('Album covers', r'^songs/|album_?covers|generic_album|/album_art|blank_album|^world/.*_keep$'),
    ('Characters', r'char/prefab|/closet/'),
    ('Posters and signs', r'^(fusion/)?(world|char|cutscenes)/|poster|practice_space|^ui/stores/store/|/shop/space'),
    ('Art maker', r'patchcreator|art_maker'),
    ('Fonts', r'/fonts/(?!.*icons)|font_library|chalet|avant|courier|/arial|fakir|cinnamonroll|bodoni|baroque|batterypark|helvetica'
              r'|pentatonic|bipolar|serif_gothic|/vhs$|agenda-semi'),
    ('Loading screens', r'/loading|loadchal|welcomescreen|load_screens|loading_screens|loadscreen|language_loading'),
    ('Pause', r'pause'),
    ('Story photos', r'/story/'),
    ('Achievements and rewards', r'accomplishment|trophy'),
    ('Tour and career', r'/tour|/office|/hub/|unlocked_venues|venue_screenshots|specialgigs|selvenue|new_vehicles|vehicle|town_venue'),
    ('Track and HUD', r'^track/|/track/|overshell|/hud'),
    ('Title screens and logos', r'splash|/startup|attract|logo|credits'),
    ('Results', r'endgame|/win/|/lose'),
    ('Tutorials', r'tutorial|trainer|practice|standardhelp|/hints'),
    ('Characters', r'character_creator|/shop|closet|/customize|/band/'),
    ('Calibration', r'calibrat'),
    ('Song select and store', r'song_select|/stores?/|/store|quickplay|setlist'),
    ('Online and multiplayer', r'matchmaking|leaderboard|botb|chat|/net'),
    ('Menus', r''),
]


def categorize(path):
    return next(name for name, pattern in CATEGORIES if re.search(pattern, path))


def wanted(path):
    if SKIP.search(path):
        return False
    name = '/' + path.split('/')[-1]
    return bool(not MODELS.search(path + '/') or 'prefab/images' in path or PICTURES.search(name) or CHOSEN.search(name))


def main(game, out=None):
    disc, output = GAMES[game], Output(out or OUT, game)
    for path in sorted(glob.glob(f'{disc}/*.PNG')):
        output.save('console/' + os.path.basename(path), Image.open(path).convert('RGBA'), 'disc', 'Console menu')
    ark, done = Ark(glob.glob(f'{disc}/USRDIR/gen/main*.hdr')[0]), set()

    def add(path, source, data, load):
        """Without images of a single colour, and without decoding the same bytes twice."""
        digest = hashlib.md5(data).digest()
        if digest in done:
            output.duplicates += 1
            return
        done.add(digest)
        try:
            image = load()
        except Exception as error:
            output.fail(path, source, error)
            return
        if max(image.size) > 8 and any(low != high for low, high in image.getextrema()):
            output.save(path, image, source, categorize(path))

    # Loose files first: they have the best names.
    for path in sorted(ark.files, key=lambda p: (p.endswith('milo_ps3'), p)):
        clean = path.replace('../../system/run/', '').replace('/gen/', '/').lower()
        if re.search(r'\.(png|bmp)(_ps3)?$', clean):
            name = re.sub(r'\.(png|bmp)(_ps3)?$', '', clean)
            if wanted(name):
                data = ark.read(path)
                add(name, path, data, lambda: decode_file(data))
        elif clean.endswith('.milo_ps3'):
            scene = clean[:-9]
            if re.match(r'songs/', scene) or SKIP.search(scene):
                continue
            try:
                found = list(textures(inflate_milo(ark.read(path))))
            except Exception as error:
                output.fail(scene, path, error)
                continue
            for name, load, info in found:
                name = re.sub(r'\.\w+$', '', re.split(r'[\\/]', name)[-1].lower())
                if not name:  # sides of cube maps, and leftovers in memory that the game draws over
                    continue
                if not wanted(f'{scene}/{name}'):
                    continue
                add(f'{scene}/{name}', path, load.__defaults__[-1], load)
    output.finish()


if __name__ == '__main__':
    main(*sys.argv[1:])
