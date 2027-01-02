"""Checks achievements.json, its icons and the installed song library: can every step be reached with these songs?

    py Tools/achievements/check.py           check everything, in about a minute
    py Tools/achievements/check.py --copy    check, and if all is well copy the file to the song folder, where the game reads it
    py Tools/achievements/check.py --quick   only the file and the icons, without looking at the songs

The exit code is 0 when all is well and 1 when there are errors. The file is checked again by the game itself, which shows
its messages on the achievements page.
"""
import collections, datetime, glob, json, os, re, shutil, struct, sys, unicodedata
from concurrent.futures import ProcessPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
RULES = os.path.join(HERE, '..', '..', 'Assets', 'Script', 'Achievements', 'Rules')
SONGS = r'Z:\Games\RockHero\Songs'
DATA = r'D:\Projects\RockHero\Data'
OFFICIAL = '1 Official'
CONFIG = os.path.join(HERE, 'achievements.json')
LIVE = os.path.join(DATA, 'achievements')

sys.dont_write_bytecode = True
sys.path.insert(0, r'D:\Projects\RockHero\Tools\CopiedDifficulties')
import copied_difficulties as cd

# The songs in the main tiers of each career, as in docs/achievements.md.
CAREER_SONGS = {
    'Guitar Hero': 30, 'Guitar Hero 2': 48, 'Guitar Hero Encore Rocks the 80s': 30, 'Guitar Hero 3': 42, 'Guitar Hero Aerosmith': 31,
    'Guitar Hero 4 World Tour': 63, 'Guitar Hero Metallica': 49, 'Guitar Hero Smash Hits': 48, 'Guitar Hero Van Halen': 47,
    'Guitar Hero 5': 85, 'Band Hero': 65, 'Guitar Hero 6 Warriors of Rock': 96, 'Guitar Hero 7 Live': 42, 'Guitar Hero On Tour': 25,
    'Guitar Hero On Tour - Decades': 25, 'Guitar Hero On Tour - Modern Hits': 28, 'Rock Band 1': 45, 'Rock Band 2': 84,
    'Rock Band ACDC Live Track Pack': 18, 'Rock Band The Beatles': 44, 'Rock Band LEGO': 45, 'Rock Band Green Day': 44,
    'Rock Band 3': 83, 'Rock Band Blitz': 25, 'Rock Band 4': 65, 'Fortnite Festival': 176,
    'Stage Tour': 95, 'Rock Hero Grunge': 70, 'Rock Hero Thrash': 80,
    'Rock Hero Nu Metal': 71, 'Rock Hero Desert': 80, 'Rock Hero Britrock': 78, 'Rock Hero Hair Metal': 79,
    'Rock Hero Classic Rock': 82, 'Rock Hero Pop Punk': 79,
    'Rock Hero Metalcore': 80,
    'Rock Hero Prog': 81}

# Our own sets take their songs from the whole library, by paths in the Songs folder
OWN_SETS = {}
for path in glob.glob(os.path.join(DATA, 'sets', '*', 'career.json')):
    with open(path, encoding='utf-8-sig') as file:
        career = json.load(file)
    if career.get('ownSet'):
        OWN_SETS[os.path.basename(os.path.dirname(path))] = career['tiers']
OWN_SONGS = {song['file'].lower() for tiers in OWN_SETS.values() for tier in tiers for song in tier['songs']}

errors, warnings = [], []


# ---------------------------------------------------------------- the file
def rule_fields():
    """The fields a rule can have, the counts and the stats, read from the game's code so this never falls behind."""
    read = lambda name: open(os.path.join(RULES, name), encoding='utf-8-sig').read()
    camel = lambda name: name[0].lower() + name[1:]
    code = read('AchievementDefinitions.cs')
    rule = code[code.index('class AchievementRule'):code.index('class AchievementStep')]
    fields = {camel(name) for name in re.findall(r'^        public [\w<>?, ]+?\s+(\w+);', rule, re.M)}
    counts = re.sub(r'//.*', '', re.search(r'enum AchievementCount\s*\{(.*?)\n    \}', code, re.S)[1])
    stats = set(re.findall(r'\["(\w+)"\] = play', read('AchievementPlay.cs')))
    instruments = set(re.findall(r'\["(\w+)"\] = instrument', code))
    return fields, {camel(name) for name in re.findall(r'\w+', counts)}, stats, instruments


def steps_of(achievement):
    """The rule of each step: what the steps share plus their own fields, as the game reads it."""
    shared = {k: v for k, v in achievement.items() if k not in INFO and k != 'steps'}
    for step in achievement.get('steps', [{}]):
        yield step.get('text', achievement.get('text')), {k: v for k, v in {**shared, **step}.items() if k != 'text' and v is not None}


INFO = 'id', 'name', 'text', 'hint', 'group', 'level', 'icon'


def check_file(data):
    fields, counts, stats, instruments = rule_fields()
    groups = {group['name']: group for group in data['groups']}
    ids, icons = collections.Counter(), collections.Counter()
    for item in data['achievements']:
        where = item.get('id', '?')
        ids[where] += 1
        icons[item.get('icon')] += 1
        for field in ('id', 'name', 'text', 'group', 'level', 'icon') + (('hint',) if groups.get(item.get('group'), {}).get('secret') else ()):
            if not item.get(field):
                errors.append(f'{where}: "{field}" is missing')
        if not re.fullmatch(r'[a-z0-9]+(-[a-z0-9]+)*', where):
            errors.append(f'{where}: ids are lower case words with "-" between them')
        if item.get('group') not in groups:
            errors.append(f'{where}: the group "{item.get("group")}" is not in the list')
        if item.get('level') not in ('Early', 'Steady', 'Tough'):
            errors.append(f'{where}: the level is Early, Steady or Tough')
        if not os.path.exists(os.path.join(LIVE, 'icons', item.get('icon') or '?')):
            errors.append(f'{where}: there is no icon "{item.get("icon")}" in {LIVE}\\icons')
        if len({text for text, _ in steps_of(item)}) < len(item.get('steps', [1])):
            errors.append(f'{where}: two steps have the same text')
        for text, rule in steps_of(item):
            for field in set(rule) - fields:
                errors.append(f'{where}: "{field}" is not a known field')
            if rule.get('count') not in counts:
                errors.append(f'{where}: "{rule.get("count")}" is not a known count')
            for stat in {rule.get('stat'), *rule.get('min', {}), *rule.get('max', {})} - stats - {None}:
                errors.append(f'{where}: "{stat}" is not a known stat')
            for name in set(rule.get('instruments', [])) - instruments:
                errors.append(f'{where}: "{name}" is not a known instrument')
            if (rule.get('target') is None) != (rule.get('count') in ('careerSongs', 'tierSongs')):
                errors.append(f'{where}: only careerSongs and tierSongs have no "target"')
    errors.extend(f'{id}: there are {n} with this id' for id, n in ids.items() if n > 1)
    errors.extend(f'{icon}: {n} achievements share this icon' for icon, n in icons.items() if icon and n > 1)
    steps = sum(len(item.get('steps', [1])) for item in data['achievements'])
    print(f'File: {len(data["achievements"])} achievements with {steps} steps')
    count = collections.Counter(item.get('group') for item in data['achievements'])
    print('  ' + ', '.join(f'{name} {count[name]}' for name in groups))


# ---------------------------------------------------------------- the songs
def normalize(name):
    """The same as NameMatcher.cs."""
    text = re.sub(r' \((WaveGroup|Steve Ouimette)\)$', '', name.strip(), flags=re.I).replace('&', ' and ')
    out = ''
    for c in unicodedata.normalize('NFD', text):
        if c.isalnum():
            out += c.lower()
        elif unicodedata.category(c) != 'Mn' and c not in "'’." and out and out[-1] != ' ':
            out += ' '
    out = out.strip()
    return out.removeprefix('the ') if out else name.strip()


RATINGS = {'guitar': ('diff_guitar',), 'bass': ('diff_bass',), 'drums': ('diff_drums', 'diff_drums_real'), 'keys': ('diff_keys', 'diff_keys_real'),
           'vocals': ('diff_vocals', 'diff_vocals_harm'), 'rhythm': ('diff_rhythm',), 'coop': ('diff_guitar_coop',),
           'proDrums': ('diff_drums_real', 'diff_drums'), 'proKeys': ('diff_keys_real', 'diff_keys')}
MIDI = {'PART RHYTHM': 'rhythm', 'PART GUITAR COOP': 'coop', 'PART DRUMS': 'drums', 'PART KEYS': 'keys', 'PART VOCALS': 'vocals',
        'PART REAL_KEYS_X': 'proKeys'}
CHART = {'ExpertDoubleRhythm': 'rhythm', 'ExpertDoubleGuitar': 'coop', 'ExpertDrums': 'drums', 'ExpertKeyboard': 'keys'}


def read_notes(data, start, end):
    """(tick, pitch, end) of every note in a MIDI track."""
    notes, held = [], {}
    for event in cd.parse_track(data, start, end)[0]:
        if event.status < 0xF0 and event.status >> 4 in (8, 9):
            if event.status >> 4 == 9 and data[event.end - 1]:
                held.setdefault(event.pitch, event.tick)
            elif event.pitch in held:
                notes.append((held.pop(event.pitch), event.pitch, event.tick))
    return notes


def longest_star_power(chart, parsed, phrases, notes):
    """The longest star power can keep running on guitar, in seconds, with every phrase hit and whammy on every long note."""
    resolution = struct.unpack('>H', chart[12:14])[0]
    tempos = [(event.tick, int.from_bytes(chart[event.end - 3:event.end], 'big')) for event in cd.parse_track(chart, *parsed.chunks[0][1:])[0]
              if event.status == 0xFF and event.pitch == 0x51]
    beats = [end / resolution for _, end in phrases]
    # A phrase fills 8 beats and the bar holds 32. Whammy fills about as much as it takes
    fills = [8 + sum(max(length for _, length in frets) for tick, _, frets in notes if start <= tick < end) / resolution
             for start, end in phrases]
    best = 0, 0
    for i, start in enumerate(beats):
        for first in (i, i + 1):        # started just before or just after this phrase ends
            energy = min(sum(fills[:first]), 32)
            if energy < 16:
                continue
            stop = start + energy
            for beat, fill in zip(beats[first:], fills[first:]):
                if beat <= stop:
                    stop = min(stop + fill, beat + 32)
            seconds = 0
            for n, (tick, tempo) in enumerate(tempos):
                until = tempos[n + 1][0] / resolution if n + 1 < len(tempos) else stop
                seconds += max(0, min(until, stop) - max(tick / resolution, start)) * tempo / 1e6
            best = max(best, (seconds, start))
    return best[0]


def measure(chart, meta, is_midi):
    """The number of notes of each instrument on Expert, and the numbers that achievements need."""
    parsed = (cd.Mid if is_midi else cd.Chart)(chart, meta)
    out = {name: len(parsed.parts[name].get('expert', ())) for name in ('guitar', 'bass')}
    guitar = parsed.parts['guitar'].get('expert', ())
    out['hammerOns'] = sum(kind == 'hopo' for _, kind, _ in guitar)
    out['gems'] = sum(len(frets) for *_, frets in guitar)
    solos = []
    if is_midi:
        tracks = {}
        for i, (kind, start, end) in enumerate(parsed.chunks):
            if kind == b'MTrk' and i:
                tracks[(parsed.track_name(start, end) or b'').decode('latin-1').strip()] = start, end
        read = lambda name: read_notes(chart, *tracks[name]) if name in tracks else []
        part = read('PART GUITAR') or read('T1 GEMS')
        solos = [(tick, stop) for tick, pitch, stop in part if pitch == 103]
        if not any(pitch == 116 for _, pitch, _ in part):       # the oldest charts mark star power like later ones mark solos
            solos = []
        out['starPowerSeconds'] = longest_star_power(
            chart, parsed, sorted((start, stop) for start, pitch, stop in part if pitch == 116), guitar)
        for name, key in MIDI.items():
            notes, low = read(name), {'vocals': 36, 'proKeys': 48}.get(key, 96)
            high = {'vocals': 84, 'proKeys': 72}.get(key, 100)
            out[key] = sum(low <= pitch <= high for _, pitch, _ in notes)
            if key == 'drums':
                out['kicks'] = sum(pitch in (95, 96) for _, pitch, _ in notes)
                out['proDrums'] = out['drums'] if meta.get('pro_drums', '').strip().lower() not in ('0', 'false') and not any(
                    pitch == 101 for _, pitch, _ in notes) else 0
                out['fills'] = sum(pitch == 120 for _, pitch, _ in notes)
            if key == 'vocals':
                out['percussion'] = sum(pitch == 96 for _, pitch, _ in notes)
    else:
        for name, *_ in parsed.sections:
            if name in CHART:
                body = parsed.body(next(s for s in parsed.sections if s[0] == name))
                notes = [int(fret) for _, fret, _ in cd.NOTE.findall(body)]
                out[CHART[name]] = sum(fret < 5 or fret == 7 for fret in notes)
                if name == 'ExpertDrums':
                    out['kicks'] = sum(fret in (0, 32) for fret in notes)
        events = parsed.other.get(('guitar', 'expert'), [])
        starts = sorted(int(tick) for tick, text in events if re.fullmatch(r'E\s+"?solo"?', text))
        ends = sorted(int(tick) for tick, text in events if re.fullmatch(r'E\s+"?soloend"?', text))
        solos = list(zip(starts, ends))
    out['longestSolo'] = max((sum(start <= tick < end for tick, *_ in guitar) for start, end in solos), default=0)
    return out


def read_song(path):
    """What achievements need to know about a song. The chart is only read for official ones and those in
    our own sets; None if it can't be read."""
    rel = os.path.relpath(path, SONGS).replace('\\', '/')
    parts = rel.split('/')
    official = parts[0] == OFFICIAL
    has_goals = official or rel.lower() in OWN_SONGS
    try:
        with open(path, 'rb') as file:
            sng = cd.Sng(file)
            chart = sng.read_chart(file) if has_goals else None
    except (ValueError, OSError, struct.error):
        return rel if has_goals else None
    meta = sng.meta
    year = re.search(r'\d{4,}', meta.get('year', ''))
    ratings = {}
    for name, keys in RATINGS.items():
        values = [int(meta[key]) for key in keys if re.fullmatch(r'\s*-?\d+\s*', meta.get(key, ''))]
        ratings[name] = next((value for value in values if value >= 0), None)
    length = meta.get('song_length', '')
    song = {'path': rel, 'title': meta.get('name', ''), 'artist': meta.get('artist', ''), 'album': meta.get('album', ''),
            'genre': meta.get('genre', ''), 'year': int(year[0]) if year else None, 'game': parts[2].removesuffix(' DLC') if official else None,
            'minutes': int(length) / 60000 if length.isdigit() else 0, 'ratings': ratings}
    if has_goals:
        try:
            song['notes'] = measure(chart, meta, sng.chart[0].lower().startswith('notes.mid'))
        except (ValueError, IndexError, struct.error) as ex:
            return f'{rel} ({ex})'
    return song


def read_library():
    paths = [os.path.join(folder, name) for folder, _, names in os.walk(SONGS) for name in names if name.lower().endswith('.sng')]
    with ProcessPoolExecutor() as pool:
        results = list(pool.map(read_song, paths, chunksize=100))
    songs = [song for song in results if isinstance(song, dict)]
    for text in results:
        if isinstance(text, str):
            warnings.append(f'song that can\'t be read: {text}')
    for song in songs:
        song['key'] = normalize(song['artist']), normalize(song['title'])
    return songs


# ---------------------------------------------------------------- can it be done?
# What a song needs before a play of it can have this value, by stat: a test with the notes and the value wanted.
NEEDS = {
    'worstSolo': lambda notes, wanted: notes['longestSolo'] > 0,
    'perfectSolo': lambda notes, wanted: notes['longestSolo'] >= wanted,
    'hammerOns': lambda notes, wanted: notes['hammerOns'] >= min(wanted, 100),
    # A note gives 50 points, times 4. Long notes and star power come on top
    'score': lambda notes, wanted: notes['gems'] * 200 >= wanted,
    'starPowerSeconds': lambda notes, wanted: notes.get('starPowerSeconds', 0) >= wanted,
    'kicks': lambda notes, wanted: notes.get('kicks', 0) > 0,
    'fillUses': lambda notes, wanted: notes.get('fills', 0) >= wanted,
    'perfectPercussion': lambda notes, wanted: notes.get('percussion', 0) > 0,
}


def find(names, value):
    """The entry of a list of names that fits, by its first spelling."""
    return next((entry.split('|')[0] for entry in names if normalize(value) in {normalize(part) for part in entry.split('|')}), None)


def fits(rule, song, cache={}):
    def listed(field, value):
        if field not in rule:
            return True
        names = cache.setdefault(tuple(rule[field]), {normalize(part) for entry in rule[field] for part in entry.split('|')})
        return normalize(value or '') in names

    instruments = [name for name in rule.get('instruments', ['guitar']) if notes_of(song, name)]
    notes = song['notes']
    limits = {**rule.get('min', {}), **({rule['stat']: rule.get('target', 0)} if rule['count'] == 'best' else {}),
              **({rule['stat']: 0} if rule['count'] == 'total' else {})}
    return (bool(instruments) and listed('songs', song['title']) and listed('artists', song['artist']) and
            listed('games', song['game']) and listed('genres', song['genre']) and
            ('decades' not in rule or song['year'] and song['year'] // 10 * 10 in rule['decades']) and
            song['minutes'] >= rule.get('minutes', 0) and
            rule.get('min', {}).get('year', 0) <= (song['year'] or 0) <= rule.get('max', {}).get('year', 9999) and
            any((song['ratings'][name] or 0) >= rule.get('rating', 0) for name in instruments) and
            all(NEEDS[stat](notes, wanted) for stat, wanted in limits.items() if stat in NEEDS) and
            (limits.get('streak', 0) <= max(notes_of(song, name) for name in instruments)))


def notes_of(song, instrument):
    return song.get('notes', {}).get(instrument, 0)


def available(rule, songs):
    """How many there are to collect of what the rule counts, in the official songs and our own sets."""
    count = rule['count']
    fitting = [song for song in songs if (song['game'] or count != 'games') and fits(rule, song)]
    different = lambda items, get: len({get(song) for song in items})
    if count == 'instruments':
        names = rule.get('instruments', ['guitar', 'bass', 'drums', 'vocals', 'keys'])
        if rule.get('within') == 'song':
            return sum(all(notes_of(song, name) for name in names) for song in songs), 'songs'
        return len({name for name in names for song in songs if notes_of(song, name)}), 'instruments'
    if count == 'artists' and 'songsEach' in rule:
        titles = collections.defaultdict(set)
        for song in fitting:
            titles[song['key'][0]].add(song['key'][1])
        return sum(len(names) >= rule['songsEach'] for names in titles.values()), 'artists'
    if count == 'songs' and rule.get('within') == 'artist':
        titles = collections.defaultdict(set)
        for song in fitting:
            titles[song['key'][0]].add(song['key'][1])
        return max(map(len, titles.values()), default=0), 'songs'
    if count in ('artists', 'games', 'genres'):
        field = count[:-1]
        return different(fitting, lambda song: find(rule[count], song[field]) if count in rule else normalize(song[field])), count
    if count == 'decades':
        return different(fitting, lambda song: song['year'] // 10), 'decades'
    return different(fitting, lambda song: song['key']), 'songs'


def check_lists(data, songs):
    """Every spelling should be in the library, or it is probably a typing error."""
    only_shown = []
    known = {'artists': {song['key'][0] for song in songs}, 'songs': {song['key'][1] for song in songs},
             'genres': {normalize(song['genre']) for song in songs}, 'games': {normalize(song['game']) for song in songs if song['game']}}
    for item in data['achievements']:
        for _, rule in steps_of(item):
            for field, names in known.items():
                for entry in rule.get(field, []):
                    parts = entry.split('|')
                    for part in parts:
                        if normalize(part) not in names and part == parts[0] and any(normalize(x) in names for x in parts):
                            only_shown.append(part)
                        elif normalize(part) not in names:
                            text = f'{item["id"]}: no song has "{part}" in {field}'
                            if text not in errors:
                                errors.append(text)
    print('Names that are only shown, not found in songs: ' + ', '.join(dict.fromkeys(only_shown)))


def check_steps(data, songs, careers):
    today = datetime.date.today().isoformat()
    challenges = [challenge for name in os.listdir(os.path.join(DATA, 'challenges')) if name.endswith('.json')
                  for challenge in read_json(os.path.join(DATA, 'challenges', name))['challenges'] if challenge['start'] <= today]
    venues = [name for name in os.listdir(r'D:\Projects\RockHero\Content\Published\venues') if name.endswith('.yarground')]
    albums = len([name for name in os.listdir(os.path.join(DATA, 'albums')) if name.endswith('.json')])
    print('\nSteps: what can be collected in the official songs and our own sets, and the target')
    for item in data['achievements']:
        row = []
        for _, rule in steps_of(item):
            count, target = rule['count'], rule.get('target', 1)
            if count.startswith('tour') or count == 'events':
                continue
            if count in ('careerSongs', 'tierSongs', 'careers', 'careerTypes'):
                have = [career for career in careers if career['main'] and career['name'] in rule.get('careers', [career['name']]) and
                        career['type'] in rule.get('careerTypes', [career['type']])]
                if 'instruments' in rule:
                    have = [career for career in have if all(notes_of(career['songs'][path], rule['instruments'][0]) for path in career['main'])]
                if count == 'tierSongs':
                    amount, what = sum(size >= rule.get('tierSongs', 1) for career in have for size in career['tiers']), 'tiers'
                elif count == 'careerTypes':
                    amount, what = len({career['type'] for career in have}), 'types'
                else:
                    amount, what = len(have), 'careers'
            elif count.startswith('challenge'):
                have = [challenge for challenge in challenges if challenge['kind'] in rule.get('challengeKinds', [challenge['kind']]) and
                        challenge['type'] in rule.get('challengeTypes', [challenge['type']]) and
                        (not rule.get('oneShot') or challenge['limits'].get('oneShot')) and
                        5 * len(challenge['songs']) >= rule.get('stars', 0)]
                week = lambda challenge: datetime.date.fromisoformat(challenge['start']).isocalendar()[:2]
                if rule.get('within') == 'week':
                    weeks = collections.defaultdict(list)
                    for challenge in have:
                        weeks[week(challenge)].append(challenge['kind'] if count == 'challengeKinds' else challenge['id'])
                    amount, what, target = sum(len(set(ids)) >= target for ids in weeks.values()), 'weeks', 1
                elif count == 'challengeTypes':
                    amount, what = len({challenge['type'] for challenge in have}), 'types'
                    for name in set(rule.get('challengeTypes', [])) - {challenge['type'] for challenge in have}:
                        errors.append(f'{item["id"]}: no challenge has the type "{name}"')
                else:
                    amount, what = len({challenge['id'] for challenge in have}), 'challenges'
            elif count == 'venues':
                amount, what = len(venues), 'venues'
            elif count == 'albums':
                amount, what = albums, 'albums'
            else:
                amount, what = available(rule, songs)
                if what == 'songs' and (count in ('best', 'total', 'plays', 'instruments')):
                    target = 1          # one song will do, however high the number is
            row.append(f'{amount:,}/{target:,} {what}')
            if amount < target:
                errors.append(f'{item["id"]}: needs {target} {what}, but there are only {amount}')
        if row:
            print(f'  {item["name"]:<28} {" · ".join(dict.fromkeys(row))}')


# ---------------------------------------------------------------- careers
def read_json(path):
    with open(path, encoding='utf-8-sig') as file:
        return json.load(file)


def check_careers(songs):
    by_path, careers = {song['path']: song for song in songs}, []
    folders = [(kind, f'{OFFICIAL}/{kind}') for kind in ('Guitar Hero', 'Rock Band', 'Other')] + [('Custom', '2 Packs')]
    print('\nCareers')
    for kind, parent in folders + [('Rock Hero', None)]:
        for name in sorted(os.listdir(os.path.join(SONGS, parent)) if parent else OWN_SETS):
            path = os.path.join(DATA, 'sets', name, 'career.json')
            if not os.path.exists(path):
                continue
            folder = f'{parent}/{name}/' if parent else ''
            files = lambda tier: [folder + song['file'] for song in tier['songs'] if song.get('file')]
            tiers = read_json(path)['tiers']
            missing = [file for tier in tiers for file in files(tier) if not os.path.exists(os.path.join(SONGS, file))]
            main = [file for tier in tiers if tier['kind'] == 'main' for file in files(tier)]
            (errors if kind != 'Custom' else warnings).extend(f'{name}: career.json lists a file that doesn\'t exist: {file}' for file in missing)
            if kind != 'Custom' and len(main) != CAREER_SONGS.get(name):
                errors.append(f'{name}: the main tiers have {len(main)} songs, but docs/achievements.md says {CAREER_SONGS.get(name)}')
            careers.append({'name': name, 'type': kind, 'main': main, 'tiers': [len(files(tier)) for tier in tiers],
                            'songs': {file: by_path.get(file, {'notes': {}}) for file in main}})
    for kind in (*dict(folders), 'Rock Hero'):
        chosen = [career for career in careers if career['type'] == kind]
        print(f'  {kind}: {len(chosen)} careers, {sum(len(career["main"]) for career in chosen):,} songs without bonus tiers')
    short = sorted((len(career['main']), career['name']) for career in careers if career['type'] == 'Custom')
    print('  Shortest packs: ' + ', '.join(f'{name} ({n})' for n, name in short[:5]))
    for instrument in ('bass', 'drums', 'vocals', 'keys'):       # known for the official games only
        whole = [career['name'] for career in careers if career['main'] and
                 all(notes_of(career['songs'][path], instrument) for path in career['main'])]
        print(f'  Every song has {instrument}: {", ".join(whole) or "none"}')
    missing = set(CAREER_SONGS) - {career['name'] for career in careers}
    errors.extend(f'{name}: there is no career' for name in missing)
    return careers


def main():
    arguments = set(sys.argv[1:])
    if arguments - {'--copy', '--quick'}:
        sys.exit(__doc__)
    try:
        data = read_json(CONFIG)
    except json.JSONDecodeError as ex:
        sys.exit(f'achievements.json is not valid: {ex}')
    check_file(data)
    if '--quick' not in arguments:
        library = read_library()
        songs = [song for song in library if 'notes' in song]
        print(f'Library: {len(library):,} songs, {len(songs):,} of them official or in our own sets')
        check_lists(data, library)
        check_steps(data, songs, check_careers(library))

    live = os.path.join(LIVE, 'achievements.json')
    same = os.path.exists(live) and open(live, 'rb').read() == open(CONFIG, 'rb').read()
    print()
    if '--copy' in arguments and not errors and not same:
        os.makedirs(LIVE, exist_ok=True)
        shutil.copyfile(CONFIG, live)
        print(f'Copied to {live}')
    elif not same:
        warnings.append(f'the file in the song folder is different; --copy replaces it ({live})')
    for text in warnings:
        print('Warning:', text)
    for text in errors:
        print('ERROR:', text)
    print(f'{len(errors)} errors, {len(warnings)} warnings')
    sys.exit(1 if errors else 0)


if __name__ == '__main__':
    main()
