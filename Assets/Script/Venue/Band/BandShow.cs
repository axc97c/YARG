using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Venue.Characters;
using YARG.Venue.VenueCamera;
using BaseGenre = YARG.Song.Genrelizer.BaseGenre;
using CameraCutConstraint = YARG.Core.Chart.CameraCutEvent.CameraCutConstraint;
using CameraCutPriority = YARG.Core.Chart.CameraCutEvent.CameraCutPriority;
using CameraCutSubject = YARG.Core.Chart.CameraCutEvent.CameraCutSubject;
using CharacterState = YARG.Core.Chart.Events.CharacterState;
using CharacterStateType = YARG.Core.Chart.Events.CharacterState.CharacterStateType;
using CharacterType = YARG.Venue.Characters.VenueCharacter.CharacterType;

namespace YARG.Venue
{
    /// <summary>
    /// Works out from the sections, beats and singing of a song what a band and its cameras would do in it, for songs that do
    /// not say so themselves. The same song always gets the same show.
    /// </summary>
    /// <remarks>
    /// After stage_show.cpp of GXNova Launcher, Copyright (c) 2026 Gustavo Garcia, MIT License. Its numbers come from what the
    /// songs of the Guitar Hero games do. See Assets/StreamingAssets/GXNova-License.txt.
    /// </remarks>
    public class BandShow
    {
        public enum Part
        {
            Quiet, Intro, Verse, PreChorus, Chorus, Bridge, Solo, Breakdown, Interlude, Outro
        }

        private enum MoveGroup
        {
            Verse, Chorus, Calm, Solo
        }

        public enum Style
        {
            Metal, Punk, Rock, Pop
        }

        // In seconds
        private const double PAUSE = 4;       // without singing, after which a singer lowers the microphone
        private const double BREATH = 1.2;    // too short to count as one
        private const double WAIT_END = 1.5;  // before the first note
        private const double MIN_SHOT = 1.2;
        private const double MAX_SHOT = 6;
        private const double MIN_LAST_SHOT = 1;
        private const double CHEER_DELAY = 0.7; // after the last note, before the band turns to the crowd
        private const double CHEER = 7;         // how much of that has to be seen
        private const double CHEER_LENGTH = 10; // how long the moves for it are
        private const double GESTURE_DELAY = 0.6, GESTURE = 12, MIN_GESTURE = 6, REST = 6; // for drummers
        private const double READY = 1;         // before drummers have to play again

        private const int SECTION_BEATS = 32; // for songs without sections
        private const int COUNT_IN = 4;

        // In this order, as a "pre-chorus" has a chorus in its name
        private static readonly (Part Part, string[] Words)[] SECTION_NAMES =
        {
            (Part.Solo,       new[] { "solo", "lead", "shred" }),
            (Part.PreChorus,  new[] { "pre-ch", "pre ch", "prech", "pre-hook", "pre hook", "pre-co", "pre co", "build" }),
            (Part.Chorus,     new[] { "chorus", "hook", "refrain" }),
            (Part.Verse,      new[] { "verse", "strophe", "couplet" }),
            (Part.Bridge,     new[] { "bridge", "middle" }),
            (Part.Breakdown,  new[] { "break", "djent", "mosh" }),
            (Part.Intro,      new[] { "intro", "start" }),
            (Part.Outro,      new[] { "outro", "ending", "final", "coda" }),
            (Part.Interlude,  new[] { "interlud", "instrumental", "riff", "jam", "ambient", "clean" }),
        };

        private readonly List<Beatline>                     _beats;
        private readonly List<(double Time, Part Part)>     _parts = new();
        private readonly List<(double Start, double End)>   _sung  = new();
        private readonly List<GuitarNote>                   _guitar;
        private readonly bool                               _hasDrums;
        private readonly bool                               _hasHarmonies;
        private readonly double                             _end;
        private readonly double                             _firstNote, _lastNote;
        private readonly List<double>                       _drums; // when the drummer has something to hit
        private readonly int                                _seed;
        private readonly List<double>                       _beatTimes;
        private readonly double                             _tempo = 120; // beats per minute, on average
        private readonly Dictionary<CharacterType, double>               _starts = new(); // the first notes
        private readonly Dictionary<CharacterType, List<CharacterState>> _cues   = new();

        public Style SongStyle { get; }

        /// <summary>When the band has won, and when it has been seen doing so.</summary>
        public double WinStart { get; private set; }
        public double WinEnd   { get; private set; }

        public BandShow(SongChart chart, BaseGenre genre, int seed)
        {
            _seed = seed;
            _beats = chart.SyncTrack.Beatlines.Where(beat => beat.Type != BeatlineType.Weak).ToList();
            _end = _beats.Count > 0 ? _beats[^1].Time : 0;
            _guitar = chart.FiveFretGuitar.TryGetDifficulty(Difficulty.Expert, out var guitar)
                ? guitar.Notes
                : new List<GuitarNote>();
            _beatTimes = _beats.Select(beat => beat.Time).ToList();
            if (_beats.Count > 1)
            {
                _tempo = 60 * (_beats.Count - 1) / (_end - _beats[0].Time);
            }

            _starts[CharacterType.Guitar] = chart.FiveFretGuitar.GetFirstNoteStartTime();
            _starts[CharacterType.Bass] = chart.FiveFretBass.GetFirstNoteStartTime();
            _cues[CharacterType.Guitar] = chart.FiveFretGuitar.Animations.CharacterStates;
            _cues[CharacterType.Bass] = chart.FiveFretBass.Animations.CharacterStates;
            _cues[CharacterType.Vocals] = chart.Vocals.Animations.CharacterStates;
            _hasDrums = !chart.ProDrums.IsEmpty;
            _drums = chart.ProDrums.Animations.AnimationEvents.Select(hit => hit.Time).ToList();
            if (chart.ProDrums.TryGetDifficulty(Difficulty.Expert, out var drums))
            {
                _drums.AddRange(drums.Notes.Select(note => note.Time));
            }

            _drums.Sort();
            _firstNote = chart.GetFirstNoteStartTime();
            _lastNote = chart.GetLastNoteEndTime();
            _hasHarmonies = !chart.Harmony.IsEmpty;
            SongStyle = genre switch
            {
                BaseGenre.Metal => Style.Metal,
                BaseGenre.Punk  => Style.Punk,
                BaseGenre.Rock  => Style.Rock,
                _               => Style.Pop,
            };

            FindSinging(chart);
            FindParts(chart.Sections);
            SetSongEnd(_end);
        }

        /// <summary>
        /// Lets the band celebrate until the time, or longer if that is too soon after the last note. Must be called before
        /// anything is made for the band to do.
        /// </summary>
        public void SetSongEnd(double time)
        {
            WinEnd = Math.Max(time, _lastNote + CHEER_DELAY + CHEER);
            WinStart = Math.Max(WinEnd - CHEER_LENGTH, _lastNote + CHEER_DELAY);
        }

        public Part PartAt(double time)
        {
            var part = _parts[0].Part;
            foreach (var (start, next) in _parts)
            {
                if (start > time + 0.1)
                {
                    break;
                }

                part = next;
            }

            return part;
        }

        /// <summary>Whether nothing is sung for so long around the time that a singer would lower the microphone.</summary>
        public bool IsSilent(double time)
        {
            double before = double.NegativeInfinity, after = double.PositiveInfinity;
            foreach (var (start, end) in _sung)
            {
                if (start <= time && time <= end)
                {
                    return false;
                }

                if (end < time)
                {
                    before = end;
                }
                else
                {
                    after = start;
                    break;
                }
            }

            // It takes a moment to come down, and is up again in time
            return after - before >= PAUSE && time >= before + 0.7 && time < after - 0.8;
        }

        /// <summary>
        /// Cuts at the start of each section and every few beats in it, to those who have something to do there. The singer is
        /// only shown singing.
        /// </summary>
        public List<CameraCutEvent> CreateCameraCuts()
        {
            var random = new Random(_seed);
            var beats = FindCuts(random);
            var cuts = new List<CameraCutEvent>();
            var last = CameraCutSubject.Stage;
            string lastWho = null;
            for (int i = 0; i < beats.Count; i++)
            {
                var start = _beats[beats[i]];
                var end = i + 1 < beats.Count ? _beats[beats[i + 1]] : _beats[^1];
                bool sings = IsSungFor(start.Time, end.Time);
                bool solo = PartAt(start.Time) == Part.Solo && !sings;
                var subject = CameraCutSubject.Stage; // which the song starts with
                string who = "stage";
                for (int tries = 0; i > 0 && tries < 12; tries++)
                {
                    who = solo ? Pick(random, ("guitar", 42), ("stage", 30), ("drums", _hasDrums ? 17 : 6), ("bass", 11))
                        : sings ? Pick(random, ("vocals", 34), ("stage", 26), ("guitar", 16), ("drums", _hasDrums ? 13 : 5), ("bass", 11))
                        : Pick(random, ("stage", 34), ("guitar", 29), ("drums", _hasDrums ? 20 : 7), ("bass", 17));
                    subject = who switch
                    {
                        "guitar" => Pick(random, (CameraCutSubject.Guitar, 50), (CameraCutSubject.GuitarCloseup, 30)),
                        "bass"   => Pick(random, (CameraCutSubject.Bass, 67), (CameraCutSubject.BassCloseup, 25)),
                        "drums"  => Pick(random, (CameraCutSubject.Drums, 75), (CameraCutSubject.DrumsCloseupHead, 30)),
                        "vocals" => Pick(random, (CameraCutSubject.Vocals, 53), (CameraCutSubject.VocalsCloseup, 30)),
                        _ => Pick(random, (CameraCutSubject.Stage, 35), (CameraCutSubject.AllFar, 25),
                            (CameraCutSubject.AllNear, 30), (CameraCutSubject.AllBehind, 10)),
                    };
                    if (subject != last && (who != lastWho || random.Next(100) < 25))
                    {
                        break;
                    }
                }

                cuts.Add(new CameraCutEvent(CameraCutPriority.Normal, CameraCutConstraint.None, subject, start.Time,
                    end.Time - start.Time, start.Tick, end.Tick - start.Tick));
                last = subject;
                lastWho = who;
            }

            return cuts;
        }

        /// <summary>Shows the whole band once it has won.</summary>
        public CameraCutEvent CreateWinCut(SyncTrack sync) => new(CameraCutPriority.Normal, CameraCutConstraint.None,
            CameraCutSubject.Stage, WinStart, WinEnd - WinStart, sync.TimeToTick(WinStart),
            sync.TimeToTick(WinEnd) - sync.TimeToTick(WinStart));

        /// <summary>
        /// The zooms in some of the shots, in the order of the cuts: a quick one where a chorus, solo or breakdown starts and now
        /// and then elsewhere, or a slow one through a long shot.
        /// </summary>
        public List<CameraZoom> CreateZooms(IEnumerable<CameraCutEvent> cuts)
        {
            var random = new Random(_seed);
            return cuts.Select(cut =>
            {
                bool startsPart = _parts.Any(part => part.Part is Part.Chorus or Part.Solo or Part.Breakdown &&
                    Math.Abs(part.Time - cut.Time) < 0.3);
                if (startsPart || random.Next(100) < 9)
                {
                    return new CameraZoom(cut.Time + 0.2, 0.33, 0.92f, random.Next(100) < 85);
                }

                return cut.TimeLength > 3.5 && random.Next(100) < 22
                    ? new CameraZoom(cut.Time + 0.13, 1.67, 0.85f, random.Next(100) < 70)
                    : CameraZoom.None;
            }).ToList();
        }

        /// <summary>
        /// Lets the guitarist and bassist sing along in the choruses, unless harmonies already say who sings what. In metal
        /// they leave it to the singer.
        /// </summary>
        public List<PerformerEvent> CreateSingalongs()
        {
            var events = new List<PerformerEvent>();
            if (_hasHarmonies || _sung.Count == 0 || SongStyle == Style.Metal)
            {
                return events;
            }

            for (int i = 0; i < _parts.Count; i++)
            {
                if (_parts[i].Part == Part.Chorus)
                {
                    var start = _beats[BeatAt(_parts[i].Time)];
                    var end = i + 1 < _parts.Count ? _beats[BeatAt(_parts[i + 1].Time)] : _beats[^1];
                    events.Add(new PerformerEvent(PerformerEventType.Singalong, Performer.Guitar | Performer.Bass,
                        start.Time, end.Time - start.Time, start.Tick, end.Tick - start.Tick));
                }
            }

            return events;
        }

        /// <summary>
        /// The faces that one of the band makes when not singing. They change with the sections, and the guitarist's every few
        /// seconds in a solo.
        /// </summary>
        public List<(double Time, FaceMood Mood)> CreateMoods(CharacterType who)
        {
            var random = new Random(_seed + (int) who + 1);
            var moods = new List<(double Time, FaceMood Mood)>();
            for (int i = 0; i < _parts.Count; i++)
            {
                var (time, part) = _parts[i];
                double end = i + 1 < _parts.Count ? _parts[i + 1].Time : _end;
                while (true)
                {
                    var mood = PickMood(random, part, who);
                    if (mood == FaceMood.EyesClosed && moods.Count > 0 && moods[^1].Mood == mood)
                    {
                        mood = SongStyle == Style.Pop ? FaceMood.Relaxed : FaceMood.Frown;
                    }

                    moods.Add((time, mood));
                    time += mood == FaceMood.EyesClosed ? 3.5 + random.NextDouble() * 3.5
                        : part == Part.Solo && who == CharacterType.Guitar ? 6 + random.NextDouble() * 6
                        : mood == FaceMood.HardFrown ? 8 + random.NextDouble() * 4
                        : mood == FaceMood.Rocking ? double.PositiveInfinity // changes by itself
                        : 14 + random.NextDouble() * 12;
                    if (time + 2.5 > end)
                    {
                        break;
                    }
                }
            }

            moods.Add((WinStart, FaceMood.Happy));
            return moods;
        }

        private FaceMood PickMood(Random random, Part part, CharacterType who)
        {
            bool hard = SongStyle is Style.Metal or Style.Punk;
            bool pop = SongStyle == Style.Pop;
            bool drums = who == CharacterType.Drums;
            switch (part)
            {
                case Part.Solo when who == CharacterType.Guitar:
                    return hard ? Pick(random, (FaceMood.Teeth, 4), (FaceMood.HardFrown, 3), (FaceMood.Frown, 1))
                        : pop ? Pick(random, (FaceMood.EyesClosed, 3), (FaceMood.Teeth, 1), (FaceMood.Happy, 2))
                        : Pick(random, (FaceMood.Teeth, 3), (FaceMood.HardFrown, 2), (FaceMood.EyesClosed, 2), (FaceMood.Frown, 1));
                case Part.Solo:
                    return pop ? Pick(random, (FaceMood.Happy, 1), (FaceMood.Relaxed, 1))
                        : Pick(random, (FaceMood.Rocking, 3), (FaceMood.Frown, 1));
                case Part.Breakdown:
                    return pop ? Pick(random, (FaceMood.Relaxed, 1), (FaceMood.Frown, 1))
                        : Pick(random, (FaceMood.OpenMouth, 2), (FaceMood.Teeth, 2), (FaceMood.Rocking, 1));
                case Part.Chorus:
                    return hard ? Pick(random, (FaceMood.Rocking, 3), (FaceMood.OpenMouth, 2), (FaceMood.Frown, drums ? 0 : 1))
                        : pop ? Pick(random, (FaceMood.Happy, 4), (FaceMood.Relaxed, 1))
                        : Pick(random, (FaceMood.Rocking, 3), (FaceMood.OpenMouth, 1), (FaceMood.Happy, 2));
                case Part.Quiet or Part.Bridge or Part.Interlude:
                    return hard ? Pick(random, (FaceMood.Frown, 2), (FaceMood.Relaxed, 2), (FaceMood.EyesClosed, drums ? 0 : 1))
                        : Pick(random, (FaceMood.Relaxed, 4), (FaceMood.EyesClosed, drums ? 0 : 2));
                case Part.PreChorus:
                    return hard ? Pick(random, (FaceMood.Frown, 1), (FaceMood.Rocking, 1))
                        : Pick(random, (FaceMood.Relaxed, 2), (FaceMood.Frown, pop ? 0 : 1));
                default:
                    return hard ? FaceMood.Rocking
                        : pop ? Pick(random, (FaceMood.Relaxed, 4), (FaceMood.Happy, 1))
                        : Pick(random, (FaceMood.Rocking, 4), (FaceMood.Relaxed, 1));
            }
        }

        /// <summary>
        /// What the guitarist, bassist or singer does: a move for the verses, one for the choruses, one for the calm parts and
        /// one for solos and breakdowns, each their own. Artists that have moves of their own do those. The singer lowers the
        /// microphone in long pauses, unless it is on a stand, and the others wait for their first note. The song's own cues say
        /// how lively it is, if there are any. Drummers have null for when they play. After the song the band has won.
        /// </summary>
        public List<(double Time, BandMove Move)> CreateMoves(CharacterType who, string character, bool isWoman,
            IReadOnlyList<BandMove> allMoves)
        {
            var changes = who == CharacterType.Drums
                ? CreateGestures(allMoves)
                : CreateSongMoves(who, allMoves.Where(move => move.IsFor(character) && move.When == BandMove.Moment.Song).ToList());
            changes.Add((WinStart, PickEnding(BandMove.Moment.Win, who, character, allMoves)));
            return isWoman ? changes.Select(change => (change.Time, change.Move?.ForWomen)).ToList() : changes;
        }

        /// <summary>
        /// What one of the band does after the song. The guitarist's is random, and the others do what was captured with it if
        /// there is something for them.
        /// </summary>
        public BandMove PickEnding(BandMove.Moment moment, CharacterType who, string character, IReadOnlyList<BandMove> allMoves)
        {
            var kind = who switch
            {
                CharacterType.Guitar => BandMove.Kind.Guitar,
                CharacterType.Bass   => BandMove.Kind.Bass,
                CharacterType.Drums  => BandMove.Kind.Drums,
                _ => PickSinging(allMoves.Where(move => move.IsFor(character) && move.When == BandMove.Moment.Song).ToList()),
            };
            var random = new Random(_seed);
            var endings = allMoves.Where(move => move.When == moment).ToList();
            var leading = endings.Where(move => move.ForKind == BandMove.Kind.Guitar).ToList();
            string performance = leading[random.Next(leading.Count)].Performance;
            var own = endings.Where(move => move.ForKind == kind).ToList();
            return own.FirstOrDefault(move => move.Performance == performance) ?? own[random.Next(own.Count)];
        }

        /// <summary>
        /// Counts the song in if it leaves the time, and does something else than drumming in long breaks and once there is
        /// nothing left to hit.
        /// </summary>
        private List<(double Time, BandMove Move)> CreateGestures(IReadOnlyList<BandMove> allMoves)
        {
            var changes = new List<(double Time, BandMove Move)> { (0, null) };
            if (_drums.Count == 0)
            {
                return changes;
            }

            var random = new Random(_seed);
            var breaks = allMoves.Where(move => move.ForKind == BandMove.Kind.DrumsBreak).OrderBy(_ => random.Next()).ToList();
            var outros = allMoves.Where(move => move.ForKind == BandMove.Kind.DrumsOutro).OrderBy(_ => random.Next()).ToList();
            double free = 0;
            int first = BeatAt(_firstNote);
            if (first > COUNT_IN && _drums[0] > _firstNote - 0.1)
            {
                // The sticks go up in the beat before, and come back down after the last count
                double count = _beats[first - COUNT_IN - 1].Time;
                FillBreak(breaks, count);
                changes.Add((count, allMoves.First(move => move.ForKind == BandMove.Kind.DrumsCount)));
                free = Math.Min(_beats[first - 1].Time + 0.05, _beats[first].Time - 0.5);
                changes.Add((free, null));
            }

            foreach (double hit in _drums.TakeWhile(hit => hit < WinStart))
            {
                FillBreak(breaks, hit);
                free = Math.Max(free, hit);
            }

            FillBreak(outros, WinStart);
            return changes;

            void FillBreak(List<BandMove> gestures, double until)
            {
                double last = until - READY;
                for (double time = free + GESTURE_DELAY; last - time >= MIN_GESTURE; time += GESTURE + REST)
                {
                    changes.Add((time, gestures[0]));
                    changes.Add((Math.Min(time + GESTURE, last), null));
                    gestures.Add(gestures[0]); // the others come first
                    gestures.RemoveAt(0);
                }
            }
        }

        private List<(double Time, BandMove Move)> CreateSongMoves(CharacterType who, List<BandMove> moves)
        {
            var random = new Random(_seed);
            var singing = PickSinging(moves);
            var guitar = new List<BandMove>();
            var bass = new List<BandMove>();
            var sing = new List<BandMove>();
            var noSing = new List<BandMove>();
            foreach (var group in new[] { MoveGroup.Verse, MoveGroup.Chorus, MoveGroup.Calm, MoveGroup.Solo })
            {
                int tempo = MoveTempo(group is MoveGroup.Chorus or MoveGroup.Solo);
                guitar.Add(PickMove(random, moves, BandMove.Kind.Guitar, tempo, guitar.Concat(bass)));
                bass.Add(PickMove(random, moves, BandMove.Kind.Guitar, tempo, guitar.Concat(bass)));
                // Solos are not sung, or like a chorus
                sing.Add(group == MoveGroup.Solo ? sing[(int) MoveGroup.Chorus]
                    : PickMove(random, moves, singing, tempo, sing));
                noSing.Add(group is MoveGroup.Calm or MoveGroup.Solo ? noSing[(int) group - 2]
                    : PickMove(random, moves, BandMove.Kind.NoSing, tempo, noSing));
            }

            var chosen = who switch
            {
                CharacterType.Guitar => guitar,
                CharacterType.Bass   => bass,
                _                    => sing,
            };
            var wait = moves.First(move => move.ForKind == (who == CharacterType.Bass ? BandMove.Kind.BassWait : BandMove.Kind.GuitarWait));
            _starts.TryGetValue(who, out double start);
            _cues.TryGetValue(who, out var cues);
            var changes = new List<(double Time, BandMove Move)>();
            foreach (var beat in _beats.Prepend(new Beatline(BeatlineType.Measure, 0, 0)))
            {
                double time = beat.Time;
                var cue = cues?.LastOrDefault(cue => cue.Time <= time + 0.1)?.Type;
                var group = GetGroup(PartAt(time), cue);
                var move = chosen[(int) group];
                if (who == CharacterType.Vocals)
                {
                    move = singing == BandMove.Kind.Sing && IsSilent(time) ? noSing[(int) group] : move;
                }
                else if ((time < start - WAIT_END && start < _end) || cue is CharacterStateType.Idle or CharacterStateType.IdleRealtime)
                {
                    move = wait;
                }

                if (changes.Count == 0 || move != changes[^1].Move)
                {
                    changes.Add((time, move));
                }
            }

            return changes;
        }

        /// <summary>
        /// How far a move is in, in seconds, when it goes along with the beats of the song. Moves for half or twice the song's
        /// tempo take two beats for one, or the other way round.
        /// </summary>
        public double GetMoveTime(int tempo, double start, double time)
        {
            double beats = Math.Pow(2, Math.Round(Math.Log(_tempo / tempo, 2)));
            return (GetBeat(time) - GetBeat(start)) / beats * 60 / tempo;
        }

        private double GetBeat(double time)
        {
            if (_beats.Count < 2)
            {
                return time * 2;
            }

            int after = Math.Clamp(_beatTimes.BinarySearch(time) is var i && i < 0 ? ~i : i, 1, _beats.Count - 1);
            double before = _beats[after - 1].Time;
            return after - 1 + (time - before) / (_beats[after].Time - before);
        }

        /// <summary>The tempos that the original songs use most for one of this tempo.</summary>
        private int MoveTempo(bool lively) => _tempo switch
        {
            < 88  => 75,
            < 112 => 100,
            < 130 => lively ? 120 : 100,
            < 178 => lively ? 120 : 75,
            < 206 => lively ? 120 : 100,
            _     => 120,
        };

        private static MoveGroup GetGroup(Part part, CharacterStateType? cue) => cue switch
        {
            CharacterStateType.Mellow or CharacterStateType.IdleMellow => MoveGroup.Calm,
            CharacterStateType.PlaySolo                                => MoveGroup.Solo,
            CharacterStateType.Intense when part is not (Part.Solo or Part.Breakdown) => MoveGroup.Chorus,
            _ => part switch
            {
                Part.Chorus                                  => MoveGroup.Chorus,
                Part.Quiet or Part.PreChorus or Part.Bridge  => MoveGroup.Calm,
                Part.Solo or Part.Breakdown                  => MoveGroup.Solo,
                _                                            => MoveGroup.Verse,
            },
        };

        /// <summary>
        /// Whether the singer holds the microphone or has it on a stand, for the whole song: as often as there are moves for it in
        /// the song's style. Artists do what they have moves of their own for.
        /// </summary>
        private BandMove.Kind PickSinging(List<BandMove> moves)
        {
            var sing = moves.Where(move => move.ForKind is BandMove.Kind.Sing or BandMove.Kind.SingAtStand
                or BandMove.Kind.SingWithGuitar).ToList();
            var own = sing.FirstOrDefault(move => move.Character != null);
            if (own != null)
            {
                return own.ForKind;
            }

            var fitting = sing.Where(move => move.Style == SongStyle).DefaultIfEmpty(sing[0]).ToList();
            return fitting[new Random(_seed).Next(fitting.Count)].ForKind;
        }

        /// <summary>One of the song's style and nearest to the tempo, that nobody else does if possible.</summary>
        private BandMove PickMove(Random random, IEnumerable<BandMove> moves, BandMove.Kind kind, int tempo,
            IEnumerable<BandMove> taken)
        {
            var best = moves.Where(move => move.ForKind == kind)
                .GroupBy(move => (taken.Contains(move) ? 100000 : 0) + (move.Character == null ? 50000 : 0) +
                    (move.Style == SongStyle ? 0 : 1000) + Math.Abs(move.Tempo - tempo))
                .OrderBy(group => group.Key).First().ToList();
            return best[random.Next(best.Count)];
        }

        private void FindSinging(SongChart chart)
        {
            var sung = new List<(double Start, double End)>();
            foreach (var phrase in chart.Vocals.Parts.Take(1).SelectMany(part => part.NotePhrases))
            {
                sung.AddRange(phrase.PhraseParentNote.ChildNotes.Where(note => !note.IsPercussion)
                    .Select(note => (note.Time, note.TotalTimeEnd)));
            }

            if (sung.Count == 0)
            {
                sung.AddRange(chart.Lyrics.Phrases.Where(phrase => phrase.Lyrics.Count > 0)
                    .Select(phrase => (phrase.Lyrics[0].Time, phrase.TimeEnd)));
            }

            foreach (var (start, end) in sung.OrderBy(note => note.Start))
            {
                if (_sung.Count > 0 && start - _sung[^1].End < BREATH)
                {
                    _sung[^1] = (_sung[^1].Start, Math.Max(_sung[^1].End, end));
                }
                else
                {
                    _sung.Add((start, end));
                }
            }
        }

        private void FindParts(List<Section> sections)
        {
            var marks = new List<(double Time, string Name)>();
            foreach (var section in sections)
            {
                if (section.Time < _end && (marks.Count == 0 || section.Time > marks[^1].Time + 1.5))
                {
                    marks.Add((section.Time, section.Name.ToLowerInvariant()));
                }
            }

            if (marks.Count < 3)
            {
                marks.Clear();
                for (int i = 0; i + SECTION_BEATS / 4 < _beats.Count; i += SECTION_BEATS)
                {
                    marks.Add((_beats[i].Time, ""));
                }
            }

            if (marks.Count == 0 || marks[0].Time > 0)
            {
                marks.Insert(0, (0, "intro"));
            }

            // A section whose name says nothing goes by how busy the guitar is in it
            var busy = marks.Select((mark, i) =>
            {
                double end = i + 1 < marks.Count ? marks[i + 1].Time : _end;
                return _guitar.Count(note => note.Time >= mark.Time && note.Time < end) / Math.Max(end - mark.Time, 1);
            }).ToList();
            double middle = Math.Max(busy.OrderBy(notes => notes).ElementAt(busy.Count / 2), 0.1);
            for (int i = 0; i < marks.Count; i++)
            {
                var named = SECTION_NAMES.Where(row => row.Words.Any(marks[i].Name.Contains)).Select(row => (Part?) row.Part)
                    .FirstOrDefault();
                _parts.Add((marks[i].Time, named ?? (
                    i == 0 ? Part.Intro :
                    i == marks.Count - 1 ? Part.Outro :
                    busy[i] > middle * 1.25 ? Part.Chorus :
                    busy[i] < middle * 0.5 ? Part.Quiet :
                    i % 2 == 1 ? Part.Verse : Part.Bridge)));
            }
        }

        /// <summary>The beats that the cameras cut on.</summary>
        private List<int> FindCuts(Random random)
        {
            var cuts = new List<int>();
            for (int i = 0; i < _parts.Count && _beats.Count > 1; i++)
            {
                int beat = i > 0 ? BeatAt(_parts[i].Time) : 0;
                int stop = i + 1 < _parts.Count ? BeatAt(_parts[i + 1].Time) : _beats.Count - 1;
                bool lively = _parts[i].Part is Part.Chorus or Part.Solo or Part.Breakdown;
                while (beat < stop)
                {
                    cuts.Add(beat);
                    int length = lively ? Pick(random, (2, 4), (3, 1), (4, 9), (6, 2), (8, 2))
                        : Pick(random, (2, 2), (4, 9), (6, 2), (8, 5));
                    while (beat + length < stop && _beats[beat + length].Time - _beats[beat].Time < MIN_SHOT)
                    {
                        length *= 2;
                    }

                    while (length > 1 && _beats[Math.Min(beat + length, stop)].Time - _beats[beat].Time > MAX_SHOT)
                    {
                        length /= 2;
                    }

                    if (beat + length >= stop || _beats[stop].Time - _beats[beat + length].Time < MIN_LAST_SHOT)
                    {
                        break;
                    }

                    beat += length;
                }
            }

            return cuts;
        }

        /// <summary>Whether there is singing from near the start of a shot to near its end, and in most of it.</summary>
        private bool IsSungFor(double start, double end)
        {
            var during = _sung.Where(sung => sung.End > start && sung.Start < end).ToList();
            return during.Count > 0 && during[0].Start - start <= BREATH && end - during[^1].End <= BREATH &&
                during.Sum(sung => Math.Min(sung.End, end) - Math.Max(sung.Start, start)) >= 0.6 * (end - start);
        }

        /// <summary>The first beat from the time on.</summary>
        private int BeatAt(double time)
        {
            int beat = _beats.FindIndex(b => b.Time >= time - 0.06);
            return beat < 0 ? _beats.Count - 1 : beat;
        }

        private static T Pick<T>(Random random, params (T Value, int Weight)[] choices)
        {
            int at = random.Next(choices.Sum(choice => choice.Weight));
            foreach (var (value, weight) in choices)
            {
                if (at < weight)
                {
                    return value;
                }

                at -= weight;
            }

            return choices[0].Value;
        }
    }
}
