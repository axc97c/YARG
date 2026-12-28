using UnityEngine;
using YARG.Career;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Persistent;
using YARG.Song;

namespace YARG.Menu.Career
{
    public class CareerViewType : ViewType
    {
        public override BackgroundType Background => BackgroundType.Normal;

        private readonly CareerPreset _career;
        public CareerPreset Career => _career;

        private readonly string _status;
        private readonly bool _isCompleted;

        /// <summary>Reads the progress, which is shown until the list is made again.</summary>
        public CareerViewType(CareerPreset career)
        {
            _career = career;
            var (done, total, completedOn) = CareerMenu.CountTiers(career);
            _isCompleted = total > 0 && done == total;
            _status = done == null ? string.Empty : TextColorer.AddDifficulty(_isCompleted
                ? Localize.Key("Menu.Challenges.Status.Completed")
                : Localize.KeyFormat("Menu.Challenges.Sections.Done", done, total), completedOn);
        }

        public override string GetPrimaryText(bool selected)
        {
            return FormatAs(_career.Name, TextType.Primary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            if (_isCompleted)
            {
                return TextColorer.StyleString(_status, MenuData.Colors.NavigationGreen, 700);
            }

            return TextColorer.StyleString(_status,
                selected ? MenuData.Colors.BrightText : MenuData.Colors.HeaderSecondary, 500);
        }

        #nullable enable
        public override Sprite? GetIcon()
        #nullable restore
        {
            var source = string.IsNullOrEmpty(_career.Source) ? "unknown" : _career.Source;
            return SongSources.SourceToIcon(source);
        }

        public override void ViewClick()
        {
            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.Career, false);
            if (menu.TryGetComponent<CareerMenu>(out var careerMenu))
            {
                // The save and its progress are resolved once, here, and handed over for the menu to
                // cache. Browsing the list afterwards never reads the database again.
                careerMenu.Initialize(_career, CareerMenu.LoadProgress(_career));
                menu.gameObject.SetActive(true);
            }
            else
            {
                ToastManager.ToastError("Failed to initialize career.");
            }
        }
    }
}
