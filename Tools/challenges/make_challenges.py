"""Writes the challenge files the game reads: one per week, holding the challenges that start in it.

  py make_challenges.py --start 2026-12-21 --weeks 4 --launch   first content, plus the 8 weeks before it
  py make_challenges.py --start 2027-01-18 --weeks 4            later weeks
  py make_challenges.py --update-limits                         apply limits.json to every existing challenge
  py make_challenges.py --check                                 look for mistakes in the existing files

limits.json holds the number of songs and the limits per type. Changed limits only reach existing files with
--update-limits, which also undoes limits edited by hand. Existing weeks are never replaced without --force, because
challenges are locked once live. Songs in other weeks' files are not picked again. The same seed, library and existing
files give the same output.
"""
import argparse, collections, glob, json, os, random, re, sys
from datetime import date, timedelta

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import library
from themes import GENRES, THEMES, genre
import copied_difficulties as cd
import guitar_ratings as gr

SONGS = os.path.dirname(gr.ROOT)
OUT = os.path.join(SONGS, '_challenges')
HISTORY = 8                                         # weeks --launch writes before the start
EPOCH = date(2026, 12, 21)                          # the rotation of long challenges counts from here
FILTERS = {name: f[1] for name, f, network in THEMES if not network}
SAME_SONGS = {name: f[0] for name, f, _ in THEMES}       # so "Get Down" counts as the genre it filters on
HARD_THEMES = 'Finger Gym', 'Epics', 'Old School Metal'     # only for runs
EXTREME = {'death metal', 'melodic death metal', 'black metal', 'metalcore', 'melodic metalcore', 'deathcore', 'grindcore'}
# Bands to leave out: two over abuse cases, an orchestra playing Brahms, and SpongeBob.
AVOID = {'lostprophets', 'spongebobsquarepants', 'bloodonthedancefloor', 'paulhenrysmithandthefauxharmonicorchestra'}
COLORS = {'<color=orange>': '<color=#ffa500>', '<color=cyan>': '<color=#00ffff>'}

# Type: display name and rules. The text is filled in from the limits, plus the number of songs (n) and the name.
REPLAY = ', replaying them as often as you like.'
TYPES = {
    'daily': ('Daily', 'Earn {stars} stars across {n} songs' + REPLAY),
    'weekly': ('Weekly', 'Earn {stars} stars across {n} songs' + REPLAY),
    'marathon': ('Marathon', 'Earn {stars} stars across {n} songs' + REPLAY),
    'climb': ('The Climb', 'Finish {n} songs in a row, from easiest to hardest, with {retries} retries for the whole run.'),
    'artist': ('Artist Spotlight', 'Earn {stars} stars across {n} songs by {name}' + REPLAY),
    'genre': ('Genre Spotlight', 'Earn {stars} stars across {n} songs of one genre, each by a different band.'),
    'years': ('Through the Years', 'Earn {stars} stars across {n} songs, one from each decade from the 70s to the 2010s.'),
    'pointbank': ('Point Bank', 'Earn {stars} stars from any of these {n} songs, counting your best result on each.'),
    'fivestar': ('Five-Star Hunt', 'Get 5 stars on any {fiveStarSongs} of these {n} songs.'),
    'strikes': ('Three Strikes', 'Play {n} songs in a row, where a song under {accuracy:g}% accuracy is a strike and '
                                 '{strikes} strikes end the run.'),
    'missbudget': ('Miss Budget', 'Finish {n} songs in a row without missing more than {missPercent:g}% of all their notes.'),
    'nosafetynet': ('No Safety Net', 'Finish {n} songs in a row without star power and without failing.'),
    **{f'powerhour{m}': ('Power Hour', 'Earn {stars} stars in {minutes:g} minutes of playing time, choosing from {n} songs.')
       for m in (15, 30, 60)},
}
LONG = ['marathon', 'climb', 'artist', 'genre', 'years', 'pointbank', 'fivestar', 'strikes', 'missbudget', 'nosafetynet']
FIRST_WEEK = LONG + ['powerhour15']
PAST = [('marathon', 'strikes'), ('genre',), ('climb',), ('artist', 'powerhour30'), ('pointbank',), ('missbudget',),
        ('years', 'nosafetynet'), ('fivestar',)]
LATER = [('genre', 'powerhour30'), ('artist', 'climb'), ('fivestar', 'powerhour60'), ('marathon', 'strikes'),
         ('years', 'missbudget'), ('pointbank', 'nosafetynet')]

# Wanted ratings, and the least and most minutes of music.
SHAPES = {
    'weekly': ([1, 2, 2, 3, 4], 0, 25),
    'marathon': ([1, 2, 2, 3, 3, 4, 3, 2, 3, 4, 4, 5], 0, 52),
    'climb': ([0, 1, 1, 2, 2, 3, 3, 4, 5, 6], 0, 45),
    'artist': ([1, 2, 2, 3, 3, 4, 4, 5], 25, 30),
    'genre': ([1, 2, 2, 3, 3, 4, 4, 5], 20, 40),
    'years': ([2, 2, 3, 3, 4], 25, 30),
    'pointbank': ([1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 3, 4, 4, 4, 5], 0, 75),
    'fivestar': ([1, 1, 1, 2, 2, 2, 2, 3, 3, 3], 0, 50),
    'strikes': ([0, 1, 1, 1, 2], 0, 25),
    'missbudget': ([1, 2, 2, 3, 3], 0, 25),
    'nosafetynet': ([2, 2, 3, 3, 4], 0, 25),
    'powerhour15': ([1, 2, 2, 3, 3, 4] * 2, 0, 99),
    'powerhour30': ([1, 2, 2, 3, 3, 4] * 3, 0, 99),
    'powerhour60': ([1, 2, 2, 3, 3, 4] * 4, 0, 99),
}

# What else a set of songs needs.
TESTS = {
    'artist': lambda songs: min(s.rating for s in songs) <= 3 and sum(s.rating >= 5 for s in songs) <= 2,
    'missbudget': lambda songs: all(all(read_song('1 Official/' + s.path)[1].values()) for s in songs),
}


def load_limits():
    with open(os.path.join(HERE, 'limits.json'), encoding='utf-8') as f:
        return json.load(f)


def apply_limits(challenge, settings):
    """Sets a challenge's limits and the description that states them, from the type its id starts with."""
    key, n = challenge['id'].split('-')[0], len(challenge['songs'])
    limits = dict(settings[key]['limits'])
    if 'starsPerSong' in limits:
        limits['stars'] = limits.pop('starsPerSong') * n
    challenge['limits'] = limits
    challenge['description'] = TYPES[key][1].format(n=n, name=challenge['name'], **limits)


def read_pack(path):
    with open(path, encoding='utf-8') as f:
        return json.load(f)


def write_pack(path, pack):
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write(json.dumps(pack, indent=2, ensure_ascii=False) + '\n')


def week_file(monday):
    year, week, _ = monday.isocalendar()
    return os.path.join(OUT, f'{year}-W{week:02}.json')


def read_song(path):
    """(metadata, notes per difficulty) as the game has them. The path is relative to the song folder."""
    with open(os.path.join(SONGS, path), 'rb') as f:
        sng = cd.Sng(f)
        parts = cd.load_chart(sng.chart[0], sng.read_chart(f), sng.meta).parts['guitar']
    charter = re.sub('<.*?>', lambda m: COLORS.get(m[0], m[0]), sng.meta['charter'])        # as YARG.Core's RichTextUtils
    return {'artist': sng.meta['artist'], 'title': sng.meta['name'], 'charter': charter, 'source': sng.meta['icon']}, \
        {d.capitalize(): len(parts.get(d, ())) for d in ('easy', 'medium', 'hard', 'expert')}


# ---------------------------------------------------------------- picking
class Picker:
    def __init__(self, songs, seed, settings):
        self.settings, self.rng = settings, random.Random(seed)
        self.all = [s for s in songs if s.artist_key not in AVOID]
        self.main = [s for s in self.all if s.game != 'Rock Band Network' and s.length <= 600]
        self.sizes = collections.Counter(s.artist_key for s in songs)       # songs per band
        for s in self.all:
            if re.search(r'\(.*\blive\b', s.title, re.I):
                s.year = 0                          # the year of the concert would put it in the wrong era
        self.used = set()                           # paths
        self.bands = collections.Counter()          # how often each band was picked
        self.names = collections.defaultdict(list)  # (is daily, theme) -> start dates

    def free_name(self, name, start, daily=False):
        return all(abs((start - d).days) >= 56 for d in self.names[daily, SAME_SONGS.get(name, name)])

    def add_name(self, name, start, daily):
        self.names[daily, SAME_SONGS.get(name, name)].append(start)

    def pick(self, songs, ratings, least=0, most=999, one_per_band=True, test=lambda songs: True):
        """One song per wanted rating, at most one off; None if the songs don't allow it."""
        songs = [s for s in songs if s.path not in self.used]
        for _ in range(300):
            chosen = []
            for want in ratings:
                free = [s for s in songs if abs(s.rating - want) <= 1 and s not in chosen
                        and not (one_per_band and any(s.artist_key == c.artist_key for c in chosen))]
                if not free:
                    break
                # Lean towards songs people know: those in both game families, on a disc, or by a band with several songs.
                chosen.append(min(free, key=lambda s: abs(s.rating - want) * 10
                                  + (not s.in_both and 2 * s.dlc + 2 * (self.sizes[s.artist_key] < 3))
                                  + self.bands[s.artist_key] * one_per_band + self.rng.random() * 6))
            if len(chosen) == len(ratings) and least <= sum(s.length for s in chosen) / 60 <= most and test(chosen):
                return self.take(chosen)
        return None

    def take(self, songs):
        self.used.update(s.path for s in songs)
        self.bands.update(s.artist_key for s in songs)
        return songs

    def themed(self, key, start):
        """(name, songs) for a weekly or long challenge."""
        shape, least, most = SHAPES[key]
        size = self.settings[key]['songs']
        if key == 'artist':
            groups = self.artists()
        elif key == 'genre':
            groups = {name: [s for s in self.main if genre(name)[1](s)] for name in GENRES}
        else:
            groups = {name: [s for s in self.main if test(s)] for name, test in FILTERS.items()
                      if key in ('climb', 'nosafetynet') or name not in HARD_THEMES}
        names = [n for n in groups if self.free_name(n, start)]
        self.rng.shuffle(names)
        if key == 'artist':                         # lean towards bands with songs on the discs, not only DLC
            names.sort(key=lambda n: -self.rng.random() * sum(s.in_both or not s.dlc for s in groups[n]))
        for name in names:
            pool = groups[name]
            if key == 'strikes':
                pool = [s for s in pool if s.rating <= 2]
            elif key == 'powerhour15':
                pool = [s for s in pool if s.length <= 180]     # longer ones don't leave time for enough stars
            sizes = [size] if isinstance(size, int) else self.rng.sample(range(size[0], size[1] + 1), size[1] - size[0] + 1)
            for n in sizes:
                ratings = shape[-n:] if key in ('artist', 'genre') else shape[:n]
                fits = [s for s in pool if s.path not in self.used and min(ratings) <= s.rating <= max(ratings)]
                if key == 'years':
                    songs = self.pick_years(fits, ratings, least, most)
                elif key != 'artist' and len(fits) < 3 * n:
                    continue
                else:
                    songs = self.pick(pool, ratings, least, most, key != 'artist', TESTS.get(key, lambda songs: True))
                if songs:
                    return name, songs if key in ('marathon', 'years') else \
                        sorted(songs, key=lambda s: (s.rating, s.speed))
        raise SystemExit(f'No theme left for {key} on {start}')

    def pick_years(self, songs, ratings, least, most):
        """One song per decade, in order. Average songs are too short to reach the wanted minutes."""
        decades = [[s for s in songs if s.year // 10 == d and 240 <= s.length <= 450] for d in range(197, 202)]
        for _ in range(300):
            chosen = [self.rng.choice(d) for d in decades if d]
            if (len(chosen) == 5 == len({s.artist_key for s in chosen}) and least <= sum(s.length for s in chosen) / 60 <= most
                    and sum(abs(s.rating - r) for s, r in zip(chosen, ratings)) <= 4):
                return self.take(chosen)
        return None

    def artists(self):
        bands = collections.defaultdict(list)
        for s in self.main:
            bands[s.artist_key].append(s)
        return {collections.Counter(s.artist for s in b).most_common(1)[0][0]: b for b in bands.values()
                if len(b) >= 8 and sum(s.genre in EXTREME for s in b) * 2 < len(b)
                and sum(s.rating >= 5 for s in b) * 2 <= len(b) and sum(s.rating <= 3 for s in b) >= 3}

    def daily(self, day, recent):
        """(name, songs) in the style of the weekday. recent = bands of the past days."""
        songs = [s for s in self.main if s.artist_key not in recent]
        style = day.weekday()
        if style == 0:
            return 'Easy Start', self.pick(songs, [0, 1, 1], most=15)
        if style == 1:
            return self.first_group({f'Class of {y}': [s for s in songs if s.year == y] for y in range(1965, 2016)}, day)
        if style == 2:
            network = [s for s in self.all if s.game == 'Rock Band Network' and s.artist_key not in recent]
            return 'Discovery', self.pick(network, [1, 2, 3], most=15)
        if style == 3:
            return self.first_group({name: [s for s in songs if genre(name)[1](s)] for name in GENRES}, day)
        if style == 4:
            return 'Big Hits', self.pick([s for s in songs if s.in_both], [1, 2, 3], most=15)
        if style == 5:
            return 'Shredders', self.pick([s for s in songs if s.chords < .4 and s.speed >= 5], [4, 4, 5], most=17)
        return 'Long Songs', self.pick([s for s in songs if 330 <= s.length <= 540], [2, 3, 3])

    def first_group(self, groups, day):
        names = [n for n in groups if self.free_name(n, day, True)]
        self.rng.shuffle(names)
        for name in names:
            if sum(s.rating <= 4 and s.path not in self.used for s in groups[name]) >= 9:
                if songs := self.pick(groups[name], [1, 2, 3], most=15):
                    return name, songs
        raise SystemExit(f'No group left for {day}')


# ---------------------------------------------------------------- the modes
def make(args):
    start = args.start
    if start.weekday():
        raise SystemExit('--start must be a Monday')
    first = start - timedelta(weeks=HISTORY if args.launch else 0)
    weeks = [first + timedelta(weeks=i) for i in range((start - first).days // 7 + args.weeks)]
    targets = [week_file(w) for w in weeks]
    if not args.force and (there := [t for t in targets if os.path.exists(t)]):
        raise SystemExit(f'Already there, and live challenges are locked (--force replaces them): {", ".join(there)}')

    settings = load_limits()
    picker = Picker(library.songs(), f'{args.seed} {start}', settings)
    for path in glob.glob(os.path.join(OUT, '*.json')):
        if os.path.normcase(path) not in map(os.path.normcase, targets):
            for c in read_pack(path)['challenges']:
                picker.add_name(c['name'], date.fromisoformat(c['start']), c['kind'] == 'Daily')
                picker.used.update(s['path'].removeprefix('1 Official/') for s in c['songs'])

    # The ones with the narrowest needs choose first: long challenges, then weeklies, then dailies.
    plan = []
    for monday in weeks:
        if monday < start:
            keys = PAST[(monday - first).days // 7]
        else:
            keys = FIRST_WEEK if args.launch and monday == start else LATER[((monday - EPOCH).days // 7 - 1) % len(LATER)]
        plan.extend((key, monday) for key in keys)
    made = [build(key, day, 28, 'Long', *picker.themed(key, day), picker) for key, day in plan]
    made += [build('weekly', day, 7, 'Weekly', *picker.themed('weekly', day), picker) for day in weeks]
    recent = collections.deque(maxlen=21)
    for day in (first + timedelta(days=i) for i in range(7 * len(weeks))):
        name, songs = picker.daily(day, recent)
        recent.extend(s.artist_key for s in songs)
        made.append(build('daily', day, 1, 'Daily', name, sorted(songs, key=lambda s: s.rating), picker))

    os.makedirs(OUT, exist_ok=True)
    for monday, target in zip(weeks, targets):
        until = monday + timedelta(days=6)
        write_pack(target, {'format': 1, 'challenges': [c for c in made if str(monday) <= c['start'] <= str(until)]})
    print(f'{len(made)} challenges with {sum(len(c["songs"]) for c in made)} songs in {len(targets)} files')


def build(key, start, days, kind, name, songs, picker):
    picker.add_name(name, start, kind == 'Daily')
    entries = []
    for s in songs:
        path = '1 Official/' + s.path
        meta, notes = read_song(path)
        entry = {'path': path, **meta, 'game': path.split('/')[2]}
        if key == 'missbudget':
            entry['notes'] = notes
        entries.append(entry)
    challenge = {'id': f'{key}-{start}', 'kind': kind, 'type': TYPES[key][0], 'name': name, 'description': '',
                 'start': str(start), 'end': str(start + timedelta(days=days - 1)), 'limits': {}, 'songs': entries}
    apply_limits(challenge, picker.settings)
    return challenge


def update_limits():
    settings, changed = load_limits(), 0
    for path in sorted(glob.glob(os.path.join(OUT, '*.json'))):
        pack = read_pack(path)
        before = json.dumps(pack)
        for challenge in pack['challenges']:
            apply_limits(challenge, settings)
        if json.dumps(pack) != before:
            write_pack(path, pack)
            changed += 1
    print(f'{changed} files changed')


def check():
    with open(os.path.join(HERE, '..', '..', 'Assets', 'Script', 'Challenges', 'Challenge.cs'), encoding='utf-8') as f:
        block = re.search(r'class ChallengeLimits\s*\{(.*?)\n    \}', f.read(), re.S)[1]
    known = {n[0].lower() + n[1:] for n in re.findall(r'public\s+\S+\s+(\w+);', block)}
    info = {'1 Official/' + s.path: s for s in library.songs()}
    settings, ids, used, problems = load_limits(), set(), set(), []
    counts, named = collections.Counter(), collections.defaultdict(list)
    for path in sorted(glob.glob(os.path.join(OUT, '*.json'))):
        for c in read_pack(path)['challenges']:
            key, songs, start = c['id'].split('-')[0], [info.get(s['path']) for s in c['songs']], date.fromisoformat(c['start'])
            say = lambda text: problems.append(f'{c["id"]}: {text}')
            counts[key] += 1
            if c['id'] in ids:
                say('id used twice')
            ids.add(c['id'])
            if week_file(start - timedelta(days=start.weekday())) != path:
                say('in the wrong file')
            if (date.fromisoformat(c['end']) - start).days != {'Daily': 0, 'Weekly': 6, 'Long': 27}[c['kind']]:
                say('wrong end date')
            if set(c['limits']) - known:
                say(f'unknown limits {set(c["limits"]) - known}')
            for s in c['songs']:
                if s['path'] in used:
                    say(f'song used twice: {s["path"]}')
                used.add(s['path'])
                if not os.path.exists(os.path.join(SONGS, s['path'])):
                    say(f'missing {s["path"]}')
                    continue
                meta, notes = read_song(s['path'])
                if any(s[k] != v for k, v in meta.items()):
                    say(f'metadata differs: {s["path"]}')
                if ('notes' in s) != (key == 'missbudget') or s.get('notes', notes) != notes:
                    say(f'wrong notes: {s["path"]}')
            size = settings[key]['songs']
            if not (len(songs) == size if isinstance(size, int) else size[0] <= len(songs) <= size[1]):
                say(f'{len(songs)} songs')
            if None in songs:
                say('song not in library.songs()')
                continue
            ratings, minutes = [s.rating for s in songs], sum(s.length for s in songs) / 60
            if key in SHAPES and not SHAPES[key][1] <= minutes <= SHAPES[key][2]:
                say(f'{minutes:.1f} minutes')
            if key != 'artist' and len({s.artist_key for s in songs}) != len(songs):
                say('a band appears twice')
            if key in ('climb', 'artist', 'genre', 'nosafetynet') and ratings != sorted(ratings):
                say('not in rising difficulty')
            if key in TESTS and not TESTS[key](songs) or key == 'strikes' and max(ratings) > 2:
                say(f'ratings {ratings} or charts do not fit')
            if key == 'years' and [s.year // 10 for s in songs] != [197, 198, 199, 200, 201]:
                say(f'years {[s.year for s in songs]}')
            if c['kind'] != 'Daily':
                named[SAME_SONGS.get(c['name'], c['name'])].append(start)
    for name, starts in named.items():
        if any((b - a).days < 56 for a, b in zip(sorted(starts), sorted(starts)[1:])):
            problems.append(f'theme {name} is used again within 8 weeks')
    print(dict(counts), f'{len(ids)} challenges, {len(used)} songs')
    print('\n'.join(problems) or 'No problems')


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('--start', type=date.fromisoformat, help='first week, a Monday')
    ap.add_argument('--weeks', type=int, default=4)
    ap.add_argument('--launch', action='store_true', help=f'also write {HISTORY} past weeks, and start one of every type')
    ap.add_argument('--seed', type=int, default=1)
    ap.add_argument('--force', action='store_true', help='replace existing weeks')
    ap.add_argument('--update-limits', action='store_true')
    ap.add_argument('--check', action='store_true')
    args = ap.parse_args()
    if args.update_limits:
        update_limits()
    elif args.check:
        check()
    elif args.start:
        make(args)
    else:
        ap.error('--start, --update-limits or --check is needed')


if __name__ == '__main__':
    main()
