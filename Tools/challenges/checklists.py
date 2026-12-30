"""The Checklist boards. A goal is (text, song filter, targets); without targets the song only has to be finished.
Targets, as in the challenge files: stars, accuracy (0-100), streak, speed (1.1 = 110%), newSong, beatBest."""
from themes import FILTER_BY_NAME as T, artists, title, years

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


def game(*names):
    return lambda s: s.game in names


def band(names):
    return artists(names)[1]


FOUR, FIVE = {'stars': 4}, {'stars': 5}

# Complete 8 of 12.
BOARDS = [
    ('Tour of the Library', 'Complete 8 of 12. A bit of everything, for a first board.', [
        ('4 stars on a song from the 60s', years(1960, 1969)[1], FOUR),
        ('4 stars on a song from the 2010s', years(2010, 2019)[1], FOUR),
        ('Finish a metal song rated 4 or higher', fits(T['Heavy Metal Thunder'], rated(4, 6)), {}),
        ('4 stars on a punk song', T['Three Chords'], FOUR),
        ('Finish a song over 6:30', T['Epics'], {}),
        ('5 stars on a song under 2:45', T['Short & Sharp'], FIVE),
        ('95% on any song rated 0 or 1', rated(0, 1), {'accuracy': 95}),
        ('4 stars on a song from Guitar Hero 1 or 2', T['Where It All Began'], FOUR),
        ('4 stars on a soul, funk or disco song', T['Get Down'], FOUR),
        ('Finish a song rated 6', rated(6, 6), {}),
        ('200-note streak in any song', anything, {'streak': 200}),
        ('4 stars on a song you have never played', anything, {'stars': 4, 'newSong': True}),
    ]),
    ('Word Search', 'Complete 8 of 12. Every goal is about the title or the band name.', [
        ('4 stars on a song with a colour in the title', T['Paint It Black'], FOUR),
        ('4 stars on a song with a number in the title', T['Count Me In'], FOUR),
        ('4 stars on a song with an animal in the title', T['Animal House'], FOUR),
        ('4 stars on a song with weather in the title', T['Weather Warning'], FOUR),
        ('4 stars on a song about fire', T['Playing with Fire'], FOUR),
        ('4 stars on a song about the night', T['Songs After Dark'], FOUR),
        ('Finish a song about heaven or hell', T['Highway to Hell'], {}),
        ('5 stars on a song with a one-word title', T['One Word Wonders'], FIVE),
        ('4 stars on a song by a band with a number in its name', T['By the Numbers'], FOUR),
        ('4 stars on a song with "rock" in the title', title('rock|rocks|rockin')[1], FOUR),
        ('4 stars on a song whose title is a question', lambda s: s.title.rstrip(' )').endswith('?'), FOUR),
        ('4 stars on a song and artist that start with the same letter',
         lambda s: s.title[0].lower() == s.artist[0].lower() and s.title[0].isalpha(), FOUR),
    ]),
    ('Guitar School', 'Complete 8 of 12. Every goal practises something.', [
        ('90% on a chord-heavy song (over 80% chords)', T['Chord Crunch'], {'accuracy': 90}),
        ('90% on a fast single-note song (Finger Gym theme, rated 5)', fits(T['Finger Gym'], rated(5, 5)), {'accuracy': 90}),
        ('95% on a song rated 2', rated(2, 2), {'accuracy': 95}),
        ('90% on a song rated 4', rated(4, 4), {'accuracy': 90}),
        ('4 stars on a song rated 5', rated(5, 5), FOUR),
        ('5 stars on any song rated 3 or higher', rated(3, 6), FIVE),
        ('300-note streak in any song', anything, {'streak': 300}),
        ('98% on a song rated 0 or 1', rated(0, 1), {'accuracy': 98}),
        ('4 stars at 110% speed', rated(0, 3), {'stars': 4, 'speed': 1.1}),
        ('Beat your own best score on any song', anything, {'beatBest': True}),
        ('4 stars on a Guitar Gods song', T['Guitar Gods'], FOUR),
        ('Finish a song over 6:30 with 90%', T['Epics'], {'accuracy': 90}),
    ]),
    ('Passport', 'Complete 8 of 14. One song from each of eight games.', [
        ('4 stars on a song from Guitar Hero 1', game('Guitar Hero'), FOUR),
        ('4 stars on a song from Guitar Hero 2', game('Guitar Hero 2'), FOUR),
        ('4 stars on a song from Guitar Hero 3', game('Guitar Hero 3'), FOUR),
        ('4 stars on a song from Guitar Hero World Tour', game('Guitar Hero 4 World Tour'), FOUR),
        ('4 stars on a song from Guitar Hero 5', game('Guitar Hero 5'), FOUR),
        ('4 stars on a song from Warriors of Rock', game('Guitar Hero 6 Warriors of Rock'), FOUR),
        ('4 stars on a song from Band Hero', game('Band Hero'), FOUR),
        ('4 stars on a song from Guitar Hero Live', game('Guitar Hero 7 Live'), FOUR),
        ('4 stars on a song from Rock Band 1', game('Rock Band 1'), FOUR),
        ('4 stars on a song from Rock Band 2', game('Rock Band 2'), FOUR),
        ('4 stars on a song from Rock Band 3', game('Rock Band 3'), FOUR),
        ('4 stars on a song from Rock Band 4', game('Rock Band 4'), FOUR),
        ('4 stars on a song from Fortnite Festival', game('Fortnite Festival'), FOUR),
        ('4 stars on a song from Stage Tour', game('Stage Tour'), FOUR),
    ]),
    ('Festival Line-Up', 'Complete 8 of 12. Every goal is a headline band.', [
        ('4 stars on a Green Day song', band('Green Day'), FOUR),
        ('4 stars on a Foo Fighters song', band('Foo Fighters'), FOUR),
        ('4 stars on a Beatles song', band('The Beatles'), FOUR),
        ('4 stars on a Queen song', band('Queen'), FOUR),
        ('4 stars on a Red Hot Chili Peppers song', band('Red Hot Chili Peppers'), FOUR),
        ('4 stars on an Aerosmith song', band('Aerosmith'), FOUR),
        ('4 stars on a Nirvana song', band('Nirvana'), FOUR),
        ('4 stars on a Pearl Jam song', band('Pearl Jam'), FOUR),
        ('5 stars on a Weezer song', band('Weezer'), FIVE),
        ('5 stars on a Blink-182 song', band('Blink-182'), FIVE),
        ('Finish a Metallica song rated 4 or higher', fits(band('Metallica'), rated(4, 6)), {}),
        ('Finish a Van Halen song rated 4 or higher', fits(band('Van Halen'), rated(4, 6)), {}),
    ]),
]

# Complete 5 of 8.
QUICK_BOARDS = [
    ('Warm-Up', 'Complete 5 of 8. Nothing harder than a 3.', [
        ('5 stars on a song rated 0', rated(0, 0), FIVE),
        ('95% on a song rated 1', rated(1, 1), {'accuracy': 95}),
        ('4 stars on a song rated 2', rated(2, 2), FOUR),
        ('Finish a song rated 3', rated(3, 3), {}),
        ('4 stars on a song under 2:45', fits(T['Short & Sharp'], rated(0, 3)), FOUR),
        ('4 stars on a pop song', fits(T['Pop Goes the Guitar'], rated(0, 3)), FOUR),
        ('4 stars on a song from both Guitar Hero and Rock Band', fits(T['Crossover Hits'], rated(0, 3)), FOUR),
        ('100-note streak in any song', anything, {'streak': 100}),
    ]),
    ('Personal Trainer', 'Complete 5 of 8. You against your own scores.', [
        ('Beat your own best score on any song', anything, {'beatBest': True}),
        ('4 stars on a song you have never played', anything, {'stars': 4, 'newSong': True}),
        ('250-note streak in any song', anything, {'streak': 250}),
        ('4 stars at 105% speed on a song rated 2 or 3', rated(2, 3), {'stars': 4, 'speed': 1.05}),
        ('Finish a song rated 0 to 2 at 120% speed', rated(0, 2), {'speed': 1.2}),
        ('97% on a song rated 1 or 2', rated(1, 2), {'accuracy': 97}),
        ('5 stars on a song rated 3', rated(3, 3), FIVE),
        ('Finish a song rated 5', rated(5, 5), {}),
    ]),
    ('Party Night', 'Complete 5 of 8. Songs everyone can sing along to.', [
        ('4 stars on a classic rock song from before 1990', T['Classic Rock Radio'], FOUR),
        ('4 stars on a glam song', T['Big Hair Day'], FOUR),
        ('4 stars on a new wave song', T['Synths & Skinny Ties'], FOUR),
        ('4 stars on a soul, funk or disco song', T['Get Down'], FOUR),
        ('5 stars on a pop song', T['Pop Goes the Guitar'], FIVE),
        ('4 stars on a song about love', T['Love Hurts'], FOUR),
        ('4 stars on a song about the night', T['Songs After Dark'], FOUR),
        ('4 stars on a song about rock', T['Rock About Rock'], FOUR),
    ]),
]
