using NUnit.Framework;
using YARG.Achievements;

namespace YARG.Tests.EditMode
{
    public class SetlistTrackerTests
    {
        private SetlistTracker _show;

        [SetUp]
        public void SetUp() => _show = new SetlistTracker();

        /// <summary>Plays one song of a show of three songs, each 10 minutes long.</summary>
        private SetlistResult Play(int index, bool counts = true, bool paused = false)
        {
            _show.StartSong(index);
            return _show.FinishSong(index, 3, counts, paused, 10);
        }

        [Test]
        public void TheLastSongFinishesTheShow()
        {
            Assert.That(Play(0).AllFinished, Is.False);
            Assert.That(Play(1).Minutes, Is.Null);

            var result = Play(2);
            Assert.That(result.AllFinished, Is.True);
            Assert.That(result.Minutes, Is.EqualTo(30));
        }

        [Test]
        public void PausingOnlyLosesTheMinutes()
        {
            Play(0);
            Play(1, paused: true);

            var result = Play(2);
            Assert.That(result.AllFinished, Is.True);
            Assert.That(result.Minutes, Is.Null);
        }

        [Test]
        public void RestartingOnlyLosesTheMinutes()
        {
            Play(0);
            _show.StartSong(1);
            Play(1);

            var result = Play(2);
            Assert.That(result.AllFinished, Is.True);
            Assert.That(result.Minutes, Is.Null);
        }

        [Test]
        public void SkippedSongsArentFinished()
        {
            Play(0);
            _show.StartSong(1);

            var result = Play(2);
            Assert.That(result.AllFinished, Is.False);
            Assert.That(result.Minutes, Is.Null);
        }

        [Test]
        public void SongsThatDontCountArentFinished()
        {
            Play(0);
            Play(1, counts: false);
            Assert.That(Play(2).AllFinished, Is.False);
        }

        [Test]
        public void PlayingTheFirstSongAgainStartsOver()
        {
            Play(0);
            Play(1, paused: true);
            Play(0);
            Play(1);
            Assert.That(Play(2).Minutes, Is.EqualTo(30));
        }

        [Test]
        public void TheLastSongAgainIsntAnotherFinishedShow()
        {
            Play(0);
            Play(1);
            Play(2);

            var result = Play(2);
            Assert.That(result.AllFinished, Is.False);
            Assert.That(result.Minutes, Is.Null);
        }
    }
}
