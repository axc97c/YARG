using System;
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
        public bool IsForSale => _result.Price != null;

        private readonly CareerSong _song;
        private readonly CareerEvaluation.SongResult _result;
        private readonly Action     _onBuy;
        private readonly string     _stableId;

        public LockedSongViewType(CareerContext context, CareerSong song, CareerEvaluation.SongResult result, Action onBuy)
        {
            _song = song;
            TierIndex = context.TierIndex;
            _result = result;
            _onBuy = onBuy;
            _stableId = $"CareerLockedSong:{context.TierId}:{context.SongIndex}";
        }

        public override string GetPrimaryText(bool selected)
        {
            var name = _song.IsEncore ? Localize.Key("Menu.Career.Encore") : _song.SongEntry.Name.ToString();
            return FormatAs(name, TextType.Secondary, selected);
        }

        public override void PrimaryButtonClick()
        {
            if (IsForSale)
                _onBuy();
        }

        public override string GetSecondaryText(bool selected)
        {
            if (_result.Price is { } price)
                return FormatAs(Localize.KeyFormat("Menu.Career.BuyFor", CareerMenu.FormatCash(price)), TextType.Secondary, selected);

            string unit = _song.OpensAfterSongs != null ? "Song" : "Star";
            var hint = _result.RemainingToOpen == 1
                ? Localize.Key($"Menu.Career.UnlockOne{unit}")
                : Localize.KeyFormat($"Menu.Career.Unlock{unit}s", _result.RemainingToOpen);
            return FormatAs(hint, TextType.Secondary, selected);
        }
    }
}
