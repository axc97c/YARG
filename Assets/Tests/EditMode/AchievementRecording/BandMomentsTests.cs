using NUnit.Framework;
using YARG.Achievements;

namespace YARG.Tests.EditMode
{
    public class BandMomentsTests
    {
        [Test]
        public void StarPowerHasToOverlap()
        {
            var band = new BandMoments(2, _ => true);
            band.SetStarPower(0, true);
            band.SetStarPower(0, false);
            band.SetStarPower(1, true);
            Assert.That(band.StarPower, Is.Zero);

            band.SetStarPower(0, true);
            band.SetStarPower(1, false);
            Assert.That(band.StarPower, Is.EqualTo(2));
        }

        [Test]
        public void StreakIsTheLongestEveryoneHadAtOnce()
        {
            var band = new BandMoments(2, _ => true);
            band.SetStreak(0, 40);
            Assert.That(band.Streak, Is.Zero);

            band.SetStreak(1, 30);
            band.SetStreak(1, 0);
            band.SetStreak(0, 60);
            band.SetStreak(1, 20);
            Assert.That(band.Streak, Is.EqualTo(30));
        }

        [Test]
        public void PlayersWhoDroppedOutArentWaitedFor()
        {
            bool playing = true;
            var band = new BandMoments(3, player => player != 1 || playing);
            band.SetStarPower(0, true);
            band.SetStreak(0, 50);
            band.SetStreak(2, 50);
            playing = false;
            band.SetStarPower(2, true);
            band.SetStreak(2, 51);

            Assert.That(band.StarPower, Is.EqualTo(2));
            Assert.That(band.Streak, Is.EqualTo(50));
        }
    }
}
