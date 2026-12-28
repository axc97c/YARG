using UnityEngine;

namespace YARG.Venue.VenueCamera
{
    /// <summary>A change of how much a camera sees during a shot. It never sees more than it does without.</summary>
    public readonly struct CameraZoom
    {
        public static readonly CameraZoom None = new(0, 0, 1f, true);

        private readonly double _start;
        private readonly double _length;
        private readonly float  _nearest;
        private readonly bool   _isIn;

        /// <param name="nearest">The share of the view that is seen when it is zoomed in.</param>
        public CameraZoom(double start, double length, float nearest, bool isIn)
        {
            (_start, _length, _nearest, _isIn) = (start, length, nearest, isIn);
        }

        /// <summary>The share of the view that is seen at a time in the song.</summary>
        public float At(double time)
        {
            float done = time < _start ? 0f : time >= _start + _length ? 1f : (float) ((time - _start) / _length);
            return Mathf.SmoothStep(_isIn ? 1f : _nearest, _isIn ? _nearest : 1f, done);
        }
    }
}
