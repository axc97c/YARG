using System.Collections.Generic;

namespace YARG.Remote
{
    /// <summary>
    /// One change of a control on the virtual gamepad, at the chart time the engine should judge it at.
    /// </summary>
    public readonly struct RemoteInputEvent
    {
        public readonly double Time;
        public readonly string Control;
        public readonly float  Value;

        public RemoteInputEvent(double time, string control, float value)
        {
            Time = time;
            Control = control;
            Value = value;
        }
    }

    /// <summary>
    /// Timed inputs waiting for their moment in the song. Doesn't use Unity, so that it can be tested without a song.
    /// </summary>
    public class RemoteInputQueue
    {
        private readonly List<RemoteInputEvent> _events = new();

        public int Queued => _events.Count;
        public int Sent { get; private set; }

        /// <summary>
        /// How many of the sent events came too late to be judged at the time they asked for.
        /// </summary>
        public int Late { get; private set; }

        /// <summary>
        /// Adds an event in time order, after any others at the same time.
        /// </summary>
        public void Add(RemoteInputEvent input)
        {
            int index = _events.Count;
            while (index > 0 && _events[index - 1].Time > input.Time)
            {
                index--;
            }

            _events.Insert(index, input);
        }

        public void Clear()
        {
            _events.Clear();
            Sent = 0;
            Late = 0;
        }

        /// <summary>
        /// Takes the next event if its time has come.
        /// </summary>
        /// <param name="now">The current input system time.</param>
        /// <param name="chartNow">The chart time at <paramref name="now"/>.</param>
        /// <param name="lastUpdate">
        /// The chart time the engine has already reached. It can't go back, so older events are moved up to it.
        /// </param>
        /// <param name="timestamp">The input system time to send the event with.</param>
        public bool TryTakeDue(double now, double chartNow, double lastUpdate, double songSpeed,
            out RemoteInputEvent input, out double timestamp)
        {
            input = default;
            timestamp = default;
            if (_events.Count == 0 || _events[0].Time > chartNow)
            {
                return false;
            }

            input = _events[0];
            _events.RemoveAt(0);
            Sent++;

            double time = input.Time;
            if (time < lastUpdate)
            {
                time = lastUpdate;
                Late++;
            }

            timestamp = GetTimestamp(time, now, chartNow, songSpeed);
            return true;
        }

        /// <summary>
        /// Converts a chart time to an input system time, given a moment at which both are known.
        /// </summary>
        public static double GetTimestamp(double chartTime, double now, double chartNow, double songSpeed)
        {
            return now - (chartNow - chartTime) / songSpeed;
        }
    }
}
