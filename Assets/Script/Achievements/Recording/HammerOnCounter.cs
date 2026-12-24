namespace YARG.Achievements
{
    /// <summary>
    /// Counts the hammer-ons and pull-offs a player hits, and those that were strummed as well. The guitar engine
    /// accepts a strum for one just before or after it is fretted, and doesn't tell which way it was hit.
    /// </summary>
    public class HammerOnCounter
    {
        // In song time, like the times given to the methods
        private readonly double _strumLeniency;
        private readonly double _hammerOnLeniency;

        private int _strummed;

        // The latest strum, as long as it hasn't been used for a note
        private bool   _strumWaiting;
        private double _strumTime;
        // It came just after a hammer-on, so it belongs to that one unless it hits another note at once
        private bool _strumIsLate;

        private bool   _lastIsHammerOn;
        private bool   _lastIsStrummed;
        private bool   _lastTakesStrum;
        private double _lastTime;

        public int Hit { get; private set; }

        public int Strummed => _strummed + (IsLateStrumNew ? 1 : 0);

        private bool IsLateStrumNew => _strumIsLate && _lastIsHammerOn && !_lastIsStrummed;

        /// <param name="strumLeniency">How long a strum waits for a note to be fretted.</param>
        /// <param name="hammerOnLeniency">How long after a hammer-on or tap a strum is ignored.</param>
        public HammerOnCounter(double strumLeniency, double hammerOnLeniency)
        {
            _strumLeniency = strumLeniency;
            _hammerOnLeniency = hammerOnLeniency;
        }

        public void OnStrum(double time)
        {
            UseLateStrum();
            _strumWaiting = true;
            _strumTime = time;
            _strumIsLate = _lastTakesStrum && time <= _lastTime + _hammerOnLeniency;
            // Only one strum is ignored
            _lastTakesStrum = false;
        }

        /// <summary>Call after <see cref="OnStrum"/> when both happen at the same time.</summary>
        public void OnNoteHit(double time, bool isHammerOn, bool isTap)
        {
            if (time > _strumTime)
            {
                UseLateStrum();
            }

            bool isStrummed = _strumWaiting && time <= _strumTime + _strumLeniency;
            _strumWaiting = false;
            _strumIsLate = false;

            if (isHammerOn)
            {
                Hit++;
                if (isStrummed)
                {
                    _strummed++;
                }
            }

            _lastIsHammerOn = isHammerOn;
            _lastIsStrummed = isStrummed;
            _lastTakesStrum = isHammerOn || isTap;
            _lastTime = time;
        }

        private void UseLateStrum()
        {
            if (!_strumIsLate)
            {
                return;
            }

            if (IsLateStrumNew)
            {
                _strummed++;
                _lastIsStrummed = true;
            }

            _strumIsLate = false;
            _strumWaiting = false;
        }
    }
}
