"""The sample Checklist boards: goals as (text, song filter)."""
from themes import FILTER_BY_NAME as T, artists, both, genre, rule, title, years

INTRO = '''Complete any 8 of 12 goals. Every goal is a filter plus a target, so you choose the songs, and the game lists what
fits. How it could grow:

- **One song can tick several goals.** Finding a song that covers three at once is the fun part, and it cuts the time.
- **Goal types:** finish it, reach 4 or 5 stars, reach an accuracy, hold a note streak, play a number of songs, or play
  a new song.
- **Three sizes:** Quick (any 5 of 8), Standard (any 8 of 12) and Big (12 of 16).
- **Bingo:** the same goals on a 4x4 grid, where two complete lines win. Position matters, so it plays differently.
- **Passport:** one song from each of eight games, with a stamp for each.'''


def rated(low, high):
    return lambda s: low <= s.rating <= high


def fits(*tests):
    return lambda s: all(t(s) for t in tests)


def anything(s):
    return True


BOARDS = [
    ('Tour of the Library', 'Complete 8 of 12. A bit of everything, for a first board.', [
        ('4 stars on a song from the 60s', years(1960, 1969)[1]),
        ('4 stars on a song from the 2010s', years(2010, 2019)[1]),
        ('Finish a metal song rated 4 or higher', fits(T['Heavy Metal Thunder'], rated(4, 6))),
        ('4 stars on a punk song', T['Three Chords']),
        ('Finish a song over 6:30', T['Epics']),
        ('5 stars on a song under 2:45', T['Short & Sharp']),
        ('95% on any song rated 0 or 1', rated(0, 1)),
        ('4 stars on a song from Guitar Hero 1 or 2', T['Where It All Began']),
        ('4 stars on a soul, funk or disco song', T['Get Down']),
        ('Finish a song rated 6', rated(6, 6)),
        ('200-note streak in any song', anything),
        ('4 stars on a song you have never played', anything),
    ]),
    ('Word Search', 'Complete 8 of 12. Every goal is about the title or the band name.', [
        ('4 stars on a song with a colour in the title', T['Paint It Black']),
        ('4 stars on a song with a number in the title', T['Count Me In']),
        ('4 stars on a song with an animal in the title', T['Animal House']),
        ('4 stars on a song with weather in the title', T['Weather Warning']),
        ('4 stars on a song about fire', T['Playing with Fire']),
        ('4 stars on a song about the night', T['Songs After Dark']),
        ('Finish a song about heaven or hell', T['Highway to Hell']),
        ('5 stars on a song with a one-word title', T['One Word Wonders']),
        ('4 stars on a song by a band with a number in its name', T['By the Numbers']),
        ('4 stars on a song with "rock" in the title', title('rock|rocks|rockin')[1]),
        ('4 stars on a song whose title is a question', lambda s: s.title.rstrip(' )').endswith('?')),
        ('4 stars on a song and artist that start with the same letter',
         lambda s: s.title[0].lower() == s.artist[0].lower() and s.title[0].isalpha()),
    ]),
    ('Guitar School', 'Complete 8 of 12. Every goal practises something.', [
        ('90% on a chord-heavy song (over 80% chords)', T['Chord Crunch']),
        ('90% on a fast single-note song (Finger Gym theme, rated 5)', fits(T['Finger Gym'], rated(5, 5))),
        ('95% on a song rated 2', rated(2, 2)),
        ('90% on a song rated 4', rated(4, 4)),
        ('4 stars on a song rated 5', rated(5, 5)),
        ('5 stars on any song rated 3 or higher', rated(3, 6)),
        ('300-note streak in any song', anything),
        ('4 stars one difficulty above your usual', rated(0, 3)),
        ('4 stars at 110% speed', rated(0, 3)),
        ('Beat your own best score on any song', anything),
        ('4 stars on a Guitar Gods song', T['Guitar Gods']),
        ('Finish a song over 6:30 with 90%', T['Epics']),
    ]),
]
