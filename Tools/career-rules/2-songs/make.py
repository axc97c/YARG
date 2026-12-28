"""Adds what opens songs inside a tier, and the skipped song on easy difficulties, to the official Guitar Hero careers.
Reads original\\<set>\\career.json (copied from the live files on the first run) and writes new\\<set>\\career.json.
The numbers come from the games' own scripts in D:\\Projects\\RockHero\\Content\\career-scripts, see COMMENTS below."""
import json, os, re, shutil, difflib
HERE = 'D:/Projects/RockHero/Content/career-update/2-songs'; LIVE = 'D:/Projects/RockHero/Data/sets'
SCRIPTS = 'D:/Projects/RockHero/Content/career-scripts'
# required_songs in Guitar Hero 1 and 2, GH3_Career_NumSongToProgress in 3 and Aerosmith. Rocks the 80s has the engine of 2, not checked.
SKIP = {'Guitar Hero': 'Medium', 'Guitar Hero 2': 'Easy', 'Guitar Hero Encore Rocks the 80s': 'Easy',
        'Guitar Hero 3': 'Medium', 'Guitar Hero Aerosmith': 'Medium'}
# The last song of these, and a boss, after everything before it. The On Tour games have no scripts, only the same kind of encores.
ENCORES = ['Guitar Hero 2', 'Guitar Hero Encore Rocks the 80s', 'Guitar Hero 3', 'Guitar Hero Aerosmith', 'Guitar Hero 4 World Tour',
           'Guitar Hero On Tour', 'Guitar Hero On Tour - Decades', 'Guitar Hero 6 Warriors of Rock']
# encore_stars, in the whole career, by tier number
CAREER_STARS = {'Guitar Hero Metallica': {3: 16, 4: 31, 5: 43, 6: 55, 7: 67},
                'Guitar Hero Smash Hits': {1: 16, 2: 37, 3: 58, 4: 79, 5: 100, 6: 121}}
# stars_for_encore, where three stars for each song would do. The others counted on the stars of the characters' powers.
CHAPTER_STARS = {2: 27, 4: 27, 6: 24, 7: 27, 8: 24}

def venue_stars():
    text = open(SCRIPTS + '/GH5.txt', encoding='utf8', errors='replace').read()
    text = text[text.index('\ngig_progression = ['):]
    return {m[1].lower(): int(m[2]) for m in re.finditer(r'gig_to_unlock = c_(?![Ss]ponsor)(\w+)\s+requires_venue_stars = (\d+)', text[:40000])}

plain = lambda text: re.sub(r'[^a-z0-9]', '', re.sub(r'\(.*?\)', '', text.lower()))
for name in sorted({*SKIP, *ENCORES, *CAREER_STARS, 'Guitar Hero 5'}):
    source = f'{HERE}/original/{name}/career.json'
    if not os.path.exists(source):
        os.makedirs(os.path.dirname(source)); shutil.copyfile(f'{LIVE}/{name}/career.json', source)
    with open(source, encoding='utf-8-sig') as f:
        career = json.load(f)
    tiers = career['tiers']
    if name in SKIP:
        career = {**{k: v for k, v in career.items() if k != 'tiers'}, 'skipSongOn': SKIP[name], 'tiers': tiers}
    for number, tier in enumerate(tiers, 1):
        songs = tier['songs']
        if name == 'Guitar Hero 4 World Tour' and number in (7, 9):
            assert 'Guitar Duel' in songs[4]['title'], songs[4]
            songs[4]['boss'] = True
        for i, song in enumerate(songs):
            if name in ENCORES and (song.get('boss') or song.get('encore')) and i > 0:
                song['opens'] = {'songs': i}
        if name == 'Guitar Hero Aerosmith' and tier['kind'] == 'main':
            for song in songs[2:4] if number < 6 else songs[3:5]:
                song['opens'] = {'songs': 2}  # The opening act first
        if number in CAREER_STARS.get(name, {}):
            songs[-1]['encore'] = True
            songs[-1]['opens'] = {'careerStars': CAREER_STARS[name][number]}
        if name == 'Guitar Hero 6 Warriors of Rock' and number in CHAPTER_STARS:
            songs[-1]['opens'] = {'stars': CHAPTER_STARS[number]}
    if name == 'Guitar Hero 6 Warriors of Rock':
        songs = tiers[4]['songs']
        songs[-1].update(encore=True, opens={'songs': 6})
        for song in tiers[9]['songs']:
            song['opens'] = {'songs': tiers[9]['songs'].index(song)}
            if song['opens']['songs'] == 0: del song['opens']
    if name == 'Guitar Hero 5':
        every = {plain(song['title']): song for tier in tiers for song in tier['songs']}
        for gig, stars in venue_stars().items():
            match = [key for key in every if key == gig] or difflib.get_close_matches(gig, every, 1, 0.6)
            print('  ', gig, '->', match and every[match[0]]['title'], stars)
            every[match[0]]['opens'] = {'stars': stars}
        # In the game it opened after Smells Like Teen Spirit (6 stars); the next song there takes 10
        every['lithium']['opens'] = {'stars': 9}
    os.makedirs(f'{HERE}/new/{name}', exist_ok=True)
    with open(f'{HERE}/new/{name}/career.json', 'w', encoding='utf-8', newline='\n') as f:
        json.dump(career, f, ensure_ascii=False, indent=2)
    print('##', name, career.get('skipSongOn'))
    for t in tiers:
        print('  ', t['name'], [f"{s['title']}{' E' if s.get('encore') else ''}{' B' if s.get('boss') else ''} {s['opens']}" for s in t['songs'] if 'opens' in s])
