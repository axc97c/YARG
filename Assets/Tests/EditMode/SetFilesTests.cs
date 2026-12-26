using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using YARG.Core.Song;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    /// <summary>The artwork and highlights of a set are in Data/sets, next to the Songs folder and not between the songs.</summary>
    public class SetFilesTests
    {
        private static readonly Type Library = Find("YARG.BaseGames.BaseGameLibrary");

        private static readonly Type Paths = Find("YARG.Helpers.PathHelper");

        private string _root;
        private object _streamingAssets;
        private TemporarySettings _settings;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RockHeroSets-" + Guid.NewGuid().ToString("N"));
            _settings = new TemporarySettings();

            // Without the standard pictures of the game itself
            _streamingAssets = GetMember(Paths, "StreamingAssetsPath");
            SetMember(Paths, "StreamingAssetsPath", _root);
            foreach (var game in new[] { "Game 1", "Game 2" })
                Directory.CreateDirectory(Path.Combine(_root, "Songs", "1 Official", "Guitar Hero", game));
            Write("Data/sets/1 Official/background.jpg");
            Write("Data/sets/Game 1/background.png");
            Write("Data/sets/Game 1/highlights.txt", "Queen|Bohemian Rhapsody");
            Write("Songs/1 Official/Guitar Hero/Game 2/background.jpg");
            ((List<string>) GetMember(_settings.Current, "SongFolders")).Add(Path.Combine(_root, "Songs"));
            Forget();
        }

        [TearDown]
        public void TearDown()
        {
            SetMember(Paths, "StreamingAssetsPath", _streamingAssets);
            _settings.Dispose();
            Forget();
            Directory.Delete(_root, true);
        }

        [Test]
        public void ArtworkComesFromTheSetsOwnFolderInDataOrElseFromOfficial()
        {
            Assert.AreEqual(At("Data/sets/Game 1/background.png"), Call("GetBackground", Game(0)));
            Assert.AreEqual(At("Data/sets/1 Official/background.jpg"), Call("GetBackground", Game(1)));
            Assert.AreEqual(At("Data/sets/1 Official/background.jpg"), Call("GetBackground", new object[] { null }));
        }

        [Test]
        public void HighlightsComeFromTheSetsOwnFolderInData()
        {
            CollectionAssert.AreEqual(new[] { ("Queen", "Bohemian Rhapsody") },
                (List<(string, string)>) Call("GetHighlights", Game(0)));
        }

        /// <summary>The library reads the folders again the next time it is used.</summary>
        private static void Forget() => Library.GetField("_state", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, null);

        private static object Game(int index)
        {
            Call("GetBackground", new object[] { null }); // reads the folders
            var categories = (System.Collections.IDictionary) Library
                .GetField("_categories", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            return ((System.Collections.IEnumerable) categories[Enum.ToObject(Find("YARG.BaseGames.SetCategory"), 0)])
                .Cast<object>().ElementAt(index);
        }

        private static object Call(string name, params object[] args) => Library.GetMethod(name).Invoke(null, args);

        private string At(string path) => Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar));

        private void Write(string path, string text = "")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(path)));
            File.WriteAllText(At(path), text);
        }
    }
}
