# Tour mode

How Tour works, how to change it, and why it is the way it is. Built from draft 2 of the design (2026-12-24). Items marked ✅ were decided
by the user; the rest was agreed as a starting point, to be tweaked after playing.

- To change numbers, tours or perks: [Changing the files](#changing-the-files)
- What was decided while building, and may need another look: [Choices made while building](#choices-made-while-building)
- Where the code is: [How it is built](#how-it-is-built)

## In short

Tour is a roguelite career. You pick a named tour, such as Garage Days or Monsters of Metal, and play it as one run of 4-20
songs. You choose each song from three. Misses wear down a health bar that lasts the whole run, and perks make you stronger
as you go. When your health and retries are gone the run is over, but the fans you won are kept. Fans open new tours and pay
for permanent upgrades, so the next run goes further.

| From Rock Band 3's career | From the roguelite plan |
|---|---|
| Several named tours of different lengths | ✅ One pick from three songs for each gig |
| Stops with their own objective, up to 5 points a song on top of the stars | ✅ A health bar beside the crowd meter |
| Bronze, silver and gold per tour | ✅ Limited retries, at a cost |
| Fans and ranks that open new tours early | ✅ Earned rerolls and star power perks |
| Goals that come in steps, each harder than the last | ✅ Permanent stat upgrades |

✅ **Fixed rules:** no goal needs a full combo or gold stars. 5 stars is a good result, not the expected one. A first attempt
at a tour gets about two-thirds of the way. No competitive modes. Ranks and medals exist only inside Tour. Tour never changes your
normal high scores.

✅ **Everything is config:** every number, tour, stop, venue, perk and reward is in JSON files. See [Config files](#config-files).

## Words used here

| Word | Meaning |
|---|---|
| **Tour** | A named set of stops with its own theme, songs and venues |
| **Run** | One attempt at a tour, from the first song until you finish or run out |
| **Stop** | A place on the tour. Has a list of venues, one objective and 2-3 gigs |
| **Gig** | One song |
| **Tips** | Money earned and spent during a run |
| **Fans** | Permanent total across all runs. Never spent, never lost |
| **Perk** | A bonus that lasts until the run ends |
| **Upgrade** | A bonus that lasts forever |

## How a run goes

1. **Pick a tour,** then a difficulty. It stays fixed for the run. Lead guitar only at first, because the song ratings are for guitar.
2. **Pick a starting perk** from three.
3. **Arrive at a stop.** The screen shows the venue, the objective and the number of gigs.
4. **Pick a song** from three. Play it. Repeat for each gig at the stop.
5. **Leave the stop.** Recover 20 health, pick a free perk from three, then visit the shop.
6. **Repeat** until the last stop. Its final gig is the headliner.
7. **The run ends,** finished or not. Tips earned become fans, and goals and medals are counted.

A run is saved after every song and can be continued days later. Each profile has one run at a time. Giving up a run ends it
and still pays its fans.

## Choosing songs

Each gig offers three songs that suit the tour's theme:

| Offer | Rating | Bonus |
|---|---|---|
| Safe | One below the gig's level | -2 tips |
| Standard | The gig's level | None |
| Bold | One above the gig's level | +4 tips |

- **Safe is limited:** one Safe pick per stop. After that its card shows a second Standard song.
- **On each card:** title, artist, year, rating, length, number of star power phrases, your best result, and the bonus.
- **Fits the objective:** star power objectives only offer songs with at least four star power phrases,
  Solo Spot only songs with a solo, and Let It Ring only songs with enough long notes.
- **Too few songs:** if a card has nothing left to offer at its rating, it shows another Standard song. Garage Days has only five
  songs rated 0, for example.
- **One song per artist:** a choice never has two songs by the same artist, also after a reroll. If there aren't enough artists,
  it shows fewer cards, but always at least one.
- **No repeats:** a song appears once in a run, and one band at most twice. Songs from your last two runs are avoided.
- **Reroll:** replaces all three songs. You start with one and can earn or buy more.
- **Headliner:** the last gig offers three well-known songs from the top of the tour's range. They can't be rerolled.

## Health, failing and retries

There are two bars during a song:

| | Crowd meter | Health |
|---|---|---|
| Lasts for | One song | The whole run |
| Goes down with | Misses and overstrums, as now | Missed notes |
| Goes up with | Hit notes, as now | 5 stars, leaving a stop, the shop and perks |
| Empty means | The song is failed | The song is failed |

**Damage** is based on the share of notes missed, so long songs and busy charts aren't punished. Missing 1% of a song costs
the tour's damage value. With a value of 6, a song at 94% costs 36 health. The bar moves with each miss, so you see it live.

**Difficulty** changes the damage: Expert x0.8, Hard x1, Medium x1.25, Easy x1.5. Without this, Expert would get much less far
than Hard, and Easy would be the quickest way to earn fans. Only Hard and Expert are based on your results.

**Recovery:** a 5-star song gives 5 health and leaving a stop gives 20. Health starts at 100 and can't go over its maximum.

✅ **Empty health stops the song at once.**

**Failing a song** (either bar empty, or you quit, restart or close the game) uses a retry:

- You play the same song again. Health goes back to what it was before the song, or 50 if that is higher.
- The failed attempt earns nothing.
- With no retries left, the run is over.

You start with one retry. More come from the shop, perks and upgrades. No Fail is ignored, as in Challenges.

## Tips and medals

Each gig pays up to 10 tips, changed by the bonus of a Safe or Bold song:

- **Stars:** 1 tip per star, up to 5.
- **Objective:** 0-5 tips.

Medals count all tips *earned*, so spending never costs you one. A tour has to be finished to give a medal. ✅ Medals are kept
per difficulty.

| Songs in the tour | 4 | 6 | 8 | 10 | 12 | 14 | 16 | 20 |
|---|---|---|---|---|---|---|---|---|
| Bronze (6 a song) | 24 | 36 | 48 | 60 | 72 | 84 | 96 | 120 |
| Silver (7 a song) | 28 | 42 | 56 | 70 | 84 | 98 | 112 | 140 |
| Gold (8 a song) | 32 | 48 | 64 | 80 | 96 | 112 | 128 | 160 |

4 stars with an average objective is 7, so silver is a normal finish and gold a strong one.

### Shop

Open after every stop except the last. A stop with two songs earns about 14 tips, so expect one purchase per visit.

| Item | Price | Limit per visit |
|---|---|---|
| Recover 20 health | 12 | No limit |
| A perk, from three on show | 12 (rare: 20) | 1 |
| Reroll | 4 | 2 |
| Retry | 24 | 1 |

## Objectives

One per stop, the same for all its gigs. Tips rise evenly between the two percentages: nothing at the first, all 5 at the
second. The percentages are estimates until they have been played.

| Objective | What counts | 0 tips at | 5 tips at |
|---|---|---|---|
| **Star power** | | | |
| Star Power Frenzy | Activations, out of the most possible | 30% | 90% |
| Full Tank | Activations with a full bar, out of the most possible | 20% | 80% |
| Perfect Timing | Activations at the highest multiplier, out of the most possible | 20% | 80% |
| Power Streak | Notes hit during star power, out of what the star power you earn allows | 40% | 85% |
| Long Burn | Time in star power, out of the most possible | 40% | 85% |
| **Streaks and sections** | | | |
| Streakmania | Notes inside streaks of 50 or more | 10% | 60% |
| Clean Sections | Sections played at 95% or better | 30% | 80% |
| Spotlight | Marked sections played at 95% or better. They light up | 30% | 80% |
| **New in draft 2** | | | |
| Solo Spot | Notes hit in guitar solos | 70% | 92% |
| Showstopper | Notes hit in the busiest 30 seconds of the song, shown with a countdown | 65% | 90% |
| Strong Finish | Notes hit in the last quarter of the song | 80% | 97% |
| Shake It Off | Breaks in your streak that you follow with 20 clean notes. No breaks is full marks | 30% | 70% |
| Let It Ring | Length of long notes held to the end | 60% | 92% |
| Light Touch | Overstrums per 100 notes, so fewer is better | 5 | 1 |

None of the six new ones use star power, because five of the first eight do. They also reward different things: recovering,
holding notes and not mashing, not only accuracy.

**Where they can appear:** an objective is used at a stop only if at least 10 songs at the gigs' level fit it. Only Solo Spot at the
first stop of Garage Days and Local Heroes falls short today.

## Perks

You get one at the start, one after each stop and any you buy. **You can hold six.** After that a new one
replaces one you pick. Each can be held once. Rare ones show up about one time in five, more often on later stops.

### Star power

| Perk | Effect | |
|---|---|---|
| Warm-Up Act | Start every song with half a bar | Common |
| Big Finish | Star power phrases fill 40% more | Common |
| Slow Burn | Star power drains 25% slower | Common |
| Crowd Surfer | +1 tip for a song with three or more activations | Common |
| Bright Lights | Misses during star power cost no health | Rare |
| Encore Energy | Unused star power carries over to the next song | Rare |
| Power Chord | Activating with a full bar gives 5 health | Rare |

### Health

| Perk | Effect | |
|---|---|---|
| Thick Skin | 15% less damage | Common |
| Slow Starter | The first 8 misses of each song cost no health | Common |
| In the Zone | Every 50 notes in a row gives 1 health | Common |
| Roadie | Recover 10 more after each stop | Common |
| Friendly Crowd | Ending a song with a full crowd meter gives 4 health | Common |
| Standing Ovation | 4 stars or more gives 8 health | Rare |
| Second Wind | Once per run, empty health becomes 50 instead | Rare |

### Tips and choice

| Perk | Effect | |
|---|---|---|
| Tip Jar | +1 tip for every song with 4 stars or more | Common |
| Inside Contact | One free reroll at each stop | Common |
| Easy Brief | Objective targets are 15% lower | Common |
| Haggler | The shop is 25% cheaper | Common |
| Wide Setlist | Four songs to choose from instead of three | Rare |
| Show-Off | Bold songs pay double their bonus | Rare |

### Deals (later)

Strong perks with a price, offered now and then. For example **Glass Guitar:** 50% more tips, 30% more damage. **All In:** no
Safe songs, and every song pays 2 more.

## The tours

✅ Eight tours. Songs come from the official games and DLC, like Challenges. "Songs" is the number that fit today, and
"Ratings" runs from the easiest Safe song to the hardest Bold one.

| # | Tour | Theme | Opens at | Stops | Gigs | Ratings | Songs | Damage |
|---|---|---|---|---|---|---|---|---|
| 1 | Garage Days | Hits that were in both Guitar Hero and Rock Band | Start | 2 | 4 | 0-3 | 300 | 7.5 |
| 2 | Local Heroes | Indie, punk and pop punk | Start | 3 | 6 | 0-4 | 241 | 8.25 |
| 3 | Highway 61 | Southern rock, blues and classic rock | Finish 1 and 2 | 4 | 8 | 0-4 | 389 | 7.25 |
| 4 | West Coast | California and Seattle, grunge | Rank 3 | 4 | 10 | 1-5 | 502 | 6 |
| 5 | Britain & Ireland | British and Irish bands from the 60s on | Rank 4 | 5 | 12 | 1-5 | 288 | 6.25 |
| 6 | Festival Season | Alternative and college rock | Rank 6 | 6 | 14 | 1-5 | 377 | 6.25 |
| 7 | Monsters of Metal | Metal, thrash and glam | Rank 8 | 6 | 16 | 2-6 | 423 | 5.5 |
| 8 | World Tour | Everything | Rank 10 | 8 | 20 | 1-6 | 2808 | 6 |

- ✅ **Tours 3 to 8 need both Garage Days and Local Heroes finished,** however many fans you have. From West Coast on they also need
  the rank in the table.
- **Length:** two songs more each time, then 20 for World Tour. That is 90 songs in all.
- **Time:** a song takes about 4-5 minutes with menus. That is under 20 minutes for 4 songs, 45 for 10, just over an hour for 14
  and an hour and a half for 20.
- **Difficulty rises within a tour,** from the bottom of its range to the top.
- **Damage** is what sets how hard a tour is. It is highest on the first tours because their songs are easy and they are short.
- **Garage Days is the exception to the two-thirds rule.** With four songs, stopping most first attempts at two-thirds would
  need one average song to cost about half your health. It is set so that six in ten first attempts finish.

### Stops

Every stop has a list of venues, and each run picks one at random, avoiding the ones from your last runs. All 183 installed venues
are used, each in one place. A venue that is later removed is skipped, and a stop left with none picks any venue.

Venues are grouped by name and game, not by looking at each one, so expect to move a few.

| Tour | Stop | Gigs | Venues |
|---|---|---|---|
| **Garage Days** | Basement jam | 2 | GH1_Basement, GHM_RehearsalRoom, GH3_Party, GHWT_FratHouse |
| **Garage Days** | Battle of the Bands | 2 | GH2_Battle, GHA_Nipmuc, RB3_CheapShotRecords, GHWT_RecordStore |
| **Local Heroes** | Dive bars | 2 | GH1_SmallClub, GH2_Small1, GH3_Dive, RB3_TheQuarterHole, RB3_CharlesPub |
| **Local Heroes** | Punk basements | 2 | WOR_PunkStage, RB2_TheUnderground, RB3_504Cypress, GDRB_TheWarehouse, GH2_Small2 |
| **Local Heroes** | Downtown | 2 | GH1_BigClub, GH2_Big, RB2_TheSaltHouse, RB2_TheRails, RB3_RampArts |
| **Highway 61** | Roadhouses | 2 | RB3_SweatysBBQ, RB3_TheBisonRoom, RB3_Gasolina, WOR_HouseBand |
| **Highway 61** | The open road | 2 | GH5_Carhenge, GH5_DragRace, GHSH_Canyon, LRB_StudFarm |
| **Highway 61** | Nashville | 2 | GH5_Nashville, GHWT_HouseOfBlues, GHWT_Studio, RB2_PalaceHotelBallroom |
| **Highway 61** | New Orleans | 2 | GH5_NewOrleans, GHWT_Bayou, GHWT_Hotel, RB3_DynamitePalace |
| **West Coast** | Seattle | 2 | RB2_TheSealthTheater, RB3_GasWorksTavern, RB3_TheEstablishment |
| **West Coast** | The Bay | 2 | GH5_SanFrancisco, RB2_BayCityTheater, RB3_AlicesFreeLoveCafe, GDRB_FoxTheaterOakland, GHM_Studio |
| **West Coast** | Sunset Strip | 3 | GHVH_Starwood, RB2_TheSnakePit, GH3_Video, WOR_RiotHouse, GHVH_Studio, GHVH_LABlockParty |
| **West Coast** | Bright lights | 3 | GH5_Vegas, GHM_Forum, RB3_WilshireForum, GH3_Artdeco, GHVH_SStage |
| **Britain & Ireland** | Church halls | 2 | AXL_Church, GHWT_Cathedral, RB2_Catedral22 |
| **Britain & Ireland** | Dublin and the docks | 2 | GH5_Dublin, LRB_TheParrotNPegleg, LRB_TheJollyRocker |
| **Britain & Ireland** | London | 2 | GHVH_London, GHSH_London, RB3_SavilleRow, GH1_Theatre, GH2_Theatre |
| **Britain & Ireland** | Castles and stones | 3 | GH2_Stonehenge, GHWT_Castle, LRB_BrickinghamCastle, LRB_BricktonManor, RB2_TheManor |
| **Britain & Ireland** | Stadium night | 3 | GDRB_MiltonKeynesBowl, GHM_Donnington, LRB_WembrickStadium |
| **Festival Season** | Small stage | 2 | AXL_Outdoor, RB3_Festival1, RB3_DeMagischeTuin |
| **Festival Season** | Fairground | 2 | GHWT_Fairgrounds, RB2_CircoDeMusica, GHWT_Ballpark, RB2_SullivanSquare |
| **Festival Season** | Desert | 2 | GH3_Wikker, RB3_RocheDePlanete, RB2_IlGrandeTeatroDellaRoccia |
| **Festival Season** | Brick stage | 2 | LRB_Challenge_FarmRain, LRB_LegoCityStation, LRB_LegoCityZoo, LRB_LegoCitySpeedway, LRB_LegoCitySkyscraper, LRB_BillDittConstruction, LRB_Challenge_Demolition, LRB_Challenge_Ghostbusters |
| **Festival Season** | Second stage | 3 | GH1_Festival, GH2_Festival, RB3_Festival2 |
| **Festival Season** | Main stage | 3 | AXL_Festival, WOR_Festival, GHSH_Quebec |
| **Monsters of Metal** | Sideshow | 2 | GH5_Freakshow, GHWT_Goth, RB2_BibliothequeMorte, RB2_LeMaisonScramme, RB3_HeebieJeebies, GHA_NineLives |
| **Monsters of Metal** | Behind bars | 2 | GH3_Prison, GHWT_Military, RB3_EchoHangar, LRB_CrystalMine |
| **Monsters of Metal** | Frozen north | 3 | GH5_Norway, RB3_MjolnirLodge, GHM_IceCave, GHSH_PolarIceCap, RB2_Klauragdalsholl, LRB_Challenge_IceBreaker |
| **Monsters of Metal** | Metal arenas | 3 | GHM_Tushino, GHM_Meadowlands, GHM_Justice, GHM_MasterOfPuppets, GHM_Stone, GHWT_MetalFest |
| **Monsters of Metal** | Caves and fire | 3 | WOR_2112Cave, WOR_Barbarian, WOR_MansionStudio, LRB_TheBoneCave, LRB_VolcanicRock |
| **Monsters of Metal** | Hell | 3 | GH3_Hell, WOR_FinalBattle, LRB_TheAbyss |
| **World Tour** | New York and Boston | 2 | GHWT_NewYork, GH5_Subway, GHA_MaxsKansasCity, RB2_EmpireSquareGarden, GHA_Orpheum, RB2_HancockTheater |
| **World Tour** | Latin America | 2 | GH5_MexicoCity, RB3_ElOcho, RB3_TheRockacabana, RB3_TeatroFantasma, GHSH_Amazon |
| **World Tour** | Western Europe | 2 | GHVH_Paris, GHVH_Rome, RB2_IlBlueDive, RB3_DiscotecaDiLuce, RB2_RanstadTheater, RB2_LaSalleDeBalRoyale, RB3_ChronosClub |
| **World Tour** | Berlin to Stockholm | 2 | RB3_TheWall, RB3_KlubWeisbrot, RB3_DasKrapfentheater, RB3_StockholmSynthdrome, RB2_SwedisphereTheater |
| **World Tour** | Egypt | 3 | GH5_Cairo, WOR_Egypt, GHSH_Sphinx |
| **World Tour** | Asia and Australia | 3 | GH3_Budokan, GHSH_GreatWall, GHWT_Harbor, RB2_ShengLiStadium, RB2_GorillaDome, RB2_BennelongOperaHouse |
| **World Tour** | Out of this world | 3 | GH5_LHC, GHWT_SciFi, GHSH_Atlantis, LRB_TheMoon, LRB_UFO, LRB_SpaceRockFestival, LRB_TheCoralRiff, LRB_Challenge_OctopusAttack, LRB_Challenge_UFOBreakdown, RB3_OrionLounge, RB3_JimmyAstros |
| **World Tour** | The big one | 3 | GH1_Arena, GH2_Arena, GHA_HalftimeShow, GHA_HallOfFame, RB2_PenfoldDome, RB3_AbazanArena, WOR_EpicStage, GHVH_DrumKit, GHVH_Frankenstrat |

### Twists

From tour 4 on, a tour has twists at some of its stops, never the first or last: one for West Coast and Britain & Ireland, two for
Festival Season and Monsters of Metal, three for World Tour. They are drawn when the run starts and shown before you commit.
Each gig there pays 2 extra tips.

| Twist | Effect |
|---|---|
| Power Cut | No star power. Never paired with a star power objective |
| Tough Crowd | The crowd meter starts at a quarter and drops twice as fast |
| Running Late | Songs play at 105% speed |
| No Soundcheck | You only see the artist, not the song |
| **Lost Luggage** (new) | Your perks don't work at this stop. Upgrades still do |
| **Dead Monitors** (new) | No health bar, crowd meter, score or streak on screen |
| **Promoter's Pick** (new) | One song on offer and no rerolls |
| **Press Night** (new) | Misses cost 25% more health, but objective tips count double |

## Tours of the original games

Twenty more tours, under their own headings, from the scripts of Rock Band 1, 2 and 3. In each city you first **pick a set list**:

| Set list | What you play |
|---|---|
| Fixed | The songs of the original, in its order |
| Random | One drawn song at a time, without rerolls. Pays 1 tip more per song |
| Your own | Each song from three, as everywhere in Tour |

| Tours | From | What is as in the game |
|---|---|---|
| Rock Band World Tour (5) | `RB1/tour_gen_<city>.txt` | 17 cities with their venues, gigs and names |
| Rock Band 2 World Tour (5) | `RB2/tour_gen_<city>.txt` | 24 cities, the same way |
| Rock Band 3 Road Challenges (10) | `RB3/config_gen_tour_descs.txt` | Names, cities, venues, objectives, number of songs and their range of difficulty |

**What we chose:**

- **One tour per region.** The world tours had no end; you travelled as you liked. The van, bus, jet and Hall of Fame that opened new places
  are ranks 2, 4, 7 and 10 here. The first tours are open from the start.
- **A longer set list is a bigger risk.** It pays more tips and needs more for a medal, but health only recovers after the stop.
- **Set lists of more than 8 songs are left out,** 13 in all, with the Endless Setlists. So are the Drum, Bass and Vocal Legends.
- **The songs of the fixed set lists in Rock Band 3** are only numbers in the scripts. We read them as places in the list by band difficulty,
  as in the first two games. *Imagine* has no guitar, so a random song takes its place.
- **Rock Band 3's set lists by genre or decade** aren't in the scripts we have, so a stop has one random and one custom list at most.
- **Damage** comes from simulated runs, to be as hard as our own tours at the same rank. It hasn't been tested by playing.

## Fans, ranks and upgrades

**Fans** come from three places:

- **Every run:** one fan per tip earned, finished or not. A failed run is never wasted.
- **Tours:** 4 per gig for finishing one the first time, plus 1, 2 and 3 per gig for its first bronze, silver and gold. That is up
  to 40 for Garage Days and 200 for World Tour.
- **Goals:** 10-40 each.

✅ Fans are the same on every difficulty.

A tour pays its finish and medal fans once, not once per difficulty.

**Ranks** need more fans each time. Every rank gives one upgrade point.

| Rank | 1 | 2 | 3 | 4 | 6 | 8 | 10 | 15 | 20 |
|---|---|---|---|---|---|---|---|---|---|
| Fans in total | 80 | 240 | 400 | 560 | 880 | 1,200 | 1,540 | 2,400 | 3,300 |

Finishing Garage Days gives about rank 1 and Local Heroes rank 2. After that, finishing a tour opens about one more. A player who hits
around 95% and finishes most tours at the first try has about 2,400 fans after all nine. Failed runs pay fans too, so later tours can
open before you finish the one before.

**Upgrades** cost one point each. ✅ They can be swapped freely between runs. 20 points fill everything.

| Upgrade | Per level | Levels |
|---|---|---|
| Stamina | +10 maximum health | 4 |
| Recovery | +5 health after each stop | 3 |
| Spare Strings | +1 retry at the start | 2 |
| Contacts | +1 reroll at the start | 2 |
| Float | +5 tips to spend at the start (not counted for medals) | 2 |
| Thick Strings | 5% less damage | 2 |
| Amplifier | Star power phrases fill 10% more | 2 |
| Regular Customer | One more perk on show in the shop | 1 |
| Good Manager | Choose the starting perk from five | 1 |
| Second Opinion | Swap the three perks on offer once per stop | 1 |

## Goals

Only Tour songs count. Each pays once. Progress adds up over all runs unless it says "in a song" or "in a run".

| Group | Goals (fans) |
|---|---|
| **On the road** | Finish 10 / 50 / 150 gigs (10 / 20 / 40). Play 15 / 40 / 80 different venues (10 / 20 / 40). Finish a run with every retry unused (30). Finish a run after dropping below 10 health (20) |
| **Star power** | Activate 25 / 100 / 300 times (10 / 20 / 30). Activate 4 times in a song (10). Stay in star power for 30 / 45 / 60 seconds without a break (10 / 20 / 30) |
| **Streaks** | 100 / 200 / 300 notes in a song (10 / 20 / 30) |
| **Accuracy** | 90% on 5 / 20 / 60 gigs (10 / 20 / 30). 95% on a song rated 3 or higher (20). 85% or better on 5 / 20 guitar solos (10 / 20) |
| **Stars** | 5 stars on 3 / 10 / 30 gigs (10 / 20 / 40). 4 stars or more on every gig in a run (30) |
| **Objectives** | All 5 tips on 5 / 25 gigs (10 / 20). All 5 tips on eight different objectives (30). All 5 tips on every gig at a stop (20) |
| **Bold choices** | Play 5 / 25 Bold songs (10 / 20). 4 stars on a song rated 5 or higher (30) |
| **Notes** | Hit 5,000 / 25,000 / 100,000 notes (10 / 20 / 30). 1,000 / 5,000 / 20,000 hammer-ons and pull-offs (10 / 20 / 30) |
| **Builds** | Finish a run with three star power perks (20). Finish a run without buying anything (30) |

That is 43 goals worth 900 fans.

**Hall of Fame:** finishing World Tour opens one last setlist, eight famous guitar songs in a fixed order with the full rules of
a run. Finishing it is the end of the mode.

| Stop | Songs (rating) |
|---|---|
| The riffs | Smoke on the Water (2), Enter Sandman (3) |
| The classics | Hotel California (3), Sweet Child O' Mine (4) |
| The masters | Cliffs of Dover (5), One (5) |
| The Hall of Fame | Free Bird (3), Through the Fire & Flames (6) |

## Balance

The numbers above come from a simulation, not from play. It played each tour 4,000 times with how well you do on Hard guitar,
taken from your 77 saved results and the rating of each song.

| Rating | 0-1 | 2 | 3 | 4 | 5 | 6 |
|---|---|---|---|---|---|---|
| Notes missed on Hard | 5% | 7% | 8% | 9% | 11% | 14% |

| Tour | First attempt gets to | First attempt finishes | Finishes with all upgrades |
|---|---|---|---|
| Garage Days | 88% | 62% | 100% |
| Local Heroes | 67% | 13% | 94% |
| Highway 61 | 69% | 18% | 97% |
| West Coast | 69% | 13% | 90% |
| Britain & Ireland | 69% | 12% | 85% |
| Festival Season | 68% | 11% | 81% |
| Monsters of Metal | 64% | 6% | 53% |
| World Tour | 76% | 12% | 31% |

Each first attempt assumes the upgrades you would have by then. Finishing all eight takes about 19 runs, or 180 songs and
14 hours. World Tour is a little easier than the two-thirds rule: at two-thirds, only one run in nine finished it even with every
upgrade, at an hour and a half each.

**What it doesn't know:** ratings 0 and 6 have very few plays, only finished songs are saved, objectives are a guess at 3 tips
each, every perk counts as 5% less damage, twists are left out, and only Standard songs are picked. Good perk choices should
therefore beat these numbers.

**Tuning:** damage per tour is the main setting.

## Config files

✅ Nothing below needs a new build. The files are in `Data/tours`, next to the `Songs` folder, and are read again each time
the Tour page opens.

| File | Holds |
|---|---|
| `rules.json` | Health, damage per difficulty, recovery, retries, Safe and Bold, tips, medals, shop, fans, ranks, upgrades |
| `objectives.json` | Each objective: what it measures, the two percentages, which songs fit |
| `perks.json` | Each perk: name, text, common or rare, its effects and their size |
| `twists.json` | Each twist: name, text, effects, extra tips |
| `goals.json` | Each goal: text, what it counts, the steps and their fans |
| `tours/<name>.json` | One tour: theme, rank, damage, medals, stops, ratings per gig, venue lists, allowed objectives and twists |
| `songs/<name>.json` | The songs that fit a tour. Made by a script, not by hand |

- **New content without code:** tours, stops, ranks, upgrades, prices and rewards. Also new perks, twists, objectives and goals, as
  long as they use an effect or measurement the game already knows.
- **Still needs code:** a new kind of effect or measurement. Each is written once and can then be reused. "Less damage" serves Thick
  Skin, Thick Strings and Press Night, for example.
- **Songs are kept apart** so that making the lists again never overwrites your edits. That is a weak spot of the Challenge files.
- **A run keeps the numbers it started with.** Changes count from the next run, so a run can't change under you.
- **Ids never change,** because progress is saved against them. Names, texts and numbers can.
- **Earned fans stay.** Your rank is worked out from them, so changing the ranks can move you up or down. If you then have fewer
  points than upgrades, the upgrades are handed back for you to choose again.
- **Mistakes** are reported on the Tour page with the file and what is wrong. A tour with an error is left out; the others still work.

### Changing the files

The game reads `D:\Projects\RockHero\Data\tours`. Edit a file there with any text editor, save it, and open the Tour page again: no build
and no restart. A run that is going keeps the numbers it started with, so start a new one to feel the change.

| To change | Edit |
|---|---|
| How hard one tour is | `damage` in `tours/<name>.json`: health lost for each 1% of notes missed. Half a point is already noticeable |
| How hard a difficulty is | `difficultyDamage` in `rules.json` |
| Health, retries, rerolls, prices, medals, ranks | `rules.json` |
| What opens a tour | `rank` and `after` in `tours/<name>.json`. `after` is one id or a list. A tour you finished once stays open |
| How strict an objective is | `zeroAt` and `fullAt` in `objectives.json`: the results that pay nothing and everything |
| How strong a perk, twist or upgrade is | `value` of its effect. Change the `text` along with it, because the game doesn't work it out |
| Which venues a stop uses | `venues` of the stop: the file name in `Content/venues`, without `_Band` and version. An unknown name is skipped without a message |
| The number of songs and how hard they are | `gigs` of a stop: one rating (0-6) for each song. Medals and fans follow the number of songs |
| Which songs a tour has | `songThemes` or `songGames`, or `setlist` for a fixed one, then make the song lists again |
| The set lists of a stop | `sets`: a `name`, and in `songs` for each gig `"choice"`, `"random"` or `"artist - title"`. Optional: `venue`, `tips` for each song. Then make the song lists again |
| A stop that always has the same objective | `objective` of the stop |
| The heading a tour is under | `group` |

**Values** of effects are plain numbers, or shares for everything that is "more" or "less": `0.4` is 40% more and `-0.25` is 25% less. All
effects and measures the game knows are in [TourEffect.cs](../Assets/Script/Tour/Rules/TourEffect.cs) and
[TourDefinitions.cs](../Assets/Script/Tour/Rules/TourDefinitions.cs), with what each does. In the files their names start with a
small letter.

**A new tour** is a new file in `tours`: copy one, change `id` (the same as the file name), `name`, `order` and the rest, then make its song
list. `after` lists the tours that have to be finished to open it, on top of `rank`. `objectives` and `twistPool` limit what can appear, and `medalTips` sets its own
medals.

**Song lists** come from the themes in `Tools/challenges/themes.py` and the ratings in the tour's `gigs`:

```powershell
py Tools/tour/make_song_lists.py
```

It takes about ten seconds and only writes `Data/tours/songs`. Run it again after adding official songs, or after changing `songThemes`,
`setlist` or the ratings of a tour.

**Something wrong?** The Tour page shows the file and the mistake. A name that the game doesn't know counts as one, so typing mistakes show
up. The rules can be checked without the game, in a few seconds, with `dotnet test Tools/tour/rules-tests`.

**A copy** of the hand-edited files is in the repository, in `Tools/tour/config`. The game doesn't read it. Copy your changes there to keep
them safe:

```powershell
Copy-Item D:\Projects\RockHero\Data\tours\*.json D:\Projects\RockHero\Game\Tools\tour\config; Copy-Item D:\Projects\RockHero\Data\tours\tours\*.json D:\Projects\RockHero\Game\Tools\tour\config\tours
```

## Screens

| Screen | Shows |
|---|---|
| **Game Modes** | New "Tour" entry |
| **Tours** | All tours with medal, best result and what opens the locked ones. Rank and fans at the top. Continue first, and Upgrades and Goals at the end under their own heading |
| **Stop** | Venue, objective, twist, and the run so far: health, retries, rerolls, tips and perks |
| **Song choice** | Three cards, with the guitar and its difficulty ring as in Quickplay. The selected song plays its preview. Green picks, Blue rerolls |
| **During a song** | Health bar beside the crowd meter, and one line for the objective |
| **Fail menu** | Retry and how many are left, or end the run. No "continue with No Fail" |
| **Score screen** | Tips for stars, objective and bonus, and the change in health |
| **Perk choice and shop** | Three cards, then the shop list |
| **End of run** | How far you got, medal, fans, goals reached and new rank |

## How it is built

| Part | Where |
|---|---|
| The rules: files, runs, health, objectives, fans, goals. No Unity code, so it can be tested in seconds | `Assets/Script/Tour/Rules` |
| Connection to the song library, saved data and players | `Assets/Script/Tour` |
| During a song: `GameManager.Tour.cs` and small changes around it | `Assets/Script/Gameplay` |
| The pages, all made in code on one prefab | `Assets/Script/Menu/Tour`, texts under `Menu.Tour` in `en-US.json` |
| Saved data: one row per run with the run as JSON, one row per player with goals and upgrades | `Assets/Script/Scores/Tour`, in the score database |
| Song lists and the copy of the files | `Tools/tour` |
| Tests | `Assets/Tests/EditMode/Tour` |

**Later:** Deals, more tours, custom songs, other instruments.

- **Scores:** star power perks raise scores. ✅ Tour never changes your normal high scores, so they are not saved.
- **Replays:** they play the song again from your inputs. A song with star power perks would go wrong unless the perks are saved with it, so
  Tour songs have no replay.

## Choices made while building

What the design left open or what didn't work as written. All can be changed later.

| Choice | Why | Where to change it |
|---|---|---|
| Objective tips are rounded down | "All 5 at the second percentage" is then exactly true | `GetObjectiveTips` in `TourRun.cs` |
| "Most possible" for star power objectives: two phrases make an activation, four a full bar. A phrase with no notes after it doesn't count. Whammy and perks come on top, up to 100% | Simple to understand, and it makes star power perks useful for these objectives | `TourObjectiveTracker.cs` |
| Power Streak and Long Burn use the average length of a measure and number of notes in the song | Exact values would need every possible way to play the song | `TourObjectiveTracker.cs` |
| Clean Sections and Spotlight need songs with at least four sections. Spotlight marks every second section, counted from the end | With fewer, one bad section decides everything | `minSections` and `every` in `objectives.json` |
| Several misses in a row are one break for Shake It Off | Otherwise one hard part makes it impossible | `TourObjectiveTracker.cs` |
| Let It Ring counts every held note, but needs a song with 20 that last at least a beat. Solo Spot needs 20 solo notes | The same limits as in the numbers behind the design | `objectives.json`, `make_song_lists.py` |
| The headliner offers two Standard songs and a Bold one | "From the top of the tour's range" leaves no room for a Safe one | `GetOfferKinds` in `TourRun.cs` |
| Well known means on a disc, or in both games. Songs that were only sold separately don't count | There is no better sign of it in the files | `famous` in `make_song_lists.py` |
| Wide Setlist adds a Standard song. Promoter's Pick offers one Standard song | The design doesn't say which | `GetOfferKinds` in `TourRun.cs` |
| If a rating has no songs left, the card shows a Standard song. If there are none of those either, the closest rating, and in the worst case one that doesn't fit the objective | A run should never get stuck. It didn't happen in 18,000 simulated runs with today's lists, which also always had enough artists for all cards | `PickSong` in `TourRun.cs` |
| Rare perks: a chance of 10% per card at the start, rising to 30% at the last stop | "One in five, more often later" | `rareChance` in `rules.json` |
| With six perks you can also keep what you have | A forced swap could only make you weaker | `SkipPerk` in `TourRun.cs` |
| Second Opinion also works on the starting perk | The first choice matters most | `OfferPerks` in `TourRun.cs` |
| Second Wind stays used when the song is failed after all | It says once per run | `FailSong` in `TourRun.cs` |
| Objectives don't repeat within a run, as long as there are enough | More variety | `PickObjective` in `TourRun.cs` |
| The Hall of Fame has four stops of two songs and a damage of 7. By the same simulation, 45% of runs finish it with all upgrades | World Tour is at 31%, but takes more than twice as many songs | `tours/hall-of-fame.json` |
| The Hall of Fame uses venues that other tours also have | All 183 already had a place | `tours/hall-of-fame.json` |
| Restarting a song from the pause menu, or leaving it, counts as failing it. The pause menu says so instead of asking. So does closing the game during a song | Otherwise a bad start could be undone for free | `RestartSong` in `GameManager.Tour.cs`, `TourSession.cs` |
| A song that can't be loaded counts as failed, and leaving the library offers new songs without using the retry | Rare, and the run never gets stuck | `FailTourSong` in `GameManager.Tour.cs`, `TourSession.cs` |
| The health bar in a song is blue and turns red at 25% or less, beside the green crowd meter. In the menus it is green, yellow and red | Two green bars next to each other are hard to tell apart | `FailMeter.cs`, `AddRunBar` in `TourMenu.Run.cs` |
| The objective is two small lines under the stars. Spotlight's sections light up like solos, and real solos don't in such a song | There was room, and one kind of light has one meaning | `TourSongText.cs`, texts under `Gameplay.Tour` in `en-US.json` |
| Dead Monitors leaves the song timer, objective and star power bar on screen | You need those to play for the objective | `HidesHud` in `GameManager.Tour.cs` |
| Red on the song cards goes to the page of the stop, where Yellow gives up the run. Elsewhere in a run Red goes to the list of tours, and the run stays saved | You can always get out without losing anything | `TourMenu.Run.cs` |
| Starting a tour while another run is going ends that one first, after a question, and shows what it earned | One run at a time | `TourMenu.Career.cs` |
| Tour is played by the first player who isn't a bot, always on lead guitar | One player, and lead guitar only | `Player` in `TourSession.cs` |
| Goals look at every run that has ended, also failed ones, unless they say "finish a run" | Nothing you do is wasted | `TourCareer.cs` |
| Ranks 1 to 20 need 80 to 3,300 fans (was 35 to 2,600), and later tours open at ranks 3, 4, 6, 8 and 10. You asked for the first two tours before the third; the rest is meant to open about one at a time | One finished Garage Days already gave rank 3. Chosen with simulated runs, starting from your first two | `ranks` in `rules.json`, `rank` in `tours/*.json` |
| Tours 4 to 8 also need the first two tours | Failed runs pay fans, so West Coast could open before Highway 61 | `after` in `tours/*.json` |
| A tour you finished stays open even if the files ask for more now. A run that is going can always be continued | Nothing you already have is taken away | `IsOpen` in `TourCareer.cs` |
| No Soundcheck plays no preview and shows no difficulty | A preview would give the song away | `AddSongCard` in `TourMenu.Run.cs` |
| Previews play at the speed of the song, so faster with Running Late | Quickplay does the same with the chosen speed | `StartPreview` in `TourMenu.Run.cs` |

## Decided on 2026-12-24

The user agreed to all of these, and to building the whole design (slices 1 to 3) in one go. Anything still open goes with the
suggestion in this document.

1. ✅ **Six perks at most,** then a new one replaces an old one. Without a limit, World Tour gives you up to 15 of the 20.
2. ✅ **Damage depends on the difficulty,** because fans are the same everywhere and Easy would earn them fastest.
3. ✅ **One Safe song per stop.** Picking Safe every time finished West Coast on 52% of first attempts instead of 12%.
4. ✅ **Garage Days is easier than the rest.** It's the tutorial, and four songs are too few for the two-thirds rule.
5. ✅ **Lead guitar only at first.** Bass and drums would need their own ratings and song lists.

## Changes in draft 2

**You asked for:** a 4-song Garage Days with the rest scaled, stops that use all the venues, six more objectives, four more twists,
and config files for everything.

**Changed after checking the numbers:**

| Change | Why |
|---|---|
| Objectives have a starting percentage | Pay used to rise from zero, so 85% on a "hit 95%" objective still paid 4 of 5 tips |
| Safe costs 2 tips and Bold pays 4 (were 1 and 2) | One rating up or down is worth about 7 health, or 4 tips in the shop. Bold was never worth it |
| 20 health after each stop (was 10) | An average song costs 40-55 health on a first run, so 10 hardly mattered |
| A retry starts at 50 health or more (was 25) | With 25, the next average song ended the run anyway |
| Shop prices are lower | A two-song stop earns about 14 tips and the cheapest useful item cost 15, so Garage Days had no real shop |
| The shop is in slice 1 (was slice 2) | Without it, tips do nothing and the damage numbers can't be tested |
| Tour rewards grow with length | Finishing 4 songs paid the same 40 fans as finishing 20 |
| Crowd meter perks and upgrade replaced | The meter ended at 98% on average in your 14 finished Challenge songs, so slowing it did nothing |
| In the Zone, Roadie, Standing Ovation and Power Chord are stronger | By my estimate they gave 1-3 health a song, against about 6 for Thick Skin |
| Tough Crowd is harsher | Your meter is nearly always full, so starting at half would hardly be noticed |
| Gigs stay one rating inside the tour's range | The first and last gigs had no Safe or Bold song to offer |
