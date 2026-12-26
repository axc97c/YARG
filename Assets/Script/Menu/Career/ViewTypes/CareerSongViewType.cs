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
        private readonly CareerSong _song;
        private readonly Guid  _careerId;
        private readonly Guid  _tierId;
        private readonly int   _tierIndex;
        private readonly int   _songIndex;
        private readonly string _tierVenueHint;
        private readonly CareerEvaluation.SongResult _result;
        private readonly Action _onPlay;

        public int TierIndex => _tierIndex;

        /// <param name="song">The career song; its <see cref="CareerSong.SongEntry"/> must not be null.</param>
        /// <param name="result">
        /// This song's row from the cached <see cref="CareerEvaluation"/>, or null when progress is
        /// not available (no completion is shown then).
        /// </param>
        /// <param name="onPlay">
        /// Invoked when the song is actually launched, so the menu knows its cached progress is stale
        /// and only reloads it when something could have changed.
        /// </param>
        public CareerSongViewType(CareerSong song, Guid careerId, Guid tierId, int tierIndex, int songIndex,
            string tierVenueHint, CareerEvaluation.SongResult result, Action onPlay)
            : base(null, song.SongEntry, $"career:{tierId}:{songIndex}")
        {
            _song = song;
            _careerId = careerId;
            _tierId = tierId;
            _tierIndex = tierIndex;
            _songIndex = songIndex;
            _tierVenueHint = tierVenueHint;
            _result = result;
            _onPlay = onPlay;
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
            GlobalVariables.State.IsPractice = false;
            GlobalVariables.State.CurrentReplay = null;
            GlobalVariables.State.PlayingWithReplay = false;
            GlobalVariables.State.SetPlaybackSong(SongEntry, new CareerContext
            {
                CareerId = _careerId,
                TierId = _tierId,
                TierIndex = _tierIndex,
                VenueHint = _tierVenueHint,
                CareerSongId = _song.Id,
                SongIndex = _songIndex,
            });

            _onPlay?.Invoke();

            MenuManager.Instance.PushMenu(MenuManager.Menu.DifficultySelect);
        }
    }
}
