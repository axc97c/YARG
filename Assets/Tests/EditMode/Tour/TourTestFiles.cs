using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using YARG.Core;

namespace YARG.Tour.Tests
{
    /// <summary>
    /// A temporary tours folder with the real files from Tools/tour/config and made-up song lists, so the tests also
    /// check what the game ships with.
    /// </summary>
    public sealed class TourTestFiles : IDisposable
    {
        public readonly string Folder = Path.Combine(Path.GetTempPath(), "tour-tests-" + Guid.NewGuid());

        public TourTestFiles()
        {
            string source = FindConfig();
            foreach (string file in Directory.GetFiles(source, "*.json", SearchOption.AllDirectories))
            {
                string target = Path.Combine(Folder, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }

            Directory.CreateDirectory(Path.Combine(Folder, "songs"));
            foreach (string file in Directory.GetFiles(Path.Combine(Folder, "tours")))
            {
                string name = "songs/" + Path.GetFileName(file);
                var songs = CreateSongs();
                // The songs that its set lists name
                var tour = JsonConvert.DeserializeObject<TourDefinition>(File.ReadAllText(file), TourConfig.SaveSettings);
                songs.AddRange(tour.Stops.SelectMany(stop => stop.Sets).SelectMany(set => set.Songs)
                    .Where(song => song is not (TourSet.CHOICE or TourSet.RANDOM)).Distinct().Select(song => new TourSong
                    {
                        Name = song,
                        Path = song,
                        Artist = song[..song.IndexOf(" - ", StringComparison.Ordinal)],
                        Title = song[(song.IndexOf(" - ", StringComparison.Ordinal) + 3)..],
                        Band = song,
                        Rating = 3,
                        StarPowerPhrases = 8,
                        Sections = 10,
                    }));
                Write(name, JsonConvert.SerializeObject(songs, TourConfig.SaveSettings));
            }
        }

        /// <summary>40 songs by 20 bands at every rating, that fit every objective.</summary>
        public static List<TourSong> CreateSongs() => Enumerable.Range(0, 7).SelectMany(rating => Enumerable.Range(0, 40).Select(i =>
            new TourSong
            {
                Path = $"{rating}/{i}",
                Title = $"Song {rating}-{i}",
                Artist = $"Band {i / 2}",
                Band = $"band{i / 2}",
                Rating = rating,
                Famous = i % 4 == 0,
                StarPowerPhrases = 8,
                SoloNotes = 50,
                LongNotes = 50,
                Sections = 10,
            })).ToList();

        // Unity runs the tests from the project folder, dotnet from deep inside it
        private static string FindConfig()
        {
            for (string folder = Directory.GetCurrentDirectory(); folder != null; folder = Path.GetDirectoryName(folder))
            {
                string config = Path.Combine(folder, "Tools", "tour", "config");
                if (Directory.Exists(config))
                {
                    return config;
                }
            }

            throw new DirectoryNotFoundException("Tools/tour/config");
        }

        public string Read(string file) => File.ReadAllText(Path.Combine(Folder, file));

        public void Write(string file, string text) => File.WriteAllText(Path.Combine(Folder, file), text);

        /// <summary>Changes a file like a player would, and makes sure that there was something to change.</summary>
        public void Replace(string file, string from, string to)
        {
            string text = Read(file);
            if (!text.Contains(from))
            {
                throw new ArgumentException($"{file} doesn't contain {from}");
            }

            Write(file, text.Replace(from, to));
        }

        public void Dispose() => Directory.Delete(Folder, true);

        #region Runs

        private static TourConfig _config;

        /// <summary>The real rules. Don't change it.</summary>
        public static TourConfig Config
        {
            get
            {
                if (_config == null)
                {
                    using var files = new TourTestFiles();
                    _config = TourConfig.Load(files.Folder);
                }

                return _config;
            }
        }

        /// <param name="perks">Held from the start. The run is then at its first stop.</param>
        public static TourRun CreateRun(string tour = "highway-61", int seed = 1, string[] perks = null,
            IEnumerable<TourEffect> upgrades = null, IReadOnlyList<TourRun> earlier = null, Difficulty difficulty = Difficulty.Hard,
            string[] venues = null)
        {
            var definition = Config.Tours.First(other => other.Id == tour);
            var run = new TourRun(Config, definition, difficulty, upgrades ?? Array.Empty<TourEffect>(),
                // The same kind of list as in the game, which refuses null
                (venues ?? definition.Stops.SelectMany(stop => stop.Venues)).Distinct().ToDictionary(venue => venue).Keys,
                earlier ?? Array.Empty<TourRun>(),
                new Random(seed));
            if (perks != null)
            {
                run.PerkOffers = perks.ToList();
                run.TakePerk(perks[0]);
                run.HeldPerks = perks.ToList();
            }

            return run;
        }

        public static TourSongStats CreateStats(TourRun run, int stars = 4, float objective = 0.6f) => new()
        {
            Stars = stars,
            Percent = 92,
            Objective = objective,
            Health = run.Health,
            LowestHealth = run.Health,
        };

        /// <summary>Plays the next song with this result.</summary>
        public static TourGigResult Play(TourRun run, TourSongStats stats = null, TourOfferKind? kind = null)
        {
            if (run.Phase == TourPhase.Stop)
            {
                run.EnterStop();
            }

            run.StartSong(kind == null ? 0 : run.Offers.FindIndex(offer => offer.Kind == kind));
            return run.FinishSong(stats ?? CreateStats(run));
        }

        /// <summary>Plays on until the run is in this phase, taking the first perk each time.</summary>
        public static void PlayUntil(TourRun run, TourPhase phase, Func<TourRun, TourSongStats> play = null)
        {
            while (run.Phase != phase)
            {
                switch (run.Phase)
                {
                    case TourPhase.StartPerk:
                    case TourPhase.Perks:
                        run.TakePerk(run.PerkOffers[0], run.PerksFull ? run.HeldPerks[0] : null);
                        break;
                    case TourPhase.Shop:
                        run.LeaveShop();
                        break;
                    case TourPhase.Stop:
                    case TourPhase.Songs:
                        Play(run, play?.Invoke(run));
                        break;
                    default:
                        throw new InvalidOperationException($"Stuck in {run.Phase}");
                }
            }
        }

        #endregion
    }
}
