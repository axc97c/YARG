"""Writes the challenge files the game reads: one per week, holding the challenges that start in it.

  py make_challenges.py --start 2026-12-21 --weeks 4 --launch   first content, plus the 8 weeks before it
  py make_challenges.py --start 2027-01-18 --weeks 4            later weeks
  py make_challenges.py --add wall ironset --start 2027-01-18   add one of each of these types to weeks that already exist
  py make_challenges.py --update-limits                         apply limits.json to every existing challenge
  py make_challenges.py --regenerate --keep ID ...              new songs for every existing challenge except these
  py make_challenges.py --check                                 look for mistakes in the existing files

limits.json holds the number of songs and the limits per type. Changed limits only reach existing files with
--update-limits, which also undoes limits edited by hand. Existing weeks are never replaced without --force, because
challenges are locked once live. A song comes back after 26 weeks at the earliest, and songs used less often go first. The
same seed, library and existing files give the same output.

--regenerate is for when many songs were added. Every challenge keeps its id, dates and type. Progress is saved by id and song number,
so --keep needs every challenge that anyone has started (docs/challenges.md says how to find them).

limits.json also takes two values that are worked out per challenge: starsPerSong (times the songs) and tries (minutes
for that many plays of the songs).
"""
import argparse, collections, functools, glob, json, os, random, re, sys
from datetime import date, timedelta

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import library
from checklists import BOARDS, QUICK_BOARDS
from themes import GENRES, THEMES, artist_key, genre, genre_tags
import copied_difficulties as cd
import guitar_ratings as gr

SONGS = os.path.dirname(gr.ROOT)
DATA = os.path.normpath(os.path.join(os.path.dirname(gr.__file__), '..', '..', 'Data'))     # the master copy, not the server's
OUT = os.path.join(DATA, 'challenges')
HISTORY = 8                                         # weeks --launch writes before the start
EPOCH = date(2026, 12, 21)                          # the rotation of long challenges counts from here
FILTERS = {name: f[1] for name, f, network in THEMES if not network}
SAME_SONGS = {name: f[0] for name, f, _ in THEMES}       # so "Get Down" counts as the genre it filters on
HARD_THEMES = 'Finger Gym', 'Epics', 'Old School Metal'     # only for runs
GAP = timedelta(weeks=26)                           # between two challenges with the same song
EXTREME = {'death metal', 'melodic death metal', 'black metal', 'metalcore', 'melodic metalcore', 'deathcore', 'grindcore',
           'melodeath', 'harsh vox'}
# Bands to leave out: two over abuse cases, an orchestra playing Brahms, and SpongeBob.
AVOID = {'lostprophets', 'spongebobsquarepants', 'bloodonthedancefloor', 'paulhenrysmithandthefauxharmonicorchestra'}
COLORS = {'<color=orange>': '<color=#ffa500>', '<color=cyan>': '<color=#00ffff>'}

# Type: display name and rules. The text is filled in from the limits, plus the number of songs (n) and the name.
REPLAY = ', replaying them as often as you like.'
ONCE = 'You get a single attempt, ever. '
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
    'wall': ('The Wall', 'Finish one of the hardest songs in the library, trying as often as you like.'),
    'ironset': ('Iron Set', 'Finish {n} songs in a row on one crowd meter, which carries over from song to song.'),
    'speedladder': ('Speed Ladder', 'Clear one song with {minStars} stars at {n} rising speeds, up to 120%, with {retries} '
                                    'retries for the whole run.'),
    'countdown': ('Five-Star Countdown', 'Get {minStars} stars on one song before {minutes} minutes of playing time run out.'),
    'mastery': ('Mastery', 'Play {each} songs in three rounds that need 85%, 90% and 95% accuracy, repeating any round as '
                           'often as you like.'),
    'stepup': ('Step Up', 'Play {each} songs with 4 stars, then the same songs one difficulty higher with 3 stars, with '
                          '{retries} retries for the whole run. You can start on any difficulty below the highest.'),
    'checklist': ('Checklist', 'Complete any {goals} of {m} goals. One song can count for several.'),
    'checklistquick': ('Quick Checklist', 'Complete any {goals} of {m} goals. One song can count for several.'),
    'oneshotstrikes': ('One Shot', ONCE + 'Play {n} songs in a row, where a song under {accuracy:g}% accuracy is a strike and '
                                          '{strikes} strikes end the run.'),
    'oneshotclimb': ('One Shot', ONCE + 'Finish {n} songs in a row, from easiest to hardest, with no retries.'),
    'oneshotbudget': ('One Shot', ONCE + 'Finish {n} songs in a row without missing more than {missPercent:g}% of all their '
                                         'notes.'),
}
LONG = ['marathon', 'climb', 'artist', 'genre', 'years', 'pointbank', 'fivestar', 'strikes', 'missbudget', 'nosafetynet']
FIRST_WEEK = LONG + ['powerhour15']
PAST = [('marathon', 'strikes'), ('genre',), ('climb',), ('artist', 'powerhour30'), ('pointbank',), ('missbudget',),
        ('years', 'nosafetynet'), ('fivestar',)]
# Two a week, so each type comes back after 12 weeks.
LATER = [('marathon', 'wall'), ('genre', 'oneshotclimb'), ('checklist', 'strikes'), ('powerhour30', 'speedladder'),
         ('artist', 'missbudget'), ('pointbank', 'oneshotstrikes'), ('climb', 'countdown'), ('powerhour60', 'stepup'),
         ('checklistquick', 'nosafetynet'), ('years', 'oneshotbudget'), ('fivestar', 'ironset'), ('powerhour15', 'mastery')]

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
    'ironset': ([1, 2, 2, 2, 3, 3, 3, 4], 25, 40),
    'mastery': ([2, 3, 3], 9, 14),
    'stepup': ([1, 1, 2, 2], 12, 18),
    'oneshotstrikes': ([0, 1, 1, 1, 2], 0, 25),
    'oneshotclimb': ([1, 2, 2, 3, 4, 5], 0, 30),
    'oneshotbudget': ([1, 2, 2, 3, 3], 0, 25),
}

# The types about one song: its rating, and what else it needs.
ONE_SONG = {
    'wall': (6, lambda s: s.rating == 6 and s.speed >= 6 and not genre_tags(s) & EXTREME),
    'speedladder': (2, lambda s: 150 <= s.length <= 300),
    'countdown': (2, lambda s: 150 <= s.length <= 360),
}

# What else a set of songs needs.
TESTS = {
    'artist': lambda songs: min(s.rating for s in songs) <= 3 and sum(s.rating >= 5 for s in songs) <= 2,
    'missbudget': lambda songs: all(all(read_song('1 Official/' + s.path)[1].values()) for s in songs),
}
TESTS['oneshotbudget'] = TESTS['missbudget']
CHECKLISTS = 'checklist', 'checklistquick'        # their songs don't count as used
NEEDS_NOTES = 'missbudget', 'oneshotbudget'
NEW_LIMITS = {'goals', 'minStars', 'sharedMeter', 'oneShot'}        # these, goals and rounds need file format 2
ROUND_VALUES = {'speed', 'accuracy', 'minStars', 'harder'}          # what a song can have to itself


def load_limits():
    with open(os.path.join(HERE, 'limits.json'), encoding='utf-8') as f:
        return json.load(f)


def apply_limits(challenge, settings):
    """Sets a challenge's limits and the description that states them, from the type its id starts with."""
    key, n = challenge['id'].split('-')[0], len(challenge['songs'])
    limits = dict(settings[key]['limits'])
    if 'starsPerSong' in limits:
        limits['stars'] = limits.pop('starsPerSong') * n
    if 'tries' in limits:
        limits['minutes'] = round(limits.pop('tries') * sum(read_length(s['path']) for s in challenge['songs']) / 60)
    challenge['limits'] = limits
    challenge['description'] = TYPES[key][1].format(n=n, each=len({s['path'] for s in challenge['songs']}), m=len(challenge.get('goals', ())), name=challenge['name'], **limits)


def read_pack(path):
    with open(path, encoding='utf-8') as f:
        return json.load(f)


def write_pack(path, pack):
    pack['format'] = 2 if any('goals' in c or NEW_LIMITS & set(c['limits']) or any(ROUND_VALUES & set(s) for s in c['songs'])
                              for c in pack['challenges']) else 1
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write(json.dumps(pack, indent=2, ensure_ascii=False) + '\n')


def week_file(monday):
    year, week, _ = monday.isocalendar()
    return os.path.join(OUT, f'{year}-W{week:02}.json')


def read_length(path):
    """Seconds."""
    with open(os.path.join(SONGS, path), 'rb') as f:
        return int(cd.Sng(f).meta['song_length']) / 1000


@functools.lru_cache(None)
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
        for s in self.all:
            if re.search(r'\(.*\blive\b', s.title, re.I):
                s.year = 0                          # the year of the concert would put it in the wrong era
        self.dates = collections.defaultdict(list)  # path -> start dates of its challenges
        self.names = collections.defaultdict(list)  # (is daily, theme) -> start dates

    def add_existing(self, replaced=()):
        """Counts what the files on disk already use, except those about to be replaced."""
        for path in sorted(glob.glob(os.path.join(OUT, '*.json'))):
            if os.path.normcase(path) not in map(os.path.normcase, replaced):
                for c in read_pack(path)['challenges']:
                    self.add_challenge(c)

    def add_challenge(self, c):
        start = date.fromisoformat(c['start'])
        self.add_name(c['name'], start, c['kind'] == 'Daily')
        if c['id'].split('-')[0] not in CHECKLISTS:
            for song in {s['path'].removeprefix('1 Official/') for s in c['songs']}:
                self.dates[song].append(start)

    def move_to(self, start):
        """Picks for a challenge that starts on this date from here on."""
        self.start = start
        self.used = {path for path, dates in self.dates.items() if any(abs(start - d) < GAP for d in dates)}

    def name_gap(self, name, start, daily=False):
        """Days between the start and the nearest use of the name."""
        return min((abs((start - d).days) for d in self.names[daily, SAME_SONGS.get(name, name)]), default=9999)

    def free_names(self, groups, start, daily=False):
        """The names that can be used, longest unused first."""
        names = [n for n in groups if self.name_gap(n, start, daily) >= 56]
        self.rng.shuffle(names)
        return sorted(names, key=lambda n: -self.name_gap(n, start, daily))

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
                chosen.append(min(free, key=lambda s: abs(s.rating - want) * 10 + len(self.dates[s.path]) * 8
                                  + self.rng.random() * 6))
            if len(chosen) == len(ratings) and least <= sum(s.length for s in chosen) / 60 <= most and test(chosen):
                return self.take(chosen)
        return None

    def take(self, songs):
        for s in songs:
            self.dates[s.path].append(self.start)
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
                      if key in ('climb', 'nosafetynet', 'oneshotclimb') or name not in HARD_THEMES}
        for name in self.free_names(groups, start):
            pool = groups[name]
            if key in ('strikes', 'oneshotstrikes'):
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

    def one_song(self, key):
        rating, test = ONE_SONG[key]
        song = min((s for s in self.main if test(s) and s.path not in self.used),
                   key=lambda s: abs(s.rating - rating) * 10 + len(self.dates[s.path]) * 8 + self.rng.random() * 6)
        return song.title, self.take([song])

    def checklist(self, key, start):
        """(name, songs, goals) of the board that was used longest ago."""
        boards = BOARDS if key == 'checklist' else QUICK_BOARDS
        name, _, board = max(boards, key=lambda b: self.name_gap(b[0], start))
        size = self.settings[key]['songsPerGoal']
        tests = [test for _, test, _ in board]
        fits = [None if all(map(test, self.main)) else [s for s in self.main if test(s)] for test in tests]
        chosen, bands = [], collections.Counter()
        # Goals with few songs first, because the songs chosen for them may fit the others too.
        for i in sorted((i for i, f in enumerate(fits) if f), key=lambda i: len(fits[i])):
            target = board[i][2]
            wanted = [0, 1, 1, 2, 2, 2, 3, 3] if target.get('stars') == 5 or target.get('accuracy', 0) >= 95 \
                else [1, 1, 2, 2, 3, 3, 4, 4]
            wanted = [wanted[j * len(wanted) // size] for j in range(size)]
            for s in chosen:
                if wanted and tests[i](s):
                    wanted.remove(min(wanted, key=lambda want: abs(want - s.rating)))
            for want in wanted:
                free = [s for s in fits[i] if s not in chosen]
                if not free:
                    break
                chosen.append(min(free, key=lambda s: abs(s.rating - want) * 3 + bands[s.artist_key] * 6
                                  - 2 * sum(f is not None and test(s) for f, test in zip(fits, tests))
                                  + self.rng.random() * 4))
                bands[chosen[-1].artist_key] += 1
        chosen.sort(key=lambda s: (s.artist_key, s.title))
        return name, chosen, [{'text': text, **({'songs': [n for n, s in enumerate(chosen) if test(s)]} if f else {}), **target}
                              for (text, test, target), f in zip(board, fits)]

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
                if len(b) >= 8 and sum(bool(genre_tags(s) & EXTREME) for s in b) * 2 < len(b)
                and sum(s.rating >= 5 for s in b) * 2 <= len(b) and sum(s.rating <= 3 for s in b) >= 3}

    def daily(self, day, recent):
        """(name, songs) in the style of the weekday. recent = bands of the past days."""
        songs = [s for s in self.main if s.artist_key not in recent]
        style = day.weekday()
        if style == 0:
            return 'Easy Start', self.pick(songs, [0, 1, 1], most=15)
        if style == 1:
            return self.first_group({f'Class of {y}': [s for s in songs if s.year == y] for y in range(1965, 2027)}, day)
        if style == 2:
            network = [s for s in self.all if s.game == 'Rock Band Network' and s.artist_key not in recent]
            return 'Discovery', self.pick(network, [1, 2, 3], most=15)
        if style == 3:
            return self.first_group({name: [s for s in songs if genre(name)[1](s)] for name in GENRES}, day)
        if style == 4:
            return 'Big Hits', self.pick([s for s in songs if s.in_both], [1, 2, 3], most=15)
        if style == 5:
            return 'Shredders', self.pick([s for s in songs if s.chords < .4 and s.speed >= 5], [4, 4, 5], most=17)
        return 'Long Songs', self.pick([s for s in songs if 300 <= s.length <= 540], [2, 3, 3])

    def first_group(self, groups, day):
        for name in self.free_names(groups, day, True):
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
    picker.add_existing(targets)

    plan = []
    for monday in weeks:
        if monday < start:
            keys = PAST[(monday - first).days // 7]
        else:
            keys = FIRST_WEEK if args.launch and monday == start else LATER[((monday - EPOCH).days // 7 - 1) % len(LATER)]
        plan.extend((key, monday) for key in keys)

    made = build_all(plan, [first + timedelta(days=i) for i in range(7 * len(weeks))], weeks, picker)
    made.sort(key=lambda c: (c['start'], ['Long', 'Weekly', 'Daily'].index(c['kind'])))

    os.makedirs(OUT, exist_ok=True)
    for monday, target in zip(weeks, targets):
        until = monday + timedelta(days=6)
        write_pack(target, {'format': None, 'challenges': [c for c in made if str(monday) <= c['start'] <= str(until)]})
    print(f'{len(made)} challenges with {sum(len(c["songs"]) for c in made)} songs in {len(targets)} files')


def build_all(plan, days, weeks, picker, kept={}):
    """Long challenges from the plan, dailies and weeklies. kept = daily challenges that stay as they are, by day."""
    # The ones with the narrowest needs choose first: a song from every decade, then dailies, then what can switch themes.
    made = [build_long(key, day, picker) for key, day in plan if key == 'years']
    recent = collections.deque(maxlen=21)
    for day in days:
        if day in kept:
            recent.extend(artist_key(s['artist']) for s in kept[day]['songs'])
            continue
        picker.move_to(day)
        name, songs = picker.daily(day, recent)
        if not songs:
            raise SystemExit(f'No songs left for {name} on {day}')
        recent.extend(s.artist_key for s in songs)
        made.append(build('daily', day, 1, 'Daily', name, sorted(songs, key=lambda s: s.rating), picker))
    made += [build_long(key, day, picker) for key, day in plan if key != 'years']
    for day in weeks:
        picker.move_to(day)
        made.append(build('weekly', day, 7, 'Weekly', *picker.themed('weekly', day), picker))
    return made


def regenerate(args):
    """Picks new songs for all challenges on disk, except those in args.keep."""
    packs = {path: read_pack(path) for path in sorted(glob.glob(os.path.join(OUT, '*.json')))}
    old = {c['id']: c for pack in packs.values() for c in pack['challenges']}
    if unknown := set(args.keep) - set(old):
        raise SystemExit(f'No such challenges: {", ".join(sorted(unknown))}')
    picker = Picker(library.songs(), f'{args.seed} regenerate', load_limits())
    kept, replaced = {}, {'Long': [], 'Weekly': [], 'Daily': []}
    for c in sorted(old.values(), key=lambda c: c['start']):
        day = date.fromisoformat(c['start'])
        if c['id'] in args.keep:
            picker.add_challenge(c)
            if c['kind'] == 'Daily':
                kept[day] = c
        if c['id'] not in args.keep or c['kind'] == 'Daily':
            replaced[c['kind']].append((c['id'].split('-')[0], day))
    made = {c['id']: c for c in build_all(replaced['Long'], [day for _, day in replaced['Daily']],
                                          [day for _, day in replaced['Weekly']], picker, kept)}
    if set(made) != set(old) - set(args.keep):
        raise SystemExit('The new challenges are not the same ones as before')
    for path, pack in packs.items():
        pack['challenges'] = [made.get(c['id'], c) for c in pack['challenges']]
        write_pack(path, pack)
    print(f'{len(made)} challenges regenerated, {len(args.keep)} kept')


def add(args):
    """Adds one challenge of each type to weeks that have files. What is there already stays as it is."""
    settings = load_limits()
    picker = Picker(library.songs(), f'{args.seed} {args.start} {" ".join(args.add)}', settings)
    picker.add_existing()
    for monday in (args.start + timedelta(weeks=i) for i in range(args.weeks)):
        pack = read_pack(week_file(monday))
        for key in args.add:
            if any(c['id'] == f'{key}-{monday}' for c in pack['challenges']):
                raise SystemExit(f'{key}-{monday} is already there')
            pack['challenges'].append(build_long(key, monday, picker))
            print(f'{key}-{monday}: {pack["challenges"][-1]["name"]}')
        write_pack(week_file(monday), pack)


def build_long(key, day, picker):
    picker.move_to(day)
    if key in CHECKLISTS:
        name, songs, goals = picker.checklist(key, day)
        return build(key, day, 28, 'Long', name, songs, picker, goals)
    return build(key, day, 28, 'Long', *(picker.one_song(key) if key in ONE_SONG else picker.themed(key, day)), picker)


def build(key, start, days, kind, name, songs, picker, goals=None):
    picker.add_name(name, start, kind == 'Daily')
    entries = []
    for s in songs:
        path = '1 Official/' + s.path
        meta, notes = read_song(path)
        entry = {'path': path, **meta, 'game': path.split('/')[2]}
        if key in NEEDS_NOTES:
            entry['notes'] = notes
        entries.append(entry)
    entries = [{**entry, **changes} for changes in picker.settings[key].get('rounds', [{}]) for entry in entries]
    challenge = {'id': f'{key}-{start}', 'kind': kind, 'type': TYPES[key][0], 'name': name, 'description': '',
                 'start': str(start), 'end': str(start + timedelta(days=days - 1)), 'limits': {},
                 **({'goals': goals} if goals else {}), 'songs': entries}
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
    settings, ids, used, problems = load_limits(), set(), collections.defaultdict(list), []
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
            rounds = settings[key].get('rounds', [{}])
            each = len(songs) // len(rounds)
            if [{k: v for k, v in s.items() if k in ROUND_VALUES} for s in c['songs']] != [x for x in rounds for _ in range(each)]:
                say('wrong rounds')
            if [s['path'] for s in c['songs']] != [s['path'] for s in c['songs'][:each]] * len(rounds):
                say('the rounds have different songs')
            songs = songs[:each]
            for s in c['songs'][:each]:
                if key not in CHECKLISTS:
                    if any(abs(start - d) < GAP for d in used[s['path']]):
                        say(f'song used twice within {GAP.days // 7} weeks: {s["path"]}')
                    used[s['path']].append(start)
                if not os.path.exists(os.path.join(SONGS, s['path'])):
                    say(f'missing {s["path"]}')
                    continue
                meta, notes = read_song(s['path'])
                if any(s[k] != v for k, v in meta.items()):
                    say(f'metadata differs: {s["path"]}')
                if ('notes' in s) != (key in NEEDS_NOTES) or s.get('notes', notes) != notes:
                    say(f'wrong notes: {s["path"]}')
            if key in CHECKLISTS:
                board = {b[0]: b[2] for b in BOARDS + QUICK_BOARDS}[c['name']]
                if len({s['path'] for s in c['songs']}) != len(songs) or None in songs or len(c['goals']) != len(board):
                    say('songs or goals are wrong')
                    continue
                for goal, (text, test, target) in zip(c['goals'], board):
                    fit = [n for n, s in enumerate(songs) if test(s)]
                    if goal != {'text': text, **({'songs': fit} if 'songs' in goal else {}), **target} or len(fit) < 4:
                        say(f'goal "{goal["text"]}" does not match its board or has few songs')
                    if 'songs' not in goal and len(fit) != len(songs):
                        say(f'goal "{goal["text"]}" does not fit every song')
                named[c['name']].append(start)
                continue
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
            if key in ('climb', 'artist', 'genre', 'nosafetynet', 'ironset', 'oneshotclimb', 'stepup') and ratings != sorted(ratings):
                say('not in rising difficulty')
            if key in TESTS and not TESTS[key](songs) or key in ('strikes', 'oneshotstrikes') and max(ratings) > 2 \
                    or key in ONE_SONG and not ONE_SONG[key][1](songs[0]):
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
    ap.add_argument('--add', nargs='+', metavar='TYPE', choices=list(TYPES)[2:],
                    help='add one challenge of each of these long types to existing weeks')
    ap.add_argument('--seed', type=int, default=1)
    ap.add_argument('--force', action='store_true', help='replace existing weeks')
    ap.add_argument('--regenerate', action='store_true', help='pick new songs for all existing challenges')
    ap.add_argument('--keep', nargs='+', metavar='ID', help='challenges that --regenerate leaves alone')
    ap.add_argument('--update-limits', action='store_true')
    ap.add_argument('--check', action='store_true')
    args = ap.parse_args()
    if args.update_limits:
        update_limits()
    elif args.check:
        check()
    elif args.regenerate and args.keep:
        regenerate(args)
    elif args.start and args.add:
        add(args)
    elif args.start:
        make(args)
    else:
        ap.error('--start, --regenerate with --keep, --update-limits or --check is needed')


if __name__ == '__main__':
    main()
