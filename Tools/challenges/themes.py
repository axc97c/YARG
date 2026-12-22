"""Challenge themes: each is a filter over the official songs. Used by sample_sets.py."""
import re, unicodedata

GENRES = {
    'Classic rock': 'classic rock, classicrock, rock and roll, arena rock, aor, roots rock, boogie rock, folk rock, soul rock',
    'Hard rock': 'hard rock, stoner rock',
    'Metal': 'metal, heavy metal, thrash metal, melodic death metal, power metal, metalcore, speed metal, groove metal, '
             'death metal, progressive metal, melodic metalcore, power metal/speed metal, gothic metal, doom metal, '
             'southern metal, instrumental metal, experimental metal, industrial metal, sludge metal, crossover thrash',
    'Nu metal': 'nu metal, nu-metal, alternative metal, rap rock, funk metal',
    'Punk': 'punk, punk rock, hardcore punk, celtic punk, ska punk, punk-metal, psychobilly, hardcore, horror punk',
    'Pop punk & emo': 'pop punk, emo, emo-pop, post-hardcore, teenager rock',
    'Grunge': 'grunge, grunge rock, post-grunge, post grunge',
    'Alternative': 'alternative, alternative rock, alt rock, modern rock, britpop, noise rock, post-punk revival',
    'Indie': 'indie rock, indie, indie pop, garage rock, garage rock revival, power pop',
    'New wave': 'new wave, synth-pop, synthpop, dark wave, goth, gothic rock, deathrock',
    'Glam': 'glam, glam rock, glam metal',
    'Southern & country': 'southern rock, country, country rock, alternative country, rockabilly',
    'Blues': 'blues, blues rock, texas blues, electric blues, rhythm & blues',
    'Prog & psych': 'prog, prog rock, progressive, progressive rock, psychedelic rock, space rock, experimental rock, '
                    'neo psychedelia, math rock',
    'Soul, funk & disco': 'r&b/soul/funk, r&b, funk, funk rock, disco, disco/pop, neo soul, motown',
    'Pop & pop rock': 'pop, pop-rock, pop rock, pop/rock, pop/dance/electronic, art pop, dance, electropop, electronic',
    'Reggae & ska': 'reggae, reggae/ska, ska, reggae fusion, ska punk reggae, reaggae rock',
}
GENRES = {k: {g.strip() for g in v.split(',')} for k, v in GENRES.items()}


def genre(*names):
    return ' or '.join(names), lambda s: any(s.genre in GENRES[n] for n in names)


def years(a, b):
    return f'year {a}' if a == b else f'year {a}-{b}', lambda s: a <= s.year <= b


def title(words):
    pattern = re.compile(rf'\b({words})\b', re.I)
    return 'title has: ' + words.replace('|', ', ').replace('?', '(?)'), lambda s: bool(pattern.search(s.title))


def artists(names):
    wanted = {artist_key(n) for n in names.split(', ')}
    return 'artist list: ' + names, lambda s: s.artist_key in wanted


def games(label, *names):
    return f'game: {label}, no DLC', lambda s: s.game in names and not s.dlc


def rule(text, test):
    return text, test


def both(*filters):
    return ' AND '.join(f[0] for f in filters), lambda s: all(f[1](s) for f in filters)


# The same band under another name: its key -> the one to use.
SAME_ARTIST = {'pnk': 'pink', 'patbenetar': 'patbenatar', 'thirtysecondstomars': '30secondstomars', 'edgarwintergroup': 'edgarwinter',
               'bobsegerandthesilverbulletband': 'bobseger', 'stevierayvaughananddoubletrouble': 'stevierayvaughan',
               'tompettyandtheheartbreakers': 'tompetty', 'joanjettandtheblackhearts': 'joanjett', 'queenanddavidbowie': 'queen',
               'paulmccartneyandwings': 'paulmccartney', 'metallicaandozzyosbourne': 'metallica',
               'daughtryfeaturingslash': 'daughtry', 'sublimewithrome': 'sublime', 'iggypopandthestooges': 'iggypop',
               'janisjoplinandthefulltiltboogieband': 'janisjoplin', 'styxreospeedwagon': 'styx'}


def artist_key(name):
    name = unicodedata.normalize('NFKD', name.lower())      # so "Motörhead" and "Motorhead" match
    name = re.sub(r'\(.*?\)|\b(feat|ft)\b.*', '', ''.join(c for c in name if not unicodedata.combining(c)))
    name = re.sub(r'^the ', '', name.strip())
    key = re.sub(r'[^\w]', '', name.replace('experience', '').replace('&', 'and'))
    return SAME_ARTIST.get(key, key)


# (name, filter, Rock Band Network songs allowed)
THEMES = [(n, f, False) for n, f in [
    # Era
    ('Sixties Flashback', years(1960, 1969)),
    ('Seventies Rewind', years(1970, 1979)),
    ('Eighties Night', years(1980, 1989)),
    ('Nineties Kids', years(1990, 1999)),
    ('Noughties Mixtape', years(2000, 2009)),
    ('The Tens', years(2010, 2019)),
    ('Class of 1977', years(1977, 1977)),
    ('Class of 1984', years(1984, 1984)),
    ('Class of 1991', years(1991, 1991)),
    ('Class of 1994', years(1994, 1994)),
    ('Class of 2007', years(2007, 2007)),
    # Genre
    ('Classic Rock Radio', both(genre('Classic rock', 'Hard rock'), years(1960, 1989))),
    ('Heavy Metal Thunder', genre('Metal')),
    ('Old School Metal', both(genre('Metal'), years(1970, 1991))),
    ('Nu Metal Nation', genre('Nu metal')),
    ('Three Chords', genre('Punk')),
    ('Eyeliner & Feelings', genre('Pop punk & emo')),
    ('Flannel Shirts', genre('Grunge')),
    ('Alternative Nation', both(genre('Alternative'), years(1985, 1999))),
    ('Indie Disco', both(genre('Indie'), years(2000, 2019))),
    ('Synths & Skinny Ties', genre('New wave')),
    ('Big Hair Day', genre('Glam')),
    ('Southern Comfort', genre('Southern & country')),
    ('Got the Blues', genre('Blues')),
    ('Odd Time Signatures', genre('Prog & psych')),
    ('Get Down', genre('Soul, funk & disco')),
    ('Pop Goes the Guitar', genre('Pop & pop rock')),
    # Where the song came from
    ('Where It All Began', games('Guitar Hero 1 and 2', 'Guitar Hero', 'Guitar Hero 2')),
    ('Legends of Rock', games('Guitar Hero 3', 'Guitar Hero 3')),
    ('Start a Band', games('Rock Band 1 and 2', 'Rock Band 1', 'Rock Band 2')),
    ('Crossover Hits', rule('song is in both a Guitar Hero and a Rock Band game', lambda s: s.in_both)),
    # Artist
    ('Seattle Sound', artists('Nirvana, Pearl Jam, Soundgarden, Alice in Chains, Mudhoney, Screaming Trees, '
                              'Temple of the Dog, Mother Love Bone, Foo Fighters, Heart, Queensryche, Jimi Hendrix')),
    ('Best of British', artists('The Beatles, The Who, Queen, The Clash, The Rolling Stones, Iron Maiden, Judas Priest, '
                                'Oasis, Muse, David Bowie, Deep Purple, Def Leppard, The Police, Motorhead, Coldplay, '
                                'Arctic Monkeys, Radiohead, Black Sabbath, Bad Company, Whitesnake, The Cure, T. Rex, '
                                'Sex Pistols, Franz Ferdinand, Kaiser Chiefs, Elton John, Duran Duran, Blur')),
    ('Women Up Front', artists('Heart, Pat Benatar, Blondie, Paramore, No Doubt, Evanescence, Garbage, Hole, '
                               'Joan Jett and the Blackhearts, Joan Jett, The Pretenders, Pretenders, Flyleaf, Lacuna Coil, '
                               'Yeah Yeah Yeahs, The Donnas, Fleetwood Mac, Alanis Morissette, Metric, Halestorm, '
                               'The Runaways, The Go-Go\'s, The Bangles, Avril Lavigne, Siouxsie and the Banshees, '
                               'Sleater-Kinney, Stevie Nicks, Tegan and Sara, The Cranberries')),
    ('Down Under', artists('AC/DC, Jet, Wolfmother, Silverchair, The Living End, INXS, Midnight Oil, The Vines, '
                           'Men at Work, Airbourne, Crowded House, Parkway Drive')),
    ('Guitar Gods', artists('Jimi Hendrix, The Jimi Hendrix Experience, Stevie Ray Vaughan and Double Trouble, '
                            'Stevie Ray Vaughan, Joe Satriani, Steve Vai, Eric Johnson, Van Halen, Ozzy Osbourne, '
                            'Gary Moore, Santana, Cream, Yngwie Malmsteen, Dire Straits, ZZ Top, Buckethead, Jeff Beck')),
    ('By the Numbers', rule('artist name has a digit', lambda s: any(c.isdigit() for c in s.artist))),
    # Title
    ('Songs After Dark', title('night|midnight|dark|darkness|moon|moonlight|tonight|dream|dreams|sleep')),
    ('Playing with Fire', title('fire|burn|burning|burnin|flame|flames|smoke|heat|hot|light')),
    ('Highway to Hell', title('hell|devil|demon|sin|evil|satan|angel|angels|heaven')),
    ('Love Hurts', title('love|loving|lover|heart|hearts|kiss|baby')),
    ('Paint It Black', title('black|white|red|blue|green|yellow|purple|gold|golden|silver|orange|pink')),
    ('Count Me In', title(r'one|two|three|four|five|six|seven|ten|hundred|thousand|million|\d+')),
    ('Weather Warning', title('rain|storm|thunder|lightning|sun|sunshine|wind|snow|cloud|clouds|sky|hurricane')),
    ('Animal House', title('cat|dog|dogs|wolf|bird|monkey|tiger|horse|horses|snake|rat|rats|bear|butterfly|animal|animals|'
                           'beast|crow|barracuda|spider|lion|pony|cow|bull|bulls|fly')),
    ('On the Road', title('road|highway|drive|driving|car|ride|train|street|run|running|runnin')),
    ('Rock About Rock', title(r"rock|rockin'?|rocks|roll|guitar|music|song|band|radio")),
    ('One Word Wonders', rule('title is a single word', lambda s: re.fullmatch(r"[^\W\d_]+", s.title) is not None)),
    # Shape of the chart
    ('Short & Sharp', rule('length under 2:45', lambda s: s.length < 165)),
    ('Epics', rule('length over 6:30', lambda s: s.length > 390)),
    ('Finger Gym', rule('rating 5-6 and few chords (under 25% of notes)', lambda s: s.rating >= 5 and s.chords < .25)),
    ('Chord Crunch', rule('chords are over 80% of notes', lambda s: s.chords > .8)),
]] + [
    ('Hidden Gems', rule('game: Rock Band Network only', lambda s: s.game == 'Rock Band Network'), True),
]

FILTER_BY_NAME = {name: f[1] for name, f, _ in THEMES}
