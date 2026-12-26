using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YARG.Core.Chart;
using YARG.Core.Engine.Vocals;
using YARG.Core.Game;
using YARG.Gameplay;
using YARG.Gameplay.HUD;
using YARG.Playlists;
using YARG.Scores;
using YARG.Venue;

namespace YARG.Achievements
{
    /// <summary>Follows everyone who plays one song, and saves a row for each of them when it is over.</summary>
    public class SongRecorder
    {
        // Setlists go on over several songs, which each have their own recorder
        private static readonly SetlistTracker _setlist = new();

        private readonly GameManager _game;
        private readonly List<PlayerRecorder> _players;
        private readonly BandMoments _band;

        /// <summary>Create it when the song starts, with all players there and nothing played yet.</summary>
        public SongRecorder(GameManager game)
        {
            _game = game;
            var people = game.Players.Where(player => !player.IsBot && !player.Player.IsReplay).ToList();
            _band = new BandMoments(people.Count, index => people[index].IsActive);
            _players = people.Select((player, index) => new PlayerRecorder(player, index, _band)).ToList();

            if (Setlist.IsPlaying)
            {
                _setlist.StartSong(Setlist.Index);
            }
        }

        /// <param name="record">The saved score; null if there is none.</param>
        public void SaveFinished(GameRecord record)
        {
            var players = GetValidPlayers();
            bool counts = players.Count > 0 && GameManager.NoFail == NoFailMode.Off && !GlobalVariables.State.PlayingWithReplay;

            var setlist = new SetlistResult();
            if (Setlist.IsPlaying)
            {
                setlist = _setlist.FinishSong(Setlist.Index, Setlist.ResolveSongs().Count, counts, _game.PauseInfo.Count > 0,
                    _game.Song.SongLengthSeconds / 60);
            }

            var plays = CreatePlays(players, record?.Date ?? DateTime.Now, counts);
            var humanIds = players.Select(player => player.Player.EngineContainer.EngineId).ToHashSet();
            var career = record == null ? null : ScoreContainer.Careers.GetSongCompletion(record.Id);
            for (int i = 0; i < plays.Count; i++)
            {
                var play = plays[i];
                players[i].AddDetails(play, _game.SongLength);

                play.GameRecordId = record?.Id ?? 0;
                play.CareerId = career?.CareerId.ToString();
                play.CareerTierId = career?.TierId.ToString();
                play.CareerSongId = career?.CareerSongId.ToString();
                play.SetlistMinutes = setlist.Minutes;
                play.FinishedAlbum = setlist.AllFinished ? GetAlbum() : null;

                play.Meter = _game.EngineManager.Happiness * 100;
                play.BandStars = (int) (record?.BandStars ?? StarAmountHelper.GetStarsFromInt((int) _game.EngineManager.Stars));
                play.Unisons = i > 0 ? null : _game.EngineManager.UnisonEvents.Count(unison =>
                    unison.EveryoneSucceeded && unison.ParticipantToPhrase.Keys.Count(humanIds.Contains) > 1);
                play.BandStarPower = _band.StarPower;
                play.BandStreak = _band.Streak;
            }

            if (_game.Tour != null)
            {
                // Perks change both
                foreach (var play in plays)
                {
                    play.Score = null;
                    play.StarPowerUses = null;
                    play.StarPowerSeconds = null;
                    play.StarPowerLeft = null;
                    play.BandStarPower = null;
                }
            }

            // Needs the stars of all players
            foreach (var play in plays)
            {
                play.AccuracyGap = SongDetails.GetAccuracyGap(plays, play);
            }

            AchievementContainer.AddPlays(plays);
        }

        public void SaveFailed()
        {
            if (GlobalVariables.State.PlayingWithReplay)
            {
                return;
            }

            var plays = CreatePlays(GetValidPlayers(), DateTime.Now, true);
            foreach (var play in plays)
            {
                play.Failed = true;
                play.Progress = Math.Clamp(_game.SongTime / _game.SongLength, 0, 1) * 100;
            }

            AchievementContainer.AddPlays(plays);
        }

        /// <summary>The people still playing, or nobody if this song can't save a score.</summary>
        private List<PlayerRecorder> GetValidPlayers()
        {
            return ScoreContainer.IsBandScoreValid(_game.SongSpeed, _game.Players.Select(player => player.Player))
                ? _players.Where(player => player.Player.IsActive).ToList()
                : new List<PlayerRecorder>();
        }

        private List<AchievementPlay> CreatePlays(List<PlayerRecorder> players, DateTime date, bool counts)
        {
            string session = Guid.NewGuid().ToString();
            string venue = GetVenue();
            return players.Select(player =>
            {
                var profile = player.Player.Player.Profile;
                var vocals = player.Player.Player.VocalSession;
                var play = new AchievementPlay
                {
                    SessionId = session,
                    Date = date,
                    Counts = counts,
                    PlayerId = profile.Id,
                    PlayerName = profile.Name,
                    Venue = venue,
                    // The same as in the saved score
                    Instrument = vocals?.ScoreInstrument ?? profile.CurrentInstrument,
                    Difficulty = profile.CurrentDifficulty,
                    Speed = Math.Round(_game.SongSpeed * 100, 1),
                    Players = players.Count,
                    InTour = _game.Tour != null,
                };
                PlayedSong.Fill(play, _game.Song, vocals?.SourceInstrument ?? play.Instrument);
                return play;
            }).ToList();
        }

        private string GetVenue()
        {
            string path = _game.BackgroundManager.VenueFile;
            return path != null && path.StartsWith(Path.GetFullPath(VenueLoader.VenueFolder), StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileNameWithoutExtension(path)
                : null;
        }

        /// <summary>The album whose songs are exactly those of the current setlist.</summary>
        private static string GetAlbum()
        {
            var songs = Setlist.ResolveSongs().Select(song => song.Hash).ToList();
            // A setlist holds a song only once
            var album = AlbumContainer.Albums.FirstOrDefault(album =>
                album.Songs.Select(song => song.Hash).Distinct().SequenceEqual(songs));
            // Not its name, which also counts how many of its tracks are in the library
            return album == null ? null : $"{album.Artist} - {album.Title}";
        }
    }
}
