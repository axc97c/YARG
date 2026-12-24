using System;

namespace YARG.Achievements
{
    /// <summary>Follows what everyone in a band manages at the same time.</summary>
    public class BandMoments
    {
        private readonly bool[] _hasStarPower;
        private readonly int[]  _streaks;
        private readonly Func<int, bool> _isPlaying;

        /// <summary>The number of players the time they all had star power running; 0 if they never did.</summary>
        public int StarPower { get; private set; }
        /// <summary>The longest streak everyone was on at once.</summary>
        public int Streak { get; private set; }

        /// <param name="isPlaying">Whether a player is still there. The others don't wait for one who dropped out.</param>
        public BandMoments(int players, Func<int, bool> isPlaying)
        {
            _hasStarPower = new bool[players];
            _streaks = new int[players];
            _isPlaying = isPlaying;
        }

        public void SetStarPower(int player, bool active)
        {
            _hasStarPower[player] = active;
            if (!active)
            {
                return;
            }

            int count = 0;
            for (int i = 0; i < _hasStarPower.Length; i++)
            {
                if (_isPlaying(i))
                {
                    if (!_hasStarPower[i])
                    {
                        return;
                    }

                    count++;
                }
            }

            StarPower = Math.Max(StarPower, count);
        }

        // Called for every note
        public void SetStreak(int player, int streak)
        {
            _streaks[player] = streak;
            if (streak <= Streak)
            {
                return;
            }

            int shortest = streak;
            for (int i = 0; i < _streaks.Length; i++)
            {
                if (_streaks[i] < shortest && _isPlaying(i))
                {
                    shortest = _streaks[i];
                }
            }

            Streak = Math.Max(Streak, shortest);
        }
    }
}
