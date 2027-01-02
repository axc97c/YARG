"""Makes the icons of the achievements from the artwork extracted from the games, and those of our own sets from their artwork.

    py Tools/achievements/make_icons.py                     make all icons
    py Tools/achievements/make_icons.py --sheet icons.jpg   also make one picture with all of them, to look them over

Needs Pillow (py -m pip install pillow). To change an icon, change its line in the table below and run this again.
The artwork belongs to the games' makers and this repository is public, so pictures only ever go to the song folder.
"""
import json, os, sys

from PIL import Image, ImageChops, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
REPOSITORY = os.path.abspath(os.path.join(HERE, '..', '..'))
OUT = r'D:\Projects\RockHero\Data\achievements\icons'
GOALS = r'D:\Projects\RockHero\Content\venues\GameImages\Rock Band 3\Achievements and rewards'     # acc_<name>_keep.png unless given in full
SETS = r'D:\Projects\RockHero\Content\sets'                         # the pictures of our own sets are in Rock Hero <name>\raw
EMBLEMS = r'D:\Projects\RockHero\Game\Assets\StreamingAssets\sources\OpenSource-master\base\icons'     # the ones shown next to songs
SIZE = 256
CORNER = 26

CAREERS = {
    'gh1': 'gh', 'gh2': 'gh2', 'gh80s': 'gh80s', 'gh3': 'gh3', 'gha': 'gha', 'ghwt': 'ghwt', 'ghm': 'ghm', 'ghsh': 'ghsh',
    'ghvh': 'ghvh', 'gh5': 'gh5', 'bandhero': 'bh', 'ghwor': 'ghwor', 'ghl': 'ghl', 'ghot': 'ghot', 'ghot-decades': 'ghotd',
    'ghot-modern-hits': 'ghotmh', 'rb1': 'rb1', 'rb2': 'rb2', 'acdc-live': 'rbacdc', 'beatles': 'tbrb', 'lego-rock-band': 'lrb',
    'green-day': 'gdrb', 'rb3': 'rb3', 'rb-blitz': 'rb_blitz', 'rb4': 'rb4',
    # These two aren't among YARG's own
    'fortnite-festival': r'D:\Projects\RockHero\Data\sets\icons\fnfestival', 'stage-tour': r'D:\Projects\RockHero\Data\sets\icons\stagetour',
}

ICONS = {
    # Careers
    'support-act': 'fivestar3rock',                         # first steps
    'on-a-roll': 'band_rb3_get5stars',                      # a long road
    'rival-camps': 'rb1_beatbeginner',                      # two lions
    'off-the-beaten-track': 'tourplayedlocal2',             # someone walking on a path
    'five-star-billing': 'rb3_band_5starexpert',            # five gold stars
    # Challenges
    'daily-grind': 'guitartutorial02',                      # training with a weight
    'full-week': 'rb3_beatbeginner',                        # a list on a notepad
    'weekender': 'proguitar_rb3_passallsolos',               # the beach
    'long-haul': 'tourbrozecontinental3',                   # an empty road
    'hat-trick': 'dlc_trinity',                             # three points
    'variety-act': 'dlc_gagaforgaga',                       # a mask
    'perfect-day': 'songfivefinish',                        # A+
    'through-the-wall': 'dlc_weloveclaudio',                # a tank
    'look-no-net': 'tourplayedlocal1',                      # someone falling
    'zero-strikes': 'monkeygonetoheaven',                   # a halo
    'straight-to-the-summit': 'basspeak',                   # a mountain
    'iron-will': 'lrb_guiltypleasures',                     # a helmet
    'terminal-velocity': 'tourplayedglobal3',               # a jet
    'one-take': 'songfourlessons',                          # 1
    # Tour
    'out-of-the-garage': 'award_van_keep.png',
    'road-dog': 'award_bus_keep.png',
    'around-the-world': 'award_jet_keep.png',
    'hall-of-fame-inductee': 'award_win_keep.png',          # a gold record
    'precious-metal': 'accaward_keep.png',                  # a cup
    'making-a-name': 'award_firstgig_keep.png',             # thumbs up
    'unplugged': 'accountlink',                             # a loose plug
    'fortune-favours-the-bold': 'award_facepaint_keep.png',
    'expect-the-unexpected': 'lrb_endlesssetlist',          # a snake
    'perk-collector': 'dlc_playanydlcsong',                 # a fork-lift truck with a crate
    # Skill
    'streaker': 'drums_rb3_streak',                         # a row of notes
    'five-star-general': 'dlc_burma',                       # a star with five around it
    'solid-gold-baby': 'goldstarprodrums',                  # a gold star
    'perfectionist': 'eightypercentbass',                   # 100%
    'expert-witness': 'rb1_dmsdftr',                        # a hooded skull
    'sharpshooter': 'dlc_robbinbankswithasixgun',           # a gunman
    'so-nearly-perfect': 'calibrate',                       # a meter just off its mark
    'off-the-deep-end': 'lrb_challengesongs',               # a dragon
    'fast-forward': 'proguitar_rb3_crazytrain4starhard',    # a train
    'who-needs-the-power': 'barre_chords',                  # lightning
    'you-aint-seen-nothing-yet': 'overdrivemaintain',       # says 30, the first step; there is none for 45
    'score-big': 'dlc_bringhomethebacon',
    'luggage-combination': 'rb3_crazycareerscore',          # 12,345,678 on a suitcase
    'back-in-black': 'dlc_closer',                          # a burning black heart
    'never-better': 'rgmediumlessons',                      # another pull-up
    'bladder-of-steel': 'dlc_imaleadingman',                # three bottles
    'long-player': 'storevisit',                            # a record
    'album-side': 'createsetlist',                          # a cassette
    # Library
    'jukebox': 'notebasics',                                # a note
    'passport': 'prokeys_rb3_sisterchristianstreak',        # an aeroplane
    'music-historian': 'rgexpertlessons',                   # a graduate's cap
    'genre-hopper': 'dlc_hmxpunks',                         # a mohawk
    'loyal-fan': 'dlc_hmxfan',                              # hands in the air
    'these-go-to-eleven': 'prokeys_rb3_shiftmaster',        # a lever to turn up
    'the-big-four': 'acdc_donedirtcheap',                   # a horned skull
    'seattle-sound': 'dlc_happyfaces',                      # smiley faces, one of them odd
    'friends-of-dave': 'band_dlc_davegrohl',
    'leading-ladies': 'dlc_voiceofjlv',                     # a woman with a halo
    'guitar-gods': 'guitar_rb3_allsolos',                   # crossed guitars
    'through-the-fire': 'dlc_thefifthcircle',               # flames
    'is-this-just-fantasy': 'rb1_allbandbre',               # a unicorn
    'hidden-gems': 'dlc_ugcmoderators',                     # the Rock Band Network logo
    'wherever-i-may-roam': 'tourplayedcontinental1',        # a moose in the wild
    # Rock Hero: Grunge. A square from one of the set's pictures, as set:picture: its middle and size, as shares of the picture's width, height and height
    'career-grunge': ('Grunge:career/10', .72, .50, .86),          # a guitar raised in front of a festival
    'everybody-loves-our-town': ('Grunge:loading/08', .27, .47, .84),
    'before-it-had-a-name': ('Grunge:career/01', .43, .52, .76),   # a drum kit in a basement
    'family-tree': ('Grunge:loading/03', .72, .52, .90),           # posters on a pole
    'cornell-university': ('Grunge:loading/10', .56, .50, .84),    # a singer
    'singles-club': ('Grunge:career/01', .84, .66, .56),           # a crate of records
    'now-a-major-motion-picture': ('Grunge:career/08', .24, .50, .80),
    'the-year-it-broke': ('Grunge:career/04', .78, .48, .80),      # an amplifier blowing up
    'verse-chorus-verse': ('Grunge:background', .68, .54, .80),
    'doll-parts': ('Grunge:career/06', .76, .52, .84),
    'candles-and-lilies': ('Grunge:career/07', .77, .60, .70),
    'life-after-grunge': ('Grunge:career/13', .58, .52, .84),      # an open door
    'radio-friendly-unit-shifter': ('Grunge:career/12', .80, .62, .56),
    'one-more-song': ('Grunge:loading/05', .58, .40, .74),         # a stage dive
    'loud-quiet-loud': ('Grunge:loading/04', .60, .55, .84),       # a boot on a pedal
    'still-alive': ('Grunge:career/03', .68, .52, .86),
    'not-the-deodorant': ('Grunge:loading/09', .36, .54, .84),     # a teenager's bedroom
    'touch-me-im-quick': ('Grunge:loading/07', .34, .52, .84),     # a drummer too fast to see
    'kick-the-bucket': ('Grunge:pause', .50, .50, 1),              # a broken guitar
    'born-loser': ('Grunge:loading/02', .40, .60, .62),            # someone alone at the back of a van
    # Rock Hero: Thrash
    'career-thrash': ('Thrash:background', .74, .48, .92),         # the mascot in front of the power plant
    'thrash-em-all': ('Thrash:loading/10', .28, .58, .84),         # the crowd on its way
    'respect-your-elders': ('Thrash:career/01', .50, .57, .84),    # a guitar being cast
    'no-life-til-leather': ('Thrash:career/02', .45, .28, .54),    # a demo tape
    'thrash-by-the-bay': ('Thrash:career/10', .28, .36, .72),      # two of the four guitarists
    'teutonic-terror': ('Thrash:career/06', .49, .42, .66),
    'raining-blisters': ('Thrash:pause', .50, .50, 1),             # a hand that has seen better days
    'rest-in-pieces': ('Thrash:career/08', .50, .33, .44),         # a solo on a wrecked tank
    'class-of-86': ('Thrash:career/04', .475, .31, .62),           # a stadium being picked up
    'under-the-covers': ('Thrash:career/12', .58, .42, .80),       # someone sewn together
    'shut-up-and-thrash': ('Thrash:career/11', .53, .50, .50),     # something from the deep
    'thrash-is-not-dead': ('Thrash:career/13', .47, .58, .60),     # someone coming back to life
    'encore-of-puppets': ('Thrash:career/09', .365, .48, .42),     # a gold record
    'battery-life': ('Thrash:loading/08', .34, .50, .94),          # a pylon playing its power lines
    'the-truth-is-in-there': ('Thrash:menu', .70, .50, .94),       # a guitar in a laboratory tank
    'just-one-pepsi': ('Thrash:loading/06', .44, .42, .80),        # a skater
    'whiplash-injury': ('Thrash:loading/07', .27, .55, .66),       # headbangers
    'ultra-marathon': ('Thrash:career/03', .40, .58, .66),         # a tour bus
    'cliff-em-all': ('Thrash:loading/03', .51, .46, .72),          # a denim jacket
    'fallen-into-the-pit': ('Thrash:loading/02', .48, .47, .96),   # a circle pit
    # Rock Hero: Nu Metal
    'career-nu-metal': ('Nu Metal:background', .61, .50, .98),          # the guitarist
    'dont-call-it-nu-metal': ('Nu Metal:loading/07', .50, .45, .80),    # the only one not in grey
    'blame-these-guys': ('Nu Metal:career/01', .525, .565, .73),          # a stereo wired to an amplifier
    'back-to-the-primitive': ('Nu Metal:career/03', .53, .525, .88),     # a guitar held by roots
    'family-reunion': ('Nu Metal:career/04', .51, .555, .80),
    'the-godfather': ('Nu Metal:loading/06', .34, .56, .74),            # a microphone on a therapist's couch
    'a-dj-in-the-band': ('Nu Metal:loading/03', .42, .50, .98),
    'y2k-compliant': ('Nu Metal:career/07', .533, .494, .98),             # silver discs
    'in-the-end': ('Nu Metal:career/10', .477, .498, .91),                # a stopped carousel
    'all-sounds-made-by-guitar': ('Nu Metal:loading/04', .50, .50, .98),
    'whos-under-there': ('Nu Metal:career/08', .538, .41, .73),
    'indoor-voices': ('Nu Metal:career/12', .665, .57, .85),             # an acoustic guitar in a pool
    'nu-generation': ('Nu Metal:career/13', .474, .498, .95),
    'open-up-this-pit': ('Nu Metal:loading/02', .50, .50, 1),
    'got-the-bounce': ('Nu Metal:loading/05', .67, .50, .84),           # a car full of loudspeakers
    'annie-are-you-ok': ('Nu Metal:career/11', .50, .49, .92),          # karaoke
    'boom-na-da-noom-na': ('Nu Metal:pause', .50, .50, 1.1),            # headphones on the mask
    'push-it-faster': ('Nu Metal:loading/10', .50, .50, .94),           # streets spinning
    'worth-the-wait': ('Nu Metal:loading/08', .32, .44, .80),           # someone waiting on a vending machine
    'called-in-sick': ('Nu Metal:career/05', .58, .484, .87),            # on the operating table
    # Rock Hero: Desert
    'career-desert': ('Desert:background', .69, .50, .98),              # the amplifier tower
    'generator-party': ('Desert:career/03', .77, .58, .84),
    'sky-valley': ('Desert:loading/05', .64, .45, .88),                 # a cactus in front of the moon
    'green-machine': ('Desert:career/10', .67, .42, .56),               # the last one playing, next to the generator
    'the-iron-riff': ('Desert:loading/04', .80, .29, .58),              # a soldering iron
    'songs-for-the-deaf': ('Desert:career/08', .83, .36, .60),          # a radio full of sand
    'six-degrees-of-josh-homme': ('Desert:career/11', .66, .44, .76),
    'the-bass-came-first': ('Desert:career/07', .70, .67, .64),
    'the-first-pancake': ('Desert:loading/06', .47, .52, .40),
    'mountain-climber': ('Desert:career/04', .73, .15, .30),            # a guitarist on a roof
    'bring-water': ('Desert:career/04', .26, .75, .44),                 # a singer in a well
    'sixteen-minutes': ('Desert:career/12', .85, .60, .50),             # someone sitting it out
    'petrolhead': ('Desert:career/07', .19, .52, .66),
    'slow-is-hard': ('Desert:career/02', .912, .49, .28),               # a tortoise
    'down-in-the-swamp': ('Desert:career/06', .66, .66, .48),           # an alligator
    'world-of-fuzz': ('Desert:loading/11', .60, .48, .86),              # a lizard on a fuzz pedal
    'super-van-vacation': ('Desert:loading/04', .40, .60, .34),         # a tiny van under a magnifying glass
    'white-whale': ('Desert:career/09', .22, .36, .70),                 # a sandstorm shaped like a bison
    'too-fast-for-the-desert': ('Desert:loading/10', .80, .44, .62),    # a roadrunner
    'last-lights': ('Desert:career/03', .195, .66, .46),                 # headlights round the band
    # Rock Hero: Britrock
    'career-britrock': ('Britrock:career/09', .62, .52, .74),           # the runaway shopping trolley
    'weekend-ticket': ('Britrock:career/10', .26, .42, .70),            # the crowd behind the drum kit
    'troublegum': ('Britrock:career/03', .79, .46, .80),                # the drummer from behind
    'supermassive': ('Britrock:career/08', .78, .46, .66),              # two people, far too loud
    'no-ones-going-to-take-me-alive': ('Britrock:loading/07', .25, .52, .84),   # the white stag
    'hysterical': ('Britrock:career/06', .61, .62, .56),                # laughing on the dance floor
    'mad-for-it': ('Britrock:career/02', .215, .50, .74),                # the guitarist in the tracksuit top
    'four-nations': ('Britrock:career/04', .74, .68, .54),              # the van with the red lion
    'im-a-creep': ('Britrock:loading/05', .555, .80, .40),              # the boiled egg with a face
    'karma-police-academy': ('Britrock:career/05', .66, .40, .80),      # the broken umbrella
    'no-guitar-required': ('Britrock:career/08', .40, .46, .34),        # the cat in mid-air
    'earth-vs-you': ('Britrock:loading/08', .47, .48, .80),             # a drum kit on someone's back
    'the-falsetto-is-optional': ('Britrock:career/11', .60, .37, .70),  # a solo on a tennis racket
    'you-look-good-on-the-dancefloor': ('Britrock:career/06', .27, .34, .62),   # the red tights
    'sticky-carpet': ('Britrock:results', .575, .87, .25),          # a shoe that stayed behind
    'i-get-knocked-down': ('Britrock:career/08', .46, .80, .32),        # a falling gnome
    'where-are-they-now': ('Britrock:career/13', .375, .165, .32),        # the gold record
    'caffeine-overdose': ('Britrock:loading/05', .22, .46, .62),        # a mug of tea, stirred with a plectrum
    'flat-out': ('Britrock:career/09', .36, .78, .42),                  # the dog that chases the trolley
    'headliner': ('Britrock:loading/03', .53, .42, .84),                # the singer on the canal boat
    # Rock Hero: Hair Metal
    'career-hair-metal': ('Hair Metal:background', .66, .42, .84),          # Trixie and Dallas back to back
    'hole-in-the-ozone-layer': ('Hair Metal:loading/05', .34, .36, .66),    # hair at the hairdresser's
    'put-your-lighters-up': ('Hair Metal:career/11', .52, .36, .70),        # on the piano
    'ladies-night': ('Hair Metal:results', .78, .50, .62),                  # wringing out her hair
    'umlaut-overload': ('Hair Metal:loading/06', .46, .34, .66),            # pearl-headed pins
    'might-as-well-practise': ('Hair Metal:career/09', .24, .56, .84),
    'the-brown-sound': ('Hair Metal:career/12', .75, .44, .84),             # solo on the roof
    'hold-on-to-what-weve-got': ('Hair Metal:career/08', .62, .42, .78),    # a mattress on the stairs
    'final-countdown': ('Hair Metal:career/06', .81, .32, .56),             # the upside-down drummer
    'dr-shred': ('Hair Metal:career/12', .29, .60, .62),                    # smoking fingers
    'scarred-for-life': ('Hair Metal:career/02', .66, .76, .46),            # under the amplifier
    'it-came-with-a-power-tool': ('Hair Metal:career/05', .24, .44, .62),   # the wind machine
    'welcome-to-the-strip': ('Hair Metal:career/04', .24, .48, .84),        # one more poster
    'heart-starter': ('Hair Metal:loading/08', .84, .48, .60),              # coffee
    'were-not-gonna-fake-it': ('Hair Metal:loading/10', .82, .36, .62),     # a wig
    'year-of-the-video': ('Hair Metal:career/05', .59, .38, .68),           # flying for the camera
    'too-much-hairspray': ('Hair Metal:career/07', .62, .34, .66),          # stuck under a bridge
    'funky-spandex': ('Hair Metal:loading/04', .235, .55, .82),              # animal print in the wash
    'before-nevermind': ('Hair Metal:career/10', .66, .44, .78),
    'encore-encore': ('Hair Metal:loading/01', .18, .82, .36),              # boots behind the curtain
    # Rock Hero: Classic Rock
    'career-classic-rock': ('Classic Rock:background', .85, .53, .50),      # one more amplifier up the hill
    'record-collection': ('Classic Rock:loading/04', .79, .31, .60),        # the record player
    'play-free-bird': ('Classic Rock:loading/08', .865, .13, .25),          # a hen on an amplifier
    'no-stairway': ('Classic Rock:career/04', .31, .31, .52),               # the landlord holds up his key
    'stairway-allowed': ('Classic Rock:career/12', .63, .60, .40),          # drums at the foot of the stairs
    'hammer-of-the-gods': ('Classic Rock:career/09', .70, .72, .56),        # coal for the organ
    'killer-queen': ('Classic Rock:career/11', .86, .42, .48),
    'is-this-the-real-life': ('Classic Rock:career/07', .79, .36, .58),     # a whole ship on the stage
    'british-invasion': ('Classic Rock:career/01', .84, .50, .56),          # hands over her ears
    'half-a-million-strong': ('Classic Rock:career/02', .25, .44, .40),     # the one who is awake
    'talkin-bout-my-bass': ('Classic Rock:career/01', .63, .31, .46),
    'glitter-bomb': ('Classic Rock:career/03', .80, .74, .52),              # platform boots
    'southern-hospitality': ('Classic Rock:career/06', .48, .63, .40),      # guitars on a pick-up truck
    'high-tide': ('Classic Rock:career/06', .74, .27, .42),                 # the catfish
    'its-a-long-one': ('Classic Rock:career/07', .19, .24, .46),            # dinner on the balcony
    'twice-as-nice': ('Classic Rock:career/08', .65, .42, .62),             # two guitars back to back
    'highway-patrol': ('Classic Rock:menu', .40, .22, .44),                 # two vans side by side
    'hello-cleveland': ('Classic Rock:menu', .64, .48, .56),                # lost, with a map
    'more-cowbell': ('Classic Rock:menu', .16, .13, .25),
    'the-crowd-wants-more': ('Classic Rock:career/13', .37, .62, .56),      # shouting into the microphone

    # Rock Hero: Pop Punk
    'career-pop-punk': ('Pop Punk:career/10', .735, .38, .56),              # Mr Pemberton sings along
    'hey-ho': ('Pop Punk:career/01', .568, .22, .42),                       # into the lampshade
    'gone-platinum': ('Pop Punk:career/02', .49, .29, .46),                 # mud in the face
    'the-riff-everyone-learned-first': ('Pop Punk:career/13', .57, .50, .62),
    'all-the-small-stars': ('Pop Punk:career/13', .257, .78, .42),          # the little brother
    'keep-em-separated': ('Pop Punk:career/04', .55, .72, .46),
    'bust-lip': ('Pop Punk:career/09', .676, .62, .46),                     # the skateboarder
    'it-was-never-a-phase': ('Pop Punk:career/05', .49, .56, .70),
    'a-title-longer-than-the-song': ('Pop Punk:menu', .58, .24, .44),       # the teacher
    'carry-on': ('Pop Punk:career/06', .67, .50, .44),                      # the skeleton suit
    'front-row': ('Pop Punk:career/07', .645, .20, .36),                    # the singer on the roof
    'dance-dance-bass-bass': ('Pop Punk:career/12', .74, .40, .66),
    'something-to-shout': ('Pop Punk:career/07', .17, .29, .56),            # the headmaster
    'not-in-this-basement': ('Pop Punk:career/08', .545, .78, .36),
    'two-minutes-on-the-clock': ('Pop Punk:loading/07', .83, .33, .58),
    'pick-it-up': ('Pop Punk:career/12', .137, .36, .48),                   # the trombone
    'better-than-the-original': ('Pop Punk:career/11', .285, .30, .54),     # the bride
    'faster-louder': ('Pop Punk:loading/05', .63, .68, .56),                # the scooter
    'pick-up-the-phone': ('Pop Punk:career/13', .53, .865, .27),
    'one-more-chorus': ('Pop Punk:loading/10', .81, .44, .38),              # somebody clapped
    # Rock Hero: Metalcore
    'career-metalcore': ('Metalcore:career/05', .52, .36, .50),             # Mr Dahl sings along
    'open-it-up': ('Metalcore:career/01', .51, .48, .60),                   # the microphone goes round
    'hall-show': ('Metalcore:results', .21, .62, .72),                      # feet in the bucket
    'good-cop-bad-cop': ('Metalcore:loading/08', .545, .54, .56),           # the customs officer
    'smudged': ('Metalcore:career/02', .63, .40, .50),
    'car-park-champion': ('Metalcore:career/03', .735, .26, .50),           # the high jump
    'crabcore': ('Metalcore:career/12', .635, .54, .42),
    'seven-deadly-strings': ('Metalcore:career/07', .355, .26, .46),        # the false beard
    'pull-harder': ('Metalcore:career/09', .70, .54, .66),
    'tears-do-fall': ('Metalcore:loading/02', .735, .67, .46),
    'sheffield-steel': ('Metalcore:background', .62, .48, .56),
    'burn-in-your-own-groove': ('Metalcore:career/08', .345, .83, .30),     # a glass that spills over
    'from-down-under': ('Metalcore:loading/06', .27, .48, .66),
    'swedish-lessons': ('Metalcore:career/11', .22, .69, .28),              # a seal
    'lower': ('Metalcore:career/12', .15, .42, .50),                        # a cow answers
    'party-breakdown': ('Metalcore:career/13', .50, .58, .48),              # the bride and the grandfather
    'guilty-pleasure': ('Metalcore:loading/10', .50, .33, .50),             # the broom
    'halo-effect': ('Metalcore:career/09', .35, .56, .60),                  # the scarf that goes on and on
    'wide-awake': ('Metalcore:loading/03', .49, .64, .34),                  # the dog
    'one-last-breakdown': ('Metalcore:career/06', .72, .46, .80),
    # Rock Hero: Prog
    'career-prog': ('Prog:background', .255, .27, .30),              # the train on the neck of the guitar
    'gatefold-collection': ('Prog:menu', .18, .535, .20),            # a bed of vinyl records
    'working-men': ('Prog:menu', .795, .76, .40),                    # two miners at lunch
    'priest-of-syrinx': ('Prog:career/06', .875, .225, .40),         # organ pipes grown through a church
    'morse-code': ('Prog:career/11', .40, .27, .30),                 # birds on the telegraph wires
    'money-time-cigar': ('Prog:loading/03', .77, .20, .38),          # a drummer inside a clock
    'seven-to-the-bar': ('Prog:career/04', .893, .21, .36),          # counting on his fingers
    'spiral-out': ('Prog:loading/02', .31, .62, .34),                # the shell of a snail
    'crimson-kings': ('Prog:career/01', .89, .46, .36),              # a king asleep
    'conservatory-graduate': ('Prog:career/08', .60, .21, .36),      # the professor
    'may-i-have-this-dance': ('Prog:career/10', .43, .31, .34),      # footprints going round in a loop
    'race-car-driver': ('Prog:loading/02', .89, .84, .30),           # a beetle that overtakes the snail
    'in-the-seventies': ('Prog:career/02', .77, .42, .80),           # a lighthouse stuck in a door
    'no-singing': ('Prog:loading/07', .472, .86, .24),               # cushions over his ears
    'put-the-kettle-on': ('Prog:loading/05', .165, .73, .40),        # a kettle of stars
    'ghost-whisperer': ('Prog:career/06', .395, .63, .36),           # rowing with a harmonium
    'whale-watching': ('Prog:career/09', .32, .765, .36),            # the whale watches back
    'lost-count': ('Prog:background', .235, .74, .38),                # out of measuring tape
    'bleeding-fingers': ('Prog:career/13', .83, .43, .56),           # one more note
    'the-last-bar': ('Prog:results', .24, .48, .40),                 # sweeping up sheet music
    # Guitar
    'solo-artist': 'guitarsolonintyexpert',                 # 90%
    'flawless-solo': 'guitarsoloany',                       # 100%
    'hopo-cidal-maniac': 'hopocidist',                      # 53,596
    'look-no-strumming': 'hopopercent',                     # 100% hammers
    'back-up-hero': 'lrb_finalcountdownsolo',               # two guitars
    # Bass
    'low-end-theory': 'fivestarnofailbass',
    'in-the-pocket': 'bassstreaklarge',                     # 500
    'against-the-grain': 'bassupstrumsninty',               # 90% up
    'bottom-line': 'rb3_bass_5starbass',
    # Drums
    'keeping-time': 'drumroll',
    'fastest-feet': 'kickpercentnintyhard',                 # 90%
    'fill-me-in': 'deploydrums',
    'heavy-cymbalism': 'realgoldstarprodrums',
    'an-i-mal': 'rb3_band_5starhardorbeatonhigher',         # a roaring tiger
    # Vocals
    'on-the-mic': 'vox_rb3_bohemiantripleawesomes',
    'serious-pipes': 'vox_rb3_tripleawesomes',              # 90%
    'mercurial-vocalist': 'vox_dlc_5starfreddy',
    'tambourine-master': 'percussionperfect',
    'virtuoso': 'perfectperformancesong',
    # Keys
    'ivory-tower': 'keyspeak',
    'keys-streaker': 'keystreakmedium',                     # 350
    'piano-man': 'fivestar3keys',
    'the-real-thing': 'realgoldprokeys',
    # Several instruments
    'jack-of-all-trades': 'tourplayedcontinental2',         # a tool belt
    'one-man-band': 'rb3_band_bandtier3',                   # three stars and every instrument
    # Band
    'getting-the-band-together': 'multiplayersession',
    'band-savior': 'singlesave',                            # a helping hand
    'in-unison': 'award_renameband',                        # two thumbs up at once
    'our-powers-combined': 'realgoldstarbass',              # a fist
    'they-ran-with-the-devil': 'tourbrozeregional2',        # a devil
    'string-twins': 'prokeystrainer3',                      # scales in balance
    'supergroup': 'rb3_band_5starhard',                     # every instrument and stars
    # Secrets
    'almost-got-it': 'keys_rb3_bohemiantripleawesomes',     # a boulder rolling back down
    'that-was-close': 'bass_rb3_streak',                    # a skull
    'dont-even-need-it': 'dlc_harddrivefiller',             # saved
    'hendrix-reborn': 'rghardlessons',                      # a guitar turned round
    'buy-a-guitar-already': 'dlc_ugcnerd',
    'ear-worm': 'rb3_proguitar_5starexpert',                # worms
    'extra-credit': 'guitartutorial03',                     # a video tape
    'tour-bus-breakdown': 'rb1_endlesssetlist',             # an explosion
}


def source_of(name):
    """The file an icon is made from, and which square of it if it isn't all."""
    picture = ICONS.get(name)
    if isinstance(picture, tuple):
        own_set, picture_name = picture[0].split(':')
        return os.path.join(SETS, f'Rock Hero {own_set}', 'raw', picture_name + '.png'), picture[1:]
    if name.startswith('career-'):
        return os.path.join(EMBLEMS, CAREERS[name.removeprefix('career-')] + '.png'), None
    if not picture.endswith('.png'):
        picture = f'acc_{picture}_keep.png'
    return os.path.join(GOALS, picture), None


def make(path, square=None):
    """A square of SIZE pixels: emblems and round awards as they are, full pictures with round corners and a thin edge."""
    picture = Image.open(path).convert('RGBA')
    if square:
        x, y, half = square[0] * picture.width, square[1] * picture.height, square[2] * picture.height / 2
        picture = picture.crop([round(side) for side in (x - half, y - half, x + half, y + half)])
    has_background = picture.getchannel('A').resize((9, 9)).getpixel((0, 0)) > 200
    if not has_background:
        picture = picture.crop(picture.getchannel('A').point(lambda a: 255 * (a > 16)).getbbox())
    box = SIZE - 8
    scale = box / max(picture.size)
    picture = picture.resize([round(side * scale) for side in picture.size], Image.LANCZOS)

    if has_background:
        large = Image.new('L', (picture.width * 4, picture.height * 4))
        ImageDraw.Draw(large).rounded_rectangle((0, 0, large.width - 1, large.height - 1), CORNER * 4, fill=255)
        picture.putalpha(ImageChops.multiply(picture.getchannel('A'), large.resize(picture.size, Image.LANCZOS)))
        # Dark pictures would have no visible shape on a dark page
        edge = Image.new('RGBA', large.size)
        ImageDraw.Draw(edge).rounded_rectangle((2, 2, large.width - 3, large.height - 3), CORNER * 4, outline=(255, 255, 255, 70), width=10)
        picture.alpha_composite(edge.resize(picture.size, Image.LANCZOS))

    icon = Image.new('RGBA', (SIZE, SIZE))
    icon.paste(picture, ((SIZE - picture.width) // 2, (SIZE - picture.height) // 2))
    return icon


def make_sheet(achievements, path):
    size, columns = 116, 13
    rows = -(-len(achievements) // columns)
    sheet = Image.new('RGB', (columns * (size + 14), rows * (size + 32)), (24, 24, 30))
    draw = ImageDraw.Draw(sheet)
    for i, item in enumerate(achievements):
        x, y = i % columns * (size + 14) + 7, i // columns * (size + 32) + 6
        icon = Image.open(os.path.join(OUT, item['icon'])).resize((size, size), Image.LANCZOS)
        sheet.paste(icon, (x, y), icon)
        draw.text((x, y + size + 4), item['name'][:21], fill=(215, 215, 215))
    sheet.save(path, quality=90)


def main():
    sheet = None
    if sys.argv[1:2] == ['--sheet'] and len(sys.argv) == 3:
        sheet = os.path.abspath(sys.argv[2])
        if os.path.normcase(sheet).startswith(os.path.normcase(REPOSITORY) + os.sep):
            sys.exit('The artwork must stay out of the repository folder, so save the sheet somewhere else.')
    elif sys.argv[1:]:
        sys.exit(__doc__)
    with open(os.path.join(HERE, 'achievements.json'), encoding='utf-8') as file:
        achievements = json.load(file)['achievements']
    names = [item['icon'].removesuffix('.png') for item in achievements]
    known = {f'career-{name}' for name in CAREERS} | set(ICONS)
    if set(names) != known:
        sys.exit(f'Not in the table: {sorted(set(names) - known)}\nNot in achievements.json: {sorted(known - set(names))}')
    sources = [source_of(name) for name in names]
    if twice := {source for source in sources if sources.count(source) > 1}:
        sys.exit(f'Used for two achievements: {sorted(twice)}')

    os.makedirs(OUT, exist_ok=True)
    for name in names:
        make(*source_of(name)).save(os.path.join(OUT, name + '.png'), optimize=True)
    for file in sorted(set(os.listdir(OUT)) - {name + '.png' for name in names}):
        print(f'Not used by any achievement: {os.path.join(OUT, file)}')
    print(f'{len(names)} icons in {OUT}')
    if sheet:
        make_sheet(achievements, sheet)
        print(f'All of them together: {sheet}')


if __name__ == '__main__':
    main()
