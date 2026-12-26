using System;
using System.Linq;
using Cysharp.Text;
using YARG.Career;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.MusicLibrary;

namespace YARG.Menu.Career
{
    /// <summary>
    /// A tier header, shown with the music library sort header row. Unlocked tiers report earned stars
    /// and completed songs; a locked tier reports what is still required to reach it and cannot be
    /// expanded or collapsed.
    /// </summary>
    public class CareerTierViewType : SortHeaderViewType
    {
        public bool IsLocked { get; }
        public CareerTier Tier => _tier;
        public bool IsForSale => _result?.Price != null;

        private readonly CareerTier                  _tier;
        private readonly CareerEvaluation.TierResult _result;
        private readonly string                      _lockHint;

        /// <param name="onClicked">For an open tier.</param>
        /// <param name="onBuy">For a tier that is for sale.</param>
        /// <param name="tierToFinish">Name of the tier that opens this one, for <see cref="UnlockType.TierFinished"/>.</param>
        public CareerTierViewType(CareerTier tier, CareerEvaluation.TierResult result, bool collapsed,
            Action onClicked, string tierToFinish = null, Action onBuy = null)
            : base(
                tier.IsBonus ? Localize.KeyFormat("Menu.Career.BonusTier", tier.Name) : tier.Name,
                tier.Songs?.Length ?? 0,
                tier.Id.ToString(),
                tier.Songs?.Where(song => song.SongEntry != null).Select(song => song.SongEntry).ToArray()
                    ?? Array.Empty<SongEntry>(),
                collapsed,
                result is { Unlocked: true } ? onClicked : onBuy)
        {
            _tier = tier;
            _result = result;
            IsLocked = result is not { Unlocked: true };
            _lockHint = IsLocked ? BuildLockHint(tierToFinish) : null;
            TotalStarsCount = result?.StarSum ?? 0;
        }

        public override string GetPrimaryText(bool selected)
        {
            var name = base.GetPrimaryText(selected);
            if (!IsLocked)
            {
                return name;
            }

            return ZString.Concat(name,
                TextColorer.StyleString(ZString.Concat("  ·  ", _lockHint), MenuData.Colors.HeaderTertiary, 500));
        }

        // "X / Y SONGS": completed songs out of the tier's songs, styled like the library song count.
        public override string GetSecondaryText(bool selected)
        {
            var completed = TextColorer.StyleString(
                ZString.Format("{0:N0} / ", _result?.CompletedSongs ?? 0),
                MenuData.Colors.HeaderSecondary,
                500);

            return ZString.Concat(completed, CreateSongCountString(_tier.Songs?.Length ?? 0));
        }

        /// <summary>
        /// What is still missing for this tier.
        /// </summary>
        private string BuildLockHint(string tierToFinish)
        {
            if (_result?.Price is { } price)
                return Localize.KeyFormat("Menu.Career.BuyFor", CareerMenu.FormatCash(price));

            var remaining = Math.Max(0, _result?.RemainingToUnlock ?? 0);

            return _tier.UnlockType switch
            {
                UnlockType.StarCount =>
                    Localize.KeyFormat("Menu.Career.UnlockStars", remaining),
                UnlockType.CompletionCount =>
                    Localize.KeyFormat("Menu.Career.UnlockSongs", remaining),
                UnlockType.TierCount when remaining == 1 =>
                    Localize.Key("Menu.Career.UnlockOneTier"),
                UnlockType.TierCount =>
                    Localize.KeyFormat("Menu.Career.UnlockTiers", remaining),
                UnlockType.TierFinished when tierToFinish != null =>
                    Localize.KeyFormat("Menu.Career.UnlockAfter", tierToFinish),
                _ => Localize.Key("Menu.Career.Locked"),
            };
        }

        public override string ToString()
        {
            return $"CareerTierViewType: {_tier.Name}{(IsLocked ? " (locked)" : "")}";
        }
    }
}
