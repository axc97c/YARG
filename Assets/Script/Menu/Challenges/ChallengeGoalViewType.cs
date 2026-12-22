using System;
using Cysharp.Text;
using YARG.Challenges;
using YARG.Core.Song;
using YARG.Menu.MusicLibrary;

namespace YARG.Menu.Challenges
{
    /// <summary>A goal of a checklist, as a header above the songs that fit it.</summary>
    public class ChallengeGoalViewType : SortHeaderViewType
    {
        private readonly bool _done;

        public ChallengeGoalViewType(ChallengeGoal goal, SongEntry[] songs, bool done, bool collapsed, Action onClicked)
            : base(goal.Text, songs.Length, goal.Text, songs, collapsed, onClicked)
        {
            _done = done;
        }

        public override string GetPrimaryText(bool selected)
        {
            string text = base.GetPrimaryText(selected);
            return _done ? ZString.Format("<s>{0}</s>", text) : text;
        }

        // There are no stars to add up for a goal.
        public override string GetSideText(bool selected) => string.Empty;
    }
}
