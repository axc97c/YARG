using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using YARG.Helpers.Extensions;

namespace YARG.Menu.Dialogs
{
    public class ListWithSettingsDialog : ListDialog
    {
        [Space]
        [SerializeField]
        private Transform _settingsContainer;
        [SerializeField]
        private ListToggleSetting _toggleSettingPrefab;

        public T AddSetting<T>(T prefab)
            where T : Object
        {
            return Instantiate(prefab, _settingsContainer);
        }

        public ListToggleSetting AddToggleSetting(string label, bool initialState, UnityAction<bool> onToggled)
        {
            var toggle = AddSetting(_toggleSettingPrefab);

            toggle.Label = label;
            toggle.Toggled = initialState;
            toggle.OnToggled.AddListener(onToggled);

            // Force canvas to update layout
            // TODO: this doesn't work; why?
            if (transform is RectTransform rect)
            {
                rect.ForceUpdateRectTransforms();
                LayoutRebuilder.MarkLayoutForRebuild(rect);
            }

            return toggle;
        }

        /// <summary>
        /// Moves the settings from above the list to below it.
        /// </summary>
        public void ShowSettingsBelowList()
        {
            // Find the list's ancestor that sits beside the settings in the layout.
            var listRoot = ListContainer;
            while (listRoot != null && listRoot.parent != _settingsContainer.parent)
                listRoot = listRoot.parent;
            if (listRoot == null)
                return;

            // The dialog is laid out by fixed offsets, so move the list up by the settings' height and
            // put the settings in the space it leaves at the bottom.
            var list = (RectTransform) listRoot;
            var settings = (RectTransform) _settingsContainer;
            float height = settings.rect.height;
            float listBottom = list.offsetMin.y;

            list.offsetMin += new Vector2(0f, height);
            list.offsetMax += new Vector2(0f, height);

            settings.anchorMin = new Vector2(settings.anchorMin.x, 0f);
            settings.anchorMax = new Vector2(settings.anchorMax.x, 0f);
            settings.pivot = new Vector2(settings.pivot.x, 1f);
            settings.anchoredPosition = new Vector2(settings.anchoredPosition.x, listBottom + height);
        }

        public void ClearSettings()
        {
            _settingsContainer.DestroyChildren();
        }

        public override void ClearDialog()
        {
            base.ClearDialog();

            ClearList();
        }
    }
}
