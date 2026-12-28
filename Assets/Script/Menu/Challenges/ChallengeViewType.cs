using System;
using System.Linq;
using UnityEngine;
using YARG.Challenges;
using YARG.Helpers;
using YARG.Menu.Career;
using YARG.Menu.Data;
using YARG.Menu.Persistent;
using YARG.Song;

namespace YARG.Menu.Challenges
{
    /// <summary>A challenge on the challenge list; confirming it opens its page.</summary>
    public class ChallengeViewType : ViewType
    {
        public override BackgroundType Background => BackgroundType.Normal;

        public Challenge       Challenge { get; }
        /// <summary>Null when nobody has joined.</summary>
        public ChallengeStatus Status    { get; }

        private bool IsDone => Status?.CompletedAt != null;

        public ChallengeViewType(Challenge challenge, ChallengeStatus status)
        {
            Challenge = challenge;
            Status = status;
        }

        public override string GetPrimaryText(bool selected)
        {
            string title = ChallengeText.GetTitle(Challenge);
            return IsDone && !selected
                ? TextColorer.StyleString(title, MenuData.Colors.NavigationGreen, 500)
                : FormatAs(title, TextType.Primary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            string status = TextColorer.AddDifficulty(ChallengeText.GetStatus(Challenge, Status, DateTime.Now), Status?.CompletedOn);
            return IsDone
                ? TextColorer.StyleString(status, MenuData.Colors.NavigationGreen, 700)
                : FormatAs(status, selected ? TextType.Secondary : TextType.Primary, selected);
        }

        #nullable enable
        public override Sprite? GetIcon()
        #nullable restore
        {
            return SongSources.SourceToIcon(Challenge.Songs.FirstOrDefault()?.Source ?? "unknown");
        }

        public override void ViewClick()
        {
            if (!Challenge.IsPlayable)
            {
                ToastManager.ToastWarning(ChallengeText.GetMissingSongs(Challenge));
                return;
            }

            ChallengeMenu.Open(Challenge);
        }
    }
}
