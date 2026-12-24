using System.Collections.Generic;
using NUnit.Framework;
using YARG.Achievements;
using YARG.Core.Engine;

namespace YARG.Tests.EditMode
{
    public class SongDetailsTests
    {
        private static SoloSection Solo(int hit, int notes) => new(0, 0, notes) { NotesHit = hit };

        [Test]
        public void FindsTheWorstAndTheLongestPerfectSolo()
        {
            var solos = new[] { Solo(30, 30), Solo(45, 50), Solo(12, 12) };
            Assert.That(SongDetails.GetWorstSolo(solos), Is.EqualTo(90));
            Assert.That(SongDetails.GetPerfectSolo(solos), Is.EqualTo(30));
        }

        [Test]
        public void SongsWithoutSolosHaveNoWorstOne()
        {
            var solos = new List<SoloSection>();
            Assert.That(SongDetails.GetWorstSolo(solos), Is.Null);
            Assert.That(SongDetails.GetPerfectSolo(solos), Is.Zero);
        }

        [Test]
        public void SungNotesSeparatePercussionSections()
        {
            var notes = new (uint, bool)[] { (1, true), (2, true), (3, false), (4, true), (5, true), (6, false), (7, true) };
            Assert.That(SongDetails.CountPerfectPercussion(notes, new HashSet<uint> { 1, 2, 4, 7 }), Is.EqualTo(2));
            Assert.That(SongDetails.CountPerfectPercussion(notes, new HashSet<uint>()), Is.Zero);
            Assert.That(SongDetails.CountPerfectPercussion(new (uint, bool)[] { (1, false) }, new HashSet<uint>()), Is.Zero);
        }

        [Test]
        public void AccuracyIsOnlyComparedWithPlayersWithAsManyStars()
        {
            var players = new[]
            {
                new AchievementPlay { Accuracy = 90, Stars = 4 },
                new AchievementPlay { Accuracy = 90.5, Stars = 3 },
                new AchievementPlay { Accuracy = 93, Stars = 5 },
            };
            Assert.That(SongDetails.GetAccuracyGap(players, players[0]), Is.EqualTo(3));
            Assert.That(SongDetails.GetAccuracyGap(players, players[1]), Is.EqualTo(0.5));
            Assert.That(SongDetails.GetAccuracyGap(players, players[2]), Is.Null);
        }
    }
}
