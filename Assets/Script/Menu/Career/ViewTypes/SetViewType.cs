using System;
using UnityEngine;
using YARG.Song;
using YARG.BaseGames;
using YARG.Localization;
using Set = YARG.BaseGames.BaseGame;

namespace YARG.Menu.Career
{
    /// <summary>A song set row on the Set list page; confirming it selects the set.</summary>
    public class SetViewType : ViewType
    {
        public override BackgroundType Background => BackgroundType.Normal;

        public Set Set { get; }

        private readonly Action<Set> _onChosen;

        public SetViewType(Set set, Action<Set> onChosen)
        {
            Set = set;
            _onChosen = onChosen;
        }

        public override string GetPrimaryText(bool selected)
        {
            return FormatAs(Set.DisplayName, TextType.Primary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            return FormatAs(Localize.KeyFormat("Menu.Main.BaseGame.SongCount", BaseGameLibrary.GetStats(Set).Songs),
                TextType.Secondary, selected);
        }

        #nullable enable
        public override Sprite? GetIcon()
        #nullable restore
        {
            return SongSources.SourceToIcon(BaseGameLibrary.GetStats(Set).Source ?? "unknown");
        }

        public override void ViewClick()
        {
            _onChosen(Set);
        }
    }
}
