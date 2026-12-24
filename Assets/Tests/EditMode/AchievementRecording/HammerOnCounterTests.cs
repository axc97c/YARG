using NUnit.Framework;
using YARG.Achievements;

namespace YARG.Tests.EditMode
{
    public class HammerOnCounterTests
    {
        // Close to what the default engine presets use
        private HammerOnCounter _counter;

        [SetUp]
        public void SetUp() => _counter = new HammerOnCounter(0.05, 0.08);


        [Test]
        public void TappedHammerOnsArentStrummed()
        {
            _counter.OnStrum(1);
            _counter.OnNoteHit(1, false, false);
            _counter.OnNoteHit(1.03, true, false);
            _counter.OnNoteHit(1.2, true, false);

            Assert.That(_counter.Hit, Is.EqualTo(2));
            Assert.That(_counter.Strummed, Is.Zero);
        }

        [Test]
        public void StrumThatHitsAHammerOnCounts()
        {
            _counter.OnStrum(1);
            _counter.OnNoteHit(1, true, false);

            Assert.That(_counter.Strummed, Is.EqualTo(1));
        }

        [Test]
        public void StrumJustBeforeFrettingCounts()
        {
            _counter.OnStrum(1);
            _counter.OnNoteHit(1.04, true, false);
            _counter.OnStrum(2);
            _counter.OnNoteHit(2.2, true, false);

            Assert.That(_counter.Hit, Is.EqualTo(2));
            Assert.That(_counter.Strummed, Is.EqualTo(1));
        }

        [Test]
        public void StrumJustAfterwardsCountsOnce()
        {
            _counter.OnNoteHit(1, true, false);
            _counter.OnStrum(1.05);
            Assert.That(_counter.Strummed, Is.EqualTo(1));

            _counter.OnStrum(1.06);
            _counter.OnNoteHit(1.3, true, false);
            Assert.That(_counter.Strummed, Is.EqualTo(1));

            _counter.OnStrum(1.6);
            Assert.That(_counter.Strummed, Is.EqualTo(1));
        }

        [Test]
        public void StrumOfTheNextNoteDoesntCountForTheHammerOnBeforeIt()
        {
            _counter.OnNoteHit(1, true, false);
            _counter.OnStrum(1.06);
            _counter.OnNoteHit(1.06, false, false);

            Assert.That(_counter.Hit, Is.EqualTo(1));
            Assert.That(_counter.Strummed, Is.Zero);
        }

        [Test]
        public void StrumOnTheNextHammerOnCountsForThatOne()
        {
            _counter.OnNoteHit(1, true, false);
            _counter.OnStrum(1.06);
            _counter.OnNoteHit(1.06, true, false);
            _counter.OnStrum(1.08);

            Assert.That(_counter.Hit, Is.EqualTo(2));
            Assert.That(_counter.Strummed, Is.EqualTo(1));
        }

        [Test]
        public void TapNotesAreNeither()
        {
            _counter.OnNoteHit(1, false, true);
            _counter.OnStrum(1.05);
            _counter.OnNoteHit(1.08, true, false);

            Assert.That(_counter.Hit, Is.EqualTo(1));
            Assert.That(_counter.Strummed, Is.Zero);
        }
    }
}
