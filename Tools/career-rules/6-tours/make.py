"""Makes the tours of Rock Band 1, 2 and 3 for Tour mode from the games' scripts. Argument: the folder with the tours.
library.json is a list of library.songs() in Tools/challenges. Run make_song_lists.py afterwards."""
import difflib, glob, json, os, re, sys
import dta
SCRIPTS = 'D:/Projects/RockHero/Content/career-scripts/'; OUT = sys.argv[1]
LIBRARY = json.load(open('library.json'))
plain = lambda text: re.sub(r'[^a-z0-9]', '', re.sub(r'\(.*?\)', '', text.lower().replace('&', 'and')))
alike = lambda a, b: difflib.SequenceMatcher(None, plain(a), plain(b)).ratio()
HAND = {'greengrass': 'Green Grass', 'saturdaynightsalright': "Saturday Night's Alright"}
venues = {}
for line in open('D:/Projects/RockHero/Game/docs/original-careers.md', encoding='utf8'):
    cells = [cell.strip() for cell in line.split('|')]
    if len(cells) == 5 and re.match(r'(small_club|big_club|theater|arena|festival)_\d\d', cells[2]):
        codes, names = cells[2].split(', '), cells[3].split(', ')
        if len(codes) == len(names) and all(name[:4] in ('RB2_', 'RB3_') for name in names):
            for code, name in zip(codes, names): assert venues.setdefault(code, name) == name, (code, name)

def find(id, song):
    title = HAND.get(id, song['title'])
    best = max(LIBRARY, key=lambda other: alike(other['title'], title) + alike(other['artist'], song['artist']) / 2)
    if alike(best['title'], title) < .85 or alike(best['artist'], song['artist']) < .75: return None
    return f"{best['artist']} - {best['title']}"

def load(game):
    songs = {id: song for id, song in dta.songs(game).items()
             if id[0] != '_' and id not in ('runs_16s', 'sustains', 'framerate', 'vocaltrainertest', 'coldasice_nobass')}
    names = {id: find(id, song) for id, song in songs.items()}
    print(game, len(songs), 'songs, not in the library:', [id for id, name in names.items() if not name])
    return songs, names

def locale(game):
    text = '\n'.join(open(f, encoding='utf8', errors='replace').read() for f in glob.glob(f'{SCRIPTS}{game}/ui*locale*.txt'))
    found = re.findall(r"^ \((\w+) (?:'((?:[^'\\]|\\.)*)'|\"([^\"]*)\"|(\w+))\)", text, re.M)
    def clean(value):
        try: value = value.encode('cp1252').decode('utf8')
        except UnicodeError: pass
        return re.sub(r'<sup>.*?</sup>', '', value).replace("\\'", "'").strip()
    return {key: clean(a or b or c) for key, a, b, c in found}

def save(tour):
    with open(f"{OUT}/{tour['id']}.json", 'w', encoding='utf8', newline='\n') as f:
        text = json.dumps(tour, ensure_ascii=False, indent=2)
        f.write(re.sub(r'\[\n\s+(-?\d[^\[\]{}]*?)\n\s+\]', lambda m: '[' + re.sub(r'\s+', ' ', m[1]) + ']', text) + '\n')

RANKS = [0, 2, 4, 7, 10]                    # hometown, van, bus, jet, Hall of Fame
# Estimated with simulated runs, to be as hard as our own tours at the same rank
DAMAGE = {'local1': 8.25, 'local2': 6.75, 'regional1': 6.75, 'regional2': 6.25, 'continental1': 7, 'continental2': 6, 'continental3': 5.5,
          'global1': 5.5, 'global2': 5.25, 'global3': 5.25}
OBJECTIVES = ['star-power-frenzy', 'full-tank', 'perfect-timing', 'power-streak', 'long-burn', 'streakmania', 'clean-sections',
              'spotlight', 'showstopper', 'strong-finish', 'shake-it-off', 'light-touch']
CITIES = dict(newyork='New York', losangeles='Los Angeles', sanfrancisco='San Francisco', montreal='Montréal', rio='Rio de Janeiro')
REGIONS = {
    'RB1': ('Rock Band World Tour', 20, 5, [
        ('west', 'The West Coast', 'Van', 0, [1, 2], ['seattle', 'sanfrancisco', 'losangeles']),
        ('east', 'The East', 'Van', 1, [2, 3], ['chicago', 'newyork', 'boston']),
        ('europe-west', 'Western Europe', 'Bus', 2, [3, 3], ['london', 'paris', 'amsterdam']),
        ('europe-east', 'From Rome to Stockholm', 'Bus', 2, [3, 4], ['rome', 'berlin', 'stockholm']),
        ('world', 'Around the Globe', 'Jet', 3, [4, 4], ['rio', 'reykjavik', 'moscow', 'tokyo', 'sydney'])]),
    'RB2': ('Rock Band 2 World Tour', 30, 5, [
        ('west', 'Seattle to Tijuana', 'Van', 0, [1, 2], ['seattle', 'sanfrancisco', 'losangeles', 'tijuana']),
        ('east', 'Austin to Montréal', 'Van', 1, [2, 3], ['austin', 'chicago', 'newyork', 'boston', 'montreal']),
        ('europe-west', 'Dublin to Amsterdam', 'Bus', 2, [3, 3], ['dublin', 'london', 'madrid', 'paris', 'amsterdam']),
        ('europe-east', 'Rome to Moscow', 'Bus', 2, [3, 4], ['rome', 'stockholm', 'berlin', 'istanbul', 'moscow']),
        ('world', 'Rio to Sydney', 'Jet', 3, [4, 4], ['rio', 'reykjavik', 'shanghai', 'tokyo', 'sydney'])])}
LONGEST = 8
left_out = []
for game, (group, order, damage, regions) in REGIONS.items():
    songs, names = load(game); texts = locale(game)
    main = {id: s for id, s in songs.items() if game == 'RB2'}
    if game == 'RB1':       # The 13 bonus songs have no number
        career = json.load(open('D:/Projects/RockHero/Data/sets/Rock Band 1/career.json', encoding='utf-8-sig'))
        titles = [re.sub(r' \(.*', '', s['title']) for t in career['tiers'] if t.get('kind', 'main') == 'main' for s in t['songs']]
        main = {id: s for id, s in songs.items() if max(alike(t, s['title']) for t in titles) > .8 or id == 'greengrass'}
        assert len(main) == 45, len(main)
    ranked = {part: sorted(main, key=lambda id: main[id]['rank'].get(part, 0)) for part in ('band', 'guitar')}
    def song(item):
        if isinstance(item, list) and len(item) == 2: item = ranked[item[0]][int(item[1]) - (int(item[1]) > 0)]
        if isinstance(item, list): item = item[0]
        if item == 'any': return 'choice'
        if item.lower().startswith('random'): return 'random'
        return names[item] or 'random'
    for index, (id, name, vehicle, rank, gigs, cities) in enumerate(regions):
        stops = []
        for position, city in enumerate(cities):
            sets = []
            for size in dta.parse(open(f'{SCRIPTS}{game}/tour_gen_{city}.txt', encoding='utf8').read())[0]:
                for gig in size[2:]:
                    items = next(x[1:] for x in gig if isinstance(x, list) and x and x[0] == 'songs')
                    if any(isinstance(x, list) and x[0] in ('drum', 'bass', 'vocals') for x in items): continue
                    title = texts.get(f'{city}_{size[0]}_{gig[0]}')
                    chosen = [song(x) for x in items]
                    if len(chosen) > LONGEST: left_out.append(f'{game} {title} ({len(chosen)})'); continue
                    if title is None: title = chosen[0].split(' - ', 1)[1] if len(chosen) == 1 else print('no name:', game, city, gig[0]) or 'Setlist'
                    entry = {'name': title, 'venue': venues[size[1]], 'songs': chosen}
                    if set(chosen) == {'random'}: entry['tips'] = 1
                    sets.append(entry)
            level = gigs[0] + (gigs[1] - gigs[0]) * (position * 2 >= len(cities))
            stops.append({'name': CITIES.get(city, city.capitalize()), 'gigs': [level] * 3, 'venues': sorted({s['venue'] for s in sets}), 'sets': sets})
        save({'id': f'{game.lower()}-{id}', 'name': name, 'text': f'{", ".join(s["name"] for s in stops[:-1])} and {stops[-1]["name"]}. Pick a set list in every city',
              'group': group, 'order': order + index, 'rank': RANKS[rank], 'damage': damage - (vehicle == 'Jet') / 2, 'twists': 0, 'objectives': OBJECTIVES,
              'songGames': ['Rock Band 1' if game == 'RB1' else 'Rock Band 2'], 'stops': stops})
        print('  ', name, [(s['name'], len(s['sets'])) for s in stops])
print('left out for their length:', left_out)

songs, names = load('RB3'); texts = locale('RB3')
ranked = sorted(songs, key=lambda id: songs[id]['rank']['band']); assert len(ranked) == 83
fixed = {entry[0]: [ranked[int(x[0])] for x in entry[2][1:]] for entry in dta.parse(open(SCRIPTS + 'RB3/config_gen_tour_fixed_sets.txt').read())[0]}
QUESTS = dict(streak='streakmania', deploycount='star-power-frenzy', accuratesectioncount='clean-sections', bandaccuracy='clean-sections',
              streakfocus='spotlight', accuracyfocus='spotlight', overdrivetimer='long-burn', maxmultdeploycount='perfect-timing',
              perfectoverdrive='power-streak', fulldeploycount='full-tank')
LEVELS = {'campaignlevel_nothing': 0, 'campaignlevel_van': 1, 'campaignlevel_bus': 2, 'campaignlevel_jet': 3, 'campaignlevel_halloffame': 4}
for index, (id, *fields) in enumerate(dta.parse(open(SCRIPTS + 'RB3/config_gen_tour_descs.txt', encoding='utf8').read())[0]):
    fields = {field[0]: field[1:] for field in fields}
    stops = []
    for (_, quest), *info in fields['gigs']:
        info = {field[0]: field[1:] for field in info}
        count, low = int(info['num_songs'][0]), int(re.search(r'diff_(\d)', info['filter'][0])[1])
        level = low + (len(stops) * 2 >= len(fields['gigs']))      # Songs of 1 to 4 (0 to 3 for us), so 1 and 2 with an easier and a harder one
        sets = []
        for kind in dict.fromkeys(info['setlist_type']):
            if kind == 'random': sets.append({'name': 'Random Setlist', 'songs': ['random'] * count, 'tips': 1})
            elif kind == 'custom': sets.append({'name': 'Custom Setlist', 'songs': ['choice'] * count})
            else:
                assert len(fixed[kind]) == count, kind
                sets.append({'name': 'Fixed Setlist', 'songs': [names[x] or 'random' for x in fixed[kind]]})
        stops.append({'name': texts[info['city'][0]], 'gigs': [level] * count, 'venues': [venues[info['venue'][0]]],
                      'objective': QUESTS[quest.split('_', 2)[2]], 'sets': sets})
    total = sum(len(s['gigs']) for s in stops)
    save({'id': 'rb3-' + id.split('_')[1], 'name': texts[id], 'text': f'{stops[0]["name"].split(",")[0]} to {stops[-1]["name"].split(",")[0]}',
          'group': 'Rock Band 3 Road Challenges', 'order': 40 + index, 'rank': RANKS[LEVELS[fields['required_campaign_level'][0]]],
          'damage': DAMAGE[id.split('_')[1]], 'twists': 0, 'songGames': ['Rock Band 3'], 'stops': stops})
    print(texts[id], total, [(s['name'], s['objective'], s['gigs']) for s in stops])
