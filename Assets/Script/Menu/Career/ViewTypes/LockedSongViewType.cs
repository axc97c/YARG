using YARG.Career;
using YARG.Localization;
using LibraryViewType = YARG.Menu.MusicLibrary.ViewType;

namespace YARG.Menu.Career
{
    /// <summary>A song of an open tier that can't be played yet, with what opens it. The title of an encore isn't given away.</summary>
    public class LockedSongViewType : LibraryViewType
    {
        public override BackgroundType Background => BackgroundType.Normal;

        public override string StableId => _stableId;

        public int TierIndex { get; }

        private readonly CareerSong _song;
        private readonly int        _remaining;
        private readonly string     _stableId;

        public LockedSongViewType(CareerContext context, CareerSong song, CareerEvaluation.SongResult result)
        {
            _song = song;
            TierIndex = context.TierIndex;
            _remaining = result.RemainingToOpen;
            _stableId = $"CareerLockedSong:{context.TierId}:{context.SongIndex}";
        }

        public override string GetPrimaryText(bool selected)
        {
            var name = _song.IsEncore ? Localize.Key("Menu.Career.Encore") : _song.SongEntry.Name.ToString();
            return FormatAs(name, TextType.Secondary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            string unit = _song.OpensAfterSongs != null ? "Song" : "Star";
            var hint = _remaining == 1
                ? Localize.Key($"Menu.Career.UnlockOne{unit}")
                : Localize.KeyFormat($"Menu.Career.Unlock{unit}s", _remaining);
            return FormatAs(hint, TextType.Secondary, selected);
        }
    }
}
