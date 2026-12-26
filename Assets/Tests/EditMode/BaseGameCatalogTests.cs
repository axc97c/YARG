using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using YARG.Core;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Covers the folder and unlock rules behind the main menu's song sets. The catalog lives in
    /// Assembly-CSharp, which test assemblies cannot reference, so it is reached by reflection.
    /// </summary>
    public class BaseGameCatalogTests
    {
        private static readonly Type Catalog = Type.GetType("YARG.BaseGames.BaseGameCatalog, Assembly-CSharp");

        private static object Call(string name, params object[] args) =>
            Catalog.GetMethod(name, args.Select(arg => arg.GetType()).ToArray())!.Invoke(null, args);

        private static object Get(object obj, string property) => obj.GetType().GetProperty(property)!.GetValue(obj);

        [TestCase("Shama_s Charts", "Shama")]
        [TestCase("Lowlander2's CH Charts", "Lowlander2")]
        [TestCase("Official CH Charts Yhughu", "Official CH Charts Yhughu")]
        [TestCase("highfine's chart zone", "highfine's chart zone")]
        public void CharterNameDropsChartsSuffix(string folder, string expected)
        {
            Assert.AreEqual(expected, Call("GetCharterName", folder));
        }

        [Test]
        public void UnlockCriteriaUsePercentOfEarlierMainSongs()
        {
            var tiers = new[] { (4, false), (4, true), (4, false), (4, false) }.ToList();
            var criteria = (int[]) Call("GetUnlockCriteria", tiers, 75);
            CollectionAssert.AreEqual(new[] { 0, 0, 3, 6 }, criteria);
        }

        [Test]
        public void UnlockCriteriaDefaultToEverySong()
        {
            var tiers = new[] { (5, false), (5, false) }.ToList();
            CollectionAssert.AreEqual(new[] { 0, 5 }, (int[]) Call("GetUnlockCriteria", tiers, 100));
        }

        [TestCase(10, 8, true)]
        [TestCase(10, 7, false)]
        [TestCase(0, 0, false)]
        public void PackIsBelowExpertAtEightyPercent(int songs, int belowExpert, bool expected)
        {
            Assert.AreEqual(expected, Call("IsMostlyBelowExpert", songs, belowExpert));
        }

        [TestCase(DifficultyMask.Expert, false)]
        [TestCase(DifficultyMask.None, false)]
        [TestCase(DifficultyMask.Hard | DifficultyMask.Expert, true)]
        [TestCase(DifficultyMask.Beginner | DifficultyMask.Easy, true)]
        public void SongIsBelowExpertWithAnyLowerChart(DifficultyMask mask, bool expected)
        {
            Assert.AreEqual(expected, Call("IsBelowExpert", mask));
        }

        [TestCase(@"C:\Songs\1 Official\Rock Band\Rock Band 3\a.sng", true)]
        [TestCase(@"C:\Songs\1 Official\Rock Band\Rock Band Network\a.sng", false)]
        [TestCase(@"C:\Songs\1 Official\Rock Band\Rock Band Network Extra\a.sng", true)]
        [TestCase(@"C:\Songs\2 Packs\a.sng", false)]
        public void ExcludedFolderIsLeftOutOfItsSet(string location, bool expected)
        {
            var type = Type.GetType("YARG.BaseGames.BaseGame, Assembly-CSharp");
            var set = Activator.CreateInstance(type!, "official", "1 Official", "Official Sets",
                new[] { @"C:\Songs\1 Official" }, null, null, @"C:\Songs\1 Official\Rock Band\Rock Band Network");

            Assert.AreEqual(expected, Call("IsInScope", location, set, false));
        }

        [Test]
        public void ChartersInBothFoldersBecomeOneSet()
        {
            var root = Path.Combine(Path.GetTempPath(), "yarg-sets-" + Guid.NewGuid());
            try
            {
                var people = Directory.CreateDirectory(Path.Combine(root, "3 People")).FullName;
                var archived = Directory.CreateDirectory(Path.Combine(root, "4 Archived")).FullName;
                Directory.CreateDirectory(Path.Combine(people, "Shama_s Charts"));
                Directory.CreateDirectory(Path.Combine(archived, "Shama_s Charts"));
                Directory.CreateDirectory(Path.Combine(archived, "Alpha_s Charts"));

                var sets = ((IEnumerable) Call("DiscoverCharters", (object) new[] { people, archived })).Cast<object>().ToList();

                CollectionAssert.AreEqual(new[] { "Alpha", "Shama" }, sets.Select(s => Get(s, "DisplayName")));
                Assert.AreEqual(2, ((IEnumerable) Get(sets[1], "Folders")).Cast<object>().Count());
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }
    }
}
