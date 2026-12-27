using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Covers which chart Album Mode uses for each track of an album. The rules live in Assembly-CSharp, which
    /// test assemblies cannot reference, so they are reached by reflection.
    /// </summary>
    public class AlbumChartPickTests
    {
        private const string GH3  = "1 Official/Guitar Hero/Guitar Hero 3";
        private const string RB2  = "1 Official/Rock Band/Rock Band 2 DLC";
        private const string RBN  = "1 Official/Rock Band/Rock Band Network";
        private const string PACK = "2 Packs/Anti Hero 2";
        private const string AUTO = "3 AutoChart";
        private const string ANN  = "4 People/Ann";
        private const string BOB  = "4 People/Bob";
        private const string CURATED = "5 Albums/Band - Album (1990)";
        private const string YARG = "6 YARG/YARG Official Setlist";

        private static readonly Type Container = Type.GetType("YARG.Playlists.AlbumContainer, Assembly-CSharp");

        private static object Call(string name, params object[] args) =>
            Container.GetMethod(name, BindingFlags.Static | BindingFlags.Public)!.Invoke(null, args);

        /// <summary>
        /// Picks for an album with one string per track, listing the folders that have a chart of it, separated by
        /// "|". A folder can end in "*n" for a chart with n difficulties, and a track can start with "+" when it is an
        /// extra. Returns the folder picked for each track.
        /// </summary>
        private static string[] Pick(string albumFolder, params string[] tracks)
        {
            var charts = tracks.Select((track, i) => track.TrimStart('+').Split('|').Select(chart =>
            {
                var parts = chart.Split('*');
                return (Path: $"{parts[0]}/Song {i}.sng", Difficulties: parts.Length > 1 ? int.Parse(parts[1]) : 1,
                    IsDuplicate: false);
            }).ToArray()).ToList();
            var extras = tracks.Select(track => track.StartsWith("+")).ToArray();

            var picks = (int[]) Call("PickCharts", charts, extras, albumFolder);
            return picks.Select((pick, i) => charts[i][pick].Path.Replace($"/Song {i}.sng", "")).ToArray();
        }

        [TestCase("D:/RockHero/Songs/1 Official/Rock Band/a.sng", "1 Official/Rock Band/a.sng")]
        [TestCase("D:/More Songs/b.sng", "b.sng")]
        [TestCase("D:/RockHero/Songs 2/c.sng", "D:/RockHero/Songs 2/c.sng")]
        public void SongsAreKnownByTheirPathFromTheSongFolder(string location, string expected)
        {
            Assert.AreEqual(expected, Call("GetLibraryPath", location, new[] { "D:/RockHero/Songs", "", "D:/More Songs" }));
        }

        private static string[] All(string folder, int count) => Enumerable.Repeat(folder, count).ToArray();

        [TestCase(PACK)]
        [TestCase(ANN)]
        [TestCase(CURATED)]
        [TestCase(YARG)]
        [TestCase(RBN)]
        [TestCase(AUTO)]
        public void ASourceWithTheWholeAlbumBeatsAnIncompleteOfficialOne(string source)
        {
            CollectionAssert.AreEqual(All(source, 3), Pick(null, $"{GH3}*4|{source}", $"{RB2}*4|{source}", source));
        }

        [Test]
        public void OfficialChartsWinWhenTheyCoverTheWholeAlbumTogether()
        {
            CollectionAssert.AreEqual(new[] { GH3, RB2, RB2 },
                Pick(null, $"{ANN}*4|{GH3}", $"{ANN}*4|{RB2}", $"{ANN}*4|{RB2}"));
        }

        [Test]
        public void AWholeAlbumFromAPackBeatsAWholeAutochartedOne()
        {
            CollectionAssert.AreEqual(All(PACK, 2), Pick(null, $"{AUTO}*4|{PACK}", $"{AUTO}*4|{PACK}"));
        }

        [Test]
        public void AMixedAlbumUsesOfficialThenCustomThenAutochart()
        {
            CollectionAssert.AreEqual(new[] { GH3, ANN, ANN, AUTO },
                Pick(null, $"{AUTO}|{ANN}|{GH3}", $"{AUTO}|{ANN}", ANN, AUTO));
        }

        [Test]
        public void RockBandNetworkComesAfterOfficialInAMixedAlbum()
        {
            CollectionAssert.AreEqual(new[] { GH3, RBN, AUTO }, Pick(null, $"{RBN}*4|{GH3}", $"{AUTO}|{RBN}", AUTO));
        }

        [Test]
        public void AMixedAlbumPrefersTheSourceWithMoreOfIt()
        {
            CollectionAssert.AreEqual(new[] { ANN, BOB, BOB, BOB, PACK },
                Pick(null, ANN, $"{ANN}*4|{BOB}", BOB, BOB, $"{AUTO}|{PACK}"));
            CollectionAssert.AreEqual(new[] { RB2, RB2, PACK }, Pick(null, $"{GH3}*4|{RB2}", RB2, PACK));
        }

        [Test]
        public void EqualSourcesGoByDifficultiesThenTheAlbumFolder()
        {
            CollectionAssert.AreEqual(All(BOB, 2), Pick(CURATED, $"{ANN}|{CURATED}|{BOB}*4", $"{ANN}|{CURATED}|{BOB}*4"));
            CollectionAssert.AreEqual(All(CURATED, 2), Pick(CURATED, $"{ANN}|{CURATED}", $"{ANN}|{CURATED}"));
        }

        [Test]
        public void FullAlbumChartsDoNotDecideWhichSourceIsComplete()
        {
            CollectionAssert.AreEqual(new[] { ANN, ANN, BOB }, Pick(null, $"{GH3}|{ANN}", ANN, $"+{BOB}"));
        }

        [Test]
        public void WithinASourceMoreDifficultiesThenNonDuplicatesWin()
        {
            var charts = new List<(string, int, bool)[]>
            {
                new[] { ($"{ANN}/a.sng", 1, false), ($"{ANN}/b.sng", 4, true), ($"{ANN}/c.sng", 4, false) },
            };
            CollectionAssert.AreEqual(new[] { 2 }, (int[]) Call("PickCharts", charts, new[] { false }, null));
        }

        [TestCase("3 AutoChart/x", "Would? (2022 Remaster)", "Would?")]
        [TestCase("3 AutoChart/x", "Dirt (Remastered 2009)", "Dirt")]
        [TestCase("3 AutoChart/x", "Untitled (Live)", "Untitled (Live)")]
        [TestCase("4 People/Ann/x.sng", "Would? (2022 Remaster)", "Would? (2022 Remaster)")]
        public void AutochartedTitlesMatchWithoutTheirRemasterSuffix(string path, string title, string expected)
        {
            Assert.AreEqual(expected, Call("GetMatchTitle", path, title));
        }

        [Test]
        public void TracksOnlyMatchChartsTaggedWithTheirAlbum()
        {
            object studio = Call("MakeKey", "Alice In Chains", "Nutshell", "Jar Of Flies");
            Assert.AreNotEqual(studio, Call("MakeKey", "Alice In Chains", "Nutshell", "Unplugged"));
            Assert.AreEqual(studio, Call("MakeKey", "Alice in Chains", "Nutshell", " <b>Jar of  Flies</b>"));
        }
    }
}
