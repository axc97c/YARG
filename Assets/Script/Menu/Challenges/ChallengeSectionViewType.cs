using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using YARG.Helpers;
using YARG.Menu.Career;
using YARG.Menu.Data;

namespace YARG.Menu.Challenges
{
    /// <summary>A heading on the challenge list; confirming it folds, unfolds or opens what is under it.</summary>
    public class ChallengeSectionViewType : ViewType
    {
        private static readonly Dictionary<string, Sprite> IconCache = new();

        // Weeks are inside a quarter
        public override BackgroundType Background => _nested ? BackgroundType.Normal : BackgroundType.Category;

        public ChallengeSection Section { get; }

        private readonly string _status;
        private readonly bool   _collapsed;
        private readonly bool   _nested;
        private readonly Action _onClick;

        public ChallengeSectionViewType(ChallengeSection section, string status, bool collapsed, bool nested, Action onClick)
        {
            Section = section;
            _status = status;
            _collapsed = collapsed;
            _nested = nested;
            _onClick = onClick;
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
            _onClick();
        }
    }
}
