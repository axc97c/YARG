using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using RockHero.Sync;
using UnityEngine;
using YARG.Online;

namespace YARG.Tests.EditMode.Online
{
    /// <summary>
    /// Covers the wording about updates, with the real English texts. It lives in Assembly-CSharp, which test assemblies
    /// cannot reference, so it is reached by reflection.
    /// </summary>
    public class UpdateTextTests
    {
        private static readonly Type Text = Type.GetType("YARG.Menu.Updates.UpdateText, Assembly-CSharp");

        [OneTimeSetUp]
        public void LoadEnglish()
        {
            var json = Newtonsoft.Json.Linq.JObject.Parse(
                File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "lang/en-US.json")));
            Type.GetType("YARG.Localization.LocalizationManager, Assembly-CSharp")!
                .GetMethod("ParseObjectRecursive", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { null, json });
        }

        private static object Call(string method, params object[] args) => Text.GetMethod(method)!.Invoke(null, args);

        private static PlannedFile[] Files(string group, params string[] paths) =>
            paths.Select(path => new PlannedFile { Group = group, Path = path }).ToArray();

        private static string News(UpdateSummary update) => (string) Call("GetNews", update);

        private static string[] List(UpdateSummary update) => ((IEnumerable) Call("GetList", update)).Cast<ITuple>()
            .Select(line => ((bool) line[1] ? "" : "- ") + line[0]).ToArray();

        [Test]
        public void NoticeNamesWhatIsNew()
        {
            var update = new UpdateSummary
            {
                GamePlan = new SyncPlan { Replaced = Files("game", "RockHero.exe") },
                ContentPlan = new SyncPlan
                {
                    New = Files("venues", "venues/a.yarground", "venues/b.yarground")
                        .Concat(Files("albums", "albums/a.json", "albums/a.png"))
                        .Concat(Files("songs", Enumerable.Range(0, 1200).Select(i => $"{i}.sng").ToArray())).ToArray(),
                    Removed = Files("songs", "old.sng"),
                },
            };

            Assert.AreEqual("New version, 1,200 songs, 2 venues, 1 album", News(update));

            update.ContentPlan.New = update.ContentPlan.New.Concat(Files("tours", "tours/tours/a.json")).ToArray();
            Assert.AreEqual("New version, 1,200 songs, 2 venues, 1 album and more", News(update));
        }

        [Test]
        public void OtherChangesAreANoticeToo()
        {
            Assert.AreEqual("Changed songs and content",
                News(new UpdateSummary { ContentPlan = new SyncPlan { Replaced = Files("songs", "a.sng") } }));
            Assert.AreEqual("New version",
                News(new UpdateSummary { GamePlan = new SyncPlan { Removed = Files("game", "old.dll") } }));
        }

        [Test]
        public void ListHasNamesUnderEachKind()
        {
            var update = new UpdateSummary
            {
                ContentPlan = new SyncPlan
                {
                    New = Files("songs", "Set/Queen - Bohemian Rhapsody.sng", "Set/ABBA - Waterloo.yargsong", "Set/cover.png")
                        .Concat(Files("tours", "tours/rules.json", "tours/tours/garage-days.json"))
                        .Concat(Files("sets", "sets/Rock Band 2/career.json", "sets/Rock Band 2/background.jpg"))
                        .Concat(Files("achievements", "achievements/achievements.json")).ToArray(),
                    Removed = Files("venues", "venues/Old Hall.yarground"),
                },
                UnavailableSongs = new[] { "Set/Rush - YYZ.sng" },
            };

            CollectionAssert.AreEqual(new[]
            {
                "New: 2 songs", "- ABBA - Waterloo", "- Queen - Bohemian Rhapsody",
                "New: 1 tour", "- garage-days",
                "New: 1 career", "- Rock Band 2",
                "New: achievements",
                "Removed: 1 venue", "- Old Hall",
                "Not on this PC: 1 song", "- Rush - YYZ",
            }, List(update));
        }

        [Test]
        public void FilesWithoutANameAreOnlyCounted()
        {
            var update = new UpdateSummary { ContentPlan = new SyncPlan { Replaced = Files("albums", "a.png", "b.png") } };

            CollectionAssert.AreEqual(new[] { "Changed: 2 files" }, List(update));
        }

        [Test]
        public void QuestionAboutRemovalsCountsEveryFile()
        {
            string Removed(PlannedFile[] files) => (string) Call("GetRemoved", new SyncPlan { Removed = files });

            Assert.AreEqual("2 songs, 1 album, 3 other files", Removed(Files("songs", "a.sng", "b.sng", "a.png", "b.png")
                .Concat(Files("albums", "a.json", "a.jpg")).ToArray()));
            Assert.AreEqual("1 song, 1 other file", Removed(Files("songs", "a.sng", "a.png")));
            Assert.AreEqual("1 song", Removed(Files("songs", "a.sng")));
            Assert.AreEqual("2 files", Removed(Files("albums", "a.png", "b.png")));
        }

        [Test]
        public void SongsOfAnAlbumAreListedWithoutTheirNumber()
        {
            var plan = new SyncPlan { New = Files("songs", "a/01 - Rush - YYZ.sng", "a/02 - ABBA - S.O.S.sng", "99 - Red.sng") };

            CollectionAssert.AreEqual(new[] { "New: 3 songs", "- 99 - Red", "- ABBA - S.O.S", "- Rush - YYZ" },
                List(new UpdateSummary { ContentPlan = plan }));
        }

        [TestCase(0, "0 KB")]
        [TestCase(1, "1 KB")]
        [TestCase(5L << 20, "5 MB")]
        [TestCase((3L << 30) / 2, "1.5 GB")]
        [TestCase(120L << 30, "120 GB")]
        public void SizesUseTheUnitsOfWindows(long bytes, string expected) => Assert.AreEqual(expected, Call("GetSize", bytes));

        [TestCase(30, "8 MB per second, less than a minute left")]
        [TestCase(61, "8 MB per second, 2 minutes left")]
        [TestCase(60, "8 MB per second, 1 minute left")]
        [TestCase(3 * 3600 + 5 * 60, "8 MB per second, 3 h 5 min left")]
        public void ProgressHasSpeedAndTimeLeft(int seconds, string expected)
        {
            const long speed = 8L << 20;
            var report = new SyncProgress { Stage = SyncStage.Downloading };
            var status = new DownloadStatus(report, 100L << 20, (100L << 20) + speed * seconds, speed);

            var (amount, text) = ((string, string)) Call("GetProgress", status);

            StringAssert.StartsWith("100 MB of ", amount);
            Assert.AreEqual(expected, text);
        }

        [Test]
        public void ErrorsAreSentences()
        {
            string Error(Exception error) => (string) Call("GetError", error);

            Assert.AreEqual("Your sign-in is no longer valid. Sign in again to go on.",
                Error(new SyncException(SyncErrorKind.KeyInvalid, "x")));
            StringAssert.StartsWith("This account has been blocked.", Error(new SyncException(SyncErrorKind.AccountBlocked, "x")));
            Assert.AreEqual("The disk is full.\nE:\\Songs", Error(new SyncException(SyncErrorKind.DiskFull, "The disk is full.", "E:\\Songs")));
            StringAssert.StartsWith("The program that updates the game is missing.", Error(new FileNotFoundException()));
            StringAssert.StartsWith("Choose a folder for your songs", Error(new DirectoryNotFoundException()));
            StringAssert.StartsWith("Something went wrong.", Error(new InvalidOperationException("secret")));
        }
    }
}
