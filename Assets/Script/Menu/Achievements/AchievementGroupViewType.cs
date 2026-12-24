using System;
using System.Collections.Generic;
using YARG.Achievements;
using YARG.Menu.ListMenu;

namespace YARG.Menu.Achievements
{
    /// <summary>A group of achievements, or the ones that are nearly there.</summary>
    public class AchievementGroupViewType : BaseViewType
    {
        private readonly string     _name;
        private readonly string     _count;
        private readonly Func<bool> _isFocused;

        /// <summary>Selecting another group is also possible while the other list has the focus, but less visible.</summary>
        public bool IsFocused => _isFocused();

        public IReadOnlyList<AchievementStatus> Statuses { get; }
        public Action OnClick { get; }

        public override BackgroundType Background => BackgroundType.Normal;

        /// <param name="count">Shown behind the name.</param>
        public AchievementGroupViewType(string name, string count, IReadOnlyList<AchievementStatus> statuses,
            Func<bool> isFocused, Action<AchievementGroupViewType> onClick)
        {
            _name = name;
            _count = count;
            _isFocused = isFocused;
            Statuses = statuses;
            OnClick = () => onClick(this);
        }

        public override string GetPrimaryText(bool selected) =>
            FormatAs(_name, selected ? TextType.Bright : TextType.Primary, selected);

        public override string GetSecondaryText(bool selected) =>
            FormatAs(_count, selected ? TextType.Bright : TextType.Primary, selected);
    }
}
