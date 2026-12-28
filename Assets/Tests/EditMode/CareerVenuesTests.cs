using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using NUnit.Framework;
using YARG.Core.Song;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    /// <summary>The tiers of a career play in the venues that its career.json lists.</summary>
    public class CareerVenuesTests
    {
        private static readonly Type Library = Find("YARG.BaseGames.BaseGameLibrary");
        private static readonly Type Background = Find("YARG.Gameplay.BackgroundManager");
        private static readonly Type Context = Find("YARG.Career.CareerContext");
        private static readonly Type Game = Find("YARG.BaseGames.BaseGame");
        private static readonly Type Venues = Find("YARG.Tour.TourVenues");

        private string _root;
        private TemporarySettings _settings;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RockHeroVenues-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_root, "Songs"));
            Directory.CreateDirectory(Path.Combine(_root, "Content", "venues"));
            foreach (var venue in new[] { "GH3_Dive_Band", "GH3_Party_Band", "GH3_Hell_Band", "LRB_UFO_Band" })
                File.WriteAllText(VenuePath(venue), "");
            _settings = new TemporarySettings();
            ((List<string>) GetMember(_settings.Current, "SongFolders")).Add(Path.Combine(_root, "Songs"));
            SetMember(Background, "_mostRecentGlobal", null);
        }

        [TearDown]
        public void TearDown()
        {
            _settings.Dispose();
            ((IDictionary) GetMember(Library, "_tierVenues")).Clear();
            SetMember(Background, "_mostRecentGlobal", null);
            Directory.Delete(_root, true);
        }

        [Test]
        public void TiersHaveTheVenuesFromTheFile()
        {
            var tiers = BuildTiers(@"{ ""tiers"": [
                { ""name"": ""1"", ""kind"": ""main"", ""venues"": [""GH3_Party"", ""GH3_Dive""], ""songs"": [{ ""file"": ""a.sng"" }] },
                { ""name"": ""2"", ""kind"": ""main"", ""songs"": [{ ""file"": ""a.sng"" }] } ] }");

            CollectionAssert.AreEqual(new[] { "GH3_Party", "GH3_Dive" }, GetTierVenues(tiers[0]));
            Assert.IsEmpty(GetTierVenues(tiers[1]));
        }

        [Test]
        public void NoCareerHasNoTierVenues()
        {
            Assert.IsEmpty((IEnumerable<string>) Call(Library, "GetTierVenues", new object[] { null }));
        }

        [Test]
        public void VenuesAreFoundByShortNameAndMissingOnesLeftOut()
        {
            CollectionAssert.AreEquivalent(new[] { VenuePath("GH3_Party_Band"), VenuePath("GH3_Dive_Band") },
                Files(Candidates("GH3_Party", "GHWT_Tool", "GH3_Dive")));
            Assert.IsEmpty(Candidates("GHWT_Tool"));
            Assert.IsEmpty(Candidates());
        }

        [Test]
        public void TheLastVenueIsLeftOutWhenThereIsAChoice()
        {
            var venues = Candidates("GH3_Party", "GH3_Dive");
            SetMember(Background, "_mostRecentGlobal", GetMember(venues[0], "CacheKey"));
            var other = Files(venues).Last();

            Call(Background, "RemoveMostRecent", venues);

            CollectionAssert.AreEqual(new[] { other }, Files(venues));
        }

        [Test]
        public void TheOnlyVenueStaysWhenItWasTheLast()
        {
            var venues = Candidates("GH3_Party");
            SetMember(Background, "_mostRecentGlobal", GetMember(venues[0], "CacheKey"));

            Call(Background, "RemoveMostRecent", venues);

            Assert.AreEqual(1, venues.Count);
        }

        [TestCase("LRB", "LRB_UFO_Band")]
        [TestCase("GH3", "GH3_Party_Band")]
        [TestCase("GH2", "GH3_Party_Band")] // nothing installed from it
        [TestCase(null, "GH3_Party_Band")]
        public void RandomVenuesAreOnlyLegoInTheLegoSet(string setVenues, string expected)
        {
            var random = Call(Background, "LimitToSet", Candidates("GH3_Party", "LRB_UFO"),
                setVenues == null ? new string[0] : new[] { setVenues });

            CollectionAssert.AreEqual(new[] { VenuePath(expected) }, Files((IList) random));
        }

        [Test]
        public void ToursLeaveOutLegoVenues()
        {
            Call(Venues, "Load");
            CollectionAssert.AreEquivalent(new[] { "GH3_Dive", "GH3_Party", "GH3_Hell" }, (IEnumerable) GetMember(Venues, "Names"));
        }

        private string VenuePath(string name) => Path.Combine(_root, "Content", "venues", name + ".yarground");

        private static IList Candidates(params string[] names) => (IList) Call(Background, "FindVenues", new object[] { names });

        private static List<string> Files(IList candidates) => candidates.Cast<object>()
            .Select(candidate => Path.GetFullPath((string) GetMember(GetMember(candidate, "Local"), "FilePath"))).ToList();

        private static IEnumerable<string> GetTierVenues(object tier)
        {
            var career = Activator.CreateInstance(Context);
            SetMember(career, "TierId", GetMember(tier, "Id"));
            return (IEnumerable<string>) Call(Library, "GetTierVenues", career);
        }

        private List<object> BuildTiers(string json)
        {
            var folder = Path.Combine(_root, "Songs", "Game");
            var song = FormatterServices.GetUninitializedObject(typeof(SongEntry).Assembly.GetTypes()
                .First(type => type.IsSubclassOf(typeof(SongEntry)) && !type.IsAbstract));
            var songs = new Dictionary<string, SongEntry> { [Path.Combine(folder, "a.sng")] = (SongEntry) song };
            var data = JsonConvert.DeserializeObject(json, Library.GetNestedType("CareerFile", System.Reflection.BindingFlags.NonPublic));
            var career = Call(Library, "BuildCareer", Activator.CreateInstance(Game, "Game", folder, null), data, songs, "");
            return ((IEnumerable) GetMember(career, "Tiers")).Cast<object>().ToList();
        }
    }
}
