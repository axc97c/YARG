using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Guitar;

namespace YARG.Tour
{
    /// <summary>
    /// Follows one song of a run: health, the objective and what is needed for goals. It gets everything from the
    /// engine's events, and doesn't change the song itself.
    /// </summary>
    public class TourPerformance
    {
        public readonly TourObjectiveTracker Objective;
        public readonly float MaxHealth;

        public float Health { get; private set; }
        public float LowestHealth { get; private set; }
        public bool  Revived { get; private set; }

        /// <summary>Health ran out. Raised once, and the song has to stop.</summary>
        public event Action HealthEmpty;
        /// <summary>Health ran out, but a perk brought it back.</summary>
        public event Action HealthRevived;

        private readonly TourEffects  _effects;
        private readonly GuitarEngine _engine;
        private readonly float        _startStarPower;
        private readonly float        _damagePerNote;
        private readonly bool         _canRevive;
        private readonly List<float>  _solos = new();

        private int    _freeMisses;
        private int    _streak;
        private int    _hammerOns;
        private bool   _empty;
        private double _starPowerStart;
        private double _longestStarPower;

        /// <param name="run">With the song that is about to be played.</param>
        public TourPerformance(TourRun run, GuitarEngine engine, InstrumentDifficulty<GuitarNote> track, SyncTrack syncTrack,
            IReadOnlyList<Section> sections)
        {
            _effects = run.Effects;
            _engine = engine;
            _startStarPower = run.StartStarPower;
            _canRevive = !run.Revived && _effects.Has(TourEffectType.Revive);
            _freeMisses = _effects.Count(TourEffectType.FreeMisses);
            MaxHealth = run.MaxHealth;
            Health = run.Health;
            LowestHealth = Health;

            // Notes of a big rock ending can't be missed
            var notes = track.Notes.Where(note => !note.IsBigRockEnding).ToList();
            _damagePerNote = run.DamagePerPercent * 100 / Math.Max(1, notes.Count);
            Objective = new TourObjectiveTracker(run.Objective, _effects.Multiplier(TourEffectType.ObjectiveTargets), notes,
                syncTrack, sections);

            engine.OnNoteHit += (_, note) => HitNote(note);
            engine.OnNoteMissed += (_, note) => MissNote(note);
            engine.OnOverstrum += Overstrum;
            engine.OnSustainEnd += (note, time, _) => Objective.EndLongNote(note, time);
            engine.OnStarPowerStatus += ChangeStarPower;
            engine.OnStarPowerPhraseHit += _ => UpdateStarPower();
            engine.OnSoloEnd += solo => _solos.Add(solo.NoteCount == 0 ? 0 : 100f * solo.NotesHit / solo.NoteCount);
            UpdateStarPower();
        }

        private BaseStats Stats => _engine.BaseStats;

        private void HitNote(GuitarNote note)
        {
            _streak++;
            _hammerOns += note.IsStrum ? 0 : 1;
            foreach (var effect in _effects.Get(TourEffectType.StreakHealth))
            {
                if (_streak % effect.Streak == 0)
                {
                    Heal(effect.Value);
                }
            }

            Objective.HitNote(note, Stats.IsStarPowerActive);
            UpdateStarPower();
        }

        private void MissNote(GuitarNote note)
        {
            _streak = 0;
            Objective.MissNote(note);

            if (Stats.IsStarPowerActive && _effects.Has(TourEffectType.SafeStarPower))
            {
                return;
            }

            if (_freeMisses > 0)
            {
                _freeMisses--;
                return;
            }

            Damage(_damagePerNote);
        }

        private void Overstrum()
        {
            _streak = 0;
            Objective.Overstrum();
        }

        private void ChangeStarPower(bool active)
        {
            if (!active)
            {
                TrackLongestStarPower();
                UpdateStarPower();
                return;
            }

            // The bar hasn't started to drain yet
            bool full = Stats.StarPowerTickAmount >= _engine.TicksPerFullSpBar;
            _starPowerStart = _engine.CurrentTime;
            Objective.ActivateStarPower(full, Stats.ScoreMultiplier >= _engine.BaseParameters.MaxMultiplier * 2);
            if (full)
            {
                Heal(_effects.Sum(TourEffectType.FullActivationHealth));
            }
        }

        private void UpdateStarPower()
        {
            Objective.SetStarPowerEarned(Stats.TotalStarPowerBarsFilled + _startStarPower);
            Objective.SetStarPowerTime(Stats.TimeInStarPower);
            if (Stats.IsStarPowerActive)
            {
                TrackLongestStarPower();
            }
        }

        private void TrackLongestStarPower() =>
            _longestStarPower = Math.Max(_longestStarPower, _engine.CurrentTime - _starPowerStart);

        private void Heal(float amount)
        {
            if (!_empty)
            {
                Health = Math.Min(MaxHealth, Health + amount);
            }
        }

        private void Damage(float amount)
        {
            if (_empty)
            {
                return;
            }

            Health = Math.Max(0, Health - amount);
            LowestHealth = Math.Min(LowestHealth, Health);
            if (Health > 0)
            {
                return;
            }

            if (_canRevive && !Revived)
            {
                Revived = true;
                Health = Math.Min(MaxHealth, _effects.Get(TourEffectType.Revive).Max(effect => effect.Value));
                HealthRevived?.Invoke();
                return;
            }

            _empty = true;
            HealthEmpty?.Invoke();
        }

        /// <summary>The result, for when the song was played to the end.</summary>
        /// <param name="fullCrowdMeter">Whether the crowd meter ended full.</param>
        public TourSongStats GetStats(bool fullCrowdMeter)
        {
            UpdateStarPower();
            return new TourSongStats
            {
                // Gold stars don't pay more
                Stars = Math.Min(5, (int) Stats.Stars),
                Percent = Stats.Percent * 100,
                Score = Stats.TotalScore,
                Notes = Stats.NotesHit,
                HammerOns = _hammerOns,
                Activations = Stats.StarPowerActivationCount,
                StarPowerSeconds = (float) _longestStarPower,
                BestStreak = Stats.MaxCombo,
                Solos = _solos,
                FullCrowdMeter = fullCrowdMeter,
                Objective = Objective.Share,
                Health = Health,
                LowestHealth = LowestHealth,
                Revived = Revived,
                StarPowerLeft = Math.Min(1, (float) _engine.GetStarPowerBarAmount()),
            };
        }
    }
}
