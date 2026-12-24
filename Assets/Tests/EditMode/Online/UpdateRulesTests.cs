using System;
using System.Linq;
using NUnit.Framework;
using RockHero.Sync;
using YARG.Online;

namespace YARG.Tests.EditMode.Online
{
    public class UpdateRulesTests
    {
        private static readonly DateTime Now = new(2026, 12, 24, 20, 0, 0, DateTimeKind.Utc);

        [Test]
        public void ServerIsAskedAtMostEveryTenMinutes()
        {
            Assert.IsTrue(UpdateRules.IsTimeToCheck(null, Now));
            Assert.IsFalse(UpdateRules.IsTimeToCheck(Now.AddMinutes(-9), Now));
            Assert.IsTrue(UpdateRules.IsTimeToCheck(Now.AddMinutes(-10), Now));
            // After the clock was set back
            Assert.IsTrue(UpdateRules.IsTimeToCheck(Now.AddHours(1), Now));
        }

        [Test]
        public void ReleaseFromBeforeThisBuildIsOlder()
        {
            var release = new GameRelease { PublishedAt = new DateTimeOffset(2026, 12, 24, 21, 0, 0, TimeSpan.FromHours(1)) };

            Assert.IsTrue(UpdateRules.IsOlderThanGame(release, Now.AddSeconds(1)));
            Assert.IsFalse(UpdateRules.IsOlderThanGame(release, Now.AddSeconds(-1)));
            Assert.IsFalse(UpdateRules.IsOlderThanGame(new GameRelease(), Now));
        }

        [Test]
        public void OnlyFilesThatChangeAreAnUpdate()
        {
            var file = new[] { new PlannedFile { Path = "a.sng" } };

            Assert.IsFalse(UpdateRules.HasChanges(null));
            Assert.IsFalse(UpdateRules.HasChanges(new SyncPlan { Adopted = file, Kept = file }));
            Assert.IsTrue(UpdateRules.HasChanges(new SyncPlan { New = file }));
            Assert.IsTrue(UpdateRules.HasChanges(new SyncPlan { Replaced = file }));
            Assert.IsTrue(UpdateRules.HasChanges(new SyncPlan { Removed = file }));
            Assert.IsTrue(UpdateRules.HasChanges(new SyncPlan { Moved = file }));
        }

        [Test]
        public void PermissionOnlyCountsForTheFilesThatWereShown()
        {
            SyncPlan Plan(params string[] removed) =>
                new() { Removed = removed.Select(path => new PlannedFile { Folder = "Songs", Path = path }).ToList() };
            var shown = Plan("a.sng", "b.sng");
            shown.AllowManyRemovals = true;
            var fewer = Plan("b.sng");
            var others = Plan("b.sng", "c.sng");

            UpdateRules.KeepPermission(shown, fewer);
            UpdateRules.KeepPermission(shown, others);

            Assert.IsTrue(fewer.AllowManyRemovals);
            Assert.IsFalse(others.AllowManyRemovals);
        }

        [Test]
        public void InstallerStartsTheGameAsItWasStarted()
        {
            CollectionAssert.AreEqual(new[] { "--update", "--wait-pid", "12", "--start" },
                UpdateRules.GetInstallerArguments(12, null, new string[0]));
            CollectionAssert.AreEqual(new[] { "--update", "--wait-pid", "12", "--start", "--", "-lang", "de-DE" },
                UpdateRules.GetInstallerArguments(12, "", new[] { "-lang", "de-DE" }));
        }

        [TestCase(@"D:\My Saves", @"""D:\My Saves""")]
        [TestCase(@"D:\My Saves\", @"""D:\My Saves\\""")]
        [TestCase("a \"b\"", "\"a \\\"b\\\"\"")]
        [TestCase("a\\\"", "\"a\\\\\\\"\"")]
        [TestCase("", "\"\"")]
        public void ArgumentsAreQuotedForWindows(string argument, string expected) =>
            Assert.AreEqual("\"--start\" " + expected, UpdateRules.Quote(new[] { "--start", argument }));

        [Test]
        public void InstallerGetsTheSaveFolderOnce()
        {
            CollectionAssert.AreEqual(
                new[] { "--update", "--wait-pid", "12", "--start", "--data-dir", @"D:\My Saves", "--", "-remote-control", "8790", "-offline" },
                UpdateRules.GetInstallerArguments(12, @"D:\My Saves",
                    new[] { "-remote-control", "8790", "-persistent-data-path", @"D:\My Saves", "-offline" }));
            CollectionAssert.AreEqual(new[] { "--update", "--wait-pid", "12", "--start", "--data-dir", "X" },
                UpdateRules.GetInstallerArguments(12, "X", new[] { "-persistent-data-path", "X" }));
        }
    }
}
