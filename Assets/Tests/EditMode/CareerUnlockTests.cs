using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using NUnit.Framework;
using YARG.Core;
using YARG.Core.Song;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    /// <summary>What opens the tiers of a career, by the "opens" of its career.json.</summary>
    public class CareerUnlockTests
    {
        private static readonly Type Library = Find("YARG.BaseGames.BaseGameLibrary");
        private static readonly Type Evaluation = Find("YARG.Career.CareerEvaluation");
        private static readonly Type Story = Find("YARG.Career.CareerStory");
        private static readonly Type Snapshot = Find("YARG.Career.CareerProgressSnapshot");
        private static readonly Type Completion = Find("YARG.Scores.CareerSongCompletions");
        private static readonly Type Score = Find("YARG.Scores.PlayerScoreRecord");
        private static readonly Type Progress = Find("YARG.Scores.CareerTierProgress");

        private TemporarySettings _settings;
        /// <summary>The version the career was started with; 0 if it wasn't yet.</summary>
        private static int _careerVersion;

        [SetUp]
        public void SetUp()
        {
            _settings = new TemporarySettings();
            _careerVersion = 0;
        }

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

        [Test]
        public void AnEncoreOpensAfterTheSongsBeforeIt()
        {
            var career = Build(SongTier("A", "", "", "encore: true, opens: { songs: 2 }"));
            Assert.AreEqual("A A2", OpenSongs(career, false, ("A", 5)));
            Assert.AreEqual("A A2 A3", OpenSongs(career, false, ("A", 1), ("A2", 1)));
        }

        [Test]
        public void AFinishedSongIsNeverLocked()
        {
            var career = Build(SongTier("A", "", "", "encore: true, opens: { songs: 2 }"));
            Assert.AreEqual("A A2 A3", OpenSongs(career, false, ("A3", 1)));
        }

        [Test]
        public void SongsOpenAtStarsInTheirTierOrTheCareer()
        {
            var career = Build(SongTier("A", "", "", "opens: { stars: 4 }"), SongTier("B", "", "", "opens: { careerStars: 8 }"));
            Assert.AreEqual("A A2 B B2", OpenSongs(career, false, ("A", 3)));
            Assert.AreEqual("A A2 A3 B B2", OpenSongs(career, false, ("A", 4)));
            Assert.AreEqual("A A2 A3 B B2 B3", OpenSongs(career, false, ("A", 4), ("B", 4)));
        }

        [Test]
        public void TooFewStarsNeverLeaveNothingToPlay()
        {
            var career = Build(SongTier("A", "", "opens: { stars: 4 }", "opens: { stars: 9 }"));
            Assert.AreEqual("A A2", OpenSongs(career, false, ("A", 1)));
            Assert.AreEqual("A A2 A3", OpenSongs(career, false, ("A", 1), ("A2", 1)));
        }

        [Test]
        public void OneSongCanBeSkippedOnAnEasyDifficulty()
        {
            var tiers = new[] { SongTier("A", "", "", "encore: true, opens: { songs: 2 }"), Tier("B") };
            Assert.AreEqual("A A2 A3 B", OpenSongs(BuildWithSkip("Easy", tiers), true, ("A", 1)));
            Assert.AreEqual("A", Open(BuildWithSkip("Easy", tiers), true, ("A", 1)));
            Assert.AreEqual("AB", Open(BuildWithSkip("Easy", tiers), true, ("A", 1), ("A3", 1)));
            Assert.AreEqual("A", Open(BuildWithSkip("Easy", tiers), false, ("A", 1), ("A3", 1)));
            Assert.AreEqual("A", Open(Build(tiers), true, ("A", 1), ("A3", 1)));
        }

        [Test]
        public void TheEncoreAndBossCannotBeSkipped()
        {
            var career = BuildWithSkip("Medium", SongTier("A", "", "boss: true, opens: { songs: 1 }", "encore: true, opens: { songs: 2 }"), Tier("B"));
            Assert.AreEqual("A A2 B", OpenSongs(career, true, ("A", 1)));
            Assert.AreEqual("A", Open(career, true, ("A", 1), ("A2", 1)));
        }

        [Test]
        public void ACareerPaysForTheBestResultOfEachSong()
        {
            const string cash = "cash: { start: 50, stars: { Expert: [150, 200, 250] }, tiers: [100, 300] }";
            var career = BuildCareer(cash, SongTier("A", "", ""), Tier("B"));
            Assert.AreEqual(50, GetCash(career, false));
            Assert.AreEqual(300, GetCash(career, false, ("A", 1), ("A", 5)));
            Assert.AreEqual(50 + 250 + 150 + 100, GetCash(career, false, ("A", 5), ("A2", 2)));
            Assert.AreEqual(50, GetCash(career, true, ("A", 5), ("A2", 5)));
            Assert.IsNull(GetCash(Build(Tier("A")), false, ("A", 5)));
        }

        [Test]
        public void ACompletedCareerHasTheLowestDifficultyOfItsSongs()
        {
            var career = Build(Tier("A", songs: 2), Tier("B", kind: "bonus"));
            Assert.IsNull(CompletedOn(career, ("A", 5, Difficulty.Expert)));
            Assert.AreEqual(Difficulty.Medium, CompletedOn(career, ("A", 5, Difficulty.Expert), ("A2", 3, Difficulty.Medium)));
            // The hardest play of a song counts, also with fewer stars, and bonus tiers don't
            Assert.AreEqual(Difficulty.Hard, CompletedOn(career, ("A", 5, Difficulty.Expert), ("A2", 5, Difficulty.Medium),
                ("A2", 3, Difficulty.Hard), ("B", 5, Difficulty.Easy)));
            Assert.IsNull(CompletedOn(career, ("A", 5, Difficulty.Expert), ("A2", 3, null)), "A song without a score");
        }

        [Test]
        public void ASongShowsTheScoreItsCareerStarsWereGotWith()
        {
            var career = Build(Tier("A", songs: 2));
            var snapshot = Activator.CreateInstance(Snapshot);
            foreach (var (play, stars, points) in new[] { (1, 3, 900), (2, 5, 700), (3, 5, 800) })
            {
                var completion = Activator.CreateInstance(Completion);
                Set(completion, "CareerSongId", SongId("A"));
                Set(completion, "GameRecordId", play);
                Set(completion, "BandStars", stars);
                Set(completion, "BandScore", points);
                ((IList) GetMember(snapshot, "Completions")).Add(completion);
                var score = Activator.CreateInstance(Score);
                Set(score, "GameRecordId", play);
                Set(score, "Score", points);
                ((IList) GetMember(snapshot, "Scores")).Add(score);
            }

            var tier = ((IEnumerable) GetMember(Call(Evaluation, "Evaluate", career, snapshot), "Tiers")).Cast<object>().Single();
            var songs = ((IEnumerable) GetMember(tier, "Songs")).Cast<object>().ToList();
            Assert.AreEqual(800, GetShownScore(songs[0]));
            Assert.IsNull(GetShownScore(songs[1]), "Not played in the career");
        }

        /// <summary>The score in the row of a song on the career page; null if it has none.</summary>
        private static object GetShownScore(object result)
        {
            var row = FormatterServices.GetUninitializedObject(Find("YARG.Menu.Career.CareerSongViewType"));
            SetMember(row, "_result", result);
            // What the music library has for the song
            var libraryBest = Activator.CreateInstance(Score);
            Set(libraryBest, "Score", 999);
            SetMember(row, "_playerScoreRecord", libraryBest);
            SetMember(row, "_fetchedScoreContext", Call(Find("YARG.Menu.MusicLibrary.ScoreContext"), "Capture"));
            SetMember(row, "_fetchedScores", true);
            var info = Call(row, "GetScoreInfo");
            return info == null ? null : GetMember(info, "Score");
        }

        private static object CompletedOn(object career, params (string Song, int Stars, Difficulty? Difficulty)[] plays)
        {
            var snapshot = Activator.CreateInstance(Snapshot);
            for (int i = 0; i < plays.Length; i++)
            {
                var completion = Activator.CreateInstance(Completion);
                Set(completion, "CareerSongId", SongId(plays[i].Song));
                Set(completion, "BandStars", plays[i].Stars);
                Set(completion, "GameRecordId", i + 1);
                ((IList) GetMember(snapshot, "Completions")).Add(completion);
                if (plays[i].Difficulty is not { } difficulty)
                    continue;

                var score = Activator.CreateInstance(Score);
                Set(score, "GameRecordId", i + 1);
                Set(score, "Difficulty", difficulty);
                ((IList) GetMember(snapshot, "Scores")).Add(score);
            }

            return GetMember(Call(Evaluation, "Evaluate", career, snapshot), "CompletedOn");
        }

        [Test]
        public void ATierWithAPriceOpensWhenItIsBought()
        {
            var career = BuildCareer("cash: { stars: { Expert: [100, 200, 300] } }",
                Tier("A", "tiers: 0"), "{ name: 'B', price: 80, kind: 'bonus', opens: { tiers: 1 }, songs: [{ file: 'B' }] }");
            var tier = Tiers(career)[1];
            Assert.IsNull(GetMember(Evaluate(career, null, false, Array.Empty<(string, int)>()).Last(), "Price"));
            Assert.AreEqual("A", Open(career, ("A", 3)));
            Assert.AreEqual(80, GetMember(Evaluate(career, null, false, new[] { ("A", 3) }).Last(), "Price"));

            var bought = Unlocked((Guid) Call(Evaluation, "GetPurchaseId", GetMember(tier, "Id")));
            Assert.AreEqual("AB", Open(career, bought, ("A", 3)));
            Assert.AreEqual(20, GetCash(career, bought, false, ("A", 3)));

            // Open from before it had a price
            Assert.AreEqual("AB", Open(career, Unlocked((Guid) GetMember(tier, "Id")), ("A", 3)));
            Assert.AreEqual(100, GetCash(career, Unlocked((Guid) GetMember(tier, "Id")), false, ("A", 3)));
        }

        [Test]
        public void SongsWithAPriceAreFreeInAnOlderSave()
        {
            var career = BuildCareer("cash: { start: 90 }", SongTier("A", "", "price: 50"));
            Assert.AreEqual("A", OpenSongs(career, false, ("A", 3)));
            Assert.AreEqual("A A2", OpenSongs(career, false, ("A2", 3)));

            var bought = Unlocked((Guid) Call(Evaluation, "GetPurchaseId", SongId("A2")));
            Assert.AreEqual(40, GetCash(career, bought, false));

            _careerVersion = 1;
            Assert.AreEqual("A A2", OpenSongs(career, false, ("A", 3)));
            _careerVersion = 2;
            Assert.AreEqual("A", OpenSongs(career, false, ("A", 3)));
        }

        [Test]
        public void ACareerWithoutTextsHasNoStory()
        {
            var career = Build(Tier("A"), Tier("B"));
            Assert.AreEqual("", Next(career, ""));
            Assert.AreEqual("", Closings(career, Array.Empty<(string, int)>(), ("A", 1), ("B", 1)));
            Assert.AreEqual("", Cards(career, 1, ("A", 1), ("B", 1)));
        }

        [Test]
        public void TheStoryOfTheFirstTierComesAfterTheOpening()
        {
            var career = BuildStory("", StoryTier("A"), StoryTier("B"));
            Assert.AreEqual("A", Next(career, ""));
            Assert.AreEqual("opening, A starts", Cards(career, 0));
            Assert.AreEqual("", Next(career, "A"), "It is told once");
        }

        [Test]
        public void TheStoryOfATierWaitsUntilTheOneBeforeItIsFinished()
        {
            var career = BuildStory("unlockPercent: 50", StoryTier("A", songs: 2), StoryTier("B", songs: 2), StoryTier("C"));
            Assert.AreEqual("AB", Open(career, ("A", 1)));
            Assert.AreEqual("", Next(career, "A", ("A", 1)));
            Assert.AreEqual("B", Next(career, "A", ("A", 1), ("A2", 1)));
            Assert.AreEqual("", Next(career, "AB", ("A", 1), ("A2", 1), ("B", 1)));
        }

        [Test]
        public void SomeoneWithProgressOnlyGetsWhatIsNext()
        {
            var career = BuildStory("", StoryTier("A"), StoryTier("B"), StoryTier("C", songs: 2), StoryTier("D", "bonus"));
            Assert.AreEqual("C", Next(career, "", ("A", 1), ("B", 1)));
            Assert.AreEqual("", Next(career, "", ("A", 1), ("B", 1), ("C", 1)));
        }

        [Test]
        public void ABonusTierTellsItsStoryWhenItOpens()
        {
            var career = BuildStory("", StoryTier("A", songs: 2), StoryTier("B", "bonus", "after: 'A'"));
            Assert.AreEqual("", Next(career, "A", ("A", 1), ("A2", 1)));
            Assert.AreEqual("B", NextAfterOpening(career, "A", "B", ("A", 1), ("A2", 1)));
        }

        [Test]
        public void TheClosingLineComesWhenATierIsFinishedAndTheEndingAfterTheLastMainTier()
        {
            var career = BuildStory("", StoryTier("A"), StoryTier("B", songs: 2), StoryTier("C", "bonus"));
            Assert.AreEqual("A ends", Closings(career, Array.Empty<(string, int)>(), ("A", 1)));
            Assert.AreEqual("", Closings(career, new[] { ("A", 1) }, ("A", 5)));
            Assert.AreEqual("", Closings(career, new[] { ("A", 1) }, ("A", 1), ("B", 1)));
            Assert.AreEqual("B ends, ending", Closings(career, new[] { ("A", 1), ("B", 1) }, ("A", 1), ("B", 1), ("B2", 1)));
            Assert.AreEqual("C ends", Closings(career, new[] { ("A", 1), ("B", 1), ("B2", 1) }, ("A", 1), ("B", 1), ("B2", 1), ("C", 1)));
        }

        [Test]
        public void OnlyWhatHappenedCanBeReadAgain()
        {
            var career = BuildStory("", StoryTier("A"), StoryTier("B"), StoryTier("C"));
            Assert.AreEqual("", Cards(career, 1));
            Assert.AreEqual("opening, A starts, A ends", Cards(career, 0, ("A", 1)));
            Assert.AreEqual("B starts", Cards(career, 1, ("A", 1)));
            Assert.AreEqual("C starts, C ends, ending", Cards(career, 2, ("A", 1), ("B", 1), ("C", 1)));
        }

        private static object BuildStory(string fields, params string[] tiers) =>
            BuildCareer($"story: 'opening', ending: 'ending'{(fields == "" ? "" : ", " + fields)}", tiers);

        private static string StoryTier(string name, string kind = "main", string opens = null, int songs = 1) =>
            $"{{ story: '{name} starts', closing: '{name} ends', {Tier(name, opens, kind, songs)[1..]}";

        /// <summary>The tiers whose story is told by itself.</summary>
        /// <param name="seen">The tiers whose story was told before.</param>
        private static string Next(object career, string seen, params (string Song, int Stars)[] finished) =>
            NextAfterOpening(career, seen, "", finished);

        private static string NextAfterOpening(object career, string seen, string opened, params (string Song, int Stars)[] finished) =>
            string.Concat(((IEnumerable<int>) Call(Story, "GetNext", career, GetEvaluation(career, null, false, finished),
                    TierIds(career, seen), TierIds(career, opened)))
                .Select(index => GetMember(Tiers(career)[index], "Name")));

        private static List<Guid> TierIds(object career, string names) =>
            Tiers(career).Where(tier => names.Contains((string) GetMember(tier, "Name"))).Select(tier => (Guid) GetMember(tier, "Id")).ToList();

        private static string Closings(object career, (string Song, int Stars)[] before, params (string Song, int Stars)[] now) =>
            Texts(Call(Story, "GetClosings", career, GetEvaluation(career, null, false, before), GetEvaluation(career, null, false, now)));

        private static string Cards(object career, int tier, params (string Song, int Stars)[] finished) =>
            Texts(Call(Story, "GetCards", career, GetEvaluation(career, null, false, finished), tier));

        private static string Texts(object cards) =>
            string.Join(", ", ((IEnumerable) cards).Cast<object>().Select(card => GetMember(card, "Text")));

        private static object GetCash(object career, bool onEasy, params (string Song, int Stars)[] finished) =>
            GetCash(career, null, onEasy, finished);

        private static object GetCash(object career, object progress, bool onEasy, params (string Song, int Stars)[] finished) =>
            GetMember(GetEvaluation(career, progress, onEasy, finished), "Cash");

        private static object Unlocked(Guid tierId)
        {
            var row = Activator.CreateInstance(Progress);
            Set(row, "TierId", tierId);
            Set(row, "UnlockedAt", DateTime.Now);
            return row;
        }

        /// <summary>A tier with a song for each of these, called like the tier with a number from the second on.</summary>
        private static string SongTier(string name, params string[] songs) =>
            $"{{ name: '{name}', kind: 'main', songs: [{string.Join(", ", songs.Select((song, i) => $"{{ file: '{name}{(i == 0 ? "" : (i + 1).ToString())}', {song} }}"))}] }}";

        private static string Tier(string name, string opens = null, string kind = "main", int songs = 1)
        {
            var files = Enumerable.Range(1, songs).Select(i => $"{{ file: '{name}{(i == 1 ? "" : i.ToString())}' }}");
            return $"{{ name: '{name}', kind: '{kind}', {(opens == null ? "" : $"opens: {{ {opens} }}, ")}songs: [{string.Join(", ", files)}] }}";
        }

        private static object Build(params string[] tiers) => BuildCareer("", tiers);

        private static object BuildWithSkip(string skipSongOn, params string[] tiers) =>
            BuildCareer($"skipSongOn: '{skipSongOn}'", tiers);

        /// <param name="fields">What the career file has besides its tiers.</param>
        private static object BuildCareer(string fields, params string[] tiers)
        {
            var folder = Path.Combine(Path.GetTempPath(), "Game");
            var entry = typeof(SongEntry).Assembly.GetTypes().First(type => type.IsSubclassOf(typeof(SongEntry)) && !type.IsAbstract);
            var songs = new Dictionary<string, SongEntry>();
            foreach (var name in "ABCD".SelectMany(tier => new[] { tier.ToString(), tier + "2", tier + "3" }))
                songs[Path.Combine(folder, name)] = (SongEntry) FormatterServices.GetUninitializedObject(entry);
            var data = JsonConvert.DeserializeObject($"{{ {(fields == "" ? "" : fields + ", ")}tiers: [{string.Join(", ", tiers)}] }}",
                Library.GetNestedType("CareerFile", BindingFlags.NonPublic));
            var career = Call(Library, "BuildCareer", Activator.CreateInstance(Find("YARG.BaseGames.BaseGame"), "Game", folder, null),
                data, songs, "");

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
        private static string Open(object career, params (string Song, int Stars)[] finished) => Open(career, null, false, finished);

        private static string Open(object career, object progress, params (string Song, int Stars)[] finished) =>
            Open(career, progress, false, finished);

        private static string Open(object career, bool onEasy, params (string Song, int Stars)[] finished) =>
            Open(career, null, onEasy, finished);

        private static string Open(object career, object progress, bool onEasy, (string Song, int Stars)[] finished) =>
            string.Concat(Tiers(career).Zip(Evaluate(career, progress, onEasy, finished),
                (tier, result) => (bool) GetMember(result, "Unlocked") ? GetMember(tier, "Name") : ""));

        /// <summary>The songs that can be played, also those of tiers that aren't open.</summary>
        private static string OpenSongs(object career, bool onEasy, params (string Song, int Stars)[] finished) =>
            string.Join(" ", Tiers(career).Zip(Evaluate(career, null, onEasy, finished), (tier, result) =>
                    ((IEnumerable) GetMember(result, "Songs")).Cast<object>().Select((song, i) => (bool) GetMember(song, "Open")
                        ? GetMember(tier, "Name") + (i == 0 ? "" : (i + 1).ToString()) : null))
                .SelectMany(names => names).Where(name => name != null));

        /// <returns>The results of the tiers.</returns>
        private static IEnumerable<object> Evaluate(object career, object progress, bool onEasy, (string Song, int Stars)[] finished) =>
            ((IEnumerable) GetMember(GetEvaluation(career, progress, onEasy, finished), "Tiers")).Cast<object>();

        private static object GetEvaluation(object career, object progress, bool onEasy, (string Song, int Stars)[] finished)
        {
            var snapshot = Activator.CreateInstance(Snapshot);
            SetMember(snapshot, "CareerVersion", _careerVersion);
            foreach (var (song, stars) in finished)
            {
                var completion = Activator.CreateInstance(Completion);
                Set(completion, "CareerSongId", SongId(song));
                Set(completion, "BandStars", stars);
                Set(completion, "GameRecordId", 1);
                ((IList) GetMember(snapshot, "Completions")).Add(completion);
            }
            var score = Activator.CreateInstance(Score);
            Set(score, "GameRecordId", 1);
            Set(score, "Difficulty", onEasy ? Difficulty.Easy : Difficulty.Expert);
            ((IList) GetMember(snapshot, "Scores")).Add(score);
            if (progress != null)
                ((IList) GetMember(snapshot, "TierProgress")).Add(progress);

            return Call(Evaluation, "Evaluate", career, snapshot);
        }

        private static void Set(object target, string property, object value) => target.GetType().GetProperty(property)!.SetValue(target, value);

        private static List<object> Tiers(object career) => ((IEnumerable) GetMember(career, "Tiers")).Cast<object>().ToList();

        private static Guid SongId(string name) => new(name.PadRight(16).Select(letter => (byte) letter).ToArray());
    }
}
