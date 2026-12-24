using System;
using YARG.Core.Chart;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Guitar.Engines;

namespace YARG.Tour
{
    /// <summary>
    /// The normal guitar engine with what perks and upgrades change about star power. Everything else in Tour only watches
    /// the engine.
    /// </summary>
    public class TourGuitarEngine : YargFiveFretGuitarEngine
    {
        private readonly float _start;
        private readonly float _gain;
        private readonly float _drain;

        /// <summary>Drain that was given back is counted in whole ticks, so the rest waits for the next update.</summary>
        private double _remainder;

        public TourGuitarEngine(InstrumentDifficulty<GuitarNote> chart, SyncTrack syncTrack, GuitarEngineParameters parameters,
            bool isBot, TourRun run) : base(chart, syncTrack, parameters, isBot)
        {
            var effects = run.Effects;
            _start = effects.Has(TourEffectType.NoStarPower) ? 0 : run.StartStarPower;
            _gain = effects.Multiplier(TourEffectType.StarPowerGain) - 1;
            _drain = Math.Max(0.01f, effects.Multiplier(TourEffectType.StarPowerDrain));

            OnStarPowerPhraseHit += _ => GainStarPower((uint) Math.Max(0, Math.Round(TicksPerQuarterSpBar * _gain)));
            FillAtStart();
        }

        public override void Reset(bool keepCurrentButtons = false)
        {
            base.Reset(keepCurrentButtons);
            FillAtStart();
        }

        private void FillAtStart()
        {
            _remainder = 0;
            BaseStats.StarPowerTickAmount = (uint) (TicksPerFullSpBar * _start);
        }

        protected override void UpdateStarPower()
        {
            if (!BaseStats.IsStarPowerActive || _drain == 1)
            {
                base.UpdateStarPower();
                return;
            }

            // Give the difference with the normal drain back before it is taken, so star power doesn't run out too early
            uint ticks = SyncTrack.QuarterTickToMeasureTick(CurrentTick) - StarPowerTickPosition;
            double change = ticks * (1 - _drain) + _remainder;
            int whole = (int) Math.Floor(change);
            _remainder = change - whole;
            BaseStats.StarPowerTickAmount = (uint) Math.Max(0, BaseStats.StarPowerTickAmount + whole);

            base.UpdateStarPower();

            if (BaseStats.IsStarPowerActive)
            {
                StarPowerTickEndPosition = StarPowerTickPosition + (uint) Math.Ceiling(BaseStats.StarPowerTickAmount / _drain);
                StarPowerEndTime = SyncTrack.FindMinTimeForMeasureTick(StarPowerTickEndPosition);
            }
        }
    }
}
