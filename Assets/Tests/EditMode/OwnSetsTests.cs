using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using NUnit.Framework;
using YARG.Core.Song;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    /// <summary>A set of our own has no song folder: its career lists songs from the whole library.</summary>
    public class OwnSetsTests
    {
        private static readonly Type Library = Find("YARG.BaseGames.BaseGameLibrary");
        private static readonly Type Artwork = Find("YARG.BaseGames.SetArtwork");
        private static readonly Type Category = Find("YARG.BaseGames.SetCategory");
        private static readonly Type Container = Find("YARG.Song.SongContainer");
        private static readonly Type Context = Find("YARG.Career.CareerContext");
        private static readonly Type Achievements = Find("YARG.Achievements.AchievementContainer");

        private const string OFFICIAL_SONG = "1 Official/Rock Band/Rock Band 2/Pearl Jam - Alive.sng";
        private const string CHARTER_SONG = "4 People/Someone/Hole - Violet.sng";
        private const string BONUS_SONG = "5 Albums/Nirvana - MTV Unplugged (1994)/04 - Nirvana - Lake of Fire.sng";
        private const string OTHER_SONG = "1 Official/Rock Band/Rock Band 2/Rush - The Trees.sng";
        private const string MISSING_SONG = "3 AutoChart/Tad - Salt Lick (1990)/07 - Tad - Loser.sng";

        private static readonly string GrungeCareer = $@"{{ ""ownSet"": true, ""careerName"": ""Rock Hero: Grunge"", ""tiers"": [
            {{ ""name"": ""1"", ""kind"": ""main"", ""venues"": [""GH1_Basement""], ""songs"": [
                {{ ""file"": ""{OFFICIAL_SONG}"" }}, {{ ""file"": ""{MISSING_SONG}"" }}, {{ ""file"": ""{CHARTER_SONG}"", ""characters"": [""WT_billy""] }} ] }},
            {{ ""name"": ""Extra"", ""kind"": ""bonus"", ""songs"": [{{ ""file"": ""{BONUS_SONG}"" }}] }} ] }}";

        private string _root;
        private TemporarySettings _settings;
        private object _previousSongs;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RockHeroOwnSets-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_root, "Songs", "1 Official", "Rock Band", "Rock Band 2"));
            Write("Rock Hero Grunge/career.json", GrungeCareer);
            Write("Rock Band 2/career.json", $@"{{ ""tiers"": [{{ ""name"": ""1"", ""kind"": ""main"", ""songs"": [
                {{ ""file"": ""{Path.GetFileName(OTHER_SONG)}"" }}] }}] }}");
            // An official game that isn't installed
            Write("Guitar Hero 2/career.json", @"{ ""careerName"": ""Guitar Hero 2"", ""tiers"": [] }");

            _settings = new TemporarySettings();
            ((List<string>) GetMember(_settings.Current, "SongFolders")).Add(Path.Combine(_root, "Songs"));
            _previousSongs = GetMember(Container, "_songs");
            SetMember(Container, "_songs", new[] { OFFICIAL_SONG, CHARTER_SONG, BONUS_SONG, OTHER_SONG }.Select(CreateSong).ToArray());
            SetMember(Library, "_state", null);
            Call(Library, "RebuildCareers");
        }

        [TearDown]
        public void TearDown()
        {
            // Without folders this takes the careers away again
            Directory.Delete(_root, true);
            Call(Library, "RebuildCareers");
            SetMember(Library, "_state", null);
            SetMember(Container, "_songs", _previousSongs);
            _settings.Dispose();
        }

        [Test]
        public void OnlyMarkedFoldersAreSets()
        {
            Assert.AreEqual(new[] { "Rock Hero Grunge" }, GetSets("RockHero").Select(set => GetMember(set, "Name")));
            Assert.IsEmpty(GetSets("GuitarHero"));
        }

        [Test]
        public void SetIsShownWithTheNameOfItsCareer()
        {
            Assert.AreEqual("Rock Hero: Grunge", GetMember(Grunge, "DisplayName"));
        }

        [Test]
        public void SetHasTheSongsOfItsCareerFromTheWholeLibrary()
        {
            Select(Grunge);

            CollectionAssert.AreEquivalent(new[] { OFFICIAL_SONG, CHARTER_SONG, BONUS_SONG }, SongsInScope());
            Assert.AreEqual(3, GetMember(Call(Library, "GetStats", Grunge), "Songs"));
        }

        [Test]
        public void AllRockHeroSetsTogetherHaveTheSongsOfEach()
        {
            Write("Rock Hero Other/career.json", $@"{{ ""ownSet"": true, ""tiers"": [{{ ""songs"": [
                {{ ""file"": ""{OFFICIAL_SONG}"" }}, {{ ""file"": ""{OTHER_SONG}"" }}] }}] }}");
            Call(Library, "RebuildCareers");
            Select(Call(Library, "GetGroup", Enum.Parse(Category, "RockHero")));

            CollectionAssert.AreEquivalent(new[] { OFFICIAL_SONG, CHARTER_SONG, BONUS_SONG, OTHER_SONG }, SongsInScope());
            Assert.AreEqual(2, CareersInScope().Count);
        }

        [Test]
        public void SongsStillBelongToTheirOwnGame()
        {
            var songs = (SongEntry[]) GetMember(Container, "_songs");
            Assert.AreEqual("Rock Band 2", GetMember(Call(Library, "GetGame", songs[0]), "Name"));
            Assert.IsNull(Call(Library, "GetGame", songs[1]));
            Assert.AreEqual(2, GetMember(Call(Library, "GetStats", GetSets("RockBand").Single()), "Songs"));
        }

        [Test]
        public void CareerHasItsSongsAndVenues()
        {
            Select(Grunge);
            var career = CareersInScope().Single();
            var tiers = ((IEnumerable) GetMember(career, "Tiers")).Cast<object>().ToList();

            Assert.AreEqual("Rock Hero: Grunge", GetMember(career, "Name"));
            Assert.AreEqual(new[] { 2, 1 }, tiers.Select(tier => ((Array) GetMember(tier, "Songs")).Length));
            Assert.AreEqual(new[] { "07 - Tad - Loser" }, Call(Library, "GetMissingSongs", GetMember(career, "Id")));

            var context = Activator.CreateInstance(Context);
            SetMember(context, "CareerId", GetMember(career, "Id"));
            SetMember(context, "TierId", GetMember(tiers[0], "Id"));
            Assert.AreEqual(new[] { "GH1_Basement" }, Call(Library, "GetTierVenues", context));
            Assert.IsEmpty((((string[], string[])) Call(Library, "GetAssets", context)).Item1);
        }

        [Test]
        public void SongHasItsCharactersOnlyInTheSet()
        {
            var songs = (SongEntry[]) GetMember(Container, "_songs");
            Select(Grunge);
            var career = Activator.CreateInstance(Context);
            SetMember(career, "CareerId", GetMember(CareersInScope().Single(), "Id"));
            Assert.AreEqual(new[] { "WT_billy" }, Call(Library, "GetSongCharacters", songs[1], null));
            Assert.IsEmpty((IEnumerable) Call(Library, "GetSongCharacters", songs[0], null));
            Select(Call(Library, "GetGroup", Enum.Parse(Category, "RockHero")));
            Assert.AreEqual(new[] { "WT_billy" }, Call(Library, "GetSongCharacters", songs[1], null));

            Select(GetSets("RockBand").Single());
            Assert.IsEmpty((IEnumerable) Call(Library, "GetSongCharacters", songs[1], null));
            Assert.AreEqual(new[] { "WT_billy" }, Call(Library, "GetSongCharacters", songs[1], career));
        }

        [Test]
        public void IconIsNotThatOfOneOfItsSongs()
        {
            Assert.IsNull(GetMember(Call(Library, "GetStats", Grunge), "Source"));
            Select(Grunge);
            Assert.IsNull(GetMember(CareersInScope().Single(), "Source"));
            Assert.AreEqual("rb2", GetMember(Call(Library, "GetStats", GetSets("RockBand").Single()), "Source"));
        }

        [Test]
        public void OtherSetsDoNotListTheCareer()
        {
            Select(GetSets("RockBand").Single());
            Assert.AreEqual(new[] { "Rock Band 2" }, CareersInScope().Select(career => GetMember(career, "Name")));

            Select(GetMember(Library, "CustomContentSet"));
            Assert.IsEmpty(CareersInScope());
        }

        [Test]
        public void SetHasItsOwnPicturesAndHighlightsAndNoLimitOnVenues()
        {
            foreach (var file in new[] { "background.jpg", "menu.jpg", "pause.png", "results.jpg", "loading/01.jpg", "career/01.jpg" })
                Write("Rock Hero Grunge/" + file);
            Write("Rock Hero Grunge/highlights.txt", "Hole|Violet");
            Select(Grunge);

            foreach (var (picture, file) in new[]
            {
                ("GetMenuPicture", "menu.jpg"), ("GetPausePicture", "pause.png"), ("GetResultsPicture", "results.jpg"),
                ("GetLoadingPicture", "01.jpg"),
            })
            {
                Assert.AreEqual(file, Path.GetFileName((string) Call(Artwork, picture)));
            }
            Assert.AreEqual("01.jpg", Path.GetFileName((string) Call(Artwork, "GetCareerPicture", CareersInScope().Single(), 1)));
            Assert.AreEqual(At("Rock Hero Grunge/background.jpg"), Call(Library, "GetBackground", Grunge));
            Assert.AreEqual(new[] { ("Hole", "Violet") }, Call(Library, "GetHighlights", Grunge));
            Assert.IsEmpty((((string[], string[])) Call(Library, "GetAssets", new object[] { null })).Item1);
        }

        [Test]
        public void UnreadableCareerDoesNotHideTheOtherSets()
        {
            Write("Broken/career.json", "{ \"ownSet\": true, ");
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            Call(Library, "RebuildCareers");

            Assert.AreEqual(1, GetSets("RockHero").Count);
        }

        [Test]
        public void AchievementsDoNotTakeTheCareerForACustomPack()
        {
            var careers = ((IEnumerable) Call(Achievements, "GetCareers")).Cast<object>()
                .ToDictionary(career => (string) GetMember(career, "Name"), career => (string) GetMember(career, "Type"));

            Assert.AreEqual("Rock Hero", careers["Rock Hero Grunge"]);
            Assert.AreEqual("Rock Band", careers["Rock Band 2"]);
        }

        [Test]
        public void OtherOfficialGameHasItsOwnListAndCareer()
        {
            const string song = "1 Official/Other/Band Hero/Culture Club - Do You Really Want to Hurt Me.sng";
            Directory.CreateDirectory(Path.Combine(_root, "Songs", "1 Official", "Other", "Band Hero"));
            Write("Band Hero/career.json", $@"{{ ""tiers"": [{{ ""name"": ""1"", ""kind"": ""main"", ""songs"": [
                {{ ""file"": ""{Path.GetFileName(song)}"" }}] }}] }}");
            SetMember(Container, "_songs", ((SongEntry[]) GetMember(Container, "_songs")).Append(CreateSong(song)).ToArray());
            Call(Library, "RebuildCareers");

            Assert.AreEqual(new[] { "Band Hero" }, GetSets("Other").Select(set => GetMember(set, "Name")));
            Assert.IsEmpty(GetSets("GuitarHero"));
            Select(Call(Library, "GetGroup", Enum.Parse(Category, "Other")));
            Assert.AreEqual(new[] { song }, SongsInScope());
            Assert.AreEqual(new[] { "Band Hero" }, CareersInScope().Select(career => GetMember(career, "Name")));
            Select(GetMember(Library, "CustomContentSet"));
            Assert.IsEmpty(SongsInScope());

            var type = ((IEnumerable) Call(Achievements, "GetCareers")).Cast<object>()
                .Where(career => (string) GetMember(career, "Name") == "Band Hero").Select(career => GetMember(career, "Type"));
            Assert.AreEqual(new[] { "Other" }, type);
        }

        [Test]
        public void AlbumsHoldsTheAlbumsAndTheAutochartedSongs()
        {
            foreach (var folder in new[] { "3 AutoChart", "5 Albums" })
                Directory.CreateDirectory(Path.Combine(_root, "Songs", folder));
            SetMember(Container, "_songs", ((SongEntry[]) GetMember(Container, "_songs")).Append(CreateSong(MISSING_SONG)).ToArray());
            Call(Library, "RebuildCareers");
            var sets = ((IEnumerable) GetMember(Library, "OtherCustomSets")).Cast<object>().ToList();

            Assert.AreEqual(new[] { "autochart", "albums" }, sets.Select(set => GetMember(set, "Id")));
            Assert.AreEqual(new[] { 1, 2 }, sets.Select(set => GetMember(Call(Library, "GetStats", set), "Songs")));
            Select(sets[1]);
            CollectionAssert.AreEquivalent(new[] { BONUS_SONG, MISSING_SONG }, SongsInScope());
            Select(sets[0]);
            Assert.AreEqual(new[] { MISSING_SONG }, SongsInScope());
        }

        private static object Grunge => GetSets("RockHero").Single();

        private static List<object> GetSets(string category) =>
            ((IEnumerable) Call(Library, "GetSets", Enum.Parse(Category, category))).Cast<object>().ToList();

        private static List<object> CareersInScope() =>
            ((IEnumerable) GetMember(Find("YARG.Career.CareerPreset"), "Defaults")).Cast<object>()
                .Where(career => Call(Library, "GetCareerSet", career) != null && (bool) Call(Library, "IsCareerInScope", career)).ToList();

        /// <returns>The paths in Songs of the songs that the selected set shows.</returns>
        private IEnumerable<string> SongsInScope() => ((SongEntry[]) GetMember(Container, "_songs"))
            .Where((Func<SongEntry, bool>) GetMember(Library, "ScopePredicate"))
            .Select(song => Path.GetRelativePath(Path.Combine(_root, "Songs"), song.ActualLocation).Replace('\\', '/'));

        // Not through Select, which saves the selection
        private static void Select(object set) => SetMember(GetMember(Library, "_state"), "Selected", GetMember(set, "Id"));

        private SongEntry CreateSong(string path)
        {
            var song = FormatterServices.GetUninitializedObject(typeof(SongEntry).Assembly.GetType("YARG.Core.Song.SngEntry"));
            GC.SuppressFinalize(song);
            SetMember(song, "_location", Path.GetFullPath(Path.Combine(_root, "Songs", path)));
            SetMember(song, "_hash", HashWrapper.Hash(System.Text.Encoding.UTF8.GetBytes(path)));
            SetMember(song, "_source", new SortString("rb2"));
            return (SongEntry) song;
        }

        private string At(string path) => Path.Combine(_root, "Data", "sets", path.Replace('/', Path.DirectorySeparatorChar));

        private void Write(string path, string text = "")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(path)));
            File.WriteAllText(At(path), text);
        }
    }
}
