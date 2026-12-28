using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    /// <summary>A set limits the random venues and band members to the ones of its game.</summary>
    public class SetAssetsTests
    {
        private static readonly Type Library = Find("YARG.BaseGames.BaseGameLibrary");
        private static readonly Type Catalog = Find("YARG.BaseGames.BaseGameCatalog");
        private static readonly Type Category = Find("YARG.BaseGames.SetCategory");
        private static readonly Type Context = Find("YARG.Career.CareerContext");

        private string _root;
        private TemporarySettings _settings;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RockHeroSets-" + Guid.NewGuid().ToString("N"));
            _settings = new TemporarySettings();
            foreach (var set in new[] { "1 Official/Guitar Hero/Guitar Hero 2", "1 Official/Rock Band/Rock Band 3", "2 Packs/Guitar Hero 2" })
                Directory.CreateDirectory(Path.Combine(_root, set));
            ((List<string>) GetMember(_settings.Current, "SongFolders")).Add(_root);
            SetMember(Library, "_state", null);
            Call(Library, "Load");
            Call(Library, "BuildGroups");
        }

        [TearDown]
        public void TearDown()
        {
            _settings.Dispose();
            ((IDictionary) GetMember(Library, "_careerGames")).Clear();
            SetMember(Library, "_state", null);
            Directory.Delete(_root, true);
        }

        [Test]
        public void SelectedGameLimitsToItsOwn()
        {
            Select(GetSet("GuitarHero"));
            Assert.AreEqual(new[] { "GH2" }, GetSelectedAssets().Venues);
        }

        [Test]
        public void SelectedGroupLimitsToAllItsGames()
        {
            Select(Call(Library, "GetGroup", Enum.Parse(Category, "RockBand")));
            Assert.AreEqual(GetAssets("RockBand", null).Venues, GetSelectedAssets().Venues);
        }

        [Test]
        public void OtherSetsDoNotLimit()
        {
            var pack = ((IEnumerable) GetMember(Library, "_packs")).Cast<object>().Single();
            foreach (var set in new[] { null, GetMember(Library, "OfficialSet"), GetMember(Library, "CustomContentSet"), pack })
            {
                Select(set);
                Assert.IsEmpty(GetSelectedAssets().Venues);
                Assert.IsEmpty(GetSelectedAssets().Characters);
            }
        }

        [Test]
        public void CareerLimitsToItsOwnGameWhateverIsSelected()
        {
            var id = Guid.NewGuid();
            ((IDictionary) GetMember(Library, "_careerGames")).Add(id, GetSet("GuitarHero"));
            var career = Activator.CreateInstance(Context);
            SetMember(career, "CareerId", id);

            foreach (var set in new[] { null, GetSet("RockBand") })
            {
                Select(set);
                Assert.AreEqual(new[] { "GH2" }, GetSelectedAssets(career).Venues);
            }
        }

        [TestCase("GuitarHero", "Guitar Hero", "GH1", "Guitar Hero 1")]
        [TestCase("GuitarHero", "Guitar Hero 2", "GH2", "Guitar Hero 2")]
        [TestCase("GuitarHero", "Guitar Hero Encore Rocks the 80s", "GH2", "Guitar Hero 2")]
        [TestCase("GuitarHero", "Guitar Hero 4 World Tour", "GHWT", "Guitar Hero World Tour")]
        [TestCase("GuitarHero", "Guitar Hero Smash Hits", "GHSH", "Guitar Hero Smash Hits,Guitar Hero World Tour")]
        [TestCase("RockBand", "Rock Band LEGO", "LRB", "Lego Rock Band")]
        public void SetHasTheVenuesAndCharactersOfItsGame(string category, string set, string venues, string characters)
        {
            var assets = GetAssets(category, set);
            Assert.AreEqual(venues, string.Join(",", assets.Venues));
            Assert.AreEqual(characters, string.Join(",", assets.Characters));
        }

        // The games share venues, which are installed once, under RB2_ or RB3_
        [TestCase("Rock Band 1", "RB2_PenfoldDome", true)]
        [TestCase("Rock Band 1", "RB3_ElOcho", true)]
        [TestCase("Rock Band 1", "RB2_TheManor", false)]
        [TestCase("Rock Band 1", "RB3_504Cypress", false)]
        [TestCase("Rock Band 2", "RB2_PenfoldDome", true)]
        [TestCase("Rock Band 2", "RB2_TheManor", true)]
        [TestCase("Rock Band 2", "RB3_ElOcho", true)]
        [TestCase("Rock Band 2", "RB3_504Cypress", true)]
        [TestCase("Rock Band 2", "RB3_Festival1", false)]
        [TestCase("Rock Band 3", "RB2_TheManor", true)]
        [TestCase("Rock Band 3", "RB2_BayCityTheater", false)]
        [TestCase("Rock Band 3", "RB3_Festival1", true)]
        [TestCase(null, "RB2_BayCityTheater", true)]
        [TestCase(null, "RB3_Festival1", true)]
        public void RockBandGameHasTheVenuesItSharesWithTheOthers(string set, string venue, bool expected)
        {
            Assert.AreEqual(expected, Call(Catalog, "IsVenueOf", venue + "_Band.yarground", GetAssets("RockBand", set).Venues));
        }

        [TestCase("RockBand", "Rock Band 1", "Rock Band 1")]
        [TestCase("RockBand", "Rock Band 2", "Rock Band 2")]
        [TestCase("RockBand", "Rock Band 3", "Rock Band 3")]
        public void RockBandGameHasItsOwnCharacters(string category, string set, string characters)
        {
            Assert.AreEqual(characters, string.Join(",", GetAssets(category, set).Characters));
        }

        [TestCase("GuitarHero", "Band Hero")]
        [TestCase("GuitarHero", "Guitar Hero 7 Live")]
        [TestCase("GuitarHero", "Guitar Hero On Tour")]
        [TestCase("RockBand", "Rock Band The Beatles")]
        [TestCase("RockBand", "Rock Band Blitz")]
        public void SetOfAGameWithoutAssetsHasNone(string category, string set)
        {
            var assets = GetAssets(category, set);
            Assert.IsEmpty(assets.Venues);
            Assert.IsEmpty(assets.Characters);
        }

        [Test]
        public void GroupHasTheVenuesAndCharactersOfAllItsGamesButLego()
        {
            var guitarHero = GetAssets("GuitarHero", null);
            CollectionAssert.AreEquivalent(new[] { "GH1", "GH2", "GH3", "GHA", "GHWT", "GHM", "GHSH", "GHVH", "GH5", "WOR" },
                guitarHero.Venues);
            CollectionAssert.AreEquivalent(new[]
            {
                "Guitar Hero 1", "Guitar Hero 2", "Guitar Hero 3", "Guitar Hero Aerosmith", "Guitar Hero World Tour",
                "Guitar Hero Metallica", "Guitar Hero Smash Hits", "Guitar Hero Van Halen", "Guitar Hero 5",
                "Guitar Hero Warriors of Rock",
            }, guitarHero.Characters);

            var rockBand = GetAssets("RockBand", null);
            CollectionAssert.IsSubsetOf(new[] { "RB3", "GDRB" }, rockBand.Venues);
            CollectionAssert.DoesNotContain(rockBand.Venues, "LRB");
            CollectionAssert.AreEquivalent(
                new[] { "Rock Band 1", "Rock Band 2", "Rock Band 3", "Green Day Rock Band" }, rockBand.Characters);
        }

        [TestCase(@"C:\Content\venues\GH2_Small1_Band.yarground", true)]
        [TestCase(@"C:\Content\venues\GH2Remix_Band.yarground", false)]
        [TestCase(@"C:\Content\venues\GH3_Dive_Band.yarground", false)]
        [TestCase(null, false)]
        public void VenueBelongsToTheGameItsFileNameStartsWith(string file, bool expected)
        {
            Assert.AreEqual(expected, Call(Catalog, "IsVenueOf", file, new[] { "GH1", "GH2" }));
        }

        private static (string[] Venues, string[] Characters) GetAssets(string category, string set) =>
            ((string[], string[])) Call(Catalog, "GetAssets", Enum.Parse(Category, category), set);

        private static (string[] Venues, string[] Characters) GetSelectedAssets(object career = null) =>
            ((string[], string[])) Call(Library, "GetAssets", career);

        private static object GetSet(string category) =>
            ((IEnumerable) ((IDictionary) GetMember(Library, "_categories"))[Enum.Parse(Category, category)]).Cast<object>().Single();

        // Not through Select, which saves the selection
        private static void Select(object set) =>
            SetMember(GetMember(Library, "_state"), "Selected", set == null ? null : GetMember(set, "Id"));
    }
}
