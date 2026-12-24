using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Vocals;
using YARG.Core.Engine.Vocals.Engines;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Gameplay.Player;
using YARG.Player;

namespace YARG.Achievements
{
    /// <summary>Follows what one person does during a song, as far as the engine doesn't remember it.</summary>
    public class PlayerRecorder
    {
        private const Modifier HAMMER_ON_MODIFIERS = Modifier.AllStrums | Modifier.AllHopos | Modifier.AllTaps |
            Modifier.HoposToTaps | Modifier.TapsToHopos;

        private readonly BaseEngine  _engine;
        private readonly BandMoments _band;
        private readonly int         _index;

        // The engine keeps updating these, so the results are also right for a solo that is still going on
        private readonly List<SoloSection> _solos = new();

        private double? _starPowerStart;
        private double  _longestStarPower;

        private readonly HammerOnCounter _hammerOns;
        private readonly IReadOnlyList<GameInput> _inputs;
        private int _nextInput;
        private int _upStrums;
        private int _downStrums;

        private int _phrases;
        private int _topPhrases;
        private readonly HashSet<uint> _percussionHit = new();

        public BasePlayer Player { get; }

        /// <param name="index">The player's place in <paramref name="band"/>.</param>
        public PlayerRecorder(BasePlayer player, int index, BandMoments band)
        {
            Player = player;
            _engine = player.BaseEngine;
            _band = band;
            _index = index;

            _engine.OnSoloStart += _solos.Add;
            _engine.OnStarPowerStatus += OnStarPower;
            _engine.OnComboIncrement += _ => _band.SetStreak(_index, _engine.BaseStats.ComboInBandUnits);
            _engine.OnComboReset += () => _band.SetStreak(_index, 0);

            switch (_engine)
            {
                case GuitarEngine guitar:
                    _inputs = player.ReplayInputs;
                    _hammerOns = new HammerOnCounter(guitar.GetStrumLeniencyTimer().SpeedAdjustedThreshold,
                        guitar.GetHopoLeniencyTimer().SpeedAdjustedThreshold);
                    guitar.OnNoteHit += OnGuitarNoteHit;
                    break;
                case VocalsEngine vocals:
                    vocals.OnNoteHit += OnVocalNoteHit;
                    if (vocals is PartyVocalsCoordinatorEngine party)
                    {
                        // Phrases without notes also have the top grade here, but no results
                        party.OnPartyVocalsPhrase += (grade, parts, _) => CountPhrase(parts.Count > 0, grade != PhraseGrade.Miss);
                    }
                    else
                    {
                        // The same limit as VocalsPlayerHUD has for "Awesome!"
                        vocals.OnPhraseHit += (percent, _, _) => CountPhrase(true, percent >= 1);
                    }
                    break;
            }
        }

        private void OnStarPower(bool active)
        {
            _band.SetStarPower(_index, active);
            if (active)
            {
                _starPowerStart ??= _engine.CurrentTime;
            }
            else
            {
                EndStarPower(_engine.CurrentTime);
            }
        }

        private void EndStarPower(double time)
        {
            if (_starPowerStart is { } start)
            {
                _longestStarPower = Math.Max(_longestStarPower, time - start);
                _starPowerStart = null;
            }
        }

        private void OnGuitarNoteHit(int index, GuitarNote note)
        {
            // The input that hits a note is in the list before the engine sees it
            ReadStrums(_engine.CurrentTime);
            // Anything goes in a big rock ending
            if (!note.IsBigRockEnding)
            {
                _hammerOns.OnNoteHit(_engine.CurrentTime, note.IsHopo, note.IsTap);
            }
        }

        private void ReadStrums(double until)
        {
            for (; _nextInput < _inputs.Count && _inputs[_nextInput].Time <= until; _nextInput++)
            {
                var input = _inputs[_nextInput];
                var action = input.GetAction<GuitarAction>();
                if (action is not (GuitarAction.StrumUp or GuitarAction.StrumDown) || !input.Button)
                {
                    continue;
                }

                _hammerOns.OnStrum(input.Time);
                if (action == GuitarAction.StrumUp)
                {
                    _upStrums++;
                }
                else
                {
                    _downStrums++;
                }
            }
        }

        private void OnVocalNoteHit(int index, VocalNote note)
        {
            if (note.IsPercussion)
            {
                _percussionHit.Add(note.Tick);
            }
        }

        private void CountPhrase(bool isSung, bool isTop)
        {
            if (isSung)
            {
                _phrases++;
                _topPhrases += isTop ? 1 : 0;
            }
        }

        /// <summary>Fills in what this player did, once the song is over.</summary>
        public void AddDetails(AchievementPlay play, double songLength)
        {
            var stats = _engine.BaseStats;
            // The song goes on for a moment after its length
            EndStarPower(Math.Min(_engine.CurrentTime, songLength));

            play.Stars = (int) StarAmountHelper.GetStarsFromInt((int) Player.Stars);
            play.Accuracy = stats.Percent * 100;
            play.Score = Player.Score;
            play.FullCombo = Player.IsFc;
            play.Streak = stats.MaxCombo;

            // Reviving someone costs star power as well, but doesn't start it
            play.StarPowerUses = stats.StarPowerActivationCount + stats.StarPowerRevives;
            play.StarPowerSeconds = _longestStarPower;
            play.StarPowerLeft = _engine.GetStarPowerBarAmount() * 100;
            play.Revives = stats.StarPowerRevives;
            play.WorstSolo = SongDetails.GetWorstSolo(_solos);
            play.PerfectSolo = SongDetails.GetPerfectSolo(_solos);

            var profile = Player.Player.Profile;
            play.LeftyFlip = profile.LeftyFlip;
            play.WrongController = IsWrongController(Player.Player);

            switch (Player)
            {
                case TrackPlayer<GuitarEngine, GuitarNote>:
                    AddGuitarDetails(play, profile);
                    break;
                case TrackPlayer<DrumsEngine, DrumNote> drums:
                    play.Kicks = GetKicks(drums.NoteTrack.Notes);
                    // Drummers can only start it by hitting the end of a fill
                    play.FillUses = stats.StarPowerActivationCount;
                    break;
                case VocalsPlayer:
                    AddVocalDetails(play);
                    break;
            }
        }

        private void AddGuitarDetails(AchievementPlay play, YargProfile profile)
        {
            ReadStrums(double.MaxValue);
            if (_upStrums + _downStrums > 0)
            {
                play.UpStrums = (double) _upStrums / (_upStrums + _downStrums) * 100;
            }

            if ((profile.CurrentModifiers & HAMMER_ON_MODIFIERS) == 0)
            {
                play.HammerOns = _hammerOns.Hit;
                play.HammerOnsStrummed = _hammerOns.Strummed;
            }
        }

        private static double? GetKicks(List<DrumNote> notes)
        {
            int hit = 0;
            int total = 0;
            foreach (var chord in notes)
            {
                foreach (var note in chord.AllNotes)
                {
                    // Kicks have the same number on four and five lane drums
                    if (note.Pad == (int) FourLaneDrumPad.Kick && !note.IsBigRockEnding)
                    {
                        total++;
                        hit += note.WasHit ? 1 : 0;
                    }
                }
            }

            return total == 0 ? null : (double) hit / total * 100;
        }

        private void AddVocalDetails(AchievementPlay play)
        {
            if (_phrases > 0)
            {
                play.TopPhrases = (double) _topPhrases / _phrases * 100;
            }

            var container = (EngineManager.EngineContainer<VocalNote, VocalsEngineParameters, VocalsStats>) Player.EngineContainer;
            play.PerfectPercussion = SongDetails.CountPerfectPercussion(
                container.InstrumentDifficulty.Notes.SelectMany(phrase => phrase.ChildNotes)
                    .Select(note => (note.Tick, note.IsPercussion)),
                _percussionHit);
        }

        /// <summary>Whether a guitar part was played on something else; null for other instruments.</summary>
        private static bool? IsWrongController(YargPlayer player)
        {
            if (player.Profile.GameMode is not (GameMode.FiveFretGuitar or GameMode.SixFretGuitar))
            {
                return null;
            }

            // Plastic guitars are a kind of device of their own
            var controllers = player.DeviceInfo.Controllers;
            return controllers.Count > 0 && controllers.All(controller => controller is Gamepad or Keyboard);
        }
    }
}
