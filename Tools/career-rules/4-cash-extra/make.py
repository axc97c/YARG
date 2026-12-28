"""Adds money and prices to the careers of Guitar Hero 1, 2, 3, Aerosmith and World Tour, and makes the extra careers: bass and band
for World Tour, Metallica, Smash Hits and Van Halen, co-op for Guitar Hero 3.
Reads ..\\2-songs\\new (and the live file for Van Halen), writes new\\<set>. All numbers and orders are from the games' scripts."""
import copy, difflib, json, os, re, shutil
HERE = 'D:/Projects/RockHero/Content/career-update/4-cash-extra'; SCRIPTS = 'D:/Projects/RockHero/Content/career-scripts/'
LIVE = 'D:/Projects/RockHero/Data/sets/'; VENUES = 'D:/Projects/RockHero/Content/Published/venues/'
BASS = ['FiveFretBass', 'SixFretBass', 'ProBass_17Fret', 'ProBass_22Fret']
COOP = ['FiveFretGuitar', 'FiveFretCoopGuitar', 'FiveFretRhythm', 'FiveFretBass', 'SixFretGuitar', 'SixFretCoopGuitar', 'SixFretRhythm', 'SixFretBass']
NEVERSOFT = {'start': 0, 'stars': {'Easy': [75, 175, 300], 'Medium': [150, 350, 600], 'Hard': [300, 700, 1200], 'Expert': [450, 1050, 1800]}}
same = lambda *amounts: {difficulty: list(amounts) for difficulty in ('Medium', 'Hard', 'Expert')}
CASH = {
    'Guitar Hero': {'start': 0, 'stars': same(100, 200, 350), 'tiers': [100, 250, 600, 1200, 2200, 4900]},
    'Guitar Hero 2': {'start': 50, 'stars': same(150, 200, 250), 'tiers': [100, 200, 300, 400, 500, 700, 800, 1000]},
    'Guitar Hero 3': NEVERSOFT, 'Guitar Hero Aerosmith': NEVERSOFT, 'Guitar Hero 4 World Tour': NEVERSOFT}
GH1_DEAR = ['Fire It Up', 'Cheat on the Church', 'Caveman Rejoice', "Eureka, I've Found Love"]
FREE = ['Through the Fire and Flames', 'Joe Perry Guitar Battle', 'Kings and Queens']  # Not in the shop
GIGS = {'Tool': 8000, "Ted's Tiki Hut": 2000, 'Recording Studio': 2000, "Tesla's Coil": 2000, "Sunna's Chariot": 3000}

def load(name):
    path = f'{HERE}/../2-songs/new/{name}/career.json'
    if not os.path.exists(path):
        path = f'{HERE}/original/{name}/career.json'
        if not os.path.exists(path):
            os.makedirs(os.path.dirname(path)); shutil.copyfile(f'{LIVE}{name}/career.json', path)
    with open(path, encoding='utf-8-sig') as f: return json.load(f)

def save(name, file, career):
    os.makedirs(f'{HERE}/new/{name}', exist_ok=True)
    with open(f'{HERE}/new/{name}/{file}', 'w', encoding='utf-8', newline='\n') as f:
        json.dump(career, f, ensure_ascii=False, indent=2)

def add(career, **fields):
    return {**{k: v for k, v in career.items() if k != 'tiers'}, **fields, 'tiers': career['tiers']}

def block(text, name):
    start = text.index(f'\n{name} = {{'); return text[start:text.index('\n}', start)]

def script_tiers(text, name):
    result = {}
    for match in re.finditer(r'\n  tier(\d+) = \{(.*?)\n  \}', block(text, name), re.S):
        songs = re.search(r'songs = \[(.*?)\]', match[2], re.S)
        value = lambda key: (re.search(rf'\n    {key} = (.*)', match[2]) or [None, None])[1]
        if songs:
            result[int(match[1])] = ([song.strip().lower() for song in songs[1].split(',')], value('level'), value('encore_stars'), value('stars'))
    return result

plain = lambda text: re.sub(r'[^a-z0-9]', '', re.sub(r'\(.*?\)', '', text.lower()))
def alike(id, song): return difflib.SequenceMatcher(None, id, plain(song['title'])).ratio()

def match_tiers(script, tiers):
    """Which of our tiers is which of the script's, and which song has which id there."""
    numbers, songs = {}, {}
    for number, (ids, *_) in script.items():
        best = max(range(len(tiers)), key=lambda i: sum(max(alike(id, song) for song in tiers[i]['songs']) for id in ids) / len(ids))
        if len(tiers[best]['songs']) != len(ids): print('   not matched:', number, ids[:3]); continue
        assert best not in numbers.values(), (number, best)
        numbers[number] = best
        left = list(tiers[best]['songs'])
        for id in sorted(ids, key=lambda id: -max(alike(id, song) for song in tiers[best]['songs'])):
            song = max(left, key=lambda song: alike(id, song)); left.remove(song); songs[id] = song
            if alike(id, song) < 0.75: print('   check:', id, '->', song['title'])
    return numbers, songs

def check(name, career):
    assert len({t['name'] for t in career['tiers']}) == len(career['tiers'])
    for tier in career['tiers']:
        for venue in tier.get('venues', []): assert os.path.exists(f'{VENUES}{venue}_Band.yarground'), venue
        for song in tier['songs']:
            assert os.path.exists(f"Z:/Games/RockHero/Songs/1 Official/Guitar Hero/{name}/{song['file']}"), song

def bare(song): return {k: v for k, v in song.items() if k not in ('opens', 'encore', 'boss', 'price')}

for name, cash in CASH.items():
    career = add(load(name), cash=cash)
    for tier in career['tiers']:
        if name == 'Guitar Hero 4 World Tour':
            price = GIGS.get(re.sub(r'^\d+\. ', '', tier['name']))
            if price: tier['price'] = price
        elif tier['name'] == 'Bonus':
            for song in tier['songs']:
                if song['title'] in FREE: print('free:', song['title']); continue
                song['price'] = {'Guitar Hero': 300 if song['title'] in GH1_DEAR else 250, 'Guitar Hero 2': 550}.get(name, 500)
    songs = [song for tier in career['tiers'] for song in tier['songs']]
    print(name, 'costs', sum(x.get('price', 0) for x in [*songs, *career['tiers']]), 'songs with a price:', sum('price' in s for s in songs),
          'most to earn before buying (Medium):', cash['start'] + sum(cash.get('tiers', [])) + cash['stars']['Medium'][2] * sum(len(t['songs']) for t in career['tiers'] if t['kind'] == 'main'))
    save(name, 'career.json', career)

for name, script, title in [('Guitar Hero 4 World Tour', 'GHWT', None), ('Guitar Hero Metallica', 'GHM', None),
                            ('Guitar Hero Smash Hits', 'GHSH', None), ('Guitar Hero Van Halen', 'GHVH', None)]:
    text = open(f'{SCRIPTS}{script}.txt', encoding='utf8', errors='replace').read()
    path = f'{HERE}/new/{name}/career.json'
    main = json.load(open(path, encoding='utf8')) if os.path.exists(path) else load(name)
    guitar = script_tiers(text, 'GH4_Career_Guitar_Songs')
    guitar = {n: t for n, t in guitar.items() if 'placeholdersong' not in t[0] and 'tenseconddebug' not in t[0]}
    print('##', name)
    numbers, songs = match_tiers(guitar, main['tiers'])
    places = {guitar[n][1]: main['tiers'][i] for n, i in numbers.items()}
    for part in ('Bass', 'Band'):
        script_part = script_tiers(text, f'GH4_Career_{part}_Songs')
        career = add(copy.deepcopy(main), careerName=main['careerName'].replace('Guitar Career', part + ' Career'),
                     notes=f'The {part.lower()} career of the game, from its scripts (GH4_Career_{part}_Songs). Made by career-update\\4-cash-extra\\make.py.',
                     **({'instruments': BASS} if part == 'Bass' else {'players': 2}))
        for key in ('unmatchedSongs', 'unplacedFiles', 'sources', 'cash'): career.pop(key, None)
        if name == 'Guitar Hero 4 World Tour': career = add(career, cash=main['cash'])
        for number, index in numbers.items():
            ids, level, encore_stars, _ = script_part[number]
            tier, old = career['tiers'][index], main['tiers'][index]
            tier['songs'] = [bare(songs[id]) for id in ids if id in songs]
            if len(tier['songs']) != len(ids): print('   missing:', part, number, [id for id in ids if id not in songs])
            if script == 'GHWT':
                place = places[level]
                tier['name'] = f"{index + 1}. " + re.sub(r'^\d+\. ', '', place['name'])
                if 'venues' in place: tier['venues'] = place['venues']
                if number <= 13: tier['songs'][-1].update(encore=True, opens={'songs': len(ids) - 1})
            else:
                assert level == guitar[number][1], (part, number, level, guitar[number][1])
                if encore_stars: tier['songs'][-1].update(encore=True, opens={'careerStars': int(encore_stars)})
        if script != 'GHWT':  # The bonus songs are in the first career
            career['tiers'] = [t for t in career['tiers'] if t['name'] not in ('Extras', '9. The Stone Nightclub')]
        after = [t['opens']['after'] for t in career['tiers'] if 'after' in t.get('opens', {})]
        assert all(name_ in [t['name'] for t in career['tiers']] for name_ in after), after
        check(name, career)
        flat = [s['file'] for t in career['tiers'] for s in t['songs']]
        print('  ', part, len(career['tiers']), 'tiers', len(flat), 'songs; twice:', {f for f in flat if flat.count(f) > 1}, 'not in it:',
              [s['title'] for t in main['tiers'] if t['kind'] == 'main' or script == 'GHWT' for s in t['songs'] if s['file'] not in flat])
        save(name, f'career.{part.lower()}.json', career)

name = 'Guitar Hero 3'
text = open(f'{SCRIPTS}GH3.txt', encoding='utf8', errors='replace').read()
main = load(name)
numbers, songs = match_tiers(script_tiers(text, 'GH3_Career_Songs'), main['tiers'])
levels = {script_tiers(text, 'GH3_Career_Songs')[n][1]: main['tiers'][i].get('venues') for n, i in numbers.items()}
for id, title in dict(sabotage='Sabotage', reptilia='Reptilia', suckmykiss='Suck My Kiss', citiesonflame='Cities on Flame with Rock and Roll',
                      helicopter='Helicopter', monsters='Monsters').items():
    songs[id] = next(s for t in main['tiers'] if t['name'] == 'Co-op' for s in t['songs'] if s['title'] == title)
titles = ['Getting a Band Together', 'We Just Wanna Be Famous', 'Overnight Success', 'Getting the Band Back Together', 'Jailhouse Rock', 'Battle for Your Souls...']
career = {'game': main.get('game'), 'careerName': main['careerName'].replace(' Career', ' Co-op Career'), 'notes': 'The co-op career of the game, from its scripts (GH3_CoopCareer_Songs), '
          'for two players on guitar, rhythm or bass. Made by career-update\\4-cash-extra\\make.py.', 'skipSongOn': 'Medium', 'instruments': COOP, 'players': 2, 'tiers': []}
for number, (ids, level, *_) in script_tiers(text, 'GH3_CoopCareer_Songs').items():
    tier = {'name': f'{number}. {titles[number - 1]}' if number < 7 else 'Unlocked Songs', 'kind': 'main' if number < 7 else 'bonus'}
    if number == 7: tier['opens'] = {'after': career['tiers'][-1]['name']}
    if levels.get(level): tier['venues'] = levels[level]
    tier['songs'] = [bare(songs[id]) for id in ids]
    if number < 7: tier['songs'][-1].update(encore=True, opens={'songs': 4})
    career['tiers'].append(tier)
    print('  ', tier['name'], level, tier.get('venues'), [s['title'] for s in tier['songs']])
check(name, career)
save(name, 'career.coop.json', career)
