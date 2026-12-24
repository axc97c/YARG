using System;
using YARG.Achievements;
using YARG.Menu.ListMenu;

namespace YARG.Menu.Achievements
{
    /// <summary>One achievement in the list.</summary>
    public class AchievementViewType : BaseViewType
    {
        private readonly Func<bool> _isFocused;

        /// <summary>The list has the focus. Otherwise nothing in it is highlighted.</summary>
        public bool IsFocused => _isFocused();

        public AchievementStatus Status { get; }
        public Action OnClick { get; }

        // The category background is the green one of finished achievements
        public override BackgroundType Background => Status.IsFinished ? BackgroundType.Category : BackgroundType.Normal;

        public AchievementViewType(AchievementStatus status, Func<bool> isFocused, Action<AchievementViewType> onClick)
        {
            Status = status;
            _isFocused = isFocused;
            OnClick = () => onClick(this);
        }

        public override string GetPrimaryText(bool selected) => FormatAs(AchievementText.GetName(Status),
            selected || Status.IsUnlocked ? TextType.Bright : TextType.Primary, selected);

        public override string GetSecondaryText(bool selected) => FormatAs(AchievementText.GetText(Status),
            selected || Status.IsFinished ? TextType.Bright : TextType.Primary, selected);
    }
}
