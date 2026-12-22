"""Generates docs/challenge-samples.md: the challenge themes plus three sample sets for each challenge idea.

  py Tools/challenges/sample_sets.py

Reads the official songs in E:\\Games\\RockHero\\Songs. The same seed and library give the same sets.
"""
import os, random, re, struct, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import library, themes
from themes import GENRES, THEMES, both, genre, title, years
import guitar_ratings as gr
import copied_difficulties as cd

OUT = os.path.join(HERE, '..', '..', 'docs', 'challenge-samples.md')
FILTERS = {name: f for name, f, _ in THEMES}
rng = random.Random(2027)
used = set()                                    # songs already in a sample, so the document shows variety
out = []


def clock(seconds):
    return f'{seconds // 60}:{seconds % 60:02}'


def pool(name):
    return [s for s in MAIN if FILTERS[name][1](s)]


def pick(songs, ratings, cap=None, one_per_artist=True):
    """One song per wanted rating, as close as the pool allows. cap = most minutes of music."""
    best = None
    for _ in range(300):
        chosen, seen = [], set()
        for want in ratings:
            free = [s for s in songs if s.key not in used and s not in chosen
                    and not (one_per_artist and s.artist_key in seen)]
            if not free:
                raise ValueError('pool too small')
            # Songs from a disc or in both game families are the ones people know, so lean towards them.
            song = min(free, key=lambda s: abs(s.rating - want) * 10 + 3 * (s.dlc and not s.in_both) + rng.random() * 6)
            chosen.append(song)
            seen.add(song.artist_key)
        minutes = sum(s.length for s in chosen) / 60
        if best is None or minutes < best[0]:
            best = minutes, chosen
        if cap is None or minutes <= cap:
            best = minutes, chosen
            break
    used.update(s.key for s in best[1])
    return best[1]


def rising(songs):
    return sorted(songs, key=lambda s: (s.rating, s.speed))


def table(songs, extra=None):
    """extra = (heading, one value per song)"""
    head = ['#', 'Song', 'Artist', 'Year', 'Rating', 'Length', 'From'] + ([extra[0]] if extra else [])
    out.append('| ' + ' | '.join(head) + ' |')
    out.append('|' + '---|' * len(head))
    for i, s in enumerate(songs):
        source = s.game.replace('Guitar Hero', 'GH').replace('Rock Band', 'RB') + (' DLC' if s.dlc else '')
        row = [i + 1, s.title, s.artist, s.year, s.rating, clock(s.length), source] + ([extra[1][i]] if extra else [])
        out.append('| ' + ' | '.join(str(v).replace('|', '/') for v in row) + ' |')
    out.append('')


def idea(number, name, text):
    out.extend([f'## {number}. {name}', '', text, ''])


def sample(tag, name, line, songs=None):
    minutes = f' {round(sum(s.length for s in songs) / 60)} min of music.' if songs and len(songs) > 3 else ''
    out.extend([f'**{tag}: {name}.** {line}{minutes}', ''])


def simple(number, names, ratings, line, cap=None, order=None, extra=None):
    """Three sets with the same rules on different themes. line and extra can depend on the songs."""
    for letter, name in zip('ABC', names):
        songs = pick(pool(name), ratings, cap)
        songs = order(songs) if order else songs
        sample(f'{number}{letter}', name, line(songs) if callable(line) else line, songs)
        table(songs, extra(songs) if extra else None)


# ---------------------------------------------------------------- practice sections, for Section Sprint
def sections(song):
    """[(name, seconds)] from the chart's practice sections."""
    with open(os.path.join(gr.ROOT, song.path), 'rb') as f:
        sng = gr.Sng(f)
        data = sng.read_chart(f)
    marks, tempos = [], []
    if sng.chart[0].lower().endswith('.chart'):
        text = data.decode('utf-8-sig', 'replace')
        resolution = int(re.search(r'Resolution\s*=\s*(\d+)', text)[1])
        tempos = [(int(t), 6e10 / int(v)) for t, v in re.findall(r'(\d+)\s*=\s*B\s+(\d+)', text)]
        marks = [(int(t), n) for t, n in re.findall(r'(\d+)\s*=\s*E\s+"\[?(?:section|prc)[ _]([^"\]]+)', text)]
    else:
        resolution = struct.unpack('>H', data[12:14])[0]
        pos = 8 + struct.unpack('>I', data[4:8])[0]
        while pos + 8 <= len(data):
            end = pos + 8 + struct.unpack('>I', data[pos + 4:pos + 8])[0]
            for e in cd.parse_track(data, pos + 8, end)[0]:
                body = data[e.body:e.end]
                if e.status == 0xFF and e.pitch == 0x51:
                    tempos.append((e.tick, int.from_bytes(body[-3:], 'big')))
                elif e.status == 0xFF and (m := re.search(rb'\[(?:section|prc)[ _]([^\]]+)\]', body)):
                    marks.append((e.tick, m[1].decode('latin-1')))
            pos = end
    seconds = gr.tick_to_seconds(tempos, resolution)
    marks = sorted(set(marks))
    return [(tidy(n), round(seconds(b) - seconds(a))) for (a, n), (b, _) in zip(marks, marks[1:])]


def tidy(name):
    words = {'gtr': 'guitar', 'vox': 'vocal', 'drm': 'drum', 'prechorus': 'pre-chorus', 'keyb': 'keyboard'}
    return ' '.join(words.get(w, w) for w in name.replace('_', ' ').lower().split()).capitalize()


# ---------------------------------------------------------------- the ideas
def write_ideas():
    idea(1, 'Marathon', '12 themed songs. Goal: 48 of 60 stars. Songs can be replayed; the best result counts.')
    simple(1, ['Eighties Night', 'Heavy Metal Thunder', 'Rock About Rock'], [1, 2, 2, 3, 3, 4, 3, 2, 3, 4, 4, 5],
           'Goal: 48 stars.', cap=52)

    idea(2, 'The Climb', '10 songs, easiest to hardest, with three retries for the whole run. When they run out, the '
         'run ends and the highest song reached is saved.')
    simple(2, ['Best of British', 'Crossover Hits', 'Noughties Mixtape'], [0, 1, 1, 2, 2, 3, 3, 4, 5, 6],
           'Goal: reach song 10 and finish it.', cap=45, order=rising)

    idea('3a', 'Artist Spotlight', '5-8 songs by one band, hardest last. Goal: an average of 4 stars.')
    for letter, name, n in (('A', 'Foo Fighters', 6), ('B', 'Queen', 7), ('C', 'Green Day', 8)):
        shape = [1, 2, 2, 3, 3, 4, 4, 5][8 - n:]
        songs = rising(pick([s for s in MAIN if s.artist_key == themes.artist_key(name)], shape, one_per_artist=False))
        sample(f'3a-{letter}', name, f'Goal: {n * 4} of {n * 5} stars.', songs)
        table(songs)

    idea('3b', 'Genre Spotlight', 'The same as Artist Spotlight, with one genre and a different band for every song.')
    for letter, name, n in (('A', 'Punk', 8), ('B', 'Grunge', 6), ('C', 'New wave', 7)):
        songs = rising(pick([s for s in MAIN if genre(name)[1](s)], [1, 2, 2, 3, 3, 4, 4, 5][8 - n:]))
        sample(f'3b-{letter}', name, f'Goal: {n * 4} of {n * 5} stars.', songs)
        table(songs)

    idea(4, 'Through the Years', 'Five songs, one per decade from the 70s to the 2010s, played in order. '
         'Goal: 21 of 25 stars.')
    for letter, name in zip('ABC', ('Heavy Metal Thunder', 'Love Hurts', 'Pop Goes the Guitar')):
        songs = [pick([s for s in pool(name) if years(d, d + 9)[1](s) and s.artist_key not in seen], [r])[0]
                 for seen in [set()] for d, r in zip(range(1970, 2020, 10), (2, 2, 3, 3, 4))]
        sample(f'4{letter}', name, 'Goal: 21 stars.', songs)
        table(songs)

    idea(5, 'Mastery', 'Three songs, three rounds each. Round 1 needs 85%, round 2 needs 90%, round 3 needs 95%. '
         'A round can be retried.')
    simple(5, ['Legends of Rock', 'Nineties Kids', 'Seventies Rewind'], [2, 3, 3],
           lambda s: f'Goal: all nine rounds, about {round(sum(x.length for x in s) / 20)} min in total.')

    idea(6, 'Step Up', 'Four songs at your usual difficulty with 4 stars, then the same four one difficulty higher '
         'with 3 stars.')
    simple(6, ['Start a Band', 'Eyeliner & Feelings', 'Down Under'], [1, 1, 2, 2], 'Each song is played twice.')

    checklist()

    idea(8, 'Point Bank', 'Reach a star total with any songs that fit the theme. Each song counts once, with its best '
         'result. The songs listed are only suggestions.')
    for letter, name, goal in (('A', 'Seattle Sound', 50), ('B', 'Indie Disco', 50), ('C', 'Class of 2007', 50)):
        songs = pick(pool(name), [1, 2, 2, 3, 3, 4], one_per_artist=name != 'Seattle Sound')
        sample(f'8{letter}', name, f'Goal: {goal} stars from {len(pool(name))} songs that fit, so 10 songs at the '
               f'very least. Suggestions:')
        table(songs)

    idea(9, 'Five-Star Hunt', 'Get 5 stars on any three of the ten songs. Unlimited tries.')
    simple(9, ['Alternative Nation', 'Women Up Front', 'Playing with Fire'], [1, 1, 1, 2, 2, 2, 2, 3, 3, 3],
           'Goal: three songs with 5 stars.')

    idea(10, 'Three Strikes', 'Trial. Five songs at 90% accuracy each. The third miss of that target ends the run and '
         'sends you back to song one.')
    simple(10, ['Synths & Skinny Ties', 'By the Numbers', 'Sixties Flashback'], [0, 1, 1, 1, 2],
           'Pass: at least three of five songs at 90%.')

    idea(11, 'Miss Budget', 'Trial. Five songs with one shared number of misses. The budget is 6% of the notes in the '
         'set, so it scales with the difficulty you play.')

    def budget(songs):
        hard, expert = (round(sum(s.notes[d] for s in songs) * .06 / 5) * 5 for d in 'HX')
        return f'Budget: {hard} misses on Hard, {expert} on Expert.'
    simple(11, ['Classic Rock Radio', 'Animal House', 'Nu Metal Nation'], [1, 2, 2, 3, 3], budget,
           extra=lambda songs: ('Notes (Hard)', [s.notes['H'] for s in songs]))

    idea(12, 'The Wall', 'Trial. One brutal song. Finish it without failing.')
    simple(12, ['Guitar Gods', 'Old School Metal', 'Epics'], [6], 'Pass: reach the end.')

    idea(13, 'No Safety Net', 'Trial. Five songs without star power. Pass: finish all five.')
    simple(13, ['Weather Warning', 'Where It All Began', 'Three Chords'], [2, 2, 3, 3, 4], 'Star power is off.', order=rising)

    idea(14, 'Iron Set', 'Trial. Eight songs sharing one crowd meter, which carries over from song to song.')
    simple(14, ['Songs After Dark', 'Alternative Nation', 'Paint It Black'], [1, 2, 2, 2, 3, 3, 3, 4],
           'Pass: finish song 8 with the meter above zero.', cap=36)

    idea(15, 'Power Hour', 'Earn as many stars as you can before the time runs out, choosing from the list. Only playing '
         'time counts. Each song counts once, so short songs are worth more per minute.')
    for letter, name, limit, n, goal in (('A', 'Short & Sharp', 15, 10, 20), ('B', 'Crossover Hits', 30, 14, 30),
                                         ('C', 'Nineties Kids', 60, 22, 58)):
        songs = pick(pool(name), ([1, 2, 2, 3, 3, 4] * 4)[:n])
        sample(f'15{letter}', name, f'{limit} minutes, goal {goal} stars. The list has more than you can fit in.', songs)
        table(songs)

    idea(16, 'Speed Ladder', 'One song. Clear it with 4 stars and it gets 5% faster. Goal: clear 120%, which is five '
         'clears.')
    simple(16, ['Seventies Rewind', 'Nineties Kids', 'Indie Disco'], [2],
           lambda s: f'About {round(sum(s[0].length / (1 + k * .05) for k in range(5)) / 60)} min if every clear is '
                     f'first try.')

    idea(17, 'Five-Star Countdown', 'One song and a time limit. Get 5 stars before it runs out.')
    simple(17, ['Eighties Night', 'Noughties Mixtape', 'Best of British'], [2],
           lambda s: f'Limit: {round(s[0].length * 4 / 60)} minutes, enough for four full tries.')

    exact_time()

    idea(19, 'Beat the Clock', 'Start with 5:00. Playing time counts down, every 25 clean notes in a row adds 5 seconds '
         'and every miss takes 1 second. Songs follow each other until the clock hits zero.')
    simple(19, ['On the Road', 'Start a Band', 'Highway to Hell'], [1, 2, 2, 3, 3, 4, 4, 5],
           'Goal: clear song 4. The queue continues up to song 8.', order=rising)

    idea(20, 'Section Sprint', 'Ten short sections from ten songs, in 5 minutes. A section is cleared at 90%; otherwise '
         'it goes to the back of the queue. Goal: clear six.')
    for letter, name in zip('ABC', ('Legends of Rock', 'Classic Rock Radio', 'Noughties Mixtape')):
        candidates = pool(name)
        while True:
            songs, parts = pick(candidates, [1, 2, 2, 2, 3, 3, 3, 4, 4, 5] * 2), []
            for s in songs:
                fits = [p for p in sections(s)[1:] if 20 <= p[1] <= 35 and not re.search('ending|outro|drum|vocal|bass', p[0], re.I)]
                parts.append(rng.choice(fits) if fits else None)
            both_ = [(s, p) for s, p in zip(songs, parts) if p][:10]
            if len(both_) == 10:
                break
        sample(f'20{letter}', name, f'{round(sum(p[1] for _, p in both_) / 60, 1)} min of sections if each is cleared '
               f'first try.')
        table([s for s, _ in both_], ('Section', [f'{p[0]} ({p[1]}s)' for _, p in both_]))

    idea(21, 'Mystery Setlist', 'A twist for any setlist idea: you only see a clue until you reach the song. Shown here '
         'on six-song sets. The clues are generated from the song data.')

    def clues(songs):
        texts = []
        for s in songs:
            words = re.findall(r"[\w'&]+", re.sub(r'\(.*?\)', '', s.title))
            group = next((g for g, names in GENRES.items() if s.genre in names), 'Rock')
            texts.append(f'{group} from the {s.year // 10 * 10}s. {len(words)} word{"s" * (len(words) != 1)}, '
                         f'starts with "{words[0][0].upper()}". Artist starts with "{s.artist[0].upper()}".')
        return 'Clue', texts
    simple(21, ['Crossover Hits', 'One Word Wonders', 'Pop Goes the Guitar'], [1, 2, 2, 3, 3, 4],
           'Goal: 24 of 30 stars.', extra=clues)

    idea(22, 'One Shot', 'A twist for any Trial: a single attempt, ever. Leaving the run counts as a fail.')
    for letter, name, base, ratings, line in (
            ('A', 'Old School Metal', 'Three Strikes', [1, 2, 2, 2, 3], 'Pass: at least three of five songs at 90%.'),
            ('B', 'Crossover Hits', 'The Climb', [1, 2, 2, 3, 4, 5], 'No retries. Pass: finish all six songs.'),
            ('C', 'Guitar Gods', 'The Wall', [5], 'Pass: finish the song.')):
        songs = rising(pick(pool(name), ratings))
        sample(f'22{letter}', f'{name} ({base})', line, songs)
        table(songs)


def exact_time():
    idea(18, 'Exact Time', 'Choose songs from the list so they add up to as close to 20:00 as you can, then play them. '
         'Pass: within 10 seconds, with an average of 4 stars.')
    for letter, name in zip('ABC', ('Class of 1991', 'Animal House', 'Get Down')):
        songs = pick(pool(name), [1, 2, 2, 2, 3, 3, 3, 4, 4, 2], one_per_artist=name != 'Class of 1991')
        totals = [sum(s.length for i, s in enumerate(songs) if bits >> i & 1) for bits in range(1 << len(songs))]
        good = sum(abs(t - 1200) <= 10 for t in totals)
        sample(f'18{letter}', name, f'{good} different setlists land within 10 seconds.')
        table(songs)


def checklist():
    from checklists import BOARDS, INTRO
    idea(7, 'Checklist', INTRO)
    for letter, (name, line, goals) in zip('ABC', BOARDS):
        sample(f'7{letter}', name, line)
        out.extend(['| # | Goal | Songs that fit | Examples |', '|---|---|---|---|'])
        for i, (text, test, _) in enumerate(goals, 1):
            fits = [s for s in MAIN if test(s)]
            if len(fits) == len(MAIN):
                out.append(f'| {i} | {text} | any | |')
                continue
            known = [s for s in fits if s.key not in used and s.rating <= 4 and (s.in_both or not s.dlc)] or fits
            shown = rng.sample(known, min(2, len(known)))
            out.append(f'| {i} | {text} | {len(fits)} | ' + '; '.join(f'{s.artist} - {s.title}' for s in shown) + ' |')
        out.append('')


def write_themes():
    out.extend(['## Themes', '',
                f'{len(THEMES)} themes. Each is a filter that runs on the song data, so new songs join by themselves. '
                f'"Songs" and "Bands" show how much each theme has to pick from. "Easy / Mid / Hard" counts songs rated '
                f'0-2, 3-4 and 5-6.', '',
                '| # | Theme | Filter | Songs | Bands | Easy / Mid / Hard |', '|---|---|---|---|---|---|'])
    for i, (name, (text, test), network) in enumerate(THEMES, 1):
        fits = [s for s in (ALL if network else MAIN) if test(s)]
        split = [sum(lo <= s.rating <= hi for s in fits) for lo, hi in ((0, 2), (3, 4), (5, 6))]
        out.append(f'| {i} | {name} | {text} | {len(fits)} | {len({s.artist_key for s in fits})} | '
                   f'{" / ".join(map(str, split))} |')
    out.extend(['', '**Genre groups.** The library has over 150 genre tags, so the filters use these groups:', ''])
    out.extend(f'- **{g}:** {", ".join(sorted(tags))}' for g, tags in GENRES.items())
    out.append('')


def main():
    global ALL, MAIN
    ALL = library.songs()
    MAIN = [s for s in ALL if s.game != 'Rock Band Network']
    out.extend(['# Challenge themes and sample sets', '',
                'For review. The rules are in [challenges.md](challenges.md). This file is generated by '
                '`Tools/challenges/sample_sets.py`, so note changes against the set number (such as 2B) and they go into '
                'the generator.', '',
                f'- **Songs:** Official only: {len(MAIN):,} different songs with a guitar part, plus '
                f'{len(ALL) - len(MAIN):,} from Rock Band Network that only the Hidden Gems theme uses. Co-op versions, '
                f'guitar battles, medleys, holiday songs and duplicate versions are left out.',
                '- **Rating:** guitar difficulty from 0 (easiest) to 6. Songs from GH1, GH2, GH3, 80s, Aerosmith and On '
                'Tour use ratings estimated from their charts.',
                '- **Year:** the earliest year tagged on any version of the song. Some tags in the library are wrong, so flag any that '
                'look off.',
                '- **Length:** music only. Menus and loading add to it.',
                '- **No song appears in two sample sets.** Checklist examples are the exception.', ''])
    write_themes()
    out.extend(['# Sample sets', ''])
    write_ideas()
    with open(OUT, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(out).rstrip() + '\n')
    print(f'{len(MAIN)} + {len(ALL) - len(MAIN)} songs, {len(used)} used, {len(out)} lines')


if __name__ == '__main__':
    main()
