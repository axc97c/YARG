# The careers of the original games

Which venue each career tier has in the original games, where that is in their files, and how to read the files again. The
result is the `venues` of each tier in `D:\Projects\RockHero\Data\sets\<game>\career.json`; [song-sets.md](song-sets.md) explains
what the game does with it.

## The extracted files

`D:\Projects\RockHero\Content\career-scripts` holds the games' own scripts as readable text (61 MB, not in Git). The paths below
are in that folder.

- **Neversoft** (Guitar Hero 3, Aerosmith, World Tour, Metallica, Smash Hits, Van Halen, 5, Warriors of Rock): one file per game
  with every value of every script. A line with `#####` starts a script. Names that no game's debug list has stay numbers.
- **Harmonix** (Guitar Hero 1 and 2, all Rock Band games): a folder per game with the scripts about careers, venues and songs.
  `files.txt` lists everything in the game's archive.

To make them again, from the game discs in `E:\Temp` (only read):

```powershell
py Tools\original-careers\neversoft_scripts.py GH3 D:\Projects\RockHero\Content\career-scripts
```

```powershell
py Tools\original-careers\harmonix_scripts.py RB3 D:\Projects\RockHero\Content\career-scripts
```

`Tools/career-rules` made the careers and Rock Band tours from these files, in the order of the numbers. Its scripts read and write in
`career-update` in the content folder, never the live files.

The names for the games are at the top of each script. World Tour is an .iso: mount it first, and set `WORLD_TOUR` to its `DATA`
folder if it isn't on `F:`.

What makes the files hard to read, all handled by the scripts:

- Neversoft: scripts are in `QB.PAK`/`QB.PAB`. In Guitar Hero 5 and Warriors of Rock the places in the `.pab` count from its start, in
  the older games from the entry. Names are stored as checksums, and `DBG.PAK` has lists of the names. Guitar Hero III's
  uncompressed files are in `DATA/PAK`.
- Harmonix: scripts are `.dtb` files in the `.ark` archives. Guitar Hero 1 uses an older cipher than the rest.

## Tier by tier

"In the files" is the game's own name of the venue; `Tools/venues/venues.txt` links those to the installed files. *Random* means that
the tier has no `venues` and gets a random venue of its game. Rock Band venues that several games have are installed once, under
`RB2_` or `RB3_`.

### Guitar Hero Career

Where: `GH1/config_gen_campaign.txt`.

Each entry of `order` is a tier: the venue, then its songs. `ghui_eng_gen_locale.txt` has the tier names (`song_header_<venue>`).

| Tier | In the files | Venue |
|---|---|---|
| 1. Opening Licks | basement | GH1_Basement |
| 2. Axe-Grinders | small_club | GH1_SmallClub |
| 3. Thrash and Burn | big_club | GH1_BigClub |
| 4. Return of the Shred | theatre | GH1_Theatre |
| 5. Fret-Burners | fest | GH1_Festival |
| 6. Face-Melters | arena | GH1_Arena |
| Bonus |  | *Random* |
| Extras |  | *Random* |

### Guitar Hero II Career

Where: `GH2/config_gen_campaign.txt`.

As in Guitar Hero. The career has no co-op version, so our Co-op tier has no venue in the game.

| Tier | In the files | Venue |
|---|---|---|
| 1. Opening Licks | battle | GH2_Battle |
| 2. Amp-Warmers | small1 | GH2_Small1 |
| 3. String-Snappers | small2 | GH2_Small2 |
| 4. Thrash and Burn | big | GH2_Big |
| 5. Return of the Shred | theatre | GH2_Theatre |
| 6. Relentless Riffs | fest | GH2_Festival |
| 7. Furious Fretwork | arena | GH2_Arena |
| 8. Face-Melters | stone | GH2_Stonehenge |
| Bonus |  | *Random* |
| Co-op |  | *Random* |

### Guitar Hero Encore: Rocks the 80s Career

Where: nowhere in our files, as we don't have this game.

[Wikipedia](https://en.wikipedia.org/wiki/Guitar_Hero_Encore:_Rocks_the_80s) says it has Guitar Hero II's venues, without RedOctane Club and Stonehenge. In `GH2/ui_eng_gen_locale.txt` each venue has a tier name (`song_header_<venue>`), and the two names missing in Rocks the 80s, "Thrash and Burn" (big) and "Face-Melters" (stone), are those of these two venues. **Derived**: no source says it per tier.

| Tier | In the files | Venue |
|---|---|---|
| 1. Opening Licks | battle | GH2_Battle |
| 2. Amp-Warmers | small1 | GH2_Small1 |
| 3. String-Snappers | small2 | GH2_Small2 |
| 4. Return of the Shred | theatre | GH2_Theatre |
| 5. Relentless Riffs | fest | GH2_Festival |
| 6. Furious Fretwork | arena | GH2_Arena |

### Guitar Hero III: Legends of Rock Career

Where: `GH3.txt`, `GH3_Career_Songs` and `GH3_CoopCareer_Songs` (`guitar_progression.qb`, `guitar_coop.qb`).

Each `tierN` has its `songs` and `level = load_z_<venue>`. The co-op career has six tiers, and each of the songs in our Co-op tier is the encore of one, so that tier has all six venues. The bonus list has a `level` too (artdeco), but it is only a filler: bonus songs are played in Quickplay, where the player picks the venue. They stay random.

| Tier | In the files | Venue |
|---|---|---|
| 1. Starting Out Small | party | GH3_Party |
| 2. Your First Real Gig | dive | GH3_Dive |
| 3. Making the Video | video | GH3_Video |
| 4. European Invasion | artdeco | GH3_Artdeco |
| 5. Bighouse Blues | prison | GH3_Prison |
| 6. The Hottest Band on Earth | wikker | GH3_Wikker |
| 7. Live in Japan | budokan | GH3_Budokan |
| 8. Battle for Your Soul... | hell | GH3_Hell |
| Bonus |  | *Random* |
| Co-op | dive, video, budokan, party, prison, hell | GH3_Dive, GH3_Video, GH3_Budokan, GH3_Party, GH3_Prison, GH3_Hell |

### Guitar Hero: Aerosmith Career

Where: `GHA.txt`, `GH3_Career_Songs`.

As in Guitar Hero III. Internal names: Fenway is the Orpheum, nine_lives Moscow, JPPlay the half-time show. The bonus list has the same kind of filler (Nipmuc) and stays random, like co-op.

| Tier | In the files | Venue |
|---|---|---|
| 1. Getting the Band Together | nipmuc | GHA_Nipmuc |
| 2. First Taste of Success | maxskc | GHA_MaxsKansasCity |
| 3. The Triumphant Return | fenway | GHA_Orpheum |
| 4. International Superstars | nine_lives | GHA_NineLives |
| 5. The Great American Band | jpplay | GHA_HalftimeShow |
| 6. Rock 'n' Roll Legends | hof | GHA_HallOfFame |
| Bonus |  | *Random* |
| Co-op |  | *Random* |

### Guitar Hero World Tour Guitar Career

Where: `GHWT.txt`, `GH4_Career_Guitar_Songs` (`guitar_progression_guitar.qb`).

Each tier is a gig with `songs` and `level`. The gigs are matched by their songs: the file has them in another order than our tiers. Not installed: the venues of Tool (gig 6) and Sunna's Chariot (gig 18, z_credits). Studio is z_studio2, the one of the career.

| Tier | In the files | Venue |
|---|---|---|
| 1. Phi Psi Kappa | frathouse | GHWT_FratHouse |
| 2. Wilted Orchid | goth | GHWT_Goth |
| 3. Bone Church | cathedral | GHWT_Cathedral |
| 4. Pang Tang Bay | harbor | GHWT_Harbor |
| 5. Amoeba Records | recordstore | GHWT_RecordStore |
| 6. Tool |  | *Random* |
| 7. Swamp Shack | bayou | GHWT_Bayou |
| 8. Rock Brigade | military | GHWT_Military |
| 9. Strutter's Farm | fairgrounds | GHWT_Fairgrounds |
| 10. House of Blues | hob | GHWT_HouseOfBlues |
| 11. Ted's Tiki Hut | hotel | GHWT_Hotel |
| 12. Will Heilm's Keep | castle | GHWT_Castle |
| 13. Recording Studio | studio2 | GHWT_Studio |
| 14. AT&T Park | ballpark | GHWT_Ballpark |
| 15. Tesla's Coil | scifi | GHWT_SciFi |
| 16. Ozzfest | metalfest | GHWT_MetalFest |
| 17. Times Square | newyork | GHWT_NewYork |
| 18. Sunna's Chariot |  | *Random* |

### Guitar Hero: Metallica Guitar Career

Where: `GHM.txt`, `GH4_Career_Guitar_Songs`; the intro tier is `gh4_1_intro_tier`.

As in World Tour. The first two gigs after the Forum are both at Tushino. Tier 9 has no songs in our library, so it isn't shown.

| Tier | In the files | Venue |
|---|---|---|
| 1. The Forum | forum | GHM_Forum |
| 2. Tushino Air Field | tushino | GHM_Tushino |
| 3. Metallica at Tushino | tushino | GHM_Tushino |
| 4. Hammersmith Apollo | mop | GHM_MasterOfPuppets |
| 5. Damaged Justice Tour | justice | GHM_Justice |
| 6. The Meadowlands | meadowlands | GHM_Meadowlands |
| 7. Donington Park | donnington | GHM_Donnington |
| 8. The Ice Cave | icecave | GHM_IceCave |
| 9. The Stone Nightclub | stone | GHM_Stone |

### Guitar Hero Smash Hits Guitar Career

Where: `GHSH.txt`, `GH4_Career_Guitar_Songs`.

As in World Tour. Our Extras are not in the game's career.

| Tier | In the files | Venue |
|---|---|---|
| 1. Amazon Rain Forest | amazon | GHSH_Amazon |
| 2. Grand Canyon | canyon | GHSH_Canyon |
| 3. Polar Ice Caps | icecap | GHSH_PolarIceCap |
| 4. London Sewerage System | london | GHSH_London |
| 5. The Sphinx | sphinx | GHSH_Sphinx |
| 6. Great Wall of China | greatwall | GHSH_GreatWall |
| 7. The Lost City of Atlantis | atlantis | GHSH_Atlantis |
| 8. Quebec City | quebec | GHSH_Quebec |
| Extras |  | *Random* |

### Guitar Hero: Van Halen Guitar Career

Where: `GHVH.txt`, `GH4_Career_Guitar_Songs`; the intro tier is `gh4_3_intro_tier`.

As in World Tour. Berlin is `z_paris` and Dallas `z_drum_kit` in the files. Two venues are used twice, as in the game.

| Tier | In the files | Venue |
|---|---|---|
| 1. Van Halen Intro | s_stage | GHVH_SStage |
| 2. Los Angeles | la_block_party | GHVH_LABlockParty |
| 3. West Hollywood | starwood | GHVH_Starwood |
| 4. Rome | rome | GHVH_Rome |
| 5. New York City | s_stage | GHVH_SStage |
| 6. Berlin | paris | GHVH_Paris |
| 7. Dallas | drum_kit | GHVH_DrumKit |
| 8. London | london | GHVH_London |
| 9. The Netherlands | frankenstrat | GHVH_Frankenstrat |
| 10. The Early Years | starwood | GHVH_Starwood |

### Guitar Hero 5 Career

Where: `GH5.txt`, `CareerLevelZoneArray` (`band_lobby_menu.qb`).

The venues of the career in order, one per tier. `LevelZones` (`venuelist.qb`) has their names. Not installed: the Hypersphere (z_cube), tier 14.

| Tier | In the files | Venue |
|---|---|---|
| 1. The 13th Rail | subway | GH5_Subway |
| 2. Club Boson | lhc | GH5_LHC |
| 3. Sideshow | freakshow | GH5_Freakshow |
| 4. Angel's Crypt | neworleans | GH5_NewOrleans |
| 5. O'Connell's Corner | dublin | GH5_Dublin |
| 6. The Aqueduct | dragrace | GH5_DragRace |
| 7. Guitarhenge | carhenge | GH5_Carhenge |
| 8. Neon Oasis | vegas | GH5_Vegas |
| 9. Electric Honky Tonk | nashville | GH5_Nashville |
| 10. Calavera Square | mexicocity | GH5_MexicoCity |
| 11. Cairo Bazaar | cairo | GH5_Cairo |
| 12. The Golden Gate | sanfrancisco | GH5_SanFrancisco |
| 13. Fjord of Swords | norway | GH5_Norway |
| 14. Hypersphere |  | *Random* |

### Guitar Hero: Warriors of Rock Quest

Where: `WOR.txt`, `quest_chapter_*` (`quest_progression_list.qb`).

Each chapter has a character, `songs` and a venue. Modular is the cave of 2112. Not installed: z_credits, the venue of Demigod of Rock. Our Extras are not in the quest.

| Tier | In the files | Venue |
|---|---|---|
| 1. Johnny Napalm | punkstage | WOR_PunkStage |
| 2. Echo Tesla | riothouse | WOR_RiotHouse |
| 3. Judy Nails | houseband | WOR_HouseBand |
| 4. Austin Tejas | mansionstudio | WOR_MansionStudio |
| 5. Legendary Guitar Stage (Rush 2112) | modular | WOR_2112Cave |
| 6. Pandora | epicstage | WOR_EpicStage |
| 7. Lars Ümlaüt | festival | WOR_Festival |
| 8. Casey Lynch | barbarian | WOR_Barbarian |
| 9. Axel Steel | egypt | WOR_Egypt |
| 10. Battle With The Beast | finalbattle | WOR_FinalBattle |
| 11. Demigod of Rock |  | *Random* |
| Extras |  | *Random* |

### Rock Band Solo Tour (Guitar)

Where: `RB1/config_gen_tour_solo.txt` and `RB1/tour_gen_<city>.txt`.

The Solo Tour has nine towns of five songs, with a venue type each: small, small, big, big, theater, theater, arena, arena, and Moscow's arena. The cities come from the FAQ in the `sources` of `career.json`; the city's file has the number of its venue of that type. `ui_eng_gen_locale_venues.txt` has the names. The 13 bonus songs are in Rio's arena. The FAQ is for the guitar tour; other instruments visit the cities in another order.

| Tier | In the files | Venue |
|---|---|---|
| 1. Warmup Songs | small_club_04 | RB3_ElOcho |
| 2. Apprentice Songs | small_club_05 | RB3_JimmyAstros |
| 3. Solid Songs | big_club_04 | RB3_TheQuarterHole |
| 4. Moderate Songs | big_club_01 | RB3_RampArts |
| 5. Skilled Songs | theater_04 | RB2_PalaceHotelBallroom |
| 6. Challenging Songs | theater_03 | RB2_SwedisphereTheater |
| 7. Blistering Songs | arena_07 | RB3_DasKrapfentheater |
| 8. Nightmare Songs | arena_06 | RB2_PenfoldDome |
| 9. Impossible Songs | arena_04 | RB3_DynamitePalace |
| Bonus Songs | arena_02 | RB3_TheRockacabana |
| Extras |  | *Random* |

### Rock Band 2 Tour Challenges (Marathons)

Where: `RB2/config_gen_tour_world.txt` (cities in `order`), `RB2/tour_gen_<city>.txt` (venues), `venue_diff` (sizes from small to arena).

The challenges that make up our tiers can be played anywhere. **Our choice**: each of the 56 venues once, by size and then in the tour's city order.

| Tier | In the files | Venue |
|---|---|---|
| 1. Warm-Up Marathon Part 1 (Tier 0: Local Upstart) | small_club_05, small_club_11, small_club_04, small_club_14, small_club_07 | RB3_JimmyAstros, RB3_AlicesFreeLoveCafe, RB3_ElOcho, RB3_SweatysBBQ, RB2_TheRails |
| 2. Warm-Up Marathon Part 2 (Tier 0: Local Upstart) | small_club_03, small_club_01, small_club_13, small_club_15, small_club_08 | RB3_HeebieJeebies, RB3_CharlesPub, RB3_CheapShotRecords, RB3_504Cypress, RB2_TheUnderground |
| 3. Apprentice Marathon Part 1 (Tier 1: Underground Favorites) | small_club_16, small_club_09, small_club_12, small_club_06, small_club_10, small_club_02 | RB2_Catedral22, RB2_BibliothequeMorte, RB2_IlBlueDive, RB3_DeMagischeTuin, RB3_StockholmSynthdrome, RB3_TheWall |
| 4. Apprentice Marathon Part 2 (Tier 1: Underground Favorites) | big_club_07, big_club_04, big_club_05, big_club_14 | RB3_GasWorksTavern, RB3_TheQuarterHole, RB2_TheSnakePit, RB3_Gasolina |
| 5. Solid Marathon Part 1 (Tier 2: Opening Act) | big_club_17, big_club_03, big_club_01, big_club_06 | RB3_TheBisonRoom, RB2_TheSaltHouse, RB3_RampArts, RB3_TheEstablishment |
| 6. Solid Marathon Part 2 (Tier 2: Opening Act) | big_club_15, big_club_16, big_club_08, big_club_13 | RB3_ChronosClub, RB2_SullivanSquare, RB3_SavilleRow, RB3_TeatroFantasma |
| 7. Moderate Marathon Part 1 (Tier 3: Chart Toppers) | big_club_09, big_club_12, big_club_02, big_club_11, big_club_10 | RB3_RocheDePlanete, RB3_DiscotecaDiLuce, RB3_OrionLounge, RB3_MjolnirLodge, RB3_KlubWeisbrot |
| 8. Moderate Marathon Part 2 (Tier 3: Chart Toppers) | theater_07, theater_09, theater_04, theater_05 | RB2_BayCityTheater, RB2_TheSealthTheater, RB2_PalaceHotelBallroom, RB2_HancockTheater |
| 9. Challenging Marathon Part 1 (Tier 4: Headliner) | theater_11, theater_08, theater_10, theater_01 | RB2_LeMaisonScramme, RB2_Klauragdalsholl, RB2_CircoDeMusica, RB2_LaSalleDeBalRoyale |
| 10. Challenging Marathon Part 2 (Tier 4: Headliner) | theater_06, theater_02, theater_03 | RB2_IlGrandeTeatroDellaRoccia, RB2_RanstadTheater, RB2_SwedisphereTheater |
| 11. Nightmare Marathon Part 1 (Tier 5: Legendary Acts) | arena_01, arena_10, arena_08 | RB3_WilshireForum, RB3_EchoHangar, RB2_EmpireSquareGarden |
| 12. Nightmare Marathon Part 2 (Tier 5: Legendary Acts) | arena_02, arena_11, arena_06 | RB3_TheRockacabana, RB2_TheManor, RB2_PenfoldDome |
| 13. Impossible Marathon Part 1 (Tier 6: The Impossible Challenges) | arena_07, arena_12, arena_04 | RB3_DasKrapfentheater, RB3_AbazanArena, RB3_DynamitePalace |
| 14. Impossible Marathon Part 2 (Tier 6: The Impossible Challenges) | arena_09, arena_03, arena_05 | RB2_ShengLiStadium, RB2_GorillaDome, RB2_BennelongOperaHouse |

### Rock Band 3 Career (by band difficulty)

Where: `RB3/config_gen_tour_descs.txt`.

Each of the ten Road Challenges has fixed venues, a difficulty (easy, medium, hard, expert) and a range of song difficulties (1-4 up to 4-7). **Our choice** is which challenge goes with which of the seven tiers: local1; local2; regional1+2; continental1+2; continental3 and global1; global2; global3. Within a challenge a venue is left out if an earlier tier has it and enough others remain.

| Tier | In the files | Venue |
|---|---|---|
| 1. Warmup | small_club_15, small_club_01, big_club_10 | RB3_504Cypress, RB3_CharlesPub, RB3_KlubWeisbrot |
| 2. Apprentice | small_club_04, small_club_05, big_club_04, big_club_01 | RB3_ElOcho, RB3_JimmyAstros, RB3_TheQuarterHole, RB3_RampArts |
| 3. Solid | small_club_03, big_club_06, big_club_09, small_club_02, small_club_10, big_club_15, big_club_02 | RB3_HeebieJeebies, RB3_TheEstablishment, RB3_RocheDePlanete, RB3_TheWall, RB3_StockholmSynthdrome, RB3_ChronosClub, RB3_OrionLounge |
| 4. Moderate | small_club_13, big_club_11, arena_01, small_club_14, big_club_07, big_club_17, arena_10 | RB3_CheapShotRecords, RB3_MjolnirLodge, RB3_WilshireForum, RB3_SweatysBBQ, RB3_GasWorksTavern, RB3_TheBisonRoom, RB3_EchoHangar |
| 5. Challenging | small_club_11, big_club_05, festival_02, small_club_06, big_club_14, arena_02 | RB3_AlicesFreeLoveCafe, RB2_TheSnakePit, RB3_Festival2, RB3_DeMagischeTuin, RB3_Gasolina, RB3_TheRockacabana |
| 6. Nightmare | arena_07, big_club_09, big_club_12, big_club_13, festival_02 | RB3_DasKrapfentheater, RB3_RocheDePlanete, RB3_DiscotecaDiLuce, RB3_TeatroFantasma, RB3_Festival2 |
| 7. Impossible | big_club_08, arena_11, arena_06, arena_12, arena_04, arena_03, festival_01 | RB3_SavilleRow, RB2_TheManor, RB2_PenfoldDome, RB3_AbazanArena, RB3_DynamitePalace, RB2_GorillaDome, RB3_Festival1 |

### LEGO Rock Band Story Mode

Where: `LRB/fusion_tour_gen_vehicles.txt` and `fusion_tour_gen_allvenues.txt`.

Story mode opens two or three venues with each vehicle, and our tiers are those vehicles. Not installed: Brick Flip Park. The six places of the Rock Power Challenges (`LRB_Challenge_*`) are left out, as they are no concerts. Some venues have another name in the files than in the game.

| Tier | In the files | Venue |
|---|---|---|
| 1. Camper Van | train_station, constructionsite | LRB_LegoCityStation, LRB_BillDittConstruction |
| 2. Minibus | haunted, powerminer | LRB_BricktonManor, LRB_CrystalMine |
| 3. Speedboat | pirateship, piratetavern | LRB_TheJollyRocker, LRB_TheParrotNPegleg |
| 4. Chopper | carsmash, rooftop | LRB_LegoCitySpeedway, LRB_LegoCitySkyscraper |
| 5. Tour Bus | barnyard, zoo | LRB_StudFarm, LRB_LegoCityZoo |
| 6. Hovercraft | bonecave, volcano | LRB_TheBoneCave, LRB_VolcanicRock |
| 7. Submarine | dome, abyssclub | LRB_TheAbyss, LRB_TheCoralRiff |
| 8. Private Jet | castlegardens, stadium | LRB_BrickinghamCastle, LRB_WembrickStadium |
| 9. Teleporter | alienship, moon, alienplanet | LRB_UFO, LRB_TheMoon, LRB_SpaceRockFestival |

### Green Day: Rock Band Career

Where: `GDRB/songs_gen_songs.txt` and `songs_gen_songs_dlc.txt`.

Every song has a `venue`: dookie (The Warehouse), americanidiot (Milton Keynes) or twentyfirst (Fox Theater).

| Tier | In the files | Venue |
|---|---|---|
| 1. The Warehouse - Set 1 | dookie | GDRB_TheWarehouse |
| 2. The Warehouse - Set 2 | dookie | GDRB_TheWarehouse |
| 3. The Warehouse - Set 3 | dookie | GDRB_TheWarehouse |
| 4. Milton Keynes - Set 1 | americanidiot | GDRB_MiltonKeynesBowl |
| 5. Milton Keynes - Set 2 | americanidiot | GDRB_MiltonKeynesBowl |
| 6. Milton Keynes - Set 3 | americanidiot | GDRB_MiltonKeynesBowl |
| 7. Milton Keynes - Set 4 | americanidiot | GDRB_MiltonKeynesBowl |
| 8. The Fox Theater - Set 1 | twentyfirst | GDRB_FoxTheaterOakland |
| 9. The Fox Theater - Set 2 | twentyfirst | GDRB_FoxTheaterOakland |
| 10. The Fox Theater - Set 3 | twentyfirst | GDRB_FoxTheaterOakland |
| Bonus - 21st Century Breakdown DLC | twentyfirst | GDRB_FoxTheaterOakland |

### Without venues in the career file

- **Band Hero**: no source found for which venues it has per tier, or for which of Guitar Hero 5's it shares, so nothing is filled in.
- **Guitar Hero Live, On Tour, The Beatles, AC/DC, Blitz, Rock Band 4**: none of their venues are installed.
