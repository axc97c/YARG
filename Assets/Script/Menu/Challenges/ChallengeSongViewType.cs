using System;
using Cysharp.Text;
using YARG.Challenges;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Playlists;
using YARG.Scores;
using LibrarySongViewType = YARG.Menu.MusicLibrary.SongViewType;

namespace YARG.Menu.Challenges
{
    /// <summary>
    /// A song on the challenge page, shown with the music library row. It has no <c>MusicLibraryMenu</c>, so
    /// every base member that would use one is overridden here.
    /// </summary>
    public class ChallengeSongViewType : LibrarySongViewType
    {
        public enum State
        {
            Playable,
            /// <summary>Done in the run under way, so it can't be played again.</summary>
            Done,
            /// <summary>Not this song's turn in the run.</summary>
            Locked,
        }

        private readonly string _title;
        private readonly string _variant;
        private readonly ChallengeAttempt _best;
        private readonly State  _state;
        private readonly Action _onPlay;

        /// <param name="row">The place in the list, which can hold a song more than once.</param>
        /// <param name="number">The place in a run played in order; 0 shows none.</param>
        /// <param name="best">The best attempt in this challenge or run; null if the song hasn't been passed.</param>
        public ChallengeSongViewType(ChallengeSong challengeSong, int row, int number, ChallengeAttempt best, State state, Action onPlay)
            : base(null, challengeSong.Entry, $"challenge:{row}", number)
        {
            var song = challengeSong.Entry;
            _variant = ChallengeMessages.GetVariant(challengeSong);
            _title = number > 0 ? $"{number:00}. {song.Name}" : song.Name;
            _best = best;
            _state = state;
            _onPlay = onPlay;
        }

        public override string GetPrimaryText(bool selected)
        {
            return _state switch
            {
                State.Done   => Strikethrough(base.GetPrimaryText(selected)),
                State.Locked => TextColorer.StyleString(_title, MenuData.Colors.DeactivatedText, 500),
                _            => base.GetPrimaryText(selected),
            };
        }

        public override string GetSecondaryText(bool selected)
        {
            string artist = base.GetSecondaryText(selected);
            string text = _state switch
            {
                State.Done   => Strikethrough(artist),
                State.Locked => ZString.Concat(TextColorer.StyleString(
                    Localize.Key("Menu.Challenges.Locked") + "  ·  ", MenuData.Colors.DeactivatedText, 500), artist),
                _            => artist,
            };
            // In front of the artist, because long titles leave no room behind them.
            return _variant.Length == 0 ? text : ZString.Concat("<color=#FFE04A>", _variant, "</color>  ·  ", text);
        }

        private static string Strikethrough(string text) => ZString.Format("<color=white><s>{0}</s></color>", text);

        public override StarAmount? GetStarAmount() => _best == null ? null : StarAmountHelper.GetStarsFromInt(_best.Stars);

        // What the stars were got on. The library's best score says nothing about the challenge.
        public override ScoreInfo? GetScoreInfo() => _best == null ? null : new ScoreInfo
        {
            Score = _best.Score,
            Difficulty = _best.Difficulty,
            Percent = _best.Percent,
            Instrument = _best.Instrument,
        };

        public override string GetSideText(bool selected) => string.Empty;

        public override void PrimaryButtonClick() => _onPlay();

        public override void SecondaryTextClick()
        {
        }

        public override void IconClick()
        {
        }

        public override void FavoriteClick()
        {
            if (!GetFavoriteInfo().IsFavorited)
            {
                PlaylistContainer.FavoritesPlaylist.AddSong(SongEntry);
            }
            else
            {
                PlaylistContainer.FavoritesPlaylist.RemoveSong(SongEntry);
            }
        }

        public override void RemoveFromPlaylist(Playlist playlist)
        {
            playlist.RemoveSong(SongEntry);
        }
    }
}
