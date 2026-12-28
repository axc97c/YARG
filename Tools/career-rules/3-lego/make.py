"""Rebuilds the LEGO Rock Band career by the nine vehicles of its story mode. Reads the live career.json once (kept as original.json)
and writes new\\Rock Band LEGO\\career.json. Source: career-scripts\\LRB, fusion_tour_gen_vehicles.txt and fusion_tour_venues_gen_*.txt."""
import json, os, shutil
HERE = 'D:/Projects/RockHero/Content/career-update/3-lego'
LIVE = 'D:/Projects/RockHero/Data/sets/Rock Band LEGO/career.json'; VENUES = 'D:/Projects/RockHero/Content/Published/venues'
# Vehicle, venues in order, songs that are a gig of their own (first those of the first venue), songs only in special gigs
TIERS = [
    ('Camper Van', ['LegoCityStation', 'BillDittConstruction'],
     [['Grace', 'Ride a White Swan', "Free Fallin'"], ['Swing, Swing', "Summer of '69", 'Dreaming of You']], ['We Will Rock You']),
    ('Minibus', ['BricktonManor', 'CrystalMine'], [['Girls & Boys', 'Check Yes Juliet'], ['Dig']], ['Ghostbusters']),
    ('Speedboat', ['TheJollyRocker', 'TheParrotNPegleg'],
     [['Accidentally in Love', 'You Give Love a Bad Name'], ['Ruby']], ['Song 2', 'The Passenger']),
    ('Chopper', ['LegoCitySpeedway', 'LegoCitySkyscraper'],
     [['Make Me Smile (Come Up and See Me)', 'Life Is a Highway'], ['Rooftops (A Liberation Broadcast)']], ["Let's Dance", 'Tick Tick Boom', 'Crash']),
    ('Tour Bus', ['StudFarm', 'LegoCityZoo'], [['Valerie', 'Walking on Sunshine'], ['Real Wild Child']], ['Short and Sweet']),
    # Monster is in no fixed gig; it goes to the tier with the fewest songs
    ('Hovercraft', ['TheBoneCave', 'VolcanicRock'],
     [['Kung Fu Fighting', 'I Want You Back'], ['Every Little Thing She Does Is Magic']], ['Monster']),
    ('Submarine', ['TheAbyss', 'TheCoralRiff'], [['Naïve', 'Stumble and Fall'], ['A-Punk']], ['Thunder']),
    ('Private Jet', ['BrickinghamCastle', 'WembrickStadium'], [['Two Princes', 'Word Up!'], ['Crocodile Rock']], ['So What']),
    ('Teleporter', ['UFO', 'TheMoon', 'SpaceRockFestival'], [['Fire'], ['Suddenly I See'], ['Aliens Exist']],
     ['The Final Countdown', 'In Too Deep', 'Breakout', 'We Are the Champions']),
]
if not os.path.exists(f'{HERE}/original.json'):
    shutil.copyfile(LIVE, f'{HERE}/original.json')
with open(f'{HERE}/original.json', encoding='utf-8-sig') as f:
    career = json.load(f)
songs = {song['title']: song for tier in career['tiers'] for song in tier['songs']}
used, tiers, before = [], [], 0
for number, (vehicle, venues, own, special) in enumerate(TIERS):
    entries = []
    for group in [*own, special]:
        first = len(entries)
        for title in group:
            used.append(title)
            song = {key: value for key, value in songs[title].items() if key != 'opens'}
            entries.append({**song, **({'opens': {'songs': first}} if first else {})})
    venues = ['LRB_' + venue for venue in venues]
    for venue in venues:
        assert os.path.exists(f'{VENUES}/{venue}_Band.yarground'), venue
    stars = 11 * number
    assert stars <= 3 * before
    before += len(entries)
    tiers.append({'name': f'{number + 1}. {vehicle}', 'kind': 'main', 'opens': {'stars': stars}, 'venues': venues, 'songs': entries})
tiers[-1]['songs'][-1].update(encore=True, opens={'songs': len(tiers[-1]['songs']) - 1})
assert sorted(used) == sorted(songs) and len(used) == 45, set(songs) ^ set(used)
career['notes'] = (
    "The story mode of the game: nine vehicles, each with two or three venues (fusion/tour/vehicles.dta and venues). A venue opens after "
    "the songs of the one before it, then the songs that were only in special gigs. The game asked for stars, fans and money; most "
    "vehicles needed a challenge that opened at 11 stars in one venue, so here each needs 11 more stars in the whole career. That "
    "number and the place of Monster, which was in no fixed gig, are our own choice. Brick Flip Park is not installed.")
career['tiers'] = tiers
os.makedirs(f'{HERE}/new/Rock Band LEGO', exist_ok=True)
with open(f'{HERE}/new/Rock Band LEGO/career.json', 'w', encoding='utf-8', newline='\n') as f:
    json.dump(career, f, ensure_ascii=False, indent=2)
for tier in tiers: print(tier['name'], tier['opens'], [(s['title'], s.get('opens', {}).get('songs', 0)) for s in tier['songs']])
