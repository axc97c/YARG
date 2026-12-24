namespace YARG.Achievements
{
    public struct SetlistResult
    {
        /// <summary>This song was the last of a setlist of which every song was finished, in order.</summary>
        public bool    AllFinished;
        /// <summary>Length of that setlist, if nothing in it was paused, failed or started again.</summary>
        public double? Minutes;
    }

    /// <summary>Follows a setlist over all of its songs.</summary>
    public class SetlistTracker
    {
        private int    _finished;
        private double _minutes;
        private bool   _isUnbroken;
        private bool   _isPlaying;

        /// <summary>Also call this when a song starts again.</summary>
        public void StartSong(int index)
        {
            if (index == 0)
            {
                // A new setlist. Starting its first song again comes down to the same.
                _finished = 0;
                _minutes = 0;
                _isUnbroken = true;
            }
            else if (_isPlaying || index != _finished)
            {
                // A song that was failed also has to start again to count
                _isUnbroken = false;
            }

            _isPlaying = true;
        }

        /// <param name="count">The number of songs in the setlist.</param>
        /// <param name="counts">Whether this song counts for achievements.</param>
        public SetlistResult FinishSong(int index, int count, bool counts, bool paused, double minutes)
        {
            _isPlaying = false;
            if (!counts || index != _finished)
            {
                _isUnbroken = false;
                return default;
            }

            _finished++;
            _minutes += minutes;
            _isUnbroken &= !paused;
            bool allFinished = _finished == count;
            return new SetlistResult
            {
                AllFinished = allFinished,
                Minutes = allFinished && _isUnbroken ? _minutes : null,
            };
        }
    }
}
