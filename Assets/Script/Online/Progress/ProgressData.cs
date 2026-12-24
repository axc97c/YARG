using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace YARG.Online.Progress
{
    // What the server keeps for a player, see docs/progress-sync.md. Every item has a key and one of these classes.
    // Adding a field that older games would lose needs a higher FORMAT.

    public abstract class ProgressData
    {
        /// <summary>Raise it when an older game would damage the items of this one. It then stops syncing.</summary>
        public const int FORMAT = 1;

        [JsonProperty(Order = -2)]
        public int Format = FORMAT;

        /// <summary>Never changes once it is there, so it only has to be looked at once.</summary>
        [JsonIgnore]
        public virtual bool IsFixed => false;

        [JsonIgnore]
        public abstract string Key { get; }

        /// <summary>In the order in which they have to be saved.</summary>
        private static readonly (string Kind, Type Type)[] Kinds =
        {
            ("player", typeof(PlayerData)),
            ("play", typeof(PlayData)),
            ("career", typeof(CareerData)),
            ("challenge", typeof(ChallengeData)),
            ("tourprofile", typeof(TourProfileData)),
            ("tour", typeof(TourData)),
            ("unlock", typeof(UnlockData)),
            ("event", typeof(EventData)),
        };

        private static readonly JsonSerializer Json = JsonSerializer.Create(new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore,
            DateParseHandling = DateParseHandling.None,
            Culture = CultureInfo.InvariantCulture,
            // Not for the keys of dictionaries, which are ids
            ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy() },
            Converters = { new MomentConverter() },
        });

        /// <summary>The place of the kind of <paramref name="key"/> in the order of saving; -1 if this game doesn't know it.</summary>
        public static int GetOrder(string key) => Array.FindIndex(Kinds, kind => key.StartsWith(kind.Kind + "/", StringComparison.Ordinal));

        /// <summary>Null for a kind that this game doesn't know.</summary>
        /// <exception cref="NewerProgressException">It was made by a newer game.</exception>
        public static ProgressData Parse(string key, JObject json)
        {
            if ((int?) json["format"] > FORMAT)
            {
                throw new NewerProgressException();
            }

            int order = GetOrder(key);
            return order < 0 ? null : (ProgressData) json.ToObject(Kinds[order].Type, Json);
        }

        public JObject ToJson() => JObject.FromObject(this, Json);

        /// <summary>Two items with the same content have the same hash.</summary>
        public string GetHash()
        {
            Sort();
            using var text = new StringWriter(CultureInfo.InvariantCulture);
            Json.Serialize(text, this);
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString())));
        }

        /// <summary>Puts lists in an order that is the same on all copies.</summary>
        protected virtual void Sort()
        {
        }

        /// <summary>A row of the database without some of its columns, whose names start with a small letter here.</summary>
        public static JObject FromRow(object row, params string[] without)
        {
            var json = JObject.FromObject(row, Json);
            foreach (string name in without)
            {
                json.Remove(name);
            }

            return json;
        }

        public static T ToRow<T>(JObject json) => json.ToObject<T>(Json);

        /// <summary>For the parts of a key that come from a file, which can have any name.</summary>
        protected static string Escape(string text) => Uri.EscapeDataString(text);

        /// <summary>The time of the clock where it was played, because the game saves no time zone.</summary>
        private class MomentConverter : JsonConverter
        {
            private const string FORMAT = "yyyy-MM-ddTHH:mm:ss.fffffff";

            public override bool CanConvert(Type type) => type == typeof(DateTime) || type == typeof(DateTime?);

            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) =>
                writer.WriteValue(((DateTime) value).ToString(FORMAT, CultureInfo.InvariantCulture));

            public override object ReadJson(JsonReader reader, Type type, object existing, JsonSerializer serializer) =>
                reader.Value == null ? null : DateTime.ParseExact((string) reader.Value, FORMAT, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>The server has progress of a newer game, which this one could damage.</summary>
    public class NewerProgressException : Exception
    {
    }

    /// <summary>Someone with progress. Kept as it was the first time.</summary>
    public class PlayerData : ProgressData
    {
        public Guid    Id;
        public string  Name;
        /// <summary>The settings of the profile; null if it was removed.</summary>
        public JObject Profile;

        public override bool IsFixed => true;
        public override string Key => GetKey(Id);
        public static string GetKey(Guid id) => $"player/{id:N}";
    }

    /// <summary>A song that was played, with everyone who took part.</summary>
    public class PlayData : ProgressData
    {
        /// <summary>The saved score; null for failed songs and Tour, which save none.</summary>
        public PlayGame Game;
        public List<PlayScore> Scores = new();
        /// <summary>What achievements remember: the columns of their table.</summary>
        public List<JObject> Achievements = new();

        public override bool IsFixed => true;
        public override string Key => Game != null
            ? GetKey(Game.Date, Game.Song)
            : $"play/{Guid.Parse((string) Achievements[0]["sessionId"]):N}";
        public static string GetKey(DateTime date, string song) => $"play/{date.Ticks}-{song}";
    }

    public class PlayGame
    {
        public DateTime Date;
        /// <summary>The hash of the song.</summary>
        public string Song;
        public string Name;
        public string Artist;
        public string Charter;
        public string GameVersion;
        public int    BandScore;
        public int    BandStars;
        public float  Speed;
        public bool   WithReplay;
        public bool   Bots;
    }

    public class PlayScore
    {
        public Guid   Player;
        public bool   Bot;
        /// <summary>A score from a replay that was played along with. It belongs to nobody.</summary>
        public bool   Replay;
        public string Instrument;
        /// <summary>For vocals: which chart was sung.</summary>
        public string Part;
        public string PartSource;
        public string Difficulty;
        public Guid   EnginePreset;
        public int    Score;
        public int    Stars;
        public int    NotesHit;
        public int    NotesMissed;
        /// <summary>A share, 0-1.</summary>
        public float? Percent;
        public bool   FullCombo;
    }

    /// <summary>One save of a career. Starting a career again makes one with the next number.</summary>
    public class CareerData : ProgressData
    {
        public Guid       Career;
        public List<Guid> Players = new();
        /// <summary>Counted from 0.</summary>
        public int        Number;
        public int        Version;
        public DateTime   Created;
        public DateTime?  LastPlayed;
        public DateTime?  Completed;
        /// <summary>The career was started again after it.</summary>
        public bool       Deleted;
        public List<CareerSongData> Songs = new();
        public List<CareerTierData> Tiers = new();

        public override string Key =>
            $"career/{Career:N}/{string.Join("+", Players.OrderBy(player => player).Select(player => player.ToString("N")))}/{Number}";

        protected override void Sort()
        {
            Players.Sort();
            Songs = Songs.OrderBy(song => song.Date).ThenBy(song => song.Id).ToList();
            Tiers = Tiers.OrderBy(tier => tier.Index).ThenBy(tier => tier.Id).ToList();
        }
    }

    public class CareerSongData
    {
        public Guid     Id;
        public Guid     Tier;
        public int      TierIndex;
        public int      SongIndex;
        public string   Song;
        /// <summary>The key of the <see cref="PlayData"/>; null without one.</summary>
        public string   Play;
        public int      Stars;
        public int      Score;
        public DateTime Date;
        public int      Source;
    }

    public class CareerTierData
    {
        public Guid      Id;
        public int       Index;
        public DateTime? Unlocked;
        public DateTime? Completed;
        public bool      Seen;
        public bool      BonusSeen;
    }

    /// <summary>Everything a player did in one challenge.</summary>
    public class ChallengeData : ProgressData
    {
        public Guid      Player;
        public string    Challenge;
        public DateTime? Completed;
        public List<ChallengeRunData>     Runs = new();
        public List<ChallengeAttemptData> Attempts = new();

        public override string Key => $"challenge/{Player:N}/{Escape(Challenge)}";

        protected override void Sort()
        {
            Runs = Runs.OrderBy(run => run.Started).ToList();
            Attempts = Attempts.OrderBy(attempt => attempt.Started).ThenBy(attempt => attempt.Song).ToList();
        }
    }

    public class ChallengeRunData
    {
        public DateTime Started;
        public int      Instrument;
        public int      Difficulty;
    }

    public class ChallengeAttemptData
    {
        public DateTime  Started;
        /// <summary>When the run that it is part of started; null in an open challenge.</summary>
        public DateTime? Run;
        public int       Song;
        public int       Instrument;
        public int       Difficulty;
        /// <summary>0 while it has no result.</summary>
        public int       Result;
        public double    Seconds;
        public int       Score;
        public int       Stars;
        public float     Percent;
        public int       NotesHit;
        public int       NotesMissed;
        public int       Streak;
        public float     Speed;
        public float     Meter;
        public int?      PreviousBest;
    }

    /// <summary>One run of a tour.</summary>
    public class TourData : ProgressData
    {
        public Guid      Player;
        public string    Tour;
        public DateTime  Started;
        public DateTime? Ended;
        /// <summary>A YARG.Tour.TourRun as JSON.</summary>
        public string    Run;

        public override bool IsFixed => Ended != null;
        public override string Key => $"tour/{Player:N}/{Started.Ticks}-{Escape(Tour)}";
    }

    /// <summary>What a player keeps between runs.</summary>
    public class TourProfileData : ProgressData
    {
        public Guid Player;
        /// <summary>The fans of each step that was reached, by goal.</summary>
        public SortedDictionary<string, List<int>> Goals = new(StringComparer.Ordinal);
        /// <summary>Levels by upgrade, without those at 0.</summary>
        public SortedDictionary<string, int> Upgrades = new(StringComparer.Ordinal);

        public override string Key => $"tourprofile/{Player:N}";
    }

    /// <summary>A step of an achievement that was reached.</summary>
    public class UnlockData : ProgressData
    {
        public string   Achievement;
        public int      Step;
        public DateTime Date;
        public string   Players;
        public string   Song;
        public string   Artist;

        public override string Key => $"unlock/{Escape(Achievement)}/{Step}";
    }

    /// <summary>Something that achievements remember from outside a song.</summary>
    public class EventData : ProgressData
    {
        public string   Name;
        public DateTime Date;
        public string   Player;

        public override bool IsFixed => true;
        public override string Key => $"event/{Escape(Name)}/{Date.Ticks}";
    }
}
