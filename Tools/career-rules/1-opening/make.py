"""Adds the original opening rules and the missing songs to the official careers.
Reads original\\<set>\\career.json (copies of the live files) and writes new\\<set>\\career.json. The live files are not touched.
Star and gig numbers come from the games' own scripts, see original-careers-check.md in Content\\career-update."""
import json, os
HERE = 'D:/Projects/RockHero/Content/career-update'
SONGS = 'Z:/Games/RockHero/Songs/1 Official/Guitar Hero/'
STARS = {
    'Guitar Hero Metallica': [0, 6, 16, 26, 36, 50, 60, 72, 72],
    'Guitar Hero Smash Hits': [0, 21, 42, 63, 84, 105, 126, 141],
    'Guitar Hero Van Halen': [0, 6, 16, 24, 33, 42, 51, 60, 69, 85],
    'Guitar Hero 5': [0, 16, 36, 60, 79, 101, 121, 140, 156, 173, 192, 212, 233],
}
GIGS = {
    'Guitar Hero 4 World Tour': [0, 0, 0, 1, 2, 2, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 10],
    'Guitar Hero 6 Warriors of Rock': [0, 0, 1, 1, 4, 5, 5, 5, 5, 9, 10],
}
PAID = ['6. Tool', "11. Ted's Tiki Hut", '13. Recording Studio', "15. Tesla's Coil", "18. Sunna's Chariot"]
DEATH_MAGNETIC = ['That Was Just Your Life', 'The End of The Line', 'Broken, Beat & Scarred', 'The Day That Never Comes', 'Cyanide',
    'The Unforgiven III', 'The Judas Kiss', 'Suicide And Redemption J.H', 'Suicide And Redemption K.H', 'My Apocalypse']

def song(artist, title, file):
    return {'artist': artist, 'title': title, 'encore': False, 'file': file}

for name in [*STARS, *GIGS]:
    with open(f'{HERE}/original/{name}/career.json', encoding='utf-8-sig') as f:
        career = json.load(f)
    tiers = career['tiers']
    for tier, stars in zip(tiers, STARS.get(name, [])):
        tier['opens'] = {'stars': stars}
    for tier, gigs in zip(tiers, GIGS.get(name, [])):
        tier['opens'] = {'tiers': gigs}
    if name == 'Guitar Hero 5':
        tiers[13]['opens'] = {'after': tiers[12]['name']}
    if name == 'Guitar Hero 4 World Tour':
        tiers[17]['opens'] = {'after': tiers[16]['name']}
        for tier in tiers:
            if tier['name'] in PAID:
                tier['kind'] = 'bonus'
        assert sum(tier['kind'] == 'bonus' for tier in tiers) == 5
    if name == 'Guitar Hero Metallica':
        tiers[8]['songs'] = [song('Metallica', title, f'../Guitar Hero Metallica DLC/Metallica - {title}.sng') for title in DEATH_MAGNETIC]
        career['unmatchedSongs'] = []
    if name == 'Guitar Hero 6 Warriors of Rock':
        extras = tiers.pop()
        assert extras['name'] == 'Extras' and len(extras['songs']) == 1
        tiers[10]['songs'] += [dict(song_, encore=False) for song_ in tiers[9]['songs'][:2]] + extras['songs']
        career['unplacedFiles'] = []
    for tier in tiers:
        for entry in tier['songs']:
            path = os.path.normpath(SONGS + name + '/' + entry['file'])
            assert os.path.basename(path) in os.listdir(os.path.dirname(path)), path  # exact case
    # Every star target takes about 3 stars a song at most. Guitar Hero 5 is just over, as its challenges gave stars too
    before = 0
    for tier in tiers:
        stars = tier.get('opens', {}).get('stars', 0)
        assert stars <= 3.1 * before, (name, tier['name'], stars, before)
        before += len(tier['songs']) if tier['kind'] == 'main' else 0
    # Every number of gigs can be reached
    for i, tier in enumerate(tiers):
        need = tier.get('opens', {}).get('tiers', 0)
        assert need <= sum(t['kind'] == 'main' and t.get('opens', {}).get('tiers', 99) < need for t in tiers), tier['name']
    os.makedirs(f'{HERE}/new/{name}', exist_ok=True)
    with open(f'{HERE}/new/{name}/career.json', 'w', encoding='utf-8', newline='\n') as f:
        json.dump(career, f, ensure_ascii=False, indent=2)
    print(name, [(t['name'], t['kind'], t.get('opens'), len(t['songs'])) for t in tiers], 'main songs:', before, '\n')
