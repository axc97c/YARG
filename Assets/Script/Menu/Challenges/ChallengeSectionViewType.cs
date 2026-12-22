using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using YARG.Helpers;
using YARG.Menu.Career;
using YARG.Menu.Data;

namespace YARG.Menu.Challenges
{
    /// <summary>A heading on the challenge list; confirming it folds or unfolds the challenges under it.</summary>
    public class ChallengeSectionViewType : ViewType
    {
        private static readonly Dictionary<string, Sprite> IconCache = new();

        public override BackgroundType Background => BackgroundType.Category;

        public ChallengeSection Section { get; }

        private readonly string _status;
        private readonly bool   _collapsed;
        private readonly Action _onToggle;

        public ChallengeSectionViewType(ChallengeSection section, string status, bool collapsed, Action onToggle)
        {
            Section = section;
            _status = status;
            _collapsed = collapsed;
            _onToggle = onToggle;
        }

        public override string GetPrimaryText(bool selected)
        {
            return TextColorer.StyleString(Section.Title,
                selected ? MenuData.Colors.HeaderSelectedPrimary : MenuData.Colors.HeaderPrimary, 600);
        }

        public override string GetSecondaryText(bool selected)
        {
            return TextColorer.StyleString(_status, MenuData.Colors.HeaderSecondary, 500);
        }

        #nullable enable
        public override Sprite? GetIcon()
        #nullable restore
        {
            string assetKey = _collapsed ? "MusicLibraryIcons[Right]" : "MusicLibraryIcons[Down]";
            if (!IconCache.TryGetValue(assetKey, out var icon))
            {
                IconCache[assetKey] = icon = Addressables.LoadAssetAsync<Sprite>(assetKey).WaitForCompletion();
            }

            return icon;
        }

        public override void ViewClick()
        {
            _onToggle();
        }
    }
}
