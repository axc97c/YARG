"""Turns extracted characters and instruments of the Guitar Hero and Rock Band games into .yargchar and .yarginst files.
See docs/converted-characters.md.

  python convert_characters.py [name ...]   -> characters and instruments in the content folder

Names are those in characters.txt and may have wildcards, such as GH3_* or GHA_aero*; without any, everything is done.
The instruments of the chosen characters come along. Needs Tools/venues/paths.json, see docs/converted-venues.md.
"""
import fnmatch
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__)).replace('\\', '/')
ROOT = os.path.dirname(os.path.dirname(HERE))
with open(f'{ROOT}/Tools/venues/paths.json') as f:
    PATHS = json.load(f)
CONTENT = PATHS['content']
OUT = f'{CONTENT}/characters'
MODELS = [f'{OUT}/{folder}' for folder in ('NeversoftCharacters/glb-warriors-of-rock', 'NeversoftCharacters/glb', 'HarmonixCharacters/glb-rock-band', 'HarmonixCharacters/instruments-rock-band',
                                                     'HarmonixCharacters/glb', 'HarmonixCharacters/glb/instruments')]


def read_list():
    """Model -> the fields that the importer wants after the path."""
    models, game = {}, None
    with open(f'{HERE}/characters.txt', encoding='utf-8') as f:
        for line in f:
            if line.startswith('['):
                game = line.strip(' []\n')
            elif line.strip() and line[0] != '#':
                name, title, kind, *rest = (field.strip() for field in line.split(';'))
                band, roles, instruments = (rest + [''] * 3)[:3]
                models[name] = [title, kind, game, band, roles, instruments]
    return models


def instruments_of(fields):
    return [i.split('=')[1] for i in fields[5].split(',') if i]


def choose(models, patterns):
    """The models with such names, or all of them, along with the instruments they play."""
    chosen = {n for n in models if any(fnmatch.fnmatchcase(n, p) for p in patterns or ['*'])}
    chosen |= {i for n in chosen for i in instruments_of(models[n])}
    return {n: fields for n, fields in models.items() if n in chosen}


def path_of(model):
    return next((p for p in (f'{folder}/{model}.glb' for folder in MODELS) if os.path.exists(p)), None)


def package(name, fields):
    return f'{CONTENT}/instruments/{name}.yarginst' if fields[1] in ('Guitar', 'Bass') else f'{OUT}/{name}.yargchar'


if __name__ == '__main__':
    if sys.argv[1:2] in (['-h'], ['--help']):
        sys.exit(__doc__)
    models = read_list()
    chosen = set(choose(models, sys.argv[1:]))
    missing = [n for n in models if n in chosen and not path_of(n)]
    if missing or not chosen:
        sys.exit(f'No model of {", ".join(missing)}' if missing else 'Nothing in characters.txt has such a name')
    for folder in OUT, f'{CONTENT}/instruments':
        os.makedirs(folder, exist_ok=True)
    with open(f'{OUT}/list.txt', 'w', encoding='utf-8') as f:
        for name, (*fields, instruments) in models.items():
            if name in chosen:
                own = ','.join(f'{i}.yarginst' for i in instruments.split(',') if i)
                f.write('; '.join([path_of(name), *fields, own]) + '\n')
    done = {n for n in chosen if os.path.exists(package(n, models[n]))}
    for name in done:
        os.remove(package(name, models[name]))
    print(f'{len(chosen)} models to do, log in {OUT}/import.log', flush=True)
    subprocess.run([PATHS['unity'], '-batchmode', '-projectPath', ROOT, '-buildTarget', 'Win', '-executeMethod', 'YARG.Editor.GuitarHeroModelImporter.Run',
                    '-models', f'{OUT}/list.txt', '-modelsOut', CONTENT, '-logFile', f'{OUT}/import.log'])
    failed = [n for n in models if n in chosen and not os.path.exists(package(n, models[n]))]
    print(f'{len(chosen) - len(failed)} of {len(chosen)} done', *(f'FAILED {n}' for n in failed), sep='\n')
    sys.exit(bool(failed))
