"""Turns the venues of the Guitar Hero and Rock Band games into .yarground files. See docs/converted-venues.md.

  python convert_venues.py export [name ...]   game files -> ports/<name>
  python convert_venues.py build [name ...]    ports/<name> -> Unity scenes -> built/<name>_Band.yarground
  python convert_venues.py all [name ...]      both

Names are those in venues.txt and may have wildcards, such as GH2_* or RB3_The*; without any, all venues are done.
The folders are in venues of the content folder. Needs paths.json next to this file, a filled in copy of paths.example.json.
"""
import base64
import fnmatch
import hashlib
import json
import os
import shutil
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__)).replace('\\', '/')
ROOT = os.path.dirname(os.path.dirname(HERE))
with open(f'{HERE}/paths.json') as f:
    PATHS = json.load(f)
PORTS, CROWDS, BUILT, LOGS = (f'{PATHS["content"]}/venues/{n}' for n in ('ports', 'crowds', 'built', 'logs'))
SCENES = 'Assets/Authoring/Venue/NeversoftPorts'
ROCK_BAND = 'RB2', 'RB3', 'LRB', 'GDRB'
AT_ONCE = 4  # programs that run next to each other
EMPTY = base64.b64decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgYGBgAAAABQABpfZFQAAAAABJRU5ErkJggg==')


def read_venues():
    """Name -> (what the game calls it, venue whose crowd sheet it uses)."""
    with open(f'{HERE}/venues.txt') as f:
        rows = [line.split() for line in f if line.strip() and line[0] != '#']
    return {name: (source, *crowd) for name, source, *crowd in rows}


def run(name, command):
    """Runs a converter, which has to end with the file it was asked for; Blender returns 0 after errors too."""
    result = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, env=ENVIRONMENT)
    log = f'{LOGS}/{name}.log'
    os.makedirs(os.path.dirname(log), exist_ok=True)
    with open(log, 'wb') as f:
        f.write(result.stdout)
    if result.returncode or b'Traceback' in result.stdout:
        raise RuntimeError(f'{name} failed, see {log}')


def blender(name, script, *arguments):
    run(name, [PATHS['blender'], '-b', '--factory-startup', '-P', f'{ROOT}/Tools/{script}', '--', *arguments])


def game_of(name):
    return name.split('_')[0]


def draw_crowd(name):
    """The crowd sheet of a Guitar Hero venue."""
    game, source, sheet = game_of(name), VENUES[name][0], f'{CROWDS}/{name}.png'
    if game == 'GH1':
        blender(f'crowd_{name}', 'harmonix-venues/render_milo_crowd_gh1.py', GAMES[game], sheet)
    elif game == 'GH2':
        blender(f'crowd_{name}', 'harmonix-venues/render_milo_crowd.py', GAMES[game], source, sheet)
    else:
        blender(f'crowd_{name}', 'neversoft-venues/render_crowd.py', GAMES[game], source, sheet, os.path.dirname(GAMES['GH5']))


def draw_rock_band_crowd(sheet):
    game, people = sheet
    blender(f'crowd_{sheet_name(*sheet)}', 'rock-band-venues/crowd_sheet.py', game, people, f'{CROWDS}/{sheet_name(*sheet)}.png')


def sheet_name(game, people):
    return f'{game}-{hashlib.md5(people.encode()).hexdigest()[:8]}'


def export(name):
    game, (source, *crowd), out = game_of(name), VENUES[name], f'{PORTS}/{name}'
    shutil.rmtree(out, ignore_errors=True)
    if game in ROCK_BAND:
        run(name, [sys.executable, f'{ROOT}/Tools/rock-band-venues/export_venue.py', game, source, out])
    else:
        script = {'GH1': 'harmonix-venues/export_milo_gh1.py', 'GH2': 'harmonix-venues/export_milo.py'}.get(game, 'neversoft-venues/export_zone.py')
        blender(name, script, GAMES[game], source, out, f'{CROWDS}/{"empty" if crowd == ["-"] else crowd[0]}.png')


def for_each(work, items):
    """Does the items next to each other; returns those that worked."""
    def attempt(item):
        try:
            work(item)
            print('done', item, flush=True)
            return True
        except Exception as e:
            print('FAILED', item, e, flush=True)
            return False
    with ThreadPoolExecutor(AT_ONCE) as pool:
        return [item for item, worked in zip(items, pool.map(attempt, items)) if worked]


def export_all(names):
    os.makedirs(CROWDS, exist_ok=True)
    with open(f'{CROWDS}/empty.png', 'wb') as f:
        f.write(EMPTY)
    crowds = sorted({VENUES[n][1] for n in names if game_of(n) not in ROCK_BAND} - {'-'})
    for_each(draw_crowd, [c for c in crowds if not os.path.exists(f'{CROWDS}/{c}.png')])
    done = for_each(export, names)

    # A Rock Band venue only names its crowd once it is exported.
    sheets = {}
    for name in done:
        if game_of(name) in ROCK_BAND:
            with open(f'{PORTS}/{name}/venue.json') as f:
                people = sorted(set(json.load(f)['people']))
            if people:
                sheets[name] = game_of(name), ','.join(people)
    live = [name for name in done if game_of(name) == 'RB2' and name in sheets]
    if live and not os.path.exists(f'{CROWDS}/people/people.json'):
        blender('people', 'rock-band-venues/crowd_people.py', f'{CROWDS}/people')
    for name in live:
        shutil.copytree(f'{CROWDS}/people', f'{PORTS}/{name}/crowd', dirs_exist_ok=True)
    for_each(draw_rock_band_crowd, sorted({s for s in sheets.values() if not os.path.exists(f'{CROWDS}/{sheet_name(*s)}.png')}))
    for name, sheet in sheets.items():
        picture = f'{CROWDS}/{sheet_name(*sheet)}.png'
        if os.path.exists(picture):
            shutil.copyfile(picture, f'{PORTS}/{name}/textures/crowd.png')
        else:
            done.remove(name)
    return done


def unity(method, log, *arguments):
    print(f'Unity: {method}, log in {log}', flush=True)
    return subprocess.run([PATHS['unity'], '-batchmode', '-projectPath', ROOT, '-executeMethod', f'YARG.Editor.{method}', '-logFile', log, *arguments]).returncode


def build_all(names):
    """Returns whether every venue was built."""
    if not os.path.exists(f'{ROOT}/Assets/Authoring/Venue/Festival.unity'):
        sys.exit("AXL's Festival venue is not in the project, see docs/converted-venues.md")
    os.makedirs(BUILT, exist_ok=True)
    for name in names:
        shutil.copytree(f'{PORTS}/{name}', f'{ROOT}/{SCENES}/{name}', dirs_exist_ok=True)
        if os.path.exists(f'{BUILT}/{name}_Band.yarground'):
            os.remove(f'{BUILT}/{name}_Band.yarground')
    if unity('NeversoftVenueImporter.Run', f'{BUILT}/import.log', '-venueFolders', ';'.join(f'{SCENES}/{n}' for n in names)):
        sys.exit('The import failed')
    with open(f'{BUILT}/list.txt', 'w') as f:
        f.writelines(f'{SCENES}/{n}/{n}.unity\n' for n in names)
    unity('VenuePilotBuilder.RunAll', f'{BUILT}/build.log', '-pilotList', f'{BUILT}/list.txt', '-pilotOut', BUILT)
    missing = [n for n in names if not os.path.exists(f'{BUILT}/{n}_Band.yarground')]
    print(f'{len(names) - len(missing)} of {len(names)} venues built in {BUILT}', *(f'FAILED {n}' for n in missing), sep='\n')
    return not missing


if __name__ == '__main__':
    if len(sys.argv) < 2 or sys.argv[1] not in ('export', 'build', 'all'):
        sys.exit(__doc__)
    GAMES, VENUES = PATHS['games'], read_venues()
    ENVIRONMENT = {**os.environ, 'PYTHONDONTWRITEBYTECODE': '1', **{f'{game}_DIR': folder for game, folder in GAMES.items()}}
    step, patterns = sys.argv[1], sys.argv[2:] or ['*']
    chosen = [n for n in VENUES if any(fnmatch.fnmatchcase(n, p) for p in patterns)]
    if not chosen:
        sys.exit('No venue in venues.txt has such a name')
    ready = export_all(chosen) if step != 'build' else chosen
    built = build_all(ready) if step != 'export' and ready else True
    if len(ready) < len(chosen) or not built:
        sys.exit(1)
