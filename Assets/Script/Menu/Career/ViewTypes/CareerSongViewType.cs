using System;
using Cysharp.Text;
using YARG.Career;
using YARG.Core.Game;
using YARG.Playlists;
using LibrarySongViewType = YARG.Menu.MusicLibrary.SongViewType;

namespace YARG.Menu.Career
{
    /// <summary>
    /// A career song found in the library, shown with the music library row. It has no
    /// <c>MusicLibraryMenu</c>, so every base member that would use one is overridden here.
    /// </summary>
    public class CareerSongViewType : LibrarySongViewType
    {
        private readonly CareerContext _context;
        private readonly CareerEvaluation.SongResult _result;
        private readonly Action _onPlay;
        private readonly Func<bool> _canPlay;

        public int TierIndex => _context.TierIndex;

        /// <param name="context">Which song of which career this is; its song must not be null.</param>
        /// <param name="result">
        /// This song's row from the cached <see cref="CareerEvaluation"/>, or null when progress is
        /// not available (no completion is shown then).
        /// </param>
        /// <param name="onPlay">
        /// Invoked when the song is actually launched, so the menu knows its cached progress is stale
        /// and only reloads it when something could have changed.
        /// </param>
        /// <param name="canPlay">Whether the career can be played now; tells the player why not.</param>
        public CareerSongViewType(CareerContext context, CareerEvaluation.SongResult result, Action onPlay, Func<bool> canPlay)
            : base(null, context.Song, $"career:{context.TierId}:{context.SongIndex}")
        {
            _context = context;
            _result = result;
            _onPlay = onPlay;
            _canPlay = canPlay;
        }

        public override string GetPrimaryText(bool selected)
        {
            return AddStrikethrough(base.GetPrimaryText(selected));
        }

        public override string GetSecondaryText(bool selected)
        {
            return AddStrikethrough(base.GetSecondaryText(selected));
        }

        private string AddStrikethrough(string text)
        {
            if (_result is { CriteriaSatisfied: true })
            {
                return ZString.Format("<color=white><s>{0}</s></color>", text);
            }

            return text;
        }

        // Career stars, not the library best. BestStars is 0..5 (gold is stored as 5).
        public override StarAmount? GetStarAmount()
        {
            if (_result is null || _result.BestStars <= 0)
            {
                return null;
            }

            return StarAmountHelper.GetStarsFromInt(_result.BestStars);
        }

        // What the career stars were got with. The library's best score says nothing about the career.
        public override ScoreInfo? GetScoreInfo() => CreateScoreInfo(_result?.BestScore);

        public override int GetDisplayedScore() => _result?.BestScore?.Score ?? 0;

        public override string GetSideText(bool selected) => FormatScore(_result?.BestScore);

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

        // Start the song in career mode: carry the career context through to gameplay so the score
        // can be linked to a committed career completion.
        public override void PrimaryButtonClick()
        {
            if (!_canPlay())
                return;

            GlobalVariables.State.IsPractice = false;
            GlobalVariables.State.CurrentReplay = null;
            GlobalVariables.State.PlayingWithReplay = false;
            GlobalVariables.State.SetPlaybackSong(SongEntry, _context);

            _onPlay?.Invoke();

            MenuManager.Instance.PushMenu(MenuManager.Menu.DifficultySelect);
        }
    }
}
