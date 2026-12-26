using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using YARG.Core;

namespace YARG.Tour
{
    /// <summary>A mistake in one of the files in Data/tours, worded for the player.</summary>
    public class TourConfigError
    {
        /// <summary>The path inside Data/tours.</summary>
        public string File;
        public string Message;

        public override string ToString() => $"{File}: {Message}";
    }

    /// <summary>
    /// Everything in Data/tours. Things with mistakes are left out and reported in <see cref="Errors"/>, so one
    /// wrong tour or perk doesn't take the others with it.
    /// </summary>
    public class TourConfig
    {
        private static readonly JsonSerializerSettings _settings =
            CreateSettings(MissingMemberHandling.Error, new DefaultContractResolver());

        /// <summary>Null if the file is missing or wrong. There are no tours then.</summary>
        public TourRules Rules;
        public List<TourObjective>  Objectives = new();
        public List<TourPerk>       Perks      = new();
        public List<TourTwist>      Twists     = new();
        public List<TourGoal>       Goals      = new();
        /// <summary>In the order of the list of tours.</summary>
        public List<TourDefinition> Tours      = new();

        /// <summary>The songs of each tour by its id, also for tours that were left out: a run may still need them.</summary>
        public Dictionary<string, List<TourSong>> Songs = new();

        public readonly List<TourConfigError> Errors = new();

        /// <summary>How runs are saved. Unlike in the files, unknown names are skipped.</summary>
        public static readonly JsonSerializerSettings SaveSettings =
            CreateSettings(MissingMemberHandling.Ignore, new SavedDataResolver());

        /// <summary>Accepts data without the members that were added after it was saved.</summary>
        private class SavedDataResolver : DefaultContractResolver
        {
            protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization serialization)
            {
                var property = base.CreateProperty(member, serialization);
                property.Required = Required.Default;
                return property;
            }
        }

        private static JsonSerializerSettings CreateSettings(MissingMemberHandling missing, DefaultContractResolver resolver)
        {
            resolver.NamingStrategy = new CamelCaseNamingStrategy();
            return new JsonSerializerSettings
            {
                // An unknown name is most likely a typing mistake, which would otherwise be hard to find
                MissingMemberHandling = missing,
                NullValueHandling = NullValueHandling.Ignore,
                ObjectCreationHandling = ObjectCreationHandling.Replace,
                ContractResolver = resolver,
                Converters = { new StringEnumConverter { NamingStrategy = new CamelCaseNamingStrategy(), AllowIntegerValues = false } },
            };
        }

        public static TourConfig Load(string folder)
        {
            var config = new TourConfig();
            if (!Directory.Exists(folder))
            {
                config.AddError("Data/tours", "The folder is missing. It belongs next to the song folder.");
                return config;
            }

            config.Rules = config.Read<TourRules>(folder, "rules.json");
            if (config.Rules != null && !config.CheckRules())
            {
                config.Rules = null;
            }

            config.Objectives = config.ReadList<TourObjective>(folder, "objectives.json", o => o.Id, CheckObjective);
            config.Perks = config.ReadList<TourPerk>(folder, "perks.json", p => p.Id, p => CheckEffects(p.Effects));
            config.Twists = config.ReadList<TourTwist>(folder, "twists.json", t => t.Id, t => CheckEffects(t.Effects));
            config.Goals = config.ReadList<TourGoal>(folder, "goals.json", g => g.Id, CheckGoal);

            foreach (string file in GetFiles(folder, "songs"))
            {
                var songs = config.Read<List<TourSong>>(folder, file);
                if (songs != null)
                {
                    config.Songs[Path.GetFileNameWithoutExtension(file)] = songs;
                }
            }

            foreach (string file in GetFiles(folder, "tours"))
            {
                var tour = config.Read<TourDefinition>(folder, file);
                string mistake = tour == null ? null : config.CheckTour(tour, Path.GetFileNameWithoutExtension(file));
                if (mistake != null)
                {
                    config.AddError(file, mistake);
                }
                else if (tour != null)
                {
                    tour.Songs = config.Songs[tour.Id];
                    config.Tours.Add(tour);
                }
            }

            config.Tours = config.Tours.OrderBy(tour => tour.Order).ToList();
            // Leaving one out can leave another without the tour it comes after
            string FindMissing(TourDefinition tour) => tour.After.FirstOrDefault(id => config.Tours.All(other => other.Id != id));
            while (config.Tours.FirstOrDefault(tour => FindMissing(tour) != null) is { } lost)
            {
                config.AddError($"tours/{lost.Id}.json", $"\"after\": there is no tour \"{FindMissing(lost)}\", or it has a mistake.");
                config.Tours.Remove(lost);
            }

            // These are needed to play any tour
            if (config.Rules == null || config.Objectives.Count == 0 || config.Perks.Count == 0)
            {
                config.Tours.Clear();
            }

            return config;
        }

        private static IEnumerable<string> GetFiles(string folder, string name)
        {
            string path = Path.Combine(folder, name);
            return Directory.Exists(path)
                ? Directory.GetFiles(path, "*.json").Select(file => $"{name}/{Path.GetFileName(file)}").OrderBy(file => file)
                : Enumerable.Empty<string>();
        }

        private void AddError(string file, string message) =>
            Errors.Add(new TourConfigError { File = file, Message = message });

        private T Read<T>(string folder, string file) where T : class
        {
            try
            {
                string text = File.ReadAllText(Path.Combine(folder, file));
                if (string.IsNullOrWhiteSpace(text))
                {
                    AddError(file, "The file is empty.");
                    return null;
                }

                var json = JToken.Parse(text);
                // The rules expect that everything in a list is there. A comma too many also ends up here
                var nothing = json.SelectTokens("$..*").FirstOrDefault(token => token.Type is JTokenType.Null or JTokenType.Undefined);
                if (nothing != null)
                {
                    AddError(file, $"There is nothing at \"{nothing.Path}\".");
                    return null;
                }

                return json.ToObject<T>(JsonSerializer.Create(_settings));
            }
            catch (FileNotFoundException)
            {
                AddError(file, "The file is missing.");
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                AddError(file, e.Message);
            }

            return null;
        }

        /// <summary>Reads a file with a list, leaving out the entries with a mistake.</summary>
        private List<T> ReadList<T>(string folder, string file, Func<T, string> getId, Func<T, string> check)
        {
            var result = new List<T>();
            foreach (var item in Read<List<T>>(folder, file) ?? new List<T>())
            {
                string id = getId(item);
                string mistake = result.Any(other => getId(other) == id) ? "This id is used twice." : check(item);
                if (mistake == null)
                {
                    result.Add(item);
                }
                else
                {
                    AddError(file, $"\"{id}\": {mistake}");
                }
            }

            return result;
        }

        private bool CheckRules()
        {
            int errors = Errors.Count;

            void Check(bool ok, string message)
            {
                if (!ok)
                {
                    AddError("rules.json", message);
                }
            }

            var missing = new[] { Difficulty.Easy, Difficulty.Medium, Difficulty.Hard, Difficulty.Expert }
                .Where(difficulty => !Rules.DifficultyDamage.ContainsKey(difficulty)).ToList();
            Check(missing.Count == 0, $"\"difficultyDamage\": {string.Join(", ", missing)} is missing.");
            Check(Rules.Health.Start > 0, "\"health.start\" has to be more than 0.");
            Check(Rules.Songs.Choices > 0, "\"songs.choices\" has to be more than 0.");
            Check(Rules.Start.PerkChoices > 0, "\"start.perkChoices\" has to be more than 0.");
            Check(Rules.Perks.Limit > 0, "\"perks.limit\" has to be more than 0.");
            Check(Rules.Perks.Choices > 0, "\"perks.choices\" has to be more than 0.");
            Check(Rises(Rules.Ranks), "\"ranks\": every rank has to need more fans than the one before.");
            Check(Rises(Rules.Medals.Select(medal => medal.TipsPerGig)),
                "\"medals\": every medal has to need more tips than the one before.");
            foreach (var upgrade in Rules.Upgrades)
            {
                string mistake = upgrade.Levels < 1 ? "\"levels\" has to be 1 or more." : CheckEffects(upgrade.Effects);
                Check(mistake == null, $"\"{upgrade.Id}\": {mistake}");
                Check(Rules.Upgrades.Count(other => other.Id == upgrade.Id) == 1, $"\"{upgrade.Id}\": This id is used twice.");
            }

            return Errors.Count == errors;
        }

        private static bool Rises<T>(IEnumerable<T> values) where T : IComparable<T>
        {
            var list = values.ToList();
            return list.Skip(1).Zip(list, (next, previous) => next.CompareTo(previous) > 0).All(rises => rises);
        }

        private static string CheckEffects(List<TourEffect> effects)
        {
            if (effects.Count == 0)
            {
                return "\"effects\" is empty.";
            }

            return effects.Select(effect => effect.Type switch
            {
                TourEffectType.StreakHealth when !(effect.Streak > 0) => "The effect \"streakHealth\" needs a \"streak\" of 1 or more.",
                TourEffectType.OnlySongChoices when effect.Value < 1 => "The effect \"onlySongChoices\" needs a \"value\" of 1 or more.",
                TourEffectType.SongSpeed when effect.Value <= -1 => "The effect \"songSpeed\" needs a \"value\" above -1.",
                _ => null,
            }).FirstOrDefault(mistake => mistake != null);
        }

        private static string CheckObjective(TourObjective objective)
        {
            string needs = objective.Measure switch
            {
                TourMeasure.StreakNotes or TourMeasure.Comebacks when !(objective.Notes > 0) => "notes",
                TourMeasure.Sections or TourMeasure.MarkedSections when !(objective.Accuracy > 0) => "accuracy",
                TourMeasure.MarkedSections when !(objective.Every > 0) => "every",
                TourMeasure.BusiestNotes when !(objective.Seconds > 0) => "seconds",
                TourMeasure.LastNotes when !(objective.Part > 0) => "part",
                _ => null,
            };
            if (needs != null)
            {
                return $"This measure needs \"{needs}\", more than 0.";
            }

            return objective.ZeroAt == objective.FullAt ? "\"zeroAt\" and \"fullAt\" can't be the same." : null;
        }

        private static string CheckGoal(TourGoal goal)
        {
            if (goal.Steps.Count == 0 || !Rises(goal.Steps.Select(step => step.Target)))
            {
                return "\"steps\" has to have at least one step, and every target has to be higher than the one before.";
            }

            return goal.Measure == TourGoalMeasure.Solos && goal.Accuracy == null
                ? "This measure needs \"accuracy\"."
                : null;
        }

        private string CheckTour(TourDefinition tour, string fileName)
        {
            if (tour.Id != fileName)
            {
                return $"The id \"{tour.Id}\" has to be the same as the file name.";
            }

            if (tour.Stops.Count == 0 || tour.Stops.Any(stop => stop.Gigs.Count == 0))
            {
                return "A tour needs at least one stop, and every stop at least one gig.";
            }

            if (tour.Stops.SelectMany(stop => stop.Gigs).Any(rating => rating is < 0 or > 6))
            {
                return "\"gigs\": ratings go from 0 to 6.";
            }

            if (tour.Stops.SelectMany(stop => stop.Sets).Any(set => set.Songs.Count == 0))
            {
                return "\"sets\": every set needs at least one song.";
            }

            if (tour.Damage < 0)
            {
                return "\"damage\" can't be less than 0.";
            }

            if (tour.Twists < 0 || tour.Twists > Math.Max(0, tour.Stops.Count - 2))
            {
                return "\"twists\": the first and last stop never have a twist, so there are not enough stops.";
            }

            string unknown =
                (tour.Objectives ?? new List<string>()).Concat(tour.Stops.Select(stop => stop.Objective).Where(id => id != null))
                    .FirstOrDefault(id => Objectives.All(objective => objective.Id != id)) ??
                tour.TwistPool?.FirstOrDefault(id => Twists.All(twist => twist.Id != id));
            if (unknown != null)
            {
                return $"\"{unknown}\" doesn't exist, or has a mistake.";
            }

            if (tour.Objectives?.Count == 0 || (tour.TwistPool?.Count ?? Twists.Count) < tour.Twists)
            {
                return "There are not enough objectives or twists to choose from.";
            }

            if (tour.MedalTips != null && (Rules == null || tour.MedalTips.Count != Rules.Medals.Count || !Rises(tour.MedalTips)))
            {
                return "\"medalTips\" needs one number for each medal in rules.json, each higher than the one before.";
            }

            if (Rules != null && tour.Rank > Rules.Ranks.Count)
            {
                return $"\"rank\": the highest rank is {Rules.Ranks.Count}.";
            }

            if (!Songs.TryGetValue(tour.Id, out var songs))
            {
                return $"The song list songs/{tour.Id}.json is missing or has a mistake.";
            }

            string noSong = tour.Stops.SelectMany(stop => stop.Sets).SelectMany(set => set.Songs)
                .FirstOrDefault(name => name is not (TourSet.CHOICE or TourSet.RANDOM) && songs.All(song => song.Name != name));
            if (noSong != null)
            {
                return $"\"{noSong}\" is not in songs/{tour.Id}.json.";
            }

            return songs.Count < tour.GigCount
                ? $"songs/{tour.Id}.json has {songs.Count} songs, but the tour has {tour.GigCount} gigs."
                : null;
        }
    }
}
