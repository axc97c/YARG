using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    /// <summary>The screens show pictures of the selected set's game, from the set's folder, or else the standard ones.</summary>
    public class SetArtworkTests
    {
        private static readonly Type Artwork = Find("YARG.BaseGames.SetArtwork");
        private static readonly Type Library = Find("YARG.BaseGames.BaseGameLibrary");
        private static readonly Type Category = Find("YARG.BaseGames.SetCategory");
        private static readonly Type Preset = Find("YARG.Career.CareerPreset");
        private static readonly Type Tier = Find("YARG.Career.CareerTier");
        private static readonly Type Context = Find("YARG.Career.CareerContext");

        private static readonly Type Paths = Find("YARG.Helpers.PathHelper");

        private string _root;
        private object _streamingAssets;
        private TemporarySettings _settings;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RockHeroSets-" + Guid.NewGuid().ToString("N"));
            var songs = Path.Combine(_root, "Songs");
            foreach (var set in new[] { "1 Official/Guitar Hero/Guitar Hero 2", "1 Official/Guitar Hero/Guitar Hero 5", "2 Packs/A Pack" })
                Directory.CreateDirectory(Path.Combine(songs, set));
            Directory.CreateDirectory(Path.Combine(_root, "Data", "sets"));

            _settings = new TemporarySettings();
            ((List<string>) GetMember(_settings.Current, "SongFolders")).Add(songs);
            SetMember(Library, "_state", null);
            Call(Library, "Load");
            SetMember(Artwork, "_lastLoading", null);

            // Without the standard pictures of the game itself
            _streamingAssets = GetMember(Paths, "StreamingAssetsPath");
            SetMember(Paths, "StreamingAssetsPath", _root);
        }

        [TearDown]
        public void TearDown()
        {
            SetMember(Paths, "StreamingAssetsPath", _streamingAssets);
            _settings.Dispose();
            ((IDictionary) GetMember(Library, "_careerGames")).Clear();
            SetMember(Library, "_state", null);
            Directory.Delete(_root, true);
        }

        [Test]
        public void SelectedGameHasItsOwnPictures()
        {
            AddPictures("Guitar Hero 2", "menu.jpg", "pause.png", "results.jpg", "loading/a.jpg");
            AddPictures("Guitar Hero 5", "menu.jpg", "pause.png", "results.jpg", "loading/a.jpg");
            Select("Guitar Hero 2");

            Assert.AreEqual("Guitar Hero 2/menu.jpg", Get("GetMenuPicture"));
            Assert.AreEqual("Guitar Hero 2/pause.png", Get("GetPausePicture"));
            Assert.AreEqual("Guitar Hero 2/results.jpg", Get("GetResultsPicture"));
            Assert.AreEqual("Guitar Hero 2/loading/a.jpg", Get("GetLoadingPicture"));
        }

        [Test]
        public void SetWithoutPicturesHasTheNormalScreens()
        {
            AddPictures("Guitar Hero 5", "menu.jpg", "pause.png", "results.jpg", "loading/a.jpg");
            AddPictures("A Pack", "menu.jpg", "pause.png", "results.jpg", "loading/a.jpg");
            Directory.CreateDirectory(Path.Combine(_root, "Data", "sets", "Guitar Hero 2", "loading"));

            foreach (var set in new[] { null, "Guitar Hero 2", "A Pack" })
            {
                Select(set);
                foreach (var picture in new[] { "GetMenuPicture", "GetPausePicture", "GetResultsPicture", "GetLoadingPicture" })
                    Assert.IsNull(Get(picture), $"{picture} of {set ?? "everything"}");
            }
        }

        [Test]
        public void SeriesLooksLikeOneOfItsGamesWithPictures()
        {
            AddPictures("Guitar Hero 5", "menu.jpg", "pause.png", "results.jpg");
            SelectGuitarHero();

            Assert.AreEqual("Guitar Hero 5/menu.jpg", Get("GetMenuPicture"));
            Assert.AreEqual("Guitar Hero 5/pause.png", Get("GetPausePicture"));

            AddPictures("Guitar Hero 2", "menu.jpg", "pause.png", "results.jpg");
            var game = Get("GetMenuPicture").Split('/')[0];
            Assert.AreEqual(game + "/menu.jpg", Get("GetMenuPicture"));
            Assert.AreEqual(game + "/pause.png", Get("GetPausePicture"));
            Assert.AreEqual(game + "/results.jpg", Get("GetResultsPicture"));
        }

        [Test]
        public void SeriesLoadsWithPicturesOfAllItsGames()
        {
            AddPictures("Guitar Hero 2", "loading/a.jpg");
            AddPictures("Guitar Hero 5", "loading/a.jpg", "loading/b.png", "loading/notes.txt");
            SelectGuitarHero();

            var shown = Enumerable.Range(0, 200).Select(_ => Get("GetLoadingPicture")).Distinct();
            CollectionAssert.AreEquivalent(
                new[] { "Guitar Hero 2/loading/a.jpg", "Guitar Hero 5/loading/a.jpg", "Guitar Hero 5/loading/b.png" }, shown);
        }

        [Test]
        public void LoadingPictureIsNotTheSameTwiceInARow()
        {
            AddPictures("Guitar Hero 2", "loading/a.jpg", "loading/b.jpg", "loading/c.jpg");
            Select("Guitar Hero 2");

            var shown = Enumerable.Range(0, 100).Select(_ => Get("GetLoadingPicture")).ToList();
            for (int i = 1; i < shown.Count; i++)
                Assert.AreNotEqual(shown[i - 1], shown[i]);
        }

        [Test]
        public void CareerHasThePicturesOfItsOwnGameWhateverIsSelected()
        {
            AddPictures("Guitar Hero 2", "loading/a.jpg");
            AddPictures("Guitar Hero 5", "loading/a.jpg");
            var career = AddCareer("Guitar Hero 2", 1);

            foreach (var set in new[] { null, "Guitar Hero 5", "A Pack" })
            {
                Select(set);
                var games = (IEnumerable) Call(Library, "GetPictureGames", ToContext(career));
                Assert.AreEqual(new[] { "Guitar Hero 2" }, games.Cast<object>().Select(game => GetMember(game, "Name")));
            }
        }

        [Test]
        public void MenusOfACareerHaveThePictureOfItsOwnSetWhateverIsSelected()
        {
            AddStandardPictures("menu/01.jpg");
            AddPictures("Guitar Hero 2", "menu.jpg");
            AddPictures("Guitar Hero 5", "menu.jpg");
            var career = AddCareer("Guitar Hero 2", 1);
            var withoutPictures = AddCareer("A Pack", 1);

            foreach (var set in new[] { null, "Guitar Hero 5", "A Pack" })
            {
                Select(set);
                Assert.AreEqual(Path.Combine(_root, "Data", "sets", "Guitar Hero 2", "menu.jpg"),
                    Call(Artwork, "GetMenuPicture", career));
                Assert.AreEqual("menu/01.jpg", ToStandard(Call(Artwork, "GetMenuPicture", withoutPictures)));
            }
        }

        [TestCase(4, 6, "1,2,3,4")]
        [TestCase(6, 6, "1,2,3,4,5,6")]
        [TestCase(6, 3, "1,1,2,2,3,3")]
        [TestCase(5, 2, "1,1,1,2,2")]
        [TestCase(3, 1, "1,1,1")]
        public void PicturesGoWithTheCareersTiersInOrder(int tiers, int pictures, string expected)
        {
            AddPictures("Guitar Hero 2", Enumerable.Range(1, pictures).Select(i => $"career/{i:00}.jpg").ToArray());
            var career = AddCareer("Guitar Hero 2", tiers);

            var shown = Enumerable.Range(0, tiers).Select(tier => int.Parse(
                Path.GetFileNameWithoutExtension((string) Call(Artwork, "GetCareerPicture", career, tier))));
            Assert.AreEqual(expected, string.Join(",", shown));
        }

        [Test]
        public void CareerWithoutPicturesHasNone()
        {
            Assert.IsNull(Call(Artwork, "GetCareerPicture", AddCareer("Guitar Hero 2", 3), 0));
        }

        [Test]
        public void StandardPicturesShowWhereTheSetHasNone()
        {
            AddStandardPictures("background/01.jpg", "menu/01.jpg", "pause/01.png", "results/01.jpg", "loading/01.jpg");
            AddPictures("1 Official", "background.jpg");
            AddPictures("Guitar Hero 2", "background.jpg", "menu.jpg", "pause.png", "results.jpg", "loading/a.jpg");
            AddPictures("Guitar Hero 5", "background.jpg");

            foreach (var set in new[] { null, GetSet("A Pack"), GetMember(Library, "_official") })
            {
                SetSelected(set == null ? null : GetMember(set, "Id"));
                Assert.AreEqual("menu/01.jpg", GetStandard("GetMenuPicture"));
                Assert.AreEqual("pause/01.png", GetStandard("GetPausePicture"));
                Assert.AreEqual("results/01.jpg", GetStandard("GetResultsPicture"));
                Assert.AreEqual("loading/01.jpg", GetStandard("GetLoadingPicture"));
                Assert.AreEqual("background/01.jpg", ToStandard(Call(Library, "GetBackground", set)));
            }

            Select("Guitar Hero 5");
            Assert.AreEqual("menu/01.jpg", GetStandard("GetMenuPicture"));
            Assert.AreEqual(Path.Combine(_root, "Data", "sets", "Guitar Hero 5", "background.jpg"),
                Call(Library, "GetBackground", GetSet("Guitar Hero 5")));

            Select("Guitar Hero 2");
            Assert.AreEqual("Guitar Hero 2/menu.jpg", Get("GetMenuPicture"));
            Assert.AreEqual("Guitar Hero 2/loading/a.jpg", Get("GetLoadingPicture"));
        }

        [Test]
        public void StandardMenusShareOneLook()
        {
            var files = new[] { "01.jpg", "02.jpg", "03.jpg", "04.jpg" };
            AddStandardPictures(new[] { "background", "menu", "pause", "results" }
                .SelectMany(folder => files.Select(file => folder + "/" + file)).ToArray());

            var looks = new[] { "GetMenuPicture", "GetPausePicture", "GetResultsPicture" }.Select(GetStandard)
                .Append(ToStandard(Call(Library, "GetBackground", new object[] { null })))
                .Select(Path.GetFileName);
            Assert.AreEqual(1, looks.Distinct().Count());
        }

        [TestCase(1, "1")]
        [TestCase(2, "1,8")]
        [TestCase(4, "1,3,5,8")]
        [TestCase(8, "1,2,3,4,5,6,7,8")]
        [TestCase(10, "1,1,2,3,4,4,5,6,7,8")]
        public void StandardCareerPicturesGoFromTheFirstTierToTheLast(int tiers, string expected)
        {
            AddStandardPictures(Enumerable.Range(1, 8).Select(i => $"career/{i:00}.jpg").ToArray());
            var career = AddCareer("Guitar Hero 5", tiers);

            var shown = Enumerable.Range(0, tiers).Select(tier => int.Parse(
                Path.GetFileNameWithoutExtension((string) Call(Artwork, "GetCareerPicture", career, tier))));
            Assert.AreEqual(expected, string.Join(",", shown));
        }

        [Test]
        public void OnlyThePlayersOwnCareersKeepTheirBackground()
        {
            AddStandardPictures("career/01.jpg");
            var career = AddCareer("Guitar Hero 5", 3, "background.jpg");
            Assert.AreEqual("career/01.jpg", ToStandard(Call(Artwork, "GetCareerPicture", career, 0)));

            ((IDictionary) GetMember(Library, "_careerGames")).Clear();
            Assert.IsNull(Call(Artwork, "GetCareerPicture", career, 0));
        }

        private void AddStandardPictures(params string[] files)
        {
            foreach (var file in files)
            {
                var path = Path.Combine(_root, "artwork", file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "");
            }
        }

        /// <returns>The picture's path in the folder of the standard artwork.</returns>
        private string GetStandard(string method) => ToStandard(Call(Artwork, method));

        private string ToStandard(object path) => Path.GetRelativePath(Path.Combine(_root, "artwork"), (string) path).Replace('\\', '/');

        private void AddPictures(string set, params string[] files)
        {
            foreach (var file in files)
            {
                var path = Path.Combine(_root, "Data", "sets", set, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "");
            }
        }

        private static object AddCareer(string set, int tiers, string background = null)
        {
            var career = Activator.CreateInstance(Preset, Guid.NewGuid(), set, "", background, true, Array.CreateInstance(Tier, tiers));
            ((IDictionary) GetMember(Library, "_careerGames")).Add(GetMember(career, "Id"), GetSet(set));
            return career;
        }

        private static object ToContext(object career)
        {
            var context = Activator.CreateInstance(Context);
            SetMember(context, "CareerId", GetMember(career, "Id"));
            return context;
        }

        /// <returns>The picture's path in Data/sets.</returns>
        private string Get(string method) =>
            ((string) Call(Artwork, method))?[(Path.Combine(_root, "Data", "sets").Length + 1)..].Replace('\\', '/');

        private static object GetSet(string name) =>
            ((IDictionary) GetMember(Library, "_categories")).Values.Cast<IEnumerable>().SelectMany(sets => sets.Cast<object>())
                .Concat(((IEnumerable) GetMember(Library, "_packs")).Cast<object>())
                .Single(set => (string) GetMember(set, "Name") == name);

        private static void SelectGuitarHero() =>
            SetSelected(Call(Library, "GetGroupId", Enum.Parse(Category, "GuitarHero")));

        private static void Select(string set) => SetSelected(set == null ? null : GetMember(GetSet(set), "Id"));

        // Not through Select, which saves the selection
        private static void SetSelected(object id) => SetMember(GetMember(Library, "_state"), "Selected", id);
    }
}
