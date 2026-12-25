"""Takes the characters and instruments of characters.txt out of the games, as .glb files for convert_characters.py.
See docs/converted-characters.md.

  python extract_characters.py [name ...]   -> _venues/NeversoftCharacters and _venues/HarmonixCharacters

Names may have wildcards, such as GH5_*. Models that are already there are left alone. Needs Python with numpy, and
Tools/venues/paths.json, see docs/converted-venues.md.
"""
import json
import os
import subprocess
import sys

from convert_characters import MODELS, ROOT, choose, path_of, read_list

WARRIORS, NEVERSOFT, ROCK_BAND, INSTRUMENTS, HARMONIX, _ = MODELS
EXTRACT = f'{ROOT}/Tools/neversoft-characters/extract_models.py'
# Characters that the games call differently
NAMES = {'GHM_lars': 'LarsUlrich', 'GHM_lars_umlaut': 'Lars', 'GHVH_eddie': 'Eddie_Van_Halen', 'GHVH_wolf': 'Wolf_Van_Halen',
         'GHVH_alex': 'Alex_Van_Halen', 'GHVH_dlr': 'David_Lee_Roth',
         'WT_aaron_steele': 'Aaron Steele'}


def neversoft(names, zones, out):
    """World Tour to Warriors of Rock put a character together from parts; an instrument is one of its owner's."""
    sys.path.insert(0, os.path.dirname(EXTRACT))
    from extract_models import Characters, Exporter, Game
    game = Game(os.path.abspath(f'{zones}/../../..'))
    characters = Characters(game)
    for name in names:
        owner, _, group = name.rpartition('_')
        if group not in ('guitar', 'bass'):
            owner, group = name, 'body'
        own = NAMES.get(owner, owner.partition('_')[2])
        key = next(k for k in (own, f'GH_Rocker_{own}') if characters.key(k) and characters.parts(k, group))
        exporter = Exporter(game)
        exporter.add_character(characters, key, group)
        exporter.glb.save(f'{out}/{name}.glb')
        print(name, flush=True)


def main(patterns):
    models = choose(read_list(), patterns)
    with open(f'{ROOT}/Tools/venues/paths.json') as f:
        folders = json.load(f)['games']
    for folder in MODELS:
        os.makedirs(folder, exist_ok=True)
    games = {}
    for name in models:
        if not path_of(name):
            games.setdefault(name.split('_')[0], []).append(name)
    for game, names in games.items():
        bare = [n.partition('_')[2] for n in names]
        if game in ('GH1', 'GH2'):
            subprocess.run([sys.executable, f'{ROOT}/Tools/harmonix-venues/extract_milo_models.py', folders[game], 'export', HARMONIX, *bare], check=True)
        elif game in ('GH3', 'GHA'):
            for name, own in zip(names, bare):
                subprocess.run([sys.executable, EXTRACT, os.path.dirname(folders[game]), 'export', own, f'{NEVERSOFT}/{name}.glb'], check=True)
        elif game in ('RB1', 'RB2', 'RB3', 'LRB', 'GDRB'):
            export = [sys.executable, f'{ROOT}/Tools/rock-band-venues/export_character.py', game]
            loose = [n for n in names if models[n][1] in ('Guitar', 'Bass')]
            if loose:  # one of each shape, so all of them at once
                subprocess.run([*export, 'instruments', INSTRUMENTS], check=True)
            for name, own in zip(names, bare):
                if name not in loose:
                    subprocess.run([*export, 'character', own, HARMONIX if game in ('RB3', 'GDRB') else ROCK_BAND], check=True)
        else:
            neversoft(names, folders['GHWT' if game == 'WT' else game], WARRIORS if game == 'WOR' else NEVERSOFT)
    missing = [n for n in models if not path_of(n)]
    print(f'{len(models) - len(missing)} of {len(models)} there', *(f'MISSING {n}' for n in missing), sep='\n')
    return bool(missing)


if __name__ == '__main__':
    sys.exit(__doc__ if sys.argv[1:2] in (['-h'], ['--help']) else main(sys.argv[1:]))
