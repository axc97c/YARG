"""Loads the official songs with a guitar chart, one version per song, with what the challenge filters need."""
import os, re, sys
from concurrent.futures import ProcessPoolExecutor
from dataclasses import dataclass

sys.path.insert(0, r'D:\Projects\RockHero\Tools\GuitarRatings')
import guitar_ratings as gr
from themes import artist_key

SKIP = re.compile(r'co-?op\b|guitar battle|guitar duel|\bbattle vs|medley|full album|drum exercises|beenox|\(career\)|^2112 pt|'
                  r'christmas|xmas|hanukkah|herald angels|three kings|carol of the bells|winterfest', re.I)       # too few holiday songs for a theme
NEWER_GAMES = 'Fortnite Festival', 'Stage Tour'      # their charts give way to those of the band games
ON_TOUR = ('Guitar Hero On Tour', 'Guitar Hero On Tour - Decades', 'Guitar Hero On Tour - Modern Hits')


# Wrong year tags that no other version of the song corrects.
YEARS = {('Rick Springfield', "Jessie's Girl"): 1981, ('Nazareth', 'Hair of the Dog'): 1975,
         ('Blue Oyster Cult', "Burnin' for You"): 1981, ('Edgar Winter', 'Free Ride'): 1972,
         ('The Sex Pistols', 'Anarchy In The UK'): 1976, ('The Sex Pistols', 'Pretty Vacant'): 1977,
         ('Sublime', 'What I Got'): 1996, ('No Doubt', "It's My Life"): 2003, ('No Doubt', 'Ex-Girlfriend'): 2000,
         ('James Brown', 'I Got You (I Feel Good)'): 1965,
         ('The Beatles', 'Within You Without You / Tomorrow Never Knows'): 1967}
YEARS.update({('Styx', 'Renegade'): 1978, ('Devo', 'Girl U Want'): 1980, ('The Jam', 'Going Underground'): 1980,
              ('Nine Inch Nails', 'Wish'): 1992, ('Aerosmith', 'Make It'): 1973, ('The Who', 'The Seeker'): 1970,
              ('Dead Kennedys', 'Police Truck'): 1980, ('Spinal Tap', 'Big Bottom'): 1984,
              ('Alice Cooper', 'No More Mr. Nice Guy'): 1973, ('Ramones', "Rock 'n' Roll High School"): 1979,
              ('Otis Redding', "(Sittin' on the) Dock of the Bay (Take 2)"): 1968, ('Cream', 'Sunshine of Your Love'): 1967,
              ('Third Eye Blind', 'Graduate'): 1997, ('Depeche Mode', 'Policy of Truth'): 1990,
              ('Marilyn Manson', 'The Beautiful People'): 1996})
YEARS.update({('Bob Marley and the Wailers', t): y for t, y in {        # tagged with the year of the Legend compilation
    'Buffalo Soldier': 1983, 'Could You Be Loved': 1980, 'Exodus': 1977, 'I Shot the Sheriff': 1973, 'Is This Love': 1978,
    'Jamming': 1977, 'No Woman No Cry': 1974, 'One Love/People Get Ready': 1977, 'Redemption Song': 1980,
    'Satisfy My Soul': 1978, 'Stir It Up': 1973, 'Three Little Birds': 1977, 'Waiting in Vain': 1977,
    'Get Up, Stand Up': 1973}.items()})

# Bands whose genre tags put them in the wrong theme, such as Soundgarden in nu metal.
ARTIST_GENRES = {'soundgarden': 'grunge', 'mychemicalromance': 'emo'}

# The same song under another spelling of its artist or title: other spelling -> the one to use.
SAME = {('Queen & David Bowie', 'Under Pressure'): ('Queen', 'Under Pressure'),
        ('Motorhead', "(We Are) The Road Crew '08"): ('Motorhead', '(We Are) The Road Crew'),
        ('Motorhead', "Ace of Spades '08"): ('Motorhead', 'Ace of Spades'),
        ('Elton John', "Saturday Night's Alright for Fighting"): ('Elton John', "Saturday Night's Alright"),
        ('KISS', 'Rock and Roll All Night ft. Steve Ouimette'): ('KISS', 'Rock and Roll All Nite'),
        ('KISS', 'Rock and Roll All Night'): ('KISS', 'Rock and Roll All Nite'),
        ('Poison', "Ain't Nothin But A Good Time"): ('Poison', "Nothin' but a Good Time"),
        ('Judas Priest', "You've Got Another Thing Comin'"): ('Judas Priest', "You Got Another Thing Comin'"),
        ('Judas Priest', 'Electric Eye'): ('Judas Priest', 'The Hellion/Electric Eye'),
        ('Paul McCartney', 'Band on the Run'): ('Paul McCartney & Wings', 'Band on the Run'),
        ('Metallica', 'Suicide & Redemption K.H.'): ('Metallica', 'Suicide & Redemption J.H.'),
        ('Metallica', 'Suicide And Redemption J.K.H.'): ('Metallica', 'Suicide & Redemption J.H.'),
        ('Stevie Ray Vaughan', 'Pride & Joy'): ('Stevie Ray Vaughan and Double Trouble', 'Pride and Joy'),
        ('Pat Benetar', 'Hit Me With Your Best Shot'): ('Pat Benatar', 'Hit Me With Your Best Shot'),
        ('Jimi Hendrix', 'Foxy Lady'): ('Jimi Hendrix', 'Foxey Lady'),
        ('Joan Jett & the Blackhearts', 'I Love Rock & Roll'): ('Joan Jett & the Blackhearts', "I Love Rock N' Roll"),
        ('Pink', 'So What'): ('P!nk', 'So What'),
        ('Boston', 'Long Time'): ('Boston', 'Foreplay / Long Time'),
        ('Anberlin', 'Feel Good Drag'): ('Anberlin', 'The Feel Good Drag'),
        ('Edgar Winter', 'Free Ride'): ('The Edgar Winter Group', 'Free Ride'),
        ('A Flock of Seagulls', 'I Ran'): ('Flock of Seagulls', 'I Ran'),
        ('The Outlaws', 'Green Grass'): ('The Outlaws', 'Green Grass and High Tides')}


@dataclass
class Song:
    path: str
    title: str
    artist: str
    artist_key: str
    genre: str
    year: int
    game: str           # folder name without " DLC"
    dlc: bool
    rating: int
    length: int         # seconds
    notes: dict         # {'H'|'X': notes or chords to hit}
    speed: float        # busiest 10 seconds on Hard, in notes per second
    chords: float       # share of Hard notes that are chords
    in_both: bool = False

    @property
    def key(self):
        # "(Live)", "(Re-Record)", "v1" and similar are versions of the same song.
        return song_key(self.artist, self.title)


def song_key(artist, title):
    key = plain_key(artist, title)
    return SAME_KEYS.get(key, key)


def plain_key(artist, title):
    return artist_key(artist), re.sub(r'\(.*?\)|\bv\d\b|\W', '', title.lower().replace('&', 'and')) or title


SAME_KEYS = {plain_key(*a): plain_key(*b) for a, b in SAME.items()}


def load(path):
    with open(path, 'rb') as f:
        sng = gr.Sng(f)
        data = sng.read_chart(f)
    m = sng.meta
    parts = (gr.read_mid if sng.chart[0].lower().startswith('notes.mid') else gr.read_chart)(data)
    hard = gr.features(parts['H'])
    rating, length, year = m.get('diff_guitar', '-1').strip(), m.get('song_length', ''), re.findall(r'19[5-9]\d|20\d\d', m.get('year', ''))
    if not hard or rating in ('', '-1') or not length.isdigit():
        return None
    rel = os.path.relpath(path, gr.ROOT).replace('\\', '/')
    folder = rel.split('/')[1]
    clean = lambda s: re.sub(r'<.*?>', '', s).strip()
    artist = re.sub(r'\s*\((WaveGroup|Steve Ouimette)\)', '', clean(m['artist']))
    return Song(rel, clean(m['name']), artist, artist_key(artist), m.get('genre', '').strip().lower(), int(year[-1]) if year else 9999,
                folder.removesuffix(' DLC'), folder.endswith(' DLC'), min(int(rating), 6), int(length) // 1000,
                {d: len({round(t, 3) for t, _ in n}) for d, n in parts.items()}, hard[3], hard[10]), 'WaveGroup' in m['artist']


def songs():
    paths = [os.path.join(d, n) for d, _, names in os.walk(gr.ROOT) for n in names if n.lower().endswith('.sng')]
    with ProcessPoolExecutor() as pool:
        loaded = [s for s in pool.map(load, paths, chunksize=40) if s]
    versions = {}
    for song, cover in loaded:
        if not SKIP.search(song.title) and song.length >= 90:
            # Prefer original recordings, then studio versions, then the main games over Network, the handheld ones and the newer games.
            rank = (cover, 'live' in song.title.lower(), song.game == 'Rock Band Network', song.game in ON_TOUR,
                    song.game in NEWER_GAMES, song.path)
            versions.setdefault(song.key, []).append((rank, song))
    fixed = {song_key(*k): v for k, v in YEARS.items()}
    out = []
    for key, group in versions.items():
        best = min(group, key=lambda v: v[0])[1]
        families = {s.path.split('/')[0] for _, s in group if s.game != 'Rock Band Network'}
        best.in_both = {'Guitar Hero', 'Rock Band'} <= families      # and not counting the games in "Other"
        best.year = fixed.get(key) or min(s.year for _, s in group)     # live and re-recorded versions carry later years
        best.genre = ARTIST_GENRES.get(best.artist_key, best.genre)
        out.append(best)
    return sorted(out, key=lambda s: s.path)
