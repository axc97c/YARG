"""Makes the song list of every tour in Data/tours, from the themes, games, set lists or setlist in the tour's own file.

    py Tools/tour/make_song_lists.py             make all lists
    py Tools/tour/make_song_lists.py west-coast  make only this one

Only the files in Data/tours/songs are written. The other files are edited by hand and never touched.
"""
import json, os, re, struct, sys
from concurrent.futures import ProcessPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'challenges'))
sys.dont_write_bytecode = True
import library
from make_challenges import DATA, read_song
from themes import THEMES

gr = library.gr
OUT = os.path.join(DATA, 'tours')
FILTERS = {name: rule[1] for name, rule, _ in THEMES}


def read_midi(data):
    """Returns the resolution, and (start, length) of Hard notes, star power, solos, and the number of sections."""
    resolution, pos, tracks = struct.unpack('>H', data[12:14])[0], 8 + struct.unpack('>I', data[4:8])[0], {}

    def number(i):
        value = 0
        while True:
            byte = data[i]
            i += 1
            value = value << 7 | byte & 127
            if byte < 128:
                return value, i

    while pos + 8 <= len(data):
        size = struct.unpack('>I', data[pos + 4:pos + 8])[0]
        if pos + 8 + size > len(data):
            break
        i, end = pos + 8, pos + 8 + size
        pos, tick, status, name, held, notes, sections = end, 0, 0, '', {}, [], 0
        while i < end:
            delta, i = number(i)
            tick += delta
            if data[i] >= 0x80:
                status_byte = data[i]
                i += 1
            else:
                status_byte = status
            if status_byte == 0xFF:
                kind = data[i]
                length, i = number(i + 1)
                text = data[i:i + length]
                if kind == 3 and not name:
                    name = text.decode('latin-1').strip()
                elif text.startswith((b'[section', b'[prc_', b'section')):
                    sections += 1
                i += length
            elif status_byte in (0xF0, 0xF7):
                length, i = number(i)
                i += length
            else:
                status, pitch = status_byte, data[i]
                if status >> 4 == 9 and data[i + 1]:
                    held[pitch] = tick
                elif status >> 4 in (8, 9) and pitch in held:
                    notes.append((held.pop(pitch), pitch, tick))
                i += 1 if status >> 4 in (12, 13) else 2
        tracks[name] = notes, sections

    guitar = (tracks.get('PART GUITAR') or tracks.get('T1 GEMS') or ([], 0))[0]
    hard = [(start, end - start) for start, pitch, end in guitar if 84 <= pitch <= 88]
    star_power = [(start, end) for start, pitch, end in guitar if pitch == 116]
    solos = [(start, end) for start, pitch, end in guitar if pitch == 103]
    if not star_power:      # the oldest charts mark star power like later ones mark solos
        star_power, solos = solos, []
    return resolution, hard, star_power, solos, tracks.get('EVENTS', ([], 0))[1]


def read_chart(data):
    text = data.decode('utf-8-sig', 'replace')
    parts = dict(re.findall(r'\[(\w+)\]\s*\{(.*?)\n?\}', text, re.S))
    resolution, guitar = int(re.search(r'Resolution\s*=\s*(\d+)', parts['Song'])[1]), parts.get('HardSingle', '')
    hard = [(int(tick), int(length)) for tick, fret, length in re.findall(r'(\d+)\s*=\s*N\s+(\d+)\s+(\d+)', guitar)
            if int(fret) <= 4 or fret == '7']
    star_power = [(int(tick), int(tick) + int(length)) for tick, length in re.findall(r'(\d+)\s*=\s*S\s+2\s+(\d+)', guitar)]
    both = parts.get('ExpertSingle', '') + guitar + ' '
    starts = sorted({int(tick) for tick in re.findall(r'(\d+)\s*=\s*E\s+"?solo"?\s', both)})
    ends = sorted({int(tick) for tick in re.findall(r'(\d+)\s*=\s*E\s+"?soloend', both)})
    return resolution, hard, star_power, list(zip(starts, ends)), len(re.findall(r'"\[?section', parts.get('Events', '')))


def measure(path):
    """What objectives need to know about the Hard guitar chart, and what identifies the song."""
    with open(os.path.join(gr.ROOT, path), 'rb') as file:
        sng = gr.Sng(file)
        data = sng.read_chart(file)
    midi = sng.chart[0].lower().startswith('notes.mid')
    resolution, hard, star_power, solos, sections = (read_midi if midi else read_chart)(data)
    chords = {}
    for tick, length in hard:
        chords[tick] = max(length, chords.get(tick, 0))
    count = lambda parts: sum(any(start <= tick < end for start, end in parts) for tick in chords)
    return read_song('1 Official/' + path)[0], {
        'starPowerPhrases': sum(any(start <= tick < end for tick in chords) for start, end in star_power),
        'soloNotes': count(solos),
        'longNotes': sum(length >= resolution for length in chords.values()),
        'sections': sections,
    }


def names_in_sets(tour):
    return {name for stop in tour['stops'] for set_ in stop.get('sets', []) for name in set_['songs']}


def pick(tour, songs, rules):
    if 'setlist' in tour:
        by_name = {f'{song.artist} - {song.title}': song for song in songs}
        return [by_name[name] for name in tour['setlist']]
    ratings = [rating for stop in tour['stops'] for rating in stop['gigs']]
    low, high = min(ratings) + rules['songs']['safe']['rating'], max(ratings) + rules['songs']['bold']['rating']
    themes = [FILTERS[name] for name in tour.get('songThemes', [])]
    games = tour.get('songGames')
    return [song for song in songs if f'{song.artist} - {song.title}' in names_in_sets(tour) or
            song.game != 'Rock Band Network' and low <= song.rating <= high and
            (not themes or any(theme(song) for theme in themes)) and (not games or song.game in games)]


def main():
    read = lambda name: json.load(open(os.path.join(OUT, name), encoding='utf-8'))
    rules = read('rules.json')
    tours = [read('tours/' + name) for name in sorted(os.listdir(os.path.join(OUT, 'tours')))]
    if len(sys.argv) > 1:
        tours = [tour for tour in tours if tour['id'] in sys.argv[1:]]
    songs = library.songs()
    lists = {tour['id']: pick(tour, songs, rules) for tour in tours}

    paths = sorted({song.path for chosen in lists.values() for song in chosen})
    with ProcessPoolExecutor() as pool:
        measured = dict(zip(paths, pool.map(measure, paths, chunksize=20)))

    os.makedirs(os.path.join(OUT, 'songs'), exist_ok=True)
    for tour in tours:
        chosen, named = lists[tour['id']], names_in_sets(tour)
        lines = []
        for song in chosen:
            version, chart = measured[song.path]
            name = f'{song.artist} - {song.title}'
            lines.append('  ' + json.dumps({
                'path': '1 Official/' + song.path, **version, 'band': song.artist_key, 'year': song.year, 'rating': song.rating,
                # Well known enough for the end of a tour: it was on a disc, not only sold separately. Epic Games' own are jingles
                'famous': song.in_both or not song.dlc and song.artist != 'Epic Games', **chart, **({'name': name} if name in named else {})}, ensure_ascii=False))
        with open(os.path.join(OUT, 'songs', tour['id'] + '.json'), 'w', encoding='utf-8', newline='\n') as file:
            file.write('[\n' + ',\n'.join(lines) + '\n]\n')
        print(f"{tour['id']}: {len(chosen)} songs")


if __name__ == '__main__':
    main()
