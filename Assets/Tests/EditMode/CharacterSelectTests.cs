using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Covers jumping by game and letter in the character screen. The code lives in Assembly-CSharp, which test
    /// assemblies cannot reference, so it is reached by reflection.
    /// </summary>
    public class CharacterSelectTests
    {
        [TestCase(0, 1, ExpectedResult = 2)]
        [TestCase(1, 1, ExpectedResult = 2)]
        [TestCase(2, 1, ExpectedResult = 3)]
        [TestCase(5, 1, ExpectedResult = 0, Description = "Goes round at the end")]
        [TestCase(5, -1, ExpectedResult = 3, Description = "First to the start of its own section")]
        [TestCase(3, -1, ExpectedResult = 2)]
        [TestCase(0, -1, ExpectedResult = 3, Description = "Goes round at the start")]
        public int JumpsToTheStartOfASection(int index, int step) => Find("AABCCC", index, step);

        [Test]
        public void StaysPutWithOneSection()
        {
            Assert.AreEqual(0, Find("A", 0, 1));
            Assert.AreEqual(0, Find("A", 0, -1));
        }

        private static int Find(string sections, int index, int step) =>
            (int) AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("YARG.ContentBrowser.CharacterSelect.CharacterDisplayManager"))
                .First(type => type != null)
                .GetMethod("FindSection")
                .Invoke(null, new object[] { sections.Select(c => c.ToString()).ToList(), index, step });
    }
}
