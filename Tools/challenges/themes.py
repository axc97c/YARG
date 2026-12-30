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
    'Alternative': 'alternative, alternative rock, alt, alt rock, modern rock, britpop, noise rock, post-punk revival',
    'Indie': 'indie rock, indie, indie pop, garage rock, garage rock revival, power pop',
    'New wave': 'new wave, synth-pop, synthpop, synthwave, post-punk, dark wave, goth, gothic rock, deathrock',
    'Glam': 'glam, glam rock, glam metal',
    'Southern & country': 'southern rock, country, country rock, alternative country, rockabilly',
    'Blues': 'blues, blues rock, texas blues, electric blues, rhythm & blues',
    'Prog & psych': 'prog, prog rock, progressive, progressive rock, psychedelic, psychedelic rock, space rock, experimental rock, '
                    'neo psychedelia, math rock',
    'Soul, funk & disco': 'r&b/soul/funk, r&b, funk, funk rock, disco, disco/pop, neo soul, motown',
    'Hip-hop & R&B': 'hip-hop/rap, hip hop, rap, pop rap, urban',
    'Pop & pop rock': 'pop, pop-rock, pop rock, pop/rock, pop/dance/electronic, art pop, dance, electropop, electronic',
    'Reggae & ska': 'reggae, reggae/ska, ska, reggae fusion, ska punk reggae, reaggae rock',
}
GENRES = {k: {g.strip() for g in v.split(',')} for k, v in GENRES.items()}


def genre_tags(s):
    """Stage Tour gives its songs several genres, such as "rock, alt, pop"."""
    return set(s.genre.split(', '))


def genre(*names):
    return ' or '.join(names), lambda s: any(genre_tags(s) & GENRES[n] for n in names)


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
               'janisjoplinandthefulltiltboogieband': 'janisjoplin', 'styxreospeedwagon': 'styx',
               'jackwhiteandaliciakeys': 'jackwhite', 'benharperandrelentless7': 'benharper',
               'benharperandtheinnocentcriminals': 'benharper'}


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
    ('The Twenties', years(2020, 2029)),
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
    ('Indie Disco', both(genre('Indie'), years(2000, 2029))),
    ('Synths & Skinny Ties', genre('New wave')),
    ('Big Hair Day', genre('Glam')),
    ('Southern Comfort', genre('Southern & country')),
    ('Got the Blues', genre('Blues')),
    ('Odd Time Signatures', genre('Prog & psych')),
    ('Get Down', genre('Soul, funk & disco')),
    ('Pop Goes the Guitar', genre('Pop & pop rock')),
    ('Beats & Rhymes', genre('Hip-hop & R&B')),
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

    # The second batch. Era
    ('Class of 1973', years(1973, 1973)),
    ('Class of 1980', years(1980, 1980)),
    ('Class of 1987', years(1987, 1987)),
    ('Class of 1999', years(1999, 1999)),
    ('Class of 2001', years(2001, 2001)),
    ('Class of 2004', years(2004, 2004)),
    ('Class of 2009', years(2009, 2009)),
    ('Before MTV', years(1960, 1980)),
    # Genre
    ('Turn It Up', both(genre('Hard rock'), years(1990, 2029))),
    ('Modern Metal', both(genre('Metal'), years(2000, 2029))),
    ("Punk's Not Dead", both(genre('Punk'), years(1990, 2029))),
    ('College Radio', both(genre('Alternative', 'Indie'), years(1980, 1999))),
    ('Alternative Airplay', both(genre('Alternative'), years(2000, 2029))),
    ('Warped Summer', both(genre('Punk', 'Pop punk & emo'), years(1998, 2012))),
    ('Seventies Rock Arena', both(genre('Classic rock', 'Hard rock'), years(1970, 1979))),
    ('Post-Grunge Parade', both(genre('Grunge'), years(1995, 2029))),
    # Where the song came from
    ('World Tour', games('Guitar Hero 4', 'Guitar Hero 4 World Tour')),
    ('High Five', games('Guitar Hero 5', 'Guitar Hero 5')),
    ('Warriors of Rock', games('Guitar Hero 6', 'Guitar Hero 6 Warriors of Rock')),
    ('Endless Setlist', games('Rock Band 2', 'Rock Band 2')),
    ('Keys to the Kingdom', games('Rock Band 3', 'Rock Band 3')),
    ('Handheld Heroes', games('Guitar Hero On Tour, all three', 'Guitar Hero On Tour', 'Guitar Hero On Tour - Decades',
                              'Guitar Hero On Tour - Modern Hits')),
    ('Still Rocking', rule('game: Rock Band 4, with DLC', lambda s: s.game == 'Rock Band 4')),
    ('Main Stage', games('Fortnite Festival', 'Fortnite Festival')),
    ('Stage Tour', games('Stage Tour', 'Stage Tour')),
    ('Downloaded', rule('DLC only', lambda s: s.dlc)),
    # Artist
    ('Thrash Titans', artists('Metallica, Megadeth, Slayer, Anthrax, Testament, Exodus, Overkill, Kreator, Sepultura, Pantera, '
                              'Lamb of God, Trivium, Machine Head, Suicidal Tendencies, Municipal Waste, Evile')),
    ('California Dreaming', artists('Red Hot Chili Peppers, Guns N\' Roses, Motley Crue, The Doors, Rage Against the Machine, '
                                    'Jane\'s Addiction, Tool, System of a Down, Korn, Green Day, Blink-182, The Offspring, '
                                    'Bad Religion, Social Distortion, Dead Kennedys, Black Flag, Weezer, Journey, Metallica, '
                                    'Creedence Clearwater Revival, The Beach Boys, Van Halen, Incubus, Papa Roach, No Doubt, '
                                    'Faith No More, Primus, Sublime, Stone Temple Pilots, Queens of the Stone Age, Poison, Ratt')),
    ('New York State of Mind', artists('Ramones, Blondie, KISS, Talking Heads, Television, The Strokes, Interpol, Anthrax, '
                                       'Beastie Boys, Living Colour, Blue Oyster Cult, Billy Joel, Twisted Sister, '
                                       'The Velvet Underground, Lou Reed, Yeah Yeah Yeahs, Helmet, Sonic Youth, New York Dolls, '
                                       'TV on the Radio, Vampire Weekend, Patti Smith, Joan Jett, Taking Back Sunday, White Zombie')),
    ('Boston Common', artists('Aerosmith, Boston, Pixies, The Cars, Godsmack, Dropkick Murphys, Staind, The J. Geils Band, '
                              'Extreme, The Mighty Mighty Bosstones, Killswitch Engage, Dinosaur Jr., The Lemonheads, '
                              'Mission of Burma, Shadows Fall, Rob Zombie, Morphine, Freezepop, Bang Camaro, Letters to Cleo')),
    ('Great White North', artists('Rush, Nickelback, Three Days Grace, Billy Talent, Sum 41, Avril Lavigne, Alanis Morissette, '
                                  'Barenaked Ladies, Bachman-Turner Overdrive, Bryan Adams, April Wine, The Guess Who, Metric, '
                                  'The Tragically Hip, Simple Plan, Loverboy, Steppenwolf, Our Lady Peace, Finger Eleven, '
                                  'Anvil, Triumph, Neil Young, Protest the Hero, Theory of a Deadman, Hot Hot Heat')),
    ('Lone Star State', artists('ZZ Top, Stevie Ray Vaughan, Pantera, Bowling for Soup, Reverend Horton Heat, Toadies, '
                                'The Toadies, Drowning Pool, Janis Joplin, Edgar Winter, The Fabulous Thunderbirds, Spoon, '
                                'Blue October, At the Drive-In, The Mars Volta, Willie Nelson, Roy Orbison, Eric Johnson, '
                                'Fair to Midland, ...And You Will Know Us by the Trail of Dead, Buddy Holly')),
    ('Motor City', artists('Bob Seger, The Stooges, Iggy Pop, MC5, The White Stripes, Ted Nugent, Alice Cooper, '
                           'Grand Funk Railroad, Eminem, Kid Rock, The Von Bondies, The Romantics, Electric Six, '
                           'The Raconteurs, Smokey Robinson and the Miracles, Stevie Wonder, Marvin Gaye, The Jackson 5')),
    ('Made in Britain', artists('Arctic Monkeys, Franz Ferdinand, Kaiser Chiefs, Bloc Party, Muse, Coldplay, Radiohead, Oasis, '
                                'Blur, Supergrass, The Verve, Placebo, The Kooks, The Fratellis, Bullet for My Valentine, '
                                'Editors, Snow Patrol, Keane, Bush, Elastica, Biffy Clyro, The Libertines, Babyshambles, '
                                'The Stone Roses, The Subways, Ash')),
    ('Family Business', artists('AC/DC, Van Halen, Oasis, Heart, Kings of Leon, The Allman Brothers Band, Pantera, Radiohead, '
                                'The Kinks, The Beach Boys, Creedence Clearwater Revival, INXS, My Chemical Romance, '
                                'Good Charlotte, Stone Temple Pilots, The Black Crowes, Dire Straits, The Jackson 5, '
                                'Bee Gees, Devo, Paramore, Hanson, Jonas Brothers')),
    ('Masks & Makeup', artists('KISS, Slipknot, GWAR, Ghost, Alice Cooper, Mudvayne, Buckethead, Marilyn Manson, Twisted Sister, '
                               'Mushroomhead, Rob Zombie, White Zombie, David Bowie, The Cure, Misfits, King Diamond, Lordi, '
                               'Poison, Motley Crue, Siouxsie and the Banshees, New York Dolls, Black Veil Brides')),
    ('The The', rule('artist name starts with "The"', lambda s: s.artist.lower().startswith('the '))),
    ('Matching Initials', rule('artist and title start with the same letter',
                               lambda s: re.sub(r'^the ', '', s.artist.lower())[0] == re.sub(r'^the ', '', s.title.lower())[0]
                               and s.title[0].isalpha())),
    # Title
    ('Body Language', title('hand|hands|eye|eyes|face|blood|bone|bones|head|skin|feet|foot|finger|fingers|arms|mouth|teeth')),
    ('Time After Time', title('time|day|days|hour|hours|minute|minutes|year|years|today|tomorrow|yesterday|forever|morning|summer')),
    ('Boys & Girls', title('girl|girls|boy|boys|man|men|woman|women|lady|kid|kids|mama|sister|brother|daddy|mother|father')),
    ('Wish You Were Here', title('city|town|america|american|california|london|new york|chicago|texas|hollywood|alabama|detroit|'
                                 'paris|china|world|country|kashmir|panama|mexico|kansas')),
    ('War Drums', title('war|wars|fight|fighting|battle|gun|guns|kill|killer|killing|soldier|soldiers|bullet|bullets|army|bomb|'
                        'shot|shoot|enemy|sword|knife')),
    ('Going Home', title('home|house|room|door|window|wall|walls|bed|kitchen|garden|back|gone|away|leave|leaving|goodbye')),
    ('Question Time', rule('title asks a question', lambda s: '?' in s.title or
                           re.match(r'(what|who|why|how|where|when|are|is|do|can|will|should)\b', s.title, re.I) is not None)),
    ('Dead or Alive', title('dead|death|die|dying|alive|life|living|grave|ghost|ghosts|zombie|buried')),
    ('Crazy Train', title('crazy|insane|mad|madness|mental|psycho|paranoid|lunatic|fool|fools|stupid|idiot|sick|mind|brain')),
    ('Space Cadets', title('star|stars|space|planet|earth|universe|rocket|alien|aliens|satellite|gravity|astronomy|supernova|'
                           'starlight|mars|moon|sky')),
    ('Bad Behaviour', title('bad|wrong|trouble|wild|dirty|rebel|outlaw|break|breaking|steal|liar|lies|lie|cheat|hate|ugly')),
    ('Just Say No', title("no|not|never|don't|dont|can't|cant|won't|ain't|aint|nothing|nobody|without")),
    ('Brackets', rule('title has brackets, other than for a version', lambda s: re.search(r'\((?!.*\b(live|version|mix|take|cover|'
                      r'edit|re-?record\w*|remaster\w*|feat|ft|acoustic|unplugged)\b)', s.title, re.I) is not None)),
    ('Long Story Short', rule('title has six words or more', lambda s: len(re.sub(r'\(.*?\)', '', s.title).split()) >= 6)),
    # Shape of the chart
    ('Speed Demons', rule('busiest 10 seconds over 6 notes a second, rated 4 or lower', lambda s: s.speed > 6 and s.rating <= 4)),
    ('Take It Easy', rule('busiest 10 seconds under 3.5 notes a second', lambda s: s.speed < 3.5)),
]] + [
    ('Hidden Gems', rule('game: Rock Band Network only', lambda s: s.game == 'Rock Band Network'), True),
]

FILTER_BY_NAME = {name: f[1] for name, f, _ in THEMES}
