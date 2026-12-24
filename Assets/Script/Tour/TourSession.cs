using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using YARG.Core;
using YARG.Core.Logging;
using YARG.Player;
using YARG.Scores;
using YARG.Settings;
using YARG.Song;

namespace YARG.Tour
{
    /// <summary>
    /// The tours, and the progress of the player who is playing them. Connects the rules to the song library, the saved
    /// data and the game: every change to a run goes through here or is followed by <see cref="Save"/>.
    /// </summary>
    public static class TourSession
    {
        /// <summary>Tours are played alone: the first person who has joined with a guitar; null if nobody has.</summary>
        public static YargPlayer Player => PlayerContainer.Players.FirstOrDefault(player =>
            !player.Profile.IsBot && player.Profile.GameMode == GameMode.FiveFretGuitar);

        public static TourConfig Config { get; private set; }
        public static TourCareer Career { get; private set; }

        /// <summary>
        /// The run that can be continued, or that just ended and is still on screen. Null if there is none.
        /// </summary>
        public static TourRun Run { get; private set; }

        /// <summary>What the end of <see cref="Run"/> brought; null while it is going.</summary>
        public static TourRunRewards Rewards { get; private set; }

        private static TourRunRecord _record;
        private static Guid _playerId;

        /// <summary>
        /// Reads the files and the player's progress again. Without a <see cref="Player"/> there is no progress.
        /// </summary>
        public static void Open()
        {
            Config = TourConfig.Load(SettingsManager.Settings.SongFolders
                .Select(folder => Path.Combine(folder, "_tours"))
                .FirstOrDefault(Directory.Exists) ?? "");
            foreach (var error in Config.Errors)
            {
                YargLogger.LogFormatWarning("Mistake in the tour files: {0}", error);
            }

            var library = new LibrarySongs(SongContainer.UnfilteredSongs);
            foreach (var songs in Config.Songs.Values)
            {
                foreach (var song in songs)
                {
                    song.Entry = library.Find(song.Path, song.Artist, song.Title, song.Charter, song.Source);
                }

                songs.RemoveAll(song => song.Entry == null);
            }

            TourVenues.Load();
            LoadProgress();
        }

        private static void LoadProgress()
        {
            Run = null;
            Rewards = null;
            _record = null;
            if (Player == null)
            {
                Career = new TourCareer(Config, new TourProfile(), Enumerable.Empty<TourRun>());
                return;
            }

            _playerId = Player.Profile.Id;
            string profile = ScoreContainer.Tours.GetProfile(_playerId)?.Data;
            var ended = new List<TourRun>();
            TourRunRecord current = null;
            foreach (var record in ScoreContainer.Tours.GetRuns(_playerId))
            {
                if (record.EndedAt == null)
                {
                    current ??= record;
                }
                else
                {
                    ended.Add(TourRun.Load(record.Data));
                }
            }

            Career = new TourCareer(Config,
                profile == null ? new TourProfile() : JsonConvert.DeserializeObject<TourProfile>(profile), ended);
            if (current == null)
            {
                return;
            }

            _record = current;
            Run = TourRun.Load(current.Data);
            if (Run.Phase != TourPhase.Ended)
            {
                Run.Attach(Config.Songs.GetValueOrDefault(Run.Tour.Id) ?? new List<TourSong>(), Career.Runs, new Random());
            }

            // Loading can change it, when the game was closed during a song
            Save();
        }

        public static void StartRun(TourDefinition tour, Difficulty difficulty)
        {
            Run = new TourRun(Config, tour, difficulty, Career.UpgradeEffects, TourVenues.Names, Career.Runs, new Random());
            Rewards = null;
            _record = new TourRunRecord
            {
                PlayerId = _playerId,
                TourId = tour.Id,
                StartedAt = DateTime.Now,
            };
            Save();
        }

        /// <summary>
        /// Saves the run after a change. Once it has ended this also hands out its rewards.
        /// </summary>
        public static void Save()
        {
            if (Run.Phase != TourPhase.Ended)
            {
                _record.Data = Run.Save();
                ScoreContainer.Tours.Save(_record);
                return;
            }

            if (Rewards != null)
            {
                return;
            }

            Rewards = Career.AddRun(Run);
            _record.Data = Run.Save();
            _record.EndedAt = DateTime.Now;
            ScoreContainer.Tours.Save(_record, CreateProfileRecord());
        }

        /// <summary>Saves the upgrades after a change.</summary>
        public static void SaveProfile() => ScoreContainer.Tours.Save(CreateProfileRecord());

        private static TourProfileRecord CreateProfileRecord() => new()
        {
            PlayerId = _playerId,
            Data = JsonConvert.SerializeObject(Career.Profile),
        };

        /// <summary>Forgets a run that has ended, once the player has seen its result.</summary>
        public static void CloseRun()
        {
            Run = null;
            Rewards = null;
        }

        /// <summary>Starts one of the songs on offer.</summary>
        public static void PlaySong(int offer)
        {
            Run.StartSong(offer);
            LoadSong();
        }

        public static void RetrySong()
        {
            Run.Retry();
            LoadSong();
        }

        private static void LoadSong()
        {
            // Saved as being played, so that closing the game counts as failing
            Save();

            var active = Player;
            foreach (var player in PlayerContainer.Players)
            {
                player.SittingOut = player != active;
            }

            active.Profile.CurrentInstrument = Instrument.FiveFretGuitar;
            active.Profile.CurrentDifficulty = Run.Difficulty;
            GlobalVariables.State.SongSpeed = Run.Effects.Multiplier(TourEffectType.SongSpeed);
            GlobalVariables.State.SetPlaybackSong(Run.GetSong(Run.Playing).Entry, tour: Run);
            GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
        }
    }
}
