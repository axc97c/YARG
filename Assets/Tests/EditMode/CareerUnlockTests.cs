using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using NUnit.Framework;
using YARG.Core.Song;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    /// <summary>What opens the tiers of a career, by the "opens" of its career.json.</summary>
    public class CareerUnlockTests
    {
        private static readonly Type Library = Find("YARG.BaseGames.BaseGameLibrary");
        private static readonly Type Evaluation = Find("YARG.Career.CareerEvaluation");
        private static readonly Type Snapshot = Find("YARG.Career.CareerProgressSnapshot");
        private static readonly Type Completion = Find("YARG.Scores.CareerSongCompletions");
        private static readonly Type Progress = Find("YARG.Scores.CareerTierProgress");

        private TemporarySettings _settings;

        [SetUp]
        public void SetUp() => _settings = new TemporarySettings();

        [TearDown]
        public void TearDown() => _settings.Dispose();

        [Test]
        public void WithoutRulesEveryEarlierSongIsNeeded()
        {
            var career = Build(Tier("A"), Tier("B"), Tier("C"));
            Assert.AreEqual("A", Open(career));
            Assert.AreEqual("AB", Open(career, ("A", 1)));
            Assert.AreEqual("AB", Open(career, ("A", 1), ("C", 5)));
        }

        [Test]
        public void FinishedTiersCountInAnyOrder()
        {
            var career = Build(Tier("A", "tiers: 0"), Tier("B", "tiers: 0"), Tier("C", "tiers: 1"), Tier("D", "tiers: 2"));
            Assert.AreEqual("AB", Open(career));
            Assert.AreEqual("ABC", Open(career, ("B", 1)));
            Assert.AreEqual("ABCD", Open(career, ("B", 1), ("C", 1)));
        }

        [Test]
        public void ATierIsFinishedWithAllItsSongs()
        {
            var career = Build(Tier("A", "tiers: 0", songs: 2), Tier("B", "tiers: 1"));
            Assert.AreEqual("A", Open(career, ("A", 5)));
            Assert.AreEqual("AB", Open(career, ("A", 1), ("A2", 1)));
        }

        [Test]
        public void OptionalTiersWithARuleCountButOtherBonusTiersDoNot()
        {
            var career = Build(Tier("A"), Tier("B", "tiers: 0", "bonus"), Tier("C", null, "bonus"), Tier("D", "tiers: 1"));
            Assert.AreEqual("ABC", Open(career));
            Assert.AreEqual("ABC", Open(career, ("C", 5)));
            Assert.AreEqual("ABCD", Open(career, ("B", 1)));
        }

        [Test]
        public void StarsOfTheWholeCareerCount()
        {
            var career = Build(Tier("A", "stars: 0", songs: 2), Tier("B", "stars: 4", songs: 2), Tier("C", "stars: 9"));
            Assert.AreEqual("A", Open(career, ("A", 3)));
            Assert.AreEqual("AB", Open(career, ("A", 4)));
            Assert.AreEqual("ABC", Open(career, ("A", 4), ("B", 5)));
        }

        [Test]
        public void FinishingEverythingBeforeItReplacesMissingStars()
        {
            var career = Build(Tier("A", "stars: 0"), Tier("B", "stars: 4"), Tier("C", "stars: 9", "bonus"));
            Assert.AreEqual("AB", Open(career, ("A", 1)));
        }

        [Test]
        public void OneTierCanOpenAnother()
        {
            var career = Build(Tier("A", "tiers: 0"), Tier("B", "tiers: 0"), Tier("C", "after: 'B'", "bonus"));
            Assert.AreEqual("AB", Open(career, ("A", 5)));
            Assert.AreEqual("ABC", Open(career, ("B", 1)));
        }

        [Test]
        public void ATierThatWasOpenStaysOpen()
        {
            var career = Build(Tier("A", "stars: 0"), Tier("B", "stars: 4"), Tier("C", "stars: 20"));
            var opened = Activator.CreateInstance(Progress);
            Set(opened, "TierId", GetMember(Tiers(career)[2], "Id"));
            Set(opened, "UnlockedAt", DateTime.Now);
            Assert.AreEqual("AC", Open(career, opened));
        }

        private static string Tier(string name, string opens = null, string kind = "main", int songs = 1)
        {
            var files = Enumerable.Range(1, songs).Select(i => $"{{ file: '{name}{(i == 1 ? "" : i.ToString())}' }}");
            return $"{{ name: '{name}', kind: '{kind}', {(opens == null ? "" : $"opens: {{ {opens} }}, ")}songs: [{string.Join(", ", files)}] }}";
        }

        private static object Build(params string[] tiers)
        {
            var folder = Path.Combine(Path.GetTempPath(), "Game");
            var entry = typeof(SongEntry).Assembly.GetTypes().First(type => type.IsSubclassOf(typeof(SongEntry)) && !type.IsAbstract);
            var songs = new Dictionary<string, SongEntry>();
            foreach (var name in "ABCD".SelectMany(tier => new[] { tier.ToString(), tier + "2" }))
                songs[Path.Combine(folder, name)] = (SongEntry) FormatterServices.GetUninitializedObject(entry);
            var data = JsonConvert.DeserializeObject($"{{ tiers: [{string.Join(", ", tiers)}] }}",
                Library.GetNestedType("CareerFile", BindingFlags.NonPublic));
            var career = Call(Library, "BuildCareer", Activator.CreateInstance(Find("YARG.BaseGames.BaseGame"), "Game", folder, null),
                data, songs);

            // The songs of the test have no contents to tell them apart by
            foreach (var tier in Tiers(career))
            {
                var tierSongs = ((IEnumerable) GetMember(tier, "Songs")).Cast<object>().ToList();
                for (int i = 0; i < tierSongs.Count; i++)
                    SetMember(tierSongs[i], "Id", SongId(GetMember(tier, "Name") + (i == 0 ? "" : (i + 1).ToString())));
            }
            return career;
        }

        /// <summary>The names of the open tiers, with these songs finished with these stars.</summary>
        private static string Open(object career, params (string Song, int Stars)[] finished) => Open(career, null, finished);

        private static string Open(object career, object progress, params (string Song, int Stars)[] finished)
        {
            var snapshot = Activator.CreateInstance(Snapshot);
            foreach (var (song, stars) in finished)
            {
                var completion = Activator.CreateInstance(Completion);
                Set(completion, "CareerSongId", SongId(song));
                Set(completion, "BandStars", stars);
                ((IList) GetMember(snapshot, "Completions")).Add(completion);
            }
            if (progress != null)
                ((IList) GetMember(snapshot, "TierProgress")).Add(progress);

            var results = ((IEnumerable) GetMember(Call(Evaluation, "Evaluate", career, snapshot), "Tiers")).Cast<object>();
            return string.Concat(Tiers(career).Zip(results, (tier, result) => (bool) GetMember(result, "Unlocked") ? GetMember(tier, "Name") : ""));
        }

        private static void Set(object target, string property, object value) => target.GetType().GetProperty(property)!.SetValue(target, value);

        private static List<object> Tiers(object career) => ((IEnumerable) GetMember(career, "Tiers")).Cast<object>().ToList();

        private static Guid SongId(string name) => new(name.PadRight(16).Select(letter => (byte) letter).ToArray());
    }
}
