using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using YARG.Achievements;
using YARG.Core;

namespace YARG.Tests.EditMode.Achievements
{
    /// <summary>
    /// Gets every step of every achievement in Tools/achievements/achievements.json, by doing just enough for it. The last
    /// thing done has to be what unlocks the step. When a target in the file changes, its scenario here has to follow.
    /// </summary>
    public class AchievementFileTests
    {
        private static readonly Guid Alex = Guid.NewGuid();
        private static readonly Difficulty[] ByStep = { Difficulty.Medium, Difficulty.Hard, Difficulty.Expert };

        private static readonly string[] Medals = { "bronze", "silver", "gold" };

        private static readonly AchievementConfig Config = AchievementConfig.Parse(File.ReadAllText(GetPath()));

        /// <summary>What to do for each step (from 0), in order.</summary>
        private static readonly Dictionary<string, Func<int, IEnumerable<object>>> Scenarios = new()
        {
            // Careers
            ["support-act"] = _ => CareerPlays("Guitar Hero", tier: 0),
            ["on-a-roll"] = step => Enumerable.Range(1, Pick(step, 3, 6, 10)).SelectMany(i => CareerPlays($"Pack {i}")),
            ["rival-camps"] = _ => CareerPlays("Guitar Hero").Concat(CareerPlays("Rock Band 1")),
            ["off-the-beaten-track"] = step => Enumerable.Range(1, Pick(step, 1, 3)).SelectMany(i => CareerPlays($"Pack {i}")),
            ["five-star-billing"] = step => CareerPlays("Guitar Hero", tier: 1, change: play =>
            {
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }),
            ["bottom-line"] = _ => CareerPlays("Pack 1", change: play => play.Instrument = Instrument.FiveFretBass),
            ["an-i-mal"] = _ => CareerPlays("Pack 1", change: play => play.Instrument = Instrument.ProDrums),
            ["virtuoso"] = _ => CareerPlays("Pack 1", change: play => play.Instrument = Instrument.Harmony),

            // Challenges
            ["daily-grind"] = step => Challenges(Pick(step, 7, 30, 100), "Daily"),
            ["full-week"] = _ => Challenges(7, "Daily"),
            ["weekender"] = step => Challenges(Pick(step, 1, 5, 20), "Weekly"),
            ["long-haul"] = step => Challenges(Pick(step, 1, 5, 15), "Long"),
            ["hat-trick"] = _ => new[] { "Daily", "Weekly", "Long" }.SelectMany(kind => Challenges(1, kind)),
            ["variety-act"] = step => new[]
            {
                "Marathon", "The Climb", "Mastery", "Step Up", "Checklist", "Point Bank", "Three Strikes", "Miss Budget",
                "The Wall", "No Safety Net", "Iron Set", "Power Hour",
            }.Take(Pick(step, 4, 8, 12)).SelectMany(type => Challenges(1, "Long", result => result.Type = type)),
            ["perfect-day"] = _ => Challenges(1, "Daily", result => result.Stars = 14)
                .Concat(Challenges(1, "Daily", result => result.Stars = 15)),
            ["through-the-wall"] = step => Challenges(1, "Long", result =>
            {
                result.Type = "The Wall";
                result.Difficulty = ByStep[step];
            }),
            ["look-no-net"] = _ => Challenges(1, "Long", result => result.Type = "No Safety Net"),
            ["zero-strikes"] = _ => new[] { 1, 0 }.SelectMany(strikes => Challenges(1, "Long", result =>
            {
                result.Type = "Three Strikes";
                result.StrikesUsed = strikes;
            })),
            ["straight-to-the-summit"] = _ => new[] { 1, 0 }.SelectMany(retries => Challenges(1, "Long", result =>
            {
                result.Type = "The Climb";
                result.RetriesUsed = retries;
            })),
            ["iron-will"] = _ => Challenges(1, "Long", result => result.Type = "Iron Set"),
            ["terminal-velocity"] = _ => Challenges(1, "Long", result => result.Type = "Speed Ladder"),
            ["one-take"] = _ => Challenges(1, "Long").Concat(Challenges(1, "Long", result => result.OneShot = true)),

            // Tour
            ["out-of-the-garage"] = _ => Tours("local-heroes", "garage-days"),
            ["road-dog"] = step => Tours(new[]
            {
                "garage-days", "local-heroes", "highway-61", "west-coast", "britain-and-ireland", "festival-season", "world-tour",
            }.Take(Pick(step, 2, 4, 7)).ToArray()),
            ["around-the-world"] = step => new object[] { Tour("world-tour", result => result.Difficulty = ByStep[step]) },
            ["hall-of-fame-inductee"] = _ => Tours("world-tour", "hall-of-fame"),
            ["precious-metal"] = step => Pick(step,
                new[] { "silver", "silver", "bronze", "silver" }, new[] { "silver", "silver", "bronze", "gold" },
                new[] { "gold", "gold", "gold", "gold" }).Select((medal, i) => Tour($"tour {i}", result =>
                    result.Medals = Medals.Take(Array.IndexOf(Medals, medal) + 1).ToList())),
            ["making-a-name"] = step => new[] { Pick(step, 3, 7, 14), Pick(step, 4, 8, 15) }
                .Select(rank => Tour("garage-days", result => result.Rank = rank)),
            ["unplugged"] = _ => new object[]
            {
                Tour("local-heroes", result => result.NoUpgrades = true), Tour("highway-61"),
                Tour("highway-61", result => result.NoUpgrades = true),
            },
            ["fortune-favours-the-bold"] = _ => new object[]
            {
                Tour("garage-days"), Tour("garage-days", result => { result.AlwaysBold = true; result.Finished = false; }),
                Tour("garage-days", result => result.AlwaysBold = true),
            },
            ["expect-the-unexpected"] = step => Enumerable.Range(1, Pick(step, 4, 8))
                .Select(i => Tour("garage-days", result => { result.Twists = new[] { "twist 1", $"twist {i}" }; result.Finished = false; })),
            ["perk-collector"] = step => Enumerable.Range(1, Pick(step, 10, 20))
                .Select(i => Tour("garage-days", result => { result.Perks = new[] { "perk 1", $"perk {i}" }; result.Finished = false; })),
            ["tour-bus-breakdown"] = _ => new object[]
            {
                Tour("garage-days", result => result.Finished = false),
                Tour("garage-days", result => { result.LostAtEnd = true; result.Finished = false; }),
            },

            // Skill
            ["streaker"] = step => Better(play => play.Streak = Pick(step, 100, 250, 500), play => play.Streak--),
            ["five-star-general"] = step => Songs(Pick(step, 10, 50, 150), play => play.Stars = 5),
            ["solid-gold-baby"] = step => Songs(Pick(step, 1, 5, 25), play => play.Stars = 6),
            ["perfectionist"] = step => Songs(Pick(step, 1, 5, 25), play => play.FullCombo = true),
            ["expert-witness"] = step => Songs(Pick(step, 1, 15, 50), play =>
            {
                play.Difficulty = Difficulty.Expert;
                play.Stars = 5;
            }),
            ["sharpshooter"] = step => Songs(Pick(step, 10, 50, 150), play =>
            {
                play.Difficulty = Difficulty.Hard;
                play.Accuracy = 95;
            }),
            ["so-nearly-perfect"] = step => Songs(Pick(step, 1, 10, 25), play =>
            {
                play.Difficulty = Difficulty.Hard;
                play.Accuracy = 98;
            }),
            ["off-the-deep-end"] = step => Better(play =>
            {
                play.Rating = 6;
                play.Difficulty = Pick(step, Difficulty.Hard, Difficulty.Expert, Difficulty.Expert);
                play.Stars = Pick(step, 1, 1, 4);
            }, play => play.Rating = 5),
            ["fast-forward"] = step => Better(play =>
            {
                play.Stars = 4;
                play.Speed = Pick(step, 110, 120, 130);
            }, play => play.Speed--),
            ["who-needs-the-power"] = step => Better(play =>
            {
                play.StarPowerUses = 0;
                play.Stars = Pick(step, 4, 5);
                play.Difficulty = ByStep[step];
            }, play => play.StarPowerUses = 1),
            ["you-aint-seen-nothing-yet"] = step => Better(play => play.StarPowerSeconds = Pick(step, 30, 45),
                play => play.StarPowerSeconds -= 0.5),
            ["score-big"] = step => Better(play => play.Score = Pick(step, 150000, 300000, 500000), play => play.Players = 2),
            ["luggage-combination"] = _ => new object[] { Song(play => play.Score = 12345677), Song(play => play.Score = 1) },
            ["back-in-black"] = _ => new object[] { Song(play => play.Failed = true), Song(play => play.Stars = 4) },
            ["never-better"] = step => Songs(Pick(step, 5, 25, 75), play => play.Score = 1000)
                .Concat(Songs(Pick(step, 5, 25, 75), play => play.Score = 1001)),
            ["bladder-of-steel"] = step => Better(play => play.SetlistMinutes = Pick(step, 30, 60), play => play.SetlistMinutes--),
            ["long-player"] = step => step == 2
                ? Better(play =>
                {
                    play.Artist = "Rush";
                    play.Title = "2112";
                    play.Minutes = 20.6;
                }, play => play.Title = "YYZ")
                : Better(play =>
                {
                    play.Stars = 4;
                    play.Minutes = Pick(step, 8, 10);
                }, play => play.Minutes--),
            ["album-side"] = step => Songs(Pick(step, 1, 5, 15), play => play.FinishedAlbum = play.Title),

            // Library
            ["jukebox"] = step => Songs(Pick(step, 100, 250, 500)),
            ["passport"] = step => OneEach(GetRule("passport", step).Games.Take(Pick(step, 5, 12, 25)), (play, game) => play.Game = game),
            ["music-historian"] = _ => OneEach(new[] { 1969, 1970, 1985, 1999, 2000, 2019 }, (play, year) =>
            {
                play.Year = year;
                play.Stars = 4;
            }),
            ["genre-hopper"] = step => OneEach(new[]
            {
                "Rock", "Classic Rock", "Hard Rock", "Thrash Metal", "Nu-Metal", "Punk", "Emo", "Grunge", "Britpop", "Indie Rock",
            }.Take(Pick(step, 5, 10)), (play, genre) =>
            {
                play.Genre = genre;
                play.Stars = 4;
            }),
            ["loyal-fan"] = step => Enumerable.Range(1, Pick(step, 1, 3))
                .SelectMany(band => Songs(10, play => play.Artist = $"Band {band}")),
            ["these-go-to-eleven"] = _ => Songs(11, play => play.Artist = "Spinal Tap"),
            ["the-big-four"] = step => ByArtists(step, "Metallica", "Megadeth", "Slayer", "Anthrax"),
            ["seattle-sound"] = _ => ByArtists(0, "Nirvana", "Pearl Jam", "Soundgarden", "Alice In Chains"),
            ["friends-of-dave"] = _ => ByArtists(0, "Nirvana", "Foo Fighters", "Queens of the Stone Age", "Tenacious D", "Nine Inch Nails"),
            ["leading-ladies"] = _ => ByArtists(0, "Heart", "Blondie", "The Runaways", "The Bangles", "Pat Benatar"),
            ["guitar-gods"] = step => ByArtists(step, "Jimi Hendrix", "Van Halen", "Joe Satriani", "Steve Vai",
                "Stevie Ray Vaughan & Double Trouble", "Eric Johnson"),
            ["through-the-fire"] = step => Better(play =>
            {
                play.Title = "Through the Fire and Flames";
                play.Difficulty = ByStep[step];
            }, play => play.Title = "Through the Never"),
            ["is-this-just-fantasy"] = _ => Better(play =>
            {
                play.Title = "Bohemian Rhapsody";
                play.Stars = 5;
            }, play => play.Stars = 4),
            ["hidden-gems"] = step => Songs(Pick(step, 5, 25), play =>
            {
                play.Game = "Rock Band Network";
                play.Stars = 4;
            }),
            ["wherever-i-may-roam"] = step => Songs(Pick(step, 25, 75, 125), play => play.Venue = play.Title),

            // Rock Hero: Grunge
            ["everybody-loves-our-town"] = step => ByArtists(0,
                GetRule("everybody-loves-our-town", step).Artists.Take(Pick(step, 10, 20, 30)).ToArray()),
            ["before-it-had-a-name"] = step => BySongs(step, ("The Stooges", "I Wanna Be Your Dog"), ("Black Sabbath", "Into The Void"),
                ("Black Flag", "My War"), ("Dinosaur Jr.", "Little Fury Things"), ("Sonic Youth", "Teen Age Riot"),
                ("Neil Young", "Rockin' in the Free World"), ("Pixies", "Debaser")),
            ["family-tree"] = step => ByArtists(step, "Green River", "Mother Love Bone", "Temple Of The Dog", "Pearl Jam", "Mad Season"),
            ["cornell-university"] = step => ByArtists(step, "Soundgarden", "Temple Of The Dog", "Audioslave"),
            ["singles-club"] = step => ByArtists(0, new[]
            {
                "Mudhoney", "Nirvana", "Tad", "Green River", "Soundgarden", "Screaming Trees", "L7", "Hole", "Smashing Pumpkins",
            }.Take(Pick(step, 5, 9)).ToArray()),
            ["now-a-major-motion-picture"] = step => BySongs(step, ("Alice in Chains", "Would?"), ("Soundgarden", "Birth Ritual"),
                ("Pearl Jam", "State of Love and Trust (Live: Drop in the Park)"), ("Screaming Trees", "Nearly Lost You"),
                ("Mother Love Bone", "Chloe Dancer/Crown of Thorns")),
            ["the-year-it-broke"] = step => new[] { 1990, 1992 }.Select(year => (object) Song(play =>
            {
                play.Artist = "Pearl Jam";
                play.Year = year;
                play.Stars = 4;
            })).Concat(Songs(Pick(step, 5, 10, 20), play =>
            {
                play.Artist = "Pearl Jam";
                play.Year = 1991;
                play.Stars = 4;
            })),
            ["verse-chorus-verse"] = step => FourStars(Pick(step, 5, 10, 20), Instrument.FiveFretGuitar, "Nirvana"),
            ["doll-parts"] = step => BySongs(step, ("L7", "Pretend We're Dead"), ("Hole", "Violet"), ("Hole", "Celebrity Skin")),
            ["candles-and-lilies"] = step => BySongs(0, ("Nirvana", "About a Girl (Unplugged Live)"),
                    ("Alice In Chains", "Got Me Wrong (Live)"), ("Alice In Chains", "Down In A Hole (Live)"),
                    ("Stone Temple Pilots", "Plush (Live)"), ("Pearl Jam", "Black (Live)"),
                    ("Nirvana", "The Man Who Sold the World (Live) (David Bowie cover)"),
                    ("Nirvana", "Where Did You Sleep Last Night? (Live) (Lead Belly cover)"), ("Alice In Chains", "Nutshell"))
                .Select(item =>
                {
                    ((AchievementPlay) item).StarPowerUses = Pick(step, 1, 0);
                    return item;
                }),
            ["life-after-grunge"] = step => ByArtists(step, "Foo Fighters", "Audioslave", "Queens of the Stone Age", "Velvet Revolver",
                "Them Crooked Vultures"),
            ["radio-friendly-unit-shifter"] = step => OneEach(new[]
                {
                    "Nickelback", "Puddle of Mudd", "Staind", "Seether", "Creed", "Fuel", "3 Doors Down",
                },
                (play, artist) =>
                {
                    play.Artist = artist;
                    play.Stars = Pick(step, 4, 5);
                }),
            ["one-more-song"] = step => BySongs(Pick(step, 0, 0, 1), new[]
            {
                ("Pixies", "Debaser"), ("Mudhoney", "Touch Me I'm Sick"), ("Mother Love Bone", "Chloe Dancer/Crown of Thorns"),
                ("Nirvana", "Smells Like Teen Spirit"), ("Alice in Chains", "Would?"), ("Nirvana", "Scentless Apprentice"),
                ("Nirvana", "You Know You're Right"), ("Bush", "Machinehead"),
                ("Soundgarden", "Burden in My Hand"), ("Foo Fighters", "Everlong"),
            }.Take(Pick(step, 5, 10, 10)).ToArray()),
            ["loud-quiet-loud"] = step => OneEach(new[] { "Debaser", "Smells Like Teen Spirit", "Heart Shaped Box" }, (play, title) =>
            {
                play.Title = title;
                play.Streak = Pick(step, 100, 200);
            }),
            ["still-alive"] = step => Better(play =>
            {
                play.Artist = "Pearl Jam";
                play.Title = "Alive";
                play.WorstSolo = Pick(step, 80, 90, 90);
                play.Difficulty = ByStep[step];
            }, play => play.WorstSolo--),
            ["not-the-deodorant"] = step => Better(play =>
            {
                play.Title = "Smells Like Teen Spirit";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["touch-me-im-quick"] = step => Better(play =>
            {
                play.Title = "Touch Me I'm Sick";
                play.Stars = 4;
                play.Speed = Pick(step, 110, 120, 130);
            }, play => play.Speed--),
            ["kick-the-bucket"] = step => Better(play =>
            {
                play.Title = "Honey Bucket";
                play.Difficulty = ByStep[step];
            }, play => play.Failed = true),
            ["born-loser"] = _ => Better(play =>
            {
                play.Artist = "Tad";
                play.Title = "Loser";
                play.Failed = true;
            }, play => play.Failed = false),

            // Rock Hero: Thrash
            ["thrash-em-all"] = step => ByArtists(0, GetRule("thrash-em-all", step).Artists.Take(Pick(step, 8, 16, 24)).ToArray()),
            ["respect-your-elders"] = step => BySongs(step, ("Queen", "Stone Cold Crazy"), ("Motorhead", "Ace of Spades"), ("Black Sabbath", "Children of the Grave"),
                ("Judas Priest", "Hell Bent for Leather"), ("Venom", "Black Metal"), ("Motorhead", "Overkill"), ("Misfits", "Astro Zombies"),
                ("Diamond Head", "Am I Evil?")),
            ["no-life-til-leather"] = step => BySongs(step, ("Metallica", "Seek & Destroy"), ("Mercyful Fate", "Evil"),
                ("Slayer", "Die by the Sword"), ("Metallica", "Hit the Lights"), ("Slayer", "Black Magic"),
                ("Metallica", "The Four Horsemen"), ("Slayer", "The Antichrist"), ("Metallica", "Whiplash")),
            ["thrash-by-the-bay"] = step => ByArtists(step, "Metallica", "Exodus", "Testament", "Death Angel"),
            ["teutonic-terror"] = step => ByArtists(step, "Kreator", "Sodom", "Destruction"),
            ["raining-blisters"] = step => FourStars(Pick(step, 4, 7, 11), Instrument.FiveFretGuitar, "Slayer"),
            ["rest-in-pieces"] = step => BySongs(step, ("Megadeth", "Holy Wars... the Punishment Due"), ("Megadeth", "Hangar 18"),
                ("Megadeth", "Tornado of Souls")),
            ["class-of-86"] = step => new[] { 1985, 1987 }.Select(year => (object) Song(play =>
            {
                play.Artist = "Megadeth";
                play.Year = year;
                play.Stars = 4;
            })).Concat(Songs(Pick(step, 5, 10, 15), play =>
            {
                play.Artist = "Megadeth";
                play.Year = 1986;
                play.Stars = 4;
            })),
            ["under-the-covers"] = step => BySongs(step, ("Megadeth", "I Ain't Superstitious"), ("Anthrax", "Got the Time (Joe Jackson cover)"),
                ("Anthrax", "Antisocial"), ("Metallica", "Blitzkrieg"), ("Testament", "Nobody's Fault"), ("Slayer", "Dissident Aggressor"),
                ("Sepultura", "Orgasmatron")),
            ["shut-up-and-thrash"] = step => BySongs(step, ("Metallica", "Orion"), ("Metallica", "(Anesthesia) - Pulling Teeth"),
                ("Metallica", "The Call Of Ktulu"), ("Death Angel", "The Ultra-Violence"), ("Metallica", "To Live is to Die")),
            ["thrash-is-not-dead"] = step => OneEach(new[]
            {
                ("Death Angel", "Dethroned"), ("Testament", "More Than Meets the Eye"), ("Municipal Waste", "The Art of Partying"),
                ("Exodus", "Riot Act"), ("Power Trip", "Executioner's Tax (Swing of the Axe)"), ("Megadeth", "This Day We Fight!"),
                ("Evile", "Thrasher"), ("Megadeth", "Ride The Lightning (Bonus Track)"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Stars = Pick(step, 4, 5);
            }),
            ["encore-of-puppets"] = step => BySongs(Pick(step, 0, 0, 1), new[]
            {
                ("Diamond Head", "Am I Evil?"), ("Metallica", "Whiplash"), ("Metallica", "Creeping Death"),
                ("Metallica", "Master of Puppets"), ("Anthrax", "Caught in a Mosh"), ("Testament", "Into the Pit"), ("Metallica", "One"),
                ("Megadeth", "Tornado of Souls"), ("Metallica", "Enter Sandman"), ("Megadeth", "Holy Wars... The Punishment Due"),
            }.Take(Pick(step, 5, 10, 10)).ToArray()),
            ["battery-life"] = step => OneEach(new[] { "Fight Fire with Fire", "Battery", "Blackened" }, (play, title) =>
            {
                play.Title = title;
                play.Streak = Pick(step, 100, 200);
            }),
            ["the-truth-is-in-there"] = step => Better(play =>
            {
                play.Artist = "Megadeth";
                play.Title = "Hangar 18";
                play.WorstSolo = Pick(step, 80, 90, 90);
                play.Difficulty = ByStep[step];
            }, play => play.WorstSolo--),
            ["just-one-pepsi"] = step => Better(play =>
            {
                play.Title = "Institutionalised";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["whiplash-injury"] = step => Better(play =>
            {
                play.Artist = "Metallica";
                play.Title = "Whiplash";
                play.Stars = 4;
                play.Speed = Pick(step, 105, 110, 120);
            }, play => play.Speed--),
            ["ultra-marathon"] = step => Better(play =>
            {
                play.Artist = "Death Angel";
                play.Title = "The Ultra-Violence";
                play.Difficulty = ByStep[step];
            }, play => play.Failed = true),
            ["cliff-em-all"] = step => OneEach(new[] { "For Whom the Bell Tolls", "Orion", "(Anesthesia) Pulling Teeth (Live)" }, (play, title) =>
            {
                play.Title = title;
                play.Instrument = Instrument.FiveFretBass;
                play.Stars = 4;
                play.Difficulty = ByStep[step];
            }),
            ["fallen-into-the-pit"] = _ => Better(play =>
            {
                play.Artist = "Testament";
                play.Title = "Into the Pit";
                play.Failed = true;
            }, play => play.Failed = false),

            // Rock Hero: Nu Metal
            ["dont-call-it-nu-metal"] = step => ByArtists(0,
                GetRule("dont-call-it-nu-metal", step).Artists.Take(Pick(step, 10, 20, 35)).Select(name => name.Split('|')[0]).ToArray()),
            ["blame-these-guys"] = step => BySongs(step, ("Anthrax", "Bring the Noise (feat. Public Enemy)"), ("Faith No More", "Epic"),
                ("Run-D.M.C.", "Walk This Way (Run-D.M.C.)"), ("Biohazard", "Punishment"), ("Helmet (WaveGroup)", "Unsung"),
                ("Rage Against The Machine", "Killing In the Name"), ("Pantera", "Walk")),
            ["back-to-the-primitive"] = step => BySongs(step, ("Sepultura", "Territory"), ("Sepultura", "Roots Bloody Roots"),
                ("Soulfly", "Eye for an Eye")),
            ["family-reunion"] = step => ByArtists(step, "KoRn", "Limp Bizkit", "Rammstein", "Incubus", "Orgy"),
            ["the-godfather"] = step => BySongs(Pick(step, 0, 0, 1), new[]
            {
                ("Korn", "Blind"), ("Korn", "Good God"), ("Limp Bizkit", "Counterfeit"),
                ("Limp Bizkit", "Faith (George Michael cover)"), ("Sepultura", "Roots Bloody Roots"),
                ("Soulfly", "Eye for an Eye"), ("Slipknot", "(sic)"), ("Slipknot", "Wait and Bleed"),
                ("Slipknot", "People = Shit"), ("Machine Head", "From This Day"),
                ("Korn", "Shoots and Ladders"), ("Sepultura", "Lookaway"), ("Soulfly", "Bleed"),
                ("Soulfly", "First Commandment"), ("Slipknot", "Left Behind"),
            }.Take(Pick(step, 5, 15, 15)).ToArray()),
            ["a-dj-in-the-band"] = step => ByArtists(0, new[]
            {
                "Limp Bizkit", "Linkin Park", "Incubus", "Slipknot", "Deftones", "Crazy Town", "(Hed) P.E.",
            }.Take(Pick(step, 4, 7)).ToArray()),
            ["y2k-compliant"] = step => new[] { 1998, 2001 }.Select(year => (object) Song(play =>
            {
                play.Artist = "Slipknot";
                play.Year = year;
                play.Stars = 4;
            })).Concat(Songs(Pick(step, 5, 10, 20), play =>
            {
                play.Artist = "Slipknot";
                play.Year = Pick(step, 1999, 2000, 2000);
                play.Stars = 4;
            })),
            ["in-the-end"] = step => FourStars(Pick(step, 5, 10, 20), Instrument.FiveFretGuitar, "Linkin Park"),
            ["all-sounds-made-by-guitar"] = step => BySongs(step, ("Rage Against the Machine", "Killing in the Name"),
                ("Rage Against The Machine", "Bulls On Parade"), ("Rage Against the Machine", "Guerrilla Radio")),
            ["whos-under-there"] = step => ByArtists(step, "Slipknot", "Mushroomhead", "Mudvayne"),
            ["indoor-voices"] = step => BySongs(0, ("Incubus", "Drive"), ("Staind", "It's Been Awhile"),
                    ("Deftones", "Change (In the House of Flies)"), ("System of a Down", "Aerials"), ("Slipknot", "Snuff"),
                    ("Deftones", "Digital Bath"), ("P.O.D.", "Youth of the Nation"))
                .Select(item =>
                {
                    ((AchievementPlay) item).StarPowerUses = Pick(step, 1, 0);
                    return item;
                }),
            ["nu-generation"] = step => OneEach(new[] { "Loathe", "Spiritbox", "Nova Twins", "Bloodywood", "Vended", "Bring Me The Horizon" },
                (play, artist) =>
                {
                    play.Artist = artist;
                    play.Stars = Pick(step, 4, 5);
                }),
            ["open-up-this-pit"] = step => BySongs(Pick(step, 0, 0, 1), new[]
            {
                ("Rage Against the Machine", "Killing in the Name"), ("Korn", "Blind"), ("Sepultura", "Roots Bloody Roots"),
                ("Korn", "Freak on a Leash"), ("Fear Factory", "Replica"), ("Limp Bizkit", "Break Stuff"),
                ("Papa Roach", "Last Resort"), ("Slipknot", "People = Shit"), ("System of a Down", "Toxicity"),
                ("System of a Down", "B.Y.O.B."),
            }.Take(Pick(step, 5, 10, 10)).ToArray()),
            ["got-the-bounce"] = step => OneEach(new[]
            {
                ("Deftones", "My Own Summer (Shove It)"), ("KoRn", "Freak on a Leash"), ("Limp Bizkit", "Break Stuff"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Streak = Pick(step, 100, 200);
            }),
            ["annie-are-you-ok"] = step => Better(play =>
            {
                play.Artist = "Alien Ant Farm";
                play.Title = "Smooth Criminal";
                play.WorstSolo = Pick(step, 80, 90, 90);
                play.Difficulty = ByStep[step];
            }, play => play.WorstSolo--),
            ["boom-na-da-noom-na"] = step => Better(play =>
            {
                play.Artist = "Korn";
                play.Title = "Freak On a Leash";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["push-it-faster"] = step => Better(play =>
            {
                play.Artist = "Static-X";
                play.Title = "Push It";
                play.Stars = 4;
                play.Speed = Pick(step, 110, 120, 130);
            }, play => play.Speed--),
            ["worth-the-wait"] = step => Better(play =>
            {
                play.Artist = "Slipknot";
                play.Title = "Wait and Bleed";
                play.Difficulty = ByStep[step];
            }, play => play.Failed = true),
            ["called-in-sick"] = _ => Better(play =>
            {
                play.Artist = "Disturbed";
                play.Title = "Down with the Sickness";
                play.Failed = true;
            }, play => play.Failed = false),

            // Rock Hero: Desert
            ["generator-party"] = step => BySongs(step,
                ("Yawning Man", "Rock Formations"), ("Kyuss", "Writhe"), ("Fatso Jetson", "Magma"), ("Kyuss", "El Rodeo"),
                ("The Obsessed", "Streetside"), ("Kyuss", "Thumb"), ("Masters of Reality", "She Got Me (When She Got Her Dress On)"),
                ("Kyuss", "Demon Cleaner")),
            ["sky-valley"] = step => BySongs(step,
                ("Kyuss", "Demon Cleaner"), ("Kyuss", "Gardenia")),
            ["the-iron-riff"] = step => BySongs(step,
                ("Black Sabbath", "Solitude"), ("Black Sabbath", "Electric Funeral"), ("Black Sabbath", "N.I.B."),
                ("Black Sabbath", "Sweet Leaf")),
            ["songs-for-the-deaf"] = step => BySongs(step,
                ("Queens of the Stone Age", "Go with the Flow"), ("Queens of the Stone Age", "A Song for the Dead"),
                ("Queens of the Stone Age", "No One Knows"), ("Queens of the Stone Age", "First It Giveth")),
            ["petrolhead"] = step => BySongs(step,
                ("Nebula", "To the Center"), ("Lowrider", "Caravan"), ("Orange Goblin", "Quincy the Pigboy"),
                ("White Zombie", "Black Sunshine"), ("Spiritual Beggars", "Left Brain Ambassadors"), ("Truckfighters", "Desert Cruiser"),
                ("Dozer", "Supersoul"), ("Fu Manchu", "King of the Road")),
            ["down-in-the-swamp"] = step => BySongs(step,
                ("Melvins", "Night Goat"), ("Bongzilla", "Greenthumb"), ("Pentagram", "Forever My Queen"), ("Acid Bath", "The Blue"),
                ("Eyehategod", "Dixie Whiskey"), ("Weedeater", "Wizard Fight")),
            ["super-van-vacation"] = step => BySongs(step,
                ("1000mods", "El Rollito"), ("1000mods", "Vidage"), ("1000mods", "Super Van Vacation")),
            ["last-lights"] = step => BySongs(step,
                ("Black Sabbath", "Sweet Leaf"), ("Danzig", "Mother"), ("Kyuss", "Demon Cleaner"),
                ("Desert Sessions", "I Wanna Make It Wit Chu"), ("Monster Magnet", "Space Lord"), ("Down", "Bury Me in Smoke"),
                ("Fu Manchu", "King of the Road"), ("Queens of the Stone Age", "No One Knows"), ("Mastodon", "Blood and Thunder"),
                ("Kyuss", "Green Machine")),
            ["green-machine"] = step => Better(play =>
            {
                play.Artist = "Kyuss";
                play.Title = "Green Machine";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["white-whale"] = step => Better(play =>
            {
                play.Artist = "Mastodon";
                play.Title = "Blood and Thunder";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["the-first-pancake"] = step => Better(play =>
            {
                play.Artist = "Queens of the Stone Age";
                play.Title = "First It Giveth";
                play.Instrument = Instrument.FiveFretBass;
                play.Stars = 4;
                play.Difficulty = ByStep[step];
            }, play => play.Instrument = Instrument.FiveFretGuitar),
            ["too-fast-for-the-desert"] = step => Better(play =>
            {
                play.Artist = "Fu Manchu";
                play.Title = "King of the Road";
                play.Stars = 4;
                play.Speed = Pick(step, 110, 120, 130);
            }, play => play.Speed--),
            ["sixteen-minutes"] = step => Better(play =>
            {
                play.Artist = "Stoned Jesus";
                play.Title = "I'm the Mountain";
                play.Stars = Pick(step, 1, 4, 5);
            }, play => play.Failed = true),
            ["six-degrees-of-josh-homme"] = step => ByArtists(step, "Kyuss", "Queens of the Stone Age", "Eagles of Death Metal",
                "Them Crooked Vultures", "Desert Sessions"),
            ["world-of-fuzz"] = step => ByArtists(0, new[]
            {
                "Candlemass", "Lowrider", "Spiritual Beggars", "Dozer", "Graveyard", "Truckfighters", "1000mods",
            }.Take(Pick(step, 4, 5, 7)).ToArray()),
            ["the-bass-came-first"] = step => OneEach(new[]
            {
                ("Black Sabbath", "N.I.B."), ("White Zombie", "Black Sunshine"), ("Brant Bjork", "Low Desert Punk"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Instrument = Instrument.FiveFretBass;
                play.Stars = Pick(step, 4, 5, 5);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }),
            ["mountain-climber"] = step => OneEach(new[]
            {
                ("Mountain", "Mississippi Queen"), ("Stoned Jesus", "I'm the Mountain"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Stars = Pick(step, 3, 4, 5);
            }),
            ["bring-water"] = step => OneEach(new[]
            {
                ("Electric Wizard", "Funeralopolis"), ("1000mods", "Vidage"), ("Stoned Jesus", "I'm the Mountain"),
                ("Hawkwind", "Master of the Universe"), ("Colour Haze", "Aquamaria"), ("SLIFT", "Ummon"),
                ("Elder", "Dead Roots Stirring"), ("1000mods", "Super Van Vacation"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Stars = Pick(step, 3, 4, 4);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }),
            ["slow-is-hard"] = step => OneEach(new[]
            {
                ("Saint Vitus", "Born Too Late"), ("Candlemass", "Solitude"), ("Electric Wizard", "Funeralopolis"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Streak = Pick(step, 100, 200, 200);
                play.FullCombo = step == 2 && song.Item2 == "Funeralopolis";
            }),

            // Rock Hero: Britrock
            ["troublegum"] = step => BySongs(step,
                ("Therapy?", "Trigger Inside"), ("Therapy?", "Screamager"), ("Therapy?", "Die Laughing"), ("Therapy?", "Nowhere")),
            ["supermassive"] = step => BySongs(step,
                ("Muse", "Plug in Baby"), ("Muse", "Stockholm Syndrome"), ("Muse", "New Born"), ("Muse", "Knights of Cydonia"),
                ("Muse", "Hysteria")),
            ["mad-for-it"] = step => BySongs(step,
                ("Oasis", "Live Forever"), ("Oasis", "Rock 'n' Roll Star"), ("Oasis", "Don't Look Back in Anger")),
            ["karma-police-academy"] = step => BySongs(step,
                ("Radiohead", "My Iron Lung"), ("Radiohead", "Creep"), ("Radiohead", "Just"), ("Radiohead", "Paranoid Android")),
            ["earth-vs-you"] = step => BySongs(step,
                ("The Wildhearts", "I Wanna Go Where the People Go"), ("The Wildhearts", "Caffeine Bomb"), ("The Wildhearts", "Everlone")),
            ["you-look-good-on-the-dancefloor"] = step => BySongs(step,
                ("Kaiser Chiefs", "I Predict a Riot"), ("Franz Ferdinand", "Take Me Out"), ("The Subways", "Rock & Roll Queen"),
                ("The Libertines", "Can't Stand Me Now"), ("The Darkness", "I Believe in a Thing Called Love"),
                ("The Futureheads", "Hounds of Love"), ("Editors", "Munich"), ("Arctic Monkeys", "I Bet You Look Good on the Dancefloor")),
            ["sticky-carpet"] = step => BySongs(step,
                ("A", "Nothing"), ("Hundred Reasons", "If I Could"), ("InMe", "Firefly"), ("Hell Is for Heroes", "I Can Climb Mountains"),
                ("Biffy Clyro", "57"), ("Reuben", "Freddy Kreuger"), ("Gallows", "In the Belly of a Shark"),
                ("Enter Shikari", "Sorry, You're Not a Winner"), ("Funeral for a Friend", "Juneau")),
            ["flat-out"] = step => BySongs(step,
                ("The Darkness", "Get Your Hands Off My Woman"), ("Placebo", "The Bitter End"), ("Supergrass", "Caught by the Fuzz"),
                ("Bloc Party", "Helicopter"), ("Ash", "Burn Baby Burn"), ("Arctic Monkeys", "Brianstorm"),
                ("The Wildhearts", "Caffeine Bomb"), ("Therapy?", "Nowhere")),
            ["headliner"] = step => BySongs(step,
                ("Ned's Atomic Dustbin", "Kill Your Television"), ("Oasis", "Rock 'n' Roll Star"),
                ("The Wildhearts", "I Wanna Go Where the People Go"), ("Feeder", "Buck Rogers"), ("Radiohead", "Creep"),
                ("Arctic Monkeys", "I Bet You Look Good on the Dancefloor"), ("Funeral for a Friend", "Juneau"),
                ("Royal Blood", "Out of the Black"), ("Therapy?", "Nowhere"), ("Muse", "Knights of Cydonia")),
            ["no-ones-going-to-take-me-alive"] = step => Better(play =>
            {
                play.Artist = "Muse";
                play.Title = "Knights of Cydonia";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["the-falsetto-is-optional"] = step => Better(play =>
            {
                play.Artist = "The Darkness";
                play.Title = "I Believe in a Thing Called Love";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["hysterical"] = step => Better(play =>
            {
                play.Artist = "Muse";
                play.Title = "Hysteria";
                play.Instrument = Instrument.FiveFretBass;
                play.Stars = Pick(step, 4, 5, 5);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }, play => play.Instrument = Instrument.FiveFretGuitar),
            ["im-a-creep"] = step => Better(play =>
            {
                play.Artist = "Radiohead";
                play.Title = "Creep";
                play.Stars = Pick(step, 1, 4, 5);
            }, play => play.Failed = true),
            ["caffeine-overdose"] = step => Better(play =>
            {
                play.Artist = "The Wildhearts";
                play.Title = "Caffeine Bomb";
                play.Stars = 4;
                play.Speed = Pick(step, 110, 120, 130);
            }, play => play.Speed--),
            ["i-get-knocked-down"] = _ => new object[]
            {
                Song(play =>
                {
                    play.Artist = "Chumbawamba";
                    play.Title = "Tubthumping";
                    play.Failed = true;
                }),
                Song(play =>
                {
                    play.Artist = "Chumbawamba";
                    play.Title = "Tubthumping";
                    play.Failed = false;
                }),
            },
            ["four-nations"] = step => ByArtists(step, "Oasis", "Stereophonics", "Biffy Clyro", "Ash"),
            ["weekend-ticket"] = step => ByArtists(0, GetRule("weekend-ticket", step).Artists.Take(Pick(step, 10, 25, 45)).ToArray()),
            ["no-guitar-required"] = step => OneEach(new[]
            {
                ("Royal Blood", "Figure It Out"), ("Royal Blood", "Out of the Black"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Instrument = Instrument.FiveFretBass;
                play.Stars = 4;
                play.Difficulty = ByStep[step];
            }),
            ["where-are-they-now"] = step => OneEach(new[]
            {
                ("Chumbawamba", "Tubthumping"), ("Spacehog", "In the Meantime"), ("Babylon Zoo", "Spaceman"),
                ("Republica", "Ready to Go"), ("Bis", "Kandy Pop"), ("Stiltskin", "Inside"), ("The Automatic", "Monster"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Stars = Pick(step, 3, 4, 5);
            }),

            // Rock Hero: Hair Metal
            ["hole-in-the-ozone-layer"] = step => ByArtists(0,
                GetRule("hole-in-the-ozone-layer", step).Artists.Take(Pick(step, 10, 20, 35)).Select(name => name.Split('|')[0]).ToArray()),
            ["ladies-night"] = step => BySongs(step,
                ("Vixen", "Edge of a Broken Heart"), ("Lita Ford", "Kiss Me Deadly")),
            ["might-as-well-practise"] = step => BySongs(step,
                ("Van Halen", "Ain't Talkin' 'Bout Love"), ("Van Halen", "Unchained"), ("Van Halen", "Panama"),
                ("Van Halen", "Hot for Teacher")),
            ["dr-shred"] = step => BySongs(step,
                ("Ozzy Osbourne", "Mr. Crowley"), ("David Lee Roth", "Yankee Rose"), ("Ozzy Osbourne", "Bark at the Moon"),
                ("Van Halen", "Hot for Teacher"), ("Joe Satriani", "Surfing with the Alien"), ("Dokken", "Mr. Scary"),
                ("Dokken", "Tooth and Nail"), ("Racer X", "Scarified")),
            ["welcome-to-the-strip"] = step => BySongs(step,
                ("Guns N' Roses", "Welcome to the Jungle"), ("Guns N' Roses", "Paradise City")),
            ["year-of-the-video"] = step => BySongs(step,
                ("Twisted Sister", "We're Not Gonna Take It"), ("Bon Jovi", "Runaway"), ("Van Halen", "Panama"),
                ("Ratt", "You're in Love"), ("Night Ranger", "(You Can Still) Rock in America"),
                ("Scorpions", "Rock You Like a Hurricane")),
            ["before-nevermind"] = step => BySongs(step,
                ("Guns N' Roses", "You Could Be Mine"), ("Ugly Kid Joe", "Everything About You"), ("Lynch Mob", "Wicked Sensation"),
                ("W.A.S.P.", "Chainsaw Charlie (Murders in the New Morgue)"), ("Skid Row", "Monkey Business"),
                ("Mr. Big", "Daddy, Brother, Lover, Little Boy (The Electric Drill Song)"), ("Extreme", "It ('s a Monster)"),
                ("Extreme", "He-Man Woman Hater"), ("Skid Row", "Slave to the Grind")),
            ["encore-encore"] = step => BySongs(step,
                ("Van Halen", "Ain't Talkin' 'Bout Love"), ("Van Halen", "Unchained"), ("Quiet Riot", "Metal Health (Bang Your Head)"),
                ("Ratt", "Round and Round"), ("Scorpions", "Rock You Like a Hurricane"), ("Europe", "The Final Countdown"),
                ("Whitesnake", "Still of the Night"), ("Guns N' Roses", "Paradise City"), ("Extreme", "Get the Funk Out"),
                ("Skid Row", "Slave to the Grind")),
            ["put-your-lighters-up"] = step => OneEach(new[]
            {
                ("Cinderella", "Don't Know What You Got (Till It's Gone)"), ("Poison", "Every Rose Has Its Thorn"),
                ("Bon Jovi", "Wanted Dead or Alive"), ("Tesla", "Love Song"), ("Skid Row", "I Remember You"),
                ("Mötley Crüe", "Home Sweet Home"), ("Guns N' Roses", "Sweet Child O' Mine"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Stars = Pick(step, 4, 5, 5);
                play.StarPowerUses = Pick(step, 1, 1, 0);
            }),
            ["umlaut-overload"] = step => OneEach(new[]
            {
                ("Mötley Crüe", "Live Wire"), ("Mötley Crüe", "Looks That Kill"), ("Mötley Crüe", "Kickstart My Heart"),
                ("Mötley Crüe", "Home Sweet Home"), ("Mötley Crüe", "Saints of Los Angeles"),
            }.Take(Pick(step, 4, 5, 5)).ToArray(), (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Stars = 4;
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }),
            ["the-brown-sound"] = step => Better(play =>
            {
                play.Artist = "Van Halen";
                play.Title = "Hot for Teacher";
                play.WorstSolo = Pick(step, 80, 90, 90);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }, play => play.WorstSolo--),
            ["hold-on-to-what-weve-got"] = step => Better(play =>
            {
                play.Artist = "Bon Jovi";
                play.Title = "Livin' on a Prayer";
                play.Stars = Pick(step, 1, 5, 5);
                play.FullCombo = step == 2;
            }, play => play.Failed = true),
            ["final-countdown"] = step => Better(play =>
            {
                play.Artist = "Europe";
                play.Title = "The Final Countdown";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["scarred-for-life"] = step => Better(play =>
            {
                play.Artist = "Racer X";
                play.Title = "Scarified";
                play.Difficulty = ByStep[step];
            }, play => play.Failed = true),
            ["it-came-with-a-power-tool"] = step => Better(play =>
            {
                play.Artist = "Mr. Big";
                play.Title = "Daddy, Brother, Lover, Little Boy (The Electric Drill Song)";
                play.WorstSolo = Pick(step, 0, 80, 80);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }, play => play.Failed = true),
            ["heart-starter"] = step => Better(play =>
            {
                play.Artist = "Mötley Crüe";
                play.Title = "Kickstart My Heart";
                play.Stars = 4;
                play.Speed = Pick(step, 110, 120, 130);
            }, play => play.Speed--),
            ["were-not-gonna-fake-it"] = step => Better(play =>
            {
                play.Artist = "Twisted Sister";
                play.Title = "We're Not Gonna Take It";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["funky-spandex"] = step => Better(play =>
            {
                play.Artist = "Extreme";
                play.Title = "Get the Funk Out";
                play.Instrument = Instrument.FiveFretBass;
                play.Stars = Pick(step, 4, 5, 5);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }, play => play.Instrument = Instrument.FiveFretGuitar),
            ["too-much-hairspray"] = _ => Better(play =>
            {
                play.Artist = "Warrant";
                play.Title = "Cherry Pie";
                play.Failed = true;
            }, play => play.Failed = false),

            // Rock Hero: Classic Rock
            ["record-collection"] = step =>
                ByArtists(0, GetRule("record-collection", step).Artists.Take(Pick(step, 15, 30, 50))
                    .Select(name => name.Split('|')[0]).ToArray()),
            ["british-invasion"] = step => BySongs(step,
                ("Them", "Gloria"), ("The Yardbirds", "Heart Full of Soul"), ("The Kinks", "You Really Got Me"),
                ("The Beatles", "Day Tripper"), ("The Who", "I Can See for Miles"), ("The Rolling Stones", "Paint It Black"),
                ("The Who", "My Generation")),
            ["half-a-million-strong"] = step => BySongs(step,
                ("Jimi Hendrix", "Voodoo Child (Slight Return) (Live at Woodstock)"),
                ("Ten Years After", "I'm Going Home (Live at Woodstock)")),
            ["glitter-bomb"] = step => BySongs(step,
                ("Sweet", "Fox on the Run"), ("Mott the Hoople", "All the Young Dudes"), ("Slade", "Mama Weer All Crazee Now"),
                ("T. Rex", "Jeepster"), ("Aerosmith", "Same Old Song and Dance"), ("Alice Cooper", "Under My Wheels"),
                ("Sparks", "This Town Ain't Big Enough for Both of Us"), ("David Bowie", "Hang On to Yourself"),
                ("David Bowie", "Ziggy Stardust")),
            ["southern-hospitality"] = step => BySongs(step,
                ("Lynyrd Skynyrd", "Saturday Night Special"), ("ZZ Top", "La Grange"), ("The Allman Brothers Band", "Jessica"),
                ("Lynyrd Skynyrd", "I Know a Little"), ("Molly Hatchet", "Flirtin' with Disaster"), ("Blackfoot", "Train, Train"),
                ("The Outlaws", "Green Grass and High Tides")),
            ["twice-as-nice"] = step => BySongs(step,
                ("Thin Lizzy", "Cowboy Song (Live)"), ("Thin Lizzy", "Emerald")),
            ["hello-cleveland"] = step => BySongs(step,
                ("ZZ Top", "Sharp Dressed Man (Live)"), ("Peter Frampton", "Do You Feel Like We Do (Live)"),
                ("MC5", "Kick Out the Jams"), ("Humble Pie", "I Don't Need No Doctor"), ("The Who", "Young Man Blues (Live at Leeds)"),
                ("Aerosmith", "Train Kept A-Rollin'"), ("Jimi Hendrix", "Voodoo Child (Slight Return) (Live at Woodstock)"),
                ("Ten Years After", "I'm Going Home (Live at Woodstock)")),
            ["the-crowd-wants-more"] = step => BySongs(step,
                ("The Who", "My Generation"), ("The Jimi Hendrix Experience", "All Along the Watchtower"),
                ("David Bowie", "Ziggy Stardust"), ("Cream", "Crossroads"), ("Boston", "Foreplay / Long Time"),
                ("The Outlaws", "Green Grass and High Tides"), ("Lynyrd Skynyrd", "Free Bird"), ("AC/DC", "Let There Be Rock"),
                ("Deep Purple", "Highway Star"), ("Led Zeppelin", "Achilles Last Stand")),
            ["hammer-of-the-gods"] = step => BySongs(0, new[]
            {
                ("Led Zeppelin", "Stairway to Heaven"), ("Led Zeppelin", "Whole Lotta Love"), ("Led Zeppelin", "Immigrant Song"),
                ("Led Zeppelin", "Communication Breakdown"), ("Led Zeppelin", "Achilles Last Stand"), ("Led Zeppelin", "Kashmir"),
                ("Led Zeppelin", "When the Levee Breaks"), ("Led Zeppelin", "The Wanton Song"), ("Led Zeppelin", "The Ocean"),
                ("Led Zeppelin", "The Song Remains the Same"), ("Led Zeppelin", "The Lemon Song"),
            }.Take(Pick(step, 5, 8, 11)).ToArray()),
            ["killer-queen"] = step => BySongs(0, new[]
            {
                ("Queen", "Bohemian Rhapsody"), ("Queen", "Keep Yourself Alive"), ("Queen", "Tie Your Mother Down"),
                ("Queen", "Brighton Rock"), ("Queen", "Ogre Battle"), ("Queen", "Another One Bites the Dust"),
                ("Queen", "The March of the Black Queen"), ("Queen", "One Vision"), ("Queen", "Hammer to Fall"),
                ("Queen", "I Want It All"), ("Queen", "Fat Bottomed Girls"), ("Queen", "Don't Stop Me Now"), ("Queen", "Dead on Time"),
            }.Take(Pick(step, 5, 8, 13)).ToArray()),
            ["play-free-bird"] = step => Better(play =>
            {
                play.Artist = "Lynyrd Skynyrd";
                play.Title = "Free Bird";
                play.WorstSolo = Pick(step, 80, 90, 90);
                play.Difficulty = ByStep[step];
            }, play => play.WorstSolo--),
            ["stairway-allowed"] = step => Better(play =>
            {
                play.Artist = "Led Zeppelin";
                play.Title = "Stairway to Heaven";
                play.WorstSolo = Pick(step, 80, 90, 90);
                play.Difficulty = ByStep[step];
            }, play => play.WorstSolo--),
            ["no-stairway"] = _ => Better(play =>
            {
                play.Artist = "Led Zeppelin";
                play.Title = "Stairway to Heaven";
                play.Failed = true;
            }, play => play.Failed = false),
            ["is-this-the-real-life"] = step => Better(play =>
            {
                play.Artist = "Queen";
                play.Title = "Bohemian Rhapsody";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["more-cowbell"] = step => Better(play =>
            {
                play.Artist = "Blue Öyster Cult";
                play.Title = "(Don't Fear) The Reaper";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["talkin-bout-my-bass"] = step => Better(play =>
            {
                play.Artist = "The Who";
                play.Title = "My Generation";
                play.Instrument = Instrument.FiveFretBass;
                play.Stars = Pick(step, 4, 5, 5);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }, play => play.Instrument = Instrument.FiveFretGuitar),
            ["high-tide"] = step => Better(play =>
            {
                play.Artist = "The Outlaws";
                play.Title = "Green Grass and High Tides";
                play.Difficulty = ByStep[step];
            }, play => play.Failed = true),
            ["highway-patrol"] = step => Better(play =>
            {
                play.Artist = "Deep Purple";
                play.Title = "Highway Star";
                play.Stars = 4;
                play.Speed = Pick(step, 105, 110, 120);
            }, play => play.Speed--),
            ["its-a-long-one"] = step => OneEach(new[]
            {
                ("Queen", "Bohemian Rhapsody"), ("Aerosmith", "Dream On"), ("The Who", "Won't Get Fooled Again"),
                ("Pink Floyd", "Comfortably Numb"), ("Led Zeppelin", "Stairway to Heaven"), ("Meat Loaf", "Bat Out of Hell"),
                ("Elton John", "Funeral for a Friend / Love Lies Bleeding"), ("Lynyrd Skynyrd", "Free Bird"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Stars = Pick(step, 3, 4, 4);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }),

            // Rock Hero: Pop Punk
            ["hey-ho"] = step => BySongs(step,
                ("Ramones", "Blitzkrieg Bop"), ("Ramones", "I Wanna Be Sedated"), ("Ramones", "Spider-Man")),
            ["gone-platinum"] = step => BySongs(step,
                ("The Offspring", "Self Esteem"), ("Green Day", "When I Come Around"), ("The Offspring", "Bad Habit"),
                ("Bad Religion", "Infected"), ("The Offspring", "Come Out and Play"), ("Jawbreaker", "Boxcar"),
                ("Green Day", "Basket Case")),
            ["it-was-never-a-phase"] = step => BySongs(step,
                ("Motion City Soundtrack", "Everything Is Alright"), ("The Used", "The Taste of Ink"),
                ("Hawthorne Heights", "Ohio Is for Lovers"), ("Dashboard Confessional", "Hands Down"), ("Yellowcard", "Ocean Avenue"),
                ("New Found Glory", "My Friends Over You"), ("Alkaline Trio", "Mercy Me"),
                ("Taking Back Sunday", "Cute Without the 'E' (Cut from the Team)"), ("All Time Low", "Dear Maria, Count Me In"),
                ("Fall Out Boy", "Sugar, We're Goin Down"), ("We the Kings", "Check Yes Juliet"),
                ("Panic! at the Disco", "I Write Sins Not Tragedies"), ("Paramore", "Misery Business"), ("My Chemical Romance", "Helena"),
                ("Fall Out Boy", "Dance, Dance"), ("My Chemical Romance", "Welcome to the Black Parade")),
            ["something-to-shout"] = step => BySongs(step,
                ("Rise Against", "Prayer of the Refugee"), ("Rise Against", "Savior"), ("Anti-Flag", "We Are the One")),
            ["not-in-this-basement"] = step => BySongs(step,
                ("State Champs", "Secrets"), ("Knuckle Puck", "Disdain"), ("The Wonder Years", "Came Out Swinging"),
                ("Neck Deep", "In Bloom"), ("The Story So Far", "Nerve"), ("Bayside", "Sick, Sick, Sick"),
                ("Four Year Strong", "Go Down in History"), ("A Day to Remember", "All I Want")),
            ["two-minutes-on-the-clock"] = step => BySongs(step,
                ("Millencolin", "No Cigar"), ("CKY", "96 Quite Bitter Beings"), ("Lagwagon", "May 16"), ("Descendents", "Bikeage"),
                ("Bad Religion", "You"), ("Dead Kennedys", "Police Truck"), ("AFI", "The Boy Who Destroyed the World"),
                ("Goldfinger", "Superman")),
            ["one-more-chorus"] = step => BySongs(step,
                ("Ramones", "I Wanna Be Sedated"), ("Green Day", "Basket Case"), ("blink-182", "Dammit"), ("blink-182", "The Rock Show"),
                ("Taking Back Sunday", "Cute Without the 'E' (Cut from the Team)"),
                ("My Chemical Romance", "Welcome to the Black Parade"), ("AFI", "Miss Murder"), ("A Day to Remember", "All I Want"),
                ("Goldfinger", "Superman"), ("Pennywise", "Bro Hymn (Tribute)")),
            ["keep-em-separated"] = step => FourStars(Pick(step, 4, 6, 10), Instrument.FiveFretGuitar, "The Offspring"),
            ["front-row"] = step => ByArtists(0,
                GetRule("front-row", step).Artists.Take(Pick(step, 5, 7, 8)).ToArray()),
            ["a-title-longer-than-the-song"] = step => OneEach(new[]
            {
                ("Panic! at the Disco", "I Write Sins Not Tragedies"), ("Taking Back Sunday", "Cute Without the 'E' (Cut from the Team)"),
                ("The Offspring", "You're Gonna Go Far, Kid"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Stars = Pick(step, 3, 4, 5);
            }),
            ["better-than-the-original"] = step => OneEach(new[]
            {
                ("New Found Glory", "Iris"), ("Social Distortion", "Ring of Fire"), ("The Ataris", "The Boys of Summer"),
                ("Ramones", "Spider-Man"), ("Goldfinger", "99 Red Balloons"), ("Reel Big Fish", "Take On Me"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Stars = Pick(step, 3, 4, 5);
            }),
            ["pick-it-up"] = step => OneEach(new[]
            {
                ("No Doubt", "Spiderwebs"), ("The Interrupters", "Anything Was Better"),
                ("The Mighty Mighty Bosstones", "The Impression That I Get"), ("Save Ferris", "Come On Eileen"),
                ("Less Than Jake", "All My Best Friends Are Metalheads"), ("Reel Big Fish", "Sell Out"), ("Rancid", "Time Bomb"),
                ("Operation Ivy", "Sound System"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Instrument = Pick(step, Instrument.FiveFretGuitar, Instrument.FiveFretBass, Instrument.FiveFretBass);
                play.Stars = 4;
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }),
            ["the-riff-everyone-learned-first"] = step => Better(play =>
            {
                play.Artist = "blink-182";
                play.Title = "Dammit";
                play.Instrument = Instrument.FiveFretGuitar;
                play.Stars = Pick(step, 1, 5, 5);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }, play => play.Instrument = Instrument.FiveFretBass),
            ["all-the-small-stars"] = step => Better(play =>
            {
                play.Artist = "blink-182";
                play.Title = "All the Small Things";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["bust-lip"] = _ => Better(play =>
            {
                play.Artist = "Sum 41";
                play.Title = "Fat Lip";
                play.Failed = true;
            }, play => play.Failed = false),
            ["carry-on"] = step => Better(play =>
            {
                play.Artist = "My Chemical Romance";
                play.Title = "Welcome to the Black Parade";
                play.Streak = Pick(step, 200, 400, 400);
                play.FullCombo = step == 2;
            }, play => (play.Streak, play.FullCombo) = (199, false)),
            ["dance-dance-bass-bass"] = step => Better(play =>
            {
                play.Artist = "Fall Out Boy";
                play.Title = "Dance, Dance";
                play.Instrument = Instrument.FiveFretBass;
                play.Stars = Pick(step, 4, 5, 5);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }, play => play.Instrument = Instrument.FiveFretGuitar),
            ["faster-louder"] = step => Better(play =>
            {
                play.Artist = "NOFX";
                play.Title = "Linoleum";
                play.Stars = 4;
                play.Speed = Pick(step, 110, 120, 130);
            }, play => play.Speed--),
            ["pick-up-the-phone"] = step => Better(play =>
            {
                play.Artist = "Strung Out";
                play.Title = "Calling";
                play.Difficulty = ByStep[step];
            }, play => play.Failed = true),

            // Rock Hero: Metalcore
            ["open-it-up"] = step => BySongs(0, new[]
            {
                ("Norma Jean", "Deathbed Atheist"), ("Terror", "Keepers of the Faith"), ("Every Time I Die", "The New Black"),
                ("Earth Crisis", "Firestorm"), ("Comeback Kid", "Wake the Dead"), ("Poison the Well", "Nerdy"),
                ("Hatebreed", "I Will Be Heard"), ("Underoath", "Writing on the Walls"), ("Atreyu", "Ex's and Oh's"),
                ("Bullet for My Valentine", "All These Things I Hate (Revolve Around Me)"), ("Killswitch Engage", "The End of Heartache"),
                ("It Dies Today", "Severed Ties Yield Severed Heads"), ("Avenged Sevenfold", "Unholy Confessions"),
                ("The Devil Wears Prada", "HTML Rulez D00d"), ("Of Mice & Men", "Second & Sebring"),
                ("A Day to Remember", "The Downfall of Us All"), ("Pierce the Veil", "Caraphernelia"),
                ("Asking Alexandria", "The Final Episode (Let's Change the Channel)"), ("We Came as Romans", "To Plant a Seed"),
                ("Attack Attack!", "Stick Stickly"), ("Bring Me the Horizon", "Chelsea Smile"), ("Parkway Drive", "Vice Grip"),
                ("The Ghost Inside", "Engine 45"), ("While She Sleeps", "Silence Speaks"), ("Architects", "A Match Made in Heaven"),
                ("Bad Omens", "Just Pretend"), ("Beartooth", "Riptide"), ("Knocked Loose", "Suffocate (feat. Poppy)"),
                ("Babymetal & Electric Callboy", "RATATATA"), ("Malevolence", "Salvation"), ("Spiritbox", "Secret Garden"),
                ("All That Remains", "This Calling"), ("Shadows Fall", "What Drives the Weak"), ("Unearth", "Zombie Autopilot"),
                ("Bleeding Through", "Love Lost in a Hail of Gunfire"),
            }.Take(Pick(step, 10, 20, 35)).ToArray()),
            ["hall-show"] = step => BySongs(step,
                ("Norma Jean", "Deathbed Atheist"), ("Terror", "Keepers of the Faith"), ("Every Time I Die", "The New Black"),
                ("Earth Crisis", "Firestorm"), ("Comeback Kid", "Wake the Dead"), ("Poison the Well", "Nerdy"),
                ("Hatebreed", "I Will Be Heard"), ("Hatebreed", "Destroy Everything")),
            ["good-cop-bad-cop"] = step => BySongs(step,
                ("Killswitch Engage", "The End of Heartache"), ("Killswitch Engage", "My Last Serenade"),
                ("Killswitch Engage", "The Arms of Sorrow"), ("Killswitch Engage", "My Curse")),
            ["smudged"] = step => BySongs(step,
                ("Underoath", "Writing on the Walls"), ("Underoath", "Reinventing Your Exit"), ("Atreyu", "Ex's and Oh's"),
                ("Bullet for My Valentine", "All These Things I Hate (Revolve Around Me)"), ("Killswitch Engage", "The End of Heartache"),
                ("It Dies Today", "Severed Ties Yield Severed Heads"), ("Atreyu", "Right Side of the Bed"),
                ("Avenged Sevenfold", "Unholy Confessions")),
            ["car-park-champion"] = step => BySongs(step,
                ("The Devil Wears Prada", "HTML Rulez D00d"), ("Of Mice & Men", "Second & Sebring"),
                ("A Day to Remember", "The Downfall of Us All"), ("Pierce the Veil", "Caraphernelia"),
                ("Asking Alexandria", "The Final Episode (Let's Change the Channel)"), ("We Came as Romans", "To Plant a Seed"),
                ("Attack Attack!", "Stick Stickly"), ("Bring Me the Horizon", "Chelsea Smile")),
            ["crabcore"] = step => Better(play =>
            {
                play.Artist = "Attack Attack!";
                play.Title = "Stick Stickly";
                play.Stars = Pick(step, 1, 4, 5);
            }, play => play.Failed = true),
            ["seven-deadly-strings"] = step => BySongs(step,
                ("Avenged Sevenfold", "Unholy Confessions"), ("Avenged Sevenfold", "Bat Country"), ("Avenged Sevenfold", "Afterlife"),
                ("Avenged Sevenfold", "Beast and the Harlot")),
            ["pull-harder"] = step => Better(play =>
            {
                play.Artist = "Trivium";
                play.Title = "Pull Harder on the Strings of Your Martyr";
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 4),
            ["tears-do-fall"] = _ => Better(play =>
            {
                play.Artist = "Bullet for My Valentine";
                play.Title = "Tears Don't Fall";
                play.Failed = true;
            }, play => play.Failed = false),
            ["sheffield-steel"] = step => BySongs(step,
                ("Bring Me the Horizon", "Chelsea Smile"), ("Bring Me the Horizon", "Can You Feel My Heart"),
                ("Bring Me the Horizon", "Shadow Moses"), ("Bring Me the Horizon", "Pray for Plagues")),
            ["burn-in-your-own-groove"] = step => BySongs(step,
                ("Lamb of God", "Now You've Got Something to Die For"), ("Lamb of God", "Laid to Rest"), ("Lamb of God", "Redneck")),
            ["from-down-under"] = step => BySongs(step,
                ("Parkway Drive", "Vice Grip"), ("Parkway Drive", "Carrion")),
            ["swedish-lessons"] = step => BySongs(step,
                ("In Flames", "Only for the Weak"), ("The Haunted", "D.O.A."), ("Soilwork", "Stabbing the Drama"),
                ("Dark Tranquillity", "Punish My Heaven"), ("At the Gates", "Blinded by Fear"), ("Arch Enemy", "Nemesis"),
                ("In Flames", "Take This Life")),
            ["lower"] = step => BySongs(step,
                ("Thy Art Is Murder", "Reign of Darkness"), ("Whitechapel", "This Is Exile"),
                ("Job for a Cowboy", "Entombment of a Machine"), ("Lorna Shore", "To the Hellfire"),
                ("Bring Me the Horizon", "Pray for Plagues"), ("Carnifex", "Until I Feel Nothing"),
                ("Suicide Silence", "You Only Live Once")),
            ["party-breakdown"] = step => Better(play =>
            {
                play.Artist = "Babymetal & Electric Callboy";
                play.Title = "RATATATA";
                play.Stars = Pick(step, 1, 5, 5);
                play.FullCombo = step == 2;
            }, play => play.Failed = true),
            ["guilty-pleasure"] = step => OneEach(new[]
            {
                ("A Day to Remember", "Since U Been Gone"), ("Machine Head", "Message in a Bottle"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Stars = Pick(step, 4, 5, 5);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }),
            ["halo-effect"] = step => Better(play =>
            {
                play.Artist = "Machine Head";
                play.Title = "Halo";
                play.Stars = Pick(step, 1, 4, 4);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }, play => play.Failed = true),
            ["wide-awake"] = step => Better(play =>
            {
                play.Artist = "Bullet for My Valentine";
                play.Title = "Waking the Demon";
                play.Stars = 4;
                play.Speed = Pick(step, 105, 110, 120);
            }, play => play.Speed--),
            ["one-last-breakdown"] = step => BySongs(step,
                ("Hatebreed", "Destroy Everything"), ("Avenged Sevenfold", "Unholy Confessions"),
                ("Bring Me the Horizon", "Chelsea Smile"), ("Architects", "Doomsday"), ("Spiritbox", "Secret Garden"),
                ("Killswitch Engage", "My Curse"), ("Trivium", "Pull Harder on the Strings of Your Martyr"),
                ("Lamb of God", "Laid to Rest"), ("August Burns Red", "Composure"), ("Machine Head", "Halo")),

            // Rock Hero: Prog
            ["gatefold-collection"] = step =>
                ByArtists(0, GetRule("gatefold-collection", step).Artists.Take(Pick(step, 10, 25, 45)).ToArray()),
            ["working-men"] = step => BySongs(step,
                ("Rush", "Tom Sawyer"), ("Rush", "Limelight"), ("Rush", "Freewill"), ("Rush", "YYZ")),
            ["spiral-out"] = step => BySongs(step,
                ("Tool", "Sober"), ("Tool", "Stinkfist"), ("Tool", "Schism"), ("Tool", "Forty Six & 2"), ("Tool", "Lateralus"),
                ("Tool", "Pneuma")),
            ["crimson-kings"] = step => BySongs(step,
                ("King Crimson", "21st Century Schizoid Man"), ("King Crimson", "Red"), ("King Crimson", "Matte Kudasai")),
            ["conservatory-graduate"] = step => BySongs(step,
                ("Dream Theater", "Pull Me Under"), ("Dream Theater", "Metropolis - Part I: The Miracle and the Sleeper"),
                ("Dream Theater", "Panic Attack"), ("Dream Theater", "The Dance of Eternity")),
            ["in-the-seventies"] = step => BySongs(step,
                ("Pink Floyd", "Time"), ("Pink Floyd", "Money"), ("Jethro Tull", "Aqualung"), ("Yes", "Roundabout"),
                ("Focus", "Hocus Pocus"), ("King Crimson", "21st Century Schizoid Man"), ("Pink Floyd", "Have a Cigar"),
                ("Camel", "Another Night"), ("Kansas", "Carry On Wayward Son"), ("Genesis", "Dancing with the Moonlit Knight"),
                ("Emerson, Lake & Palmer", "Karn Evil 9: First Impression, Part 2"), ("Gentle Giant", "Free Hand"),
                ("King Crimson", "Red")),
            ["no-singing"] = step => BySongs(step,
                ("Polyphia", "G.O.A.T."), ("Scale the Summit", "The Great Plains"), ("Plini", "Electric Sunrise"),
                ("Animals as Leaders", "CAFO"), ("Dream Theater", "The Dance of Eternity"), ("Arch Echo", "Hip Dipper")),
            ["ghost-whisperer"] = step => BySongs(step,
                ("Opeth", "Windowpane"), ("Opeth", "Ghost of Perdition"), ("Opeth", "Heir Apparent"), ("Opeth", "Cusp of Eternity"),
                ("Opeth", "Blackwater Park")),
            ["the-last-bar"] = step => BySongs(step,
                ("King Crimson", "21st Century Schizoid Man"), ("King Crimson", "Red"), ("Rush", "YYZ"),
                ("Dream Theater", "Metropolis - Part I: The Miracle and the Sleeper"), ("Tool", "Lateralus"),
                ("Opeth", "Ghost of Perdition"), ("Coheed and Cambria", "Welcome Home"), ("Haken", "Cockroach King"),
                ("Dream Theater", "Panic Attack"), ("Meshuggah", "Bleed")),
            ["priest-of-syrinx"] = step => Better(play =>
            {
                play.Artist = "Rush";
                play.Title = "2112";
                play.Stars = Pick(step, 1, 4, 4);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }, play => play.Failed = true),
            ["morse-code"] = step => Better(play =>
            {
                play.Artist = "Rush";
                play.Title = "YYZ";
                play.Instrument = Instrument.FiveFretBass;
                play.Stars = 5;
                play.Difficulty = ByStep[step];
            }, play => play.Instrument = Instrument.FiveFretGuitar),
            ["race-car-driver"] = step => Better(play =>
            {
                play.Artist = "Primus";
                play.Title = "Jerry Was a Race Car Driver";
                play.Instrument = Instrument.FiveFretBass;
                play.Stars = Pick(step, 4, 5, 5);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }, play => play.Instrument = Instrument.FiveFretGuitar),
            ["whale-watching"] = step => Better(play =>
            {
                play.Artist = "Gojira";
                play.Title = "Flying Whales";
                play.Stars = Pick(step, 4, 5, 5);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }, play => play.Stars--),
            ["seven-to-the-bar"] = step => Better(play =>
            {
                play.Artist = "Pink Floyd";
                play.Title = "Money";
                play.Streak = Pick(step, 100, 200, 300);
                play.FullCombo = step == 2;
            }, play => (play.Streak, play.FullCombo) = (play.Streak - 1, false)),
            ["may-i-have-this-dance"] = step => Better(play =>
            {
                play.Artist = "Dream Theater";
                play.Title = "The Dance of Eternity";
                play.Difficulty = ByStep[step];
            }, play => play.Failed = true),
            ["bleeding-fingers"] = step => Better(play =>
            {
                play.Artist = "Meshuggah";
                play.Title = "Bleed";
                play.Difficulty = ByStep[step];
            }, play => play.Failed = true),
            ["lost-count"] = _ => Better(play =>
            {
                play.Artist = "Tool";
                play.Title = "Schism";
                play.Failed = true;
            }, play => play.Failed = false),
            ["money-time-cigar"] = step => OneEach(new[]
            {
                ("Pink Floyd", "Time"), ("Pink Floyd", "Money"), ("Pink Floyd", "Have a Cigar"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Stars = Pick(step, 4, 5, 5);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }),
            ["put-the-kettle-on"] = step => OneEach(new[]
            {
                ("Pink Floyd", "Shine On You Crazy Diamond, Pts. 1-5"), ("Tool", "Pneuma"), ("Yes", "Heart of the Sunrise"),
                ("Opeth", "Blackwater Park"), ("Rush", "2112"), ("Mastodon", "The Last Baron"),
            }, (play, song) =>
            {
                (play.Artist, play.Title) = song;
                play.Stars = Pick(step, 1, 4, 4);
                play.Difficulty = Pick(step, Difficulty.Medium, Difficulty.Medium, Difficulty.Expert);
            }),

            // Guitar
            ["solo-artist"] = step => Songs(Pick(step, 1, 10, 30), play =>
            {
                play.Difficulty = Difficulty.Hard;
                play.WorstSolo = 90;
            }),
            ["flawless-solo"] = step => Better(play =>
            {
                play.PerfectSolo = 30;
                play.Difficulty = ByStep[step];
            }, play => play.PerfectSolo = 29),
            ["hopo-cidal-maniac"] = step => new object[]
            {
                Song(play => play.HammerOns = Pick(step, 5000, 20000, 53596) - 1), Song(play => play.HammerOns = 1),
            },
            ["look-no-strumming"] = step => Better(play =>
            {
                play.Stars = 4;
                play.HammerOns = 100;
                play.HammerOnsStrummed = 0;
                play.Difficulty = ByStep[step];
            }, play => play.HammerOnsStrummed = 1),
            ["back-up-hero"] = _ => Songs(4, play => play.Instrument = Instrument.FiveFretRhythm)
                .Append(Song(play => play.Instrument = Instrument.FiveFretCoopGuitar)),

            // Bass
            ["low-end-theory"] = step => FourStars(Pick(step, 1, 15, 40), Instrument.FiveFretBass),
            ["in-the-pocket"] = step => Better(play =>
            {
                play.Instrument = Instrument.FiveFretBass;
                play.Streak = Pick(step, 100, 250, 500);
            }, play => play.Streak--),
            ["against-the-grain"] = step => Better(play =>
            {
                play.Instrument = Instrument.FiveFretBass;
                play.UpStrums = 90;
                play.Difficulty = ByStep[step];
            }, play => play.UpStrums = 89),

            // Drums
            ["keeping-time"] = step => FourStars(Pick(step, 1, 15, 40), Instrument.FourLaneDrums),
            ["fastest-feet"] = step => Better(play =>
            {
                play.Instrument = Instrument.ProDrums;
                play.Kicks = 90;
                play.Difficulty = ByStep[step];
            }, play => play.Kicks = 89),
            ["fill-me-in"] = _ => Better(play =>
            {
                play.Instrument = Instrument.ProDrums;
                play.FillUses = 3;
            }, play => play.FillUses = 2),
            ["heavy-cymbalism"] = step => FourStars(Pick(step, 1, 15), Instrument.ProDrums),

            // Vocals
            ["on-the-mic"] = step => FourStars(Pick(step, 1, 15, 40), Instrument.Vocals),
            ["serious-pipes"] = step => Better(play =>
            {
                play.Instrument = Instrument.Vocals;
                play.TopPhrases = 90;
                play.Difficulty = ByStep[step];
            }, play => play.TopPhrases = 89),
            ["mercurial-vocalist"] = _ => FourStars(5, Instrument.Vocals, "Queen"),
            ["tambourine-master"] = _ => Better(play =>
            {
                play.Instrument = Instrument.Vocals;
                play.PerfectPercussion = 1;
            }, play => play.PerfectPercussion = 0),

            // Keys
            ["ivory-tower"] = step => FourStars(Pick(step, 1, 15, 40), Instrument.Keys),
            ["keys-streaker"] = step => Better(play =>
            {
                play.Instrument = Instrument.Keys;
                play.Streak = Pick(step, 50, 150, 350);
            }, play => play.Streak--),
            ["piano-man"] = _ => FourStars(5, Instrument.Keys, "Billy Joel"),
            ["the-real-thing"] = step => Better(play =>
            {
                play.Instrument = Instrument.ProKeys;
                play.Difficulty = ByStep[step];
            }, play => play.Stars = 2),

            // Several instruments
            ["jack-of-all-trades"] = step => OneEach(new[]
            {
                Instrument.FiveFretGuitar, Instrument.ProDrums, Instrument.Vocals, Instrument.FiveFretBass, Instrument.Keys,
            }.Take(Pick(step, 3, 5)), (play, instrument) => play.Instrument = instrument),
            ["one-man-band"] = _ => OneEach(new[]
            {
                Instrument.FiveFretGuitar, Instrument.FiveFretBass, Instrument.ProDrums, Instrument.Vocals,
            }, (play, instrument) =>
            {
                play.Instrument = instrument;
                play.Title = "Same Song";
            }),

            // Band
            ["getting-the-band-together"] = step => Better(play => play.Players = step + 2, play => play.Players--),
            ["band-savior"] = step => Songs(Pick(step, 1, 10), InBand(2, play => play.Revives = 1)),
            ["in-unison"] = step => Songs(Pick(step, 1, 25), InBand(2, play => play.Unisons = 1)),
            ["our-powers-combined"] = step => Better(InBand(Pick(step, 2, 4), play => play.BandStarPower = play.Players),
                play => play.BandStarPower = 0),
            ["they-ran-with-the-devil"] = step => Better(InBand(Pick(step, 2, 4), play => play.BandStreak = 50),
                play => play.BandStreak = 49),
            ["string-twins"] = _ => Better(InBand(2, play =>
            {
                play.Stars = 4;
                play.AccuracyGap = 1;
            }), play => play.AccuracyGap = 1.1),
            ["supergroup"] = step => Better(InBand(Pick(step, 2, 4), play => play.BandStars = 5), play => play.BandStars = 4),

            // Secrets
            ["almost-got-it"] = _ => Better(play =>
            {
                play.Failed = true;
                play.Progress = 90;
            }, play => play.Progress = 89),
            ["that-was-close"] = _ => Better(play => play.Meter = 33, play => play.Meter = 34),
            ["dont-even-need-it"] = _ => Better(play =>
            {
                play.StarPowerLeft = 100;
                play.StarPowerUses = 0;
            }, play => play.StarPowerUses = 1),
            ["hendrix-reborn"] = _ => Better(play =>
            {
                play.LeftyFlip = true;
                play.Accuracy = 50;
            }, play => play.LeftyFlip = false),
            ["buy-a-guitar-already"] = _ => Better(play =>
            {
                play.WrongController = true;
                play.Difficulty = Difficulty.Hard;
            }, play => play.WrongController = false),
            ["ear-worm"] = _ => Enumerable.Range(0, 10).Select(_ => Song()),
            ["extra-credit"] = _ => new object[] { new AchievementEvent { Name = "credits", PlayerName = "Alex" } },
        };

        private static IEnumerable<TestCaseData> Steps => Config.Achievements
            .SelectMany(achievement => achievement.Steps.Select((_, step) =>
                new TestCaseData(achievement.Id, step).SetName($"{achievement.Id} step {step + 1}")));

        [Test]
        public void HasAllAchievements()
        {
            Assert.That(Config.Errors, Is.Empty);
            Assert.That(Config.Achievements, Has.Count.EqualTo(329));
            Assert.That(Config.Achievements.Count(achievement => achievement.Steps.Any(step => step.Rule.IsOfTour)), Is.EqualTo(11),
                "Ten for Tour and a secret");
        }

        [TestCaseSource(nameof(Steps))]
        public void CanBeReached(string id, int step)
        {
            var items = (id.StartsWith("career-") ? GetWholeCareer(id, step) : Scenarios[id](step)).ToList();
            Assert.That(GetStepsDone(id, items.SkipLast(1)), Is.LessThanOrEqualTo(step), "Reached too early");
            Assert.That(GetStepsDone(id, items), Is.EqualTo(step + 1));
        }

        private static IEnumerable<object> GetWholeCareer(string id, int step) =>
            CareerPlays(GetRule(id, step).Careers.Single(), change: play => play.Difficulty = ByStep[step]);

        private static int GetStepsDone(string id, IEnumerable<object> items)
        {
            var list = items.ToList();
            // A thing a day, except for challenges, which have a week each unless they are of a different kind
            var date = new DateTime(2026, 1, 5);
            foreach (object item in list)
            {
                date = date.AddDays(1);
                switch (item)
                {
                    case AchievementPlay play: play.Date = date; break;
                    case ChallengeResult result: result.Date = date; break;
                    case TourResult result: result.Date = date; break;
                    case AchievementEvent happened: happened.Date = date; break;
                }
            }

            var history = new AchievementHistory
            {
                Careers = CareerNames.Select(MakeCareer).ToList(),
                Challenges = list.OfType<ChallengeResult>().ToList(),
                Tours = list.OfType<TourResult>().ToList(),
                Events = list.OfType<AchievementEvent>().ToList(),
            };
            history.AddRange(list.OfType<AchievementPlay>());
            var overview = AchievementOverview.Create(Config, history, Array.Empty<AchievementUnlock>());
            return overview.Statuses.FirstOrDefault(status => status.Achievement.Id == id)?.StepsDone ?? 0;
        }

        private static AchievementRule GetRule(string id, int step) =>
            Config.Achievements.First(achievement => achievement.Id == id).Steps[step].Rule;

        private static T Pick<T>(int step, params T[] values) => values[step];

        #region Things to do

        private static int _challenge;

        private static AchievementPlay Song(Action<AchievementPlay> change = null)
        {
            var play = new AchievementPlay
            {
                Counts = true, PlayerId = Alex, PlayerName = "Alex", Artist = "Artist", Title = "Song", Players = 1, Speed = 100,
                Instrument = Instrument.FiveFretGuitar, Difficulty = Difficulty.Medium, Stars = 3,
            };
            change?.Invoke(play);
            return play;
        }

        /// <summary>Different songs.</summary>
        private static IEnumerable<object> Songs(int count, Action<AchievementPlay> change = null) =>
            Enumerable.Range(1, count).Select(i => Song(play =>
            {
                play.Title = $"Song {i}";
                change?.Invoke(play);
            }));

        /// <summary>A play that comes just short, and then one that does it.</summary>
        private static IEnumerable<object> Better(Action<AchievementPlay> change, Action<AchievementPlay> makeWorse) =>
            new object[] { Song(change + makeWorse), Song(change) };

        private static Action<AchievementPlay> InBand(int players, Action<AchievementPlay> change) =>
            (play => play.Players = players) + change;

        private static IEnumerable<object> OneEach<T>(IEnumerable<T> values, Action<AchievementPlay, T> change) =>
            values.Select((value, i) => Song(play =>
            {
                play.Title = $"Song {i}";
                change(play, value);
            }));

        private static IEnumerable<object> ByArtists(int step, params string[] artists) => OneEach(artists, (play, artist) =>
        {
            play.Artist = artist;
            play.Stars = 4;
            play.Difficulty = ByStep[step];
        });

        private static IEnumerable<object> BySongs(int step, params (string Artist, string Title)[] songs) => OneEach(songs, (play, song) =>
        {
            (play.Artist, play.Title) = song;
            play.Stars = 4;
            play.Difficulty = ByStep[step];
        });

        private static IEnumerable<object> FourStars(int count, Instrument instrument, string artist = "Artist") => Songs(count, play =>
        {
            play.Artist = artist;
            play.Instrument = instrument;
            play.Stars = 4;
        });

        private static TourResult Tour(string id, Action<TourResult> change = null)
        {
            var result = new TourResult { TourId = id, Name = id, PlayerName = "Alex", Difficulty = Difficulty.Medium, Finished = true };
            change?.Invoke(result);
            return result;
        }

        private static IEnumerable<object> Tours(params string[] ids) => ids.Select(id => Tour(id));

        private static IEnumerable<object> Challenges(int count, string kind, Action<ChallengeResult> change = null) =>
            Enumerable.Range(0, count).Select(i =>
            {
                var result = new ChallengeResult
                {
                    ChallengeId = $"{kind} {++_challenge}", Kind = kind, PlayerId = Alex, PlayerName = "Alex",
                    Difficulty = Difficulty.Medium, Week = new DateTime(2026, 1, 5).AddDays(kind == "Daily" ? i / 7 * 7 : i * 7),
                };
                change?.Invoke(result);
                return result;
            });

        #endregion

        #region Careers

        private static readonly List<string> CareerNames = Config.Achievements
            .Where(achievement => achievement.Id.StartsWith("career-"))
            .Select(achievement => achievement.Steps[0].Rule.Careers.Single())
            .Concat(Enumerable.Range(1, 10).Select(i => $"Pack {i}")).ToList();

        /// <summary>Tiers of 3 and 5 songs and a bonus tier.</summary>
        private static CareerInfo MakeCareer(string name) => new()
        {
            Id = name, Name = name, DisplayName = name,
            Type = name.StartsWith("Pack") ? "Custom" : name.StartsWith("Rock Band") ? "Rock Band"
                : name.StartsWith("Rock Hero") ? "Rock Hero" : "Guitar Hero",
            Tiers = new[] { 3, 5, 4 }.Select((count, tier) => new CareerTierInfo
            {
                Id = $"{tier}", Name = $"Tier {tier}", IsBonus = tier == 2,
                Songs = Enumerable.Range(0, count).Select(i => new CareerSongInfo { Id = $"{tier}-{i}", Title = $"Song {tier}-{i}" }).ToList(),
            }).ToList(),
        };

        /// <summary>Plays the main tiers of a career, or only one tier.</summary>
        private static IEnumerable<object> CareerPlays(string name, int? tier = null, Action<AchievementPlay> change = null)
        {
            var career = MakeCareer(name);
            return career.Tiers.Where(item => tier == null ? !item.IsBonus : item.Id == $"{tier}").SelectMany(item => item.Songs)
                .Select(song => Song(play =>
                {
                    play.Title = song.Title;
                    play.CareerId = career.Id;
                    play.CareerSongId = song.Id;
                    change?.Invoke(play);
                }));
        }

        #endregion

        private static string GetPath([CallerFilePath] string here = null) =>
            Path.Combine(Path.GetDirectoryName(here), "../../../../Tools/achievements/achievements.json");
    }
}
