using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace YARG.Achievements
{
    /// <summary>
    /// The achievements of an "achievements.json" file. A mistake in one achievement leaves out only that one, and ends
    /// up in <see cref="Errors"/> in words the person editing the file can use.
    /// </summary>
    public class AchievementConfig
    {
        /// <summary>The newest file layout this version of the game understands.</summary>
        public const int CURRENT_FORMAT = 1;

        private static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings
        {
            // Finds typing errors in field names
            MissingMemberHandling = MissingMemberHandling.Error,
            ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy() },
            Converters = { new StringEnumConverter(new CamelCaseNamingStrategy()) { AllowIntegerValues = false } },
        });

        public IReadOnlyList<AchievementGroup> Groups { get; private set; } = Array.Empty<AchievementGroup>();
        public IReadOnlyList<Achievement> Achievements { get; private set; } = Array.Empty<Achievement>();
        public IReadOnlyList<string> Errors { get; private set; } = Array.Empty<string>();

        // An achievement is what follows plus the fields of AchievementRule, which each step can add to or replace.
        private class AchievementFile
        {
            public string           Id;
            public string           Name;
            public string           Text;
            public string           Hint;
            public string           Group;
            public AchievementLevel Level;
            public string           Icon;
        }

        private class GroupFile
        {
            public string  Name;
            public bool    Secret;
            public JObject AppearsAfter;
        }

        private static readonly string[] AchievementFields = { "id", "name", "text", "hint", "group", "level", "icon" };

        public static AchievementConfig Parse(string json)
        {
            var errors = new List<string>();
            var config = new AchievementConfig { Errors = errors };

            JObject file;
            try
            {
                // Reading the root by hand keeps line numbers in the messages and finds text after the end.
                using var reader = new JsonTextReader(new StringReader(json));
                file = JObject.Load(reader, new JsonLoadSettings
                {
                    DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
                });
                while (reader.Read())
                {
                    if (reader.TokenType != JsonToken.Comment)
                    {
                        throw new JsonException($"There is more after the last \"}}\", on line {reader.LineNumber}.");
                    }
                }
            }
            catch (JsonException ex)
            {
                errors.Add(ex.Message);
                return config;
            }

            if (!(file["format"] is JValue { Value: long format }) || format < 1)
            {
                errors.Add("\"format\" is missing. It should be 1.");
                return config;
            }

            if (format > CURRENT_FORMAT)
            {
                errors.Add($"\"format\" is {format}: the file needs a newer version of the game.");
                return config;
            }

            foreach (string field in file.Properties().Select(property => property.Name)
                .Except(new[] { "format", "groups", "achievements" }))
            {
                errors.Add($"\"{field}\" is not a known field.");
            }

            config.Groups = ParseList(file, "groups", errors, ParseGroup, group => group.Name);
            config.Achievements = ParseList(file, "achievements", errors,
                item => ParseAchievement(item, config.Groups), achievement => achievement.Id);
            return config;
        }

        private static List<T> ParseList<T>(JObject file, string field, List<string> errors, Func<JObject, T> parse,
            Func<T, string> getId)
        {
            var result = new List<T>();
            if (!(file[field] is JArray items))
            {
                errors.Add($"The list \"{field}\" is missing.");
                return result;
            }

            var ids = new HashSet<string>();
            foreach (var item in items)
            {
                string name = item is JObject named ? (named["id"] ?? named["name"])?.ToString() : null;
                try
                {
                    var parsed = parse(item as JObject ?? throw new JsonException("Expected something between { and }."));
                    if (!ids.Add(getId(parsed)))
                    {
                        throw new JsonException("There are two with this id.");
                    }

                    result.Add(parsed);
                }
                catch (JsonException ex)
                {
                    int line = ((IJsonLineInfo) item).LineNumber;
                    errors.Add($"{name ?? field} (line {line}): {GetMessage(ex)}");
                }
            }

            return result;
        }

        /// <summary>Replaces the parts of a message that only mean something in code.</summary>
        private static string GetMessage(JsonException ex)
        {
            const string UNKNOWN_FIELD = "Could not find member '";
            if (ex.Message.StartsWith(UNKNOWN_FIELD, StringComparison.Ordinal))
            {
                return $"\"{ex.Message[UNKNOWN_FIELD.Length..].Split('\'')[0]}\" is not a known field.";
            }

            // Bad values are wrapped, with the details inside
            string message = ex.Message;
            int path = message.IndexOf(" Path '", StringComparison.Ordinal);
            if (path >= 0)
            {
                string field = message[(path + " Path '".Length)..].Split('\'')[0];
                return $"\"{field.Split('.')[^1]}\" has a value that doesn't fit. {message[..path]}";
            }

            return message;
        }

        private static AchievementGroup ParseGroup(JObject item)
        {
            var file = item.ToObject<GroupFile>(Serializer);
            Require(file.Name, "name");
            return new AchievementGroup
            {
                Name = file.Name,
                Secret = file.Secret,
                AppearsAfter = file.AppearsAfter == null ? null : ParseRule(file.AppearsAfter),
            };
        }

        private static Achievement ParseAchievement(JObject item, IReadOnlyList<AchievementGroup> groups)
        {
            var fields = new JObject(item.Properties().Where(property => AchievementFields.Contains(property.Name)));
            var file = fields.ToObject<AchievementFile>(Serializer);
            Require(file.Id, "id");
            Require(file.Name, "name");
            Require(file.Text, "text");
            Require(file.Group, "group");
            Require(item["level"]?.ToString(), "level");

            var achievement = new Achievement
            {
                Id = file.Id,
                Name = file.Name,
                Text = file.Text,
                Hint = file.Hint,
                Group = groups.FirstOrDefault(group => group.Name == file.Group) ??
                    throw new JsonException($"\"{file.Group}\" is not in the list of groups."),
                Level = file.Level,
                Icon = file.Icon,
            };
            if (achievement.Group.Secret)
            {
                Require(file.Hint, "hint");
            }

            var shared = new JObject(item.Properties().Where(property =>
                !AchievementFields.Contains(property.Name) && property.Name != "steps"));
            var steps = item["steps"] switch
            {
                null => new List<JObject> { new() },
                JArray { Count: > 0 } array => array.Select(step => step as JObject ??
                    throw new JsonException("Each step should be between { and }.")).ToList(),
                _ => throw new JsonException("\"steps\" should be a list with at least one step."),
            };

            foreach (var step in steps)
            {
                var rule = (JObject) shared.DeepClone();
                foreach (var property in step.Properties().Where(property => property.Name != "text"))
                {
                    rule[property.Name] = property.Value;
                }

                // A null in a step takes away what the steps share
                foreach (var property in rule.Properties().Where(property => property.Value.Type == JTokenType.Null).ToList())
                {
                    property.Remove();
                }

                achievement.Steps.Add(new AchievementStep
                {
                    Text = step["text"]?.ToString() ?? file.Text,
                    Rule = ParseRule(rule),
                });
            }

            return achievement;
        }

        private static AchievementRule ParseRule(JObject item)
        {
            Require(item["count"]?.ToString(), "count");
            var rule = item.ToObject<AchievementRule>(Serializer);

            if (rule.HasOwnTarget)
            {
                Check(rule.Target == null, $"\"{item["count"]}\" has no target: it is all songs of the career or tier.");
            }
            else
            {
                Check(rule.Target > 0, "\"target\" should be a number above 0.");
            }

            bool usesStat = rule.Count is AchievementCount.Total or AchievementCount.Best;
            Check(usesStat == (rule.Stat != null), usesStat
                ? $"\"{item["count"]}\" needs a \"stat\"."
                : "\"stat\" is only for \"total\" and \"best\".");
            foreach (string stat in new[] { rule.Stat }.Concat(GetKeys(rule.Min)).Concat(GetKeys(rule.Max)))
            {
                Check(stat == null || AchievementPlay.Stats.ContainsKey(stat), $"\"{stat}\" is not a known stat.");
            }

            foreach (string instrument in rule.Instruments ?? new List<string>())
            {
                Check(InstrumentNames.IsKnown(instrument), $"\"{instrument}\" is not a known instrument.");
            }

            Check(rule.SongsEach == null || rule.Count == AchievementCount.Artists, "\"songsEach\" is only for \"artists\".");
            Check(rule.Count != AchievementCount.Events || rule.Event != null, "\"events\" needs an \"event\".");
            Check(rule.Within == null || (rule.IsOfChallenge ? rule.Within == AchievementWithin.Week
                    : rule.Within != AchievementWithin.Week && !rule.IsOfCareer && !rule.NeedsTour && !usesStat &&
                    rule.Count != AchievementCount.Events),
                $"\"within\" can't be \"{item["within"]}\" for \"{item["count"]}\".");

            foreach (var list in new[] { rule.Songs, rule.Artists, rule.Games, rule.Genres, rule.Instruments, rule.Careers,
                rule.CareerTypes, rule.ChallengeKinds, rule.ChallengeTypes })
            {
                Check(list == null || list.Count > 0 && list.All(name => !string.IsNullOrWhiteSpace(name)),
                    "A list is empty, or has an empty name in it.");
            }

            int? available = rule.Count switch
            {
                AchievementCount.Songs when rule.Songs != null && rule.Artists == null => rule.Songs.Count,
                AchievementCount.Artists => rule.Artists?.Count,
                AchievementCount.Games => rule.Games?.Count,
                AchievementCount.Genres => rule.Genres?.Count,
                AchievementCount.Decades => rule.Decades?.Count,
                AchievementCount.Instruments => rule.Instruments?.Count ?? InstrumentNames.Families.Count,
                AchievementCount.CareerTypes => rule.CareerTypes?.Count,
                AchievementCount.ChallengeTypes => rule.ChallengeTypes?.Count,
                AchievementCount.ChallengeKinds => rule.ChallengeKinds?.Count,
                _ => null,
            };
            Check(available == null || rule.Target <= available, $"The target is {rule.Target}, but there are only {available}.");
            return rule;
        }

        private static IEnumerable<string> GetKeys(Dictionary<string, double> values) =>
            values?.Keys ?? Enumerable.Empty<string>();

        private static void Require(string value, string field) =>
            Check(!string.IsNullOrWhiteSpace(value), $"\"{field}\" is missing.");

        private static void Check(bool valid, string message)
        {
            if (!valid)
            {
                throw new JsonException(message);
            }
        }
    }
}
