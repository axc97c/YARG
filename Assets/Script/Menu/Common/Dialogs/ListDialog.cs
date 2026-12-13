using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Helpers.Extensions;
using YARG.Menu.Data;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;

namespace YARG.Menu.Dialogs
{
    public class ListDialog : Dialog
    {
        [Space]
        [SerializeField]
        private Transform _listContainer;
        [SerializeField]
        private ColoredButton _listButtonPrefab;

        // List buttons are plain Unity buttons, so controller navigation over them is handled here.
        private readonly List<ColoredButton> _listButtons = new();
        private readonly List<NavigationScheme.Entry> _extraEntries = new();
        private int _selectedIndex = -1;

        protected Transform ListContainer => _listContainer;

        public ColoredButton AddListButton(string text, UnityAction handler = null, bool closeOnClick = true)
        {
            var button = AddListEntry(_listButtonPrefab);
            _listButtons.Add(button);
            if (_listButtons.Count == 1)
                Select(0);

            button.Text.text = text;
            if (closeOnClick)
            {
                if (handler != null)
                {
                    button.OnClick.AddListener(() =>
                    {
                        handler();
                        DialogManager.Instance.ClearDialog();
                    });
                }
                else
                {
                    button.OnClick.AddListener(() => DialogManager.Instance.ClearDialog());
                }
            }
            else if (handler != null)
            {
                button.OnClick.AddListener(handler);
            }

            return button;
        }

        /// <summary>
        /// Adds a controller action (such as a colour button) to this dialog, shown in the help bar.
        /// </summary>
        public void AddNavigationAction(MenuAction action, string localizeKey, UnityAction handler)
        {
            _extraEntries.Add(new NavigationScheme.Entry(action, localizeKey, () => handler()));

            // The scheme was pushed when the dialog opened, so replace it to include the new action.
            Navigator.Instance.PopScheme();
            Navigator.Instance.PushSchemeImmediate(GetNavigationScheme());
        }

        protected override NavigationScheme GetNavigationScheme()
        {
            var entries = new List<NavigationScheme.Entry>
            {
                new(MenuAction.Up, "Menu.Common.Up", ctx =>
                {
                    if (_listButtons.Count > 0)
                        Select(_selectedIndex - 1);
                    else
                        NavigationGroup.SelectPrevious(ctx.IsRepeat);
                }),
                new(MenuAction.Down, "Menu.Common.Down", ctx =>
                {
                    if (_listButtons.Count > 0)
                        Select(_selectedIndex + 1);
                    else
                        NavigationGroup.SelectNext(ctx.IsRepeat);
                }),
                new(MenuAction.Green, "Menu.Common.Confirm", () =>
                {
                    if (_selectedIndex >= 0 && _selectedIndex < _listButtons.Count)
                        _listButtons[_selectedIndex].OnClick.Invoke();
                    else
                        NavigationGroup.ConfirmSelection();
                }),
                new(MenuAction.Red, "Menu.Common.Back", () => DialogManager.Instance.ClearDialog()),
            };
            entries.AddRange(_extraEntries);
            return new NavigationScheme(entries, null);
        }

        private void Select(int index)
        {
            if (_listButtons.Count == 0)
                return;

            // Wrap around, like other menus.
            index = (index % _listButtons.Count + _listButtons.Count) % _listButtons.Count;

            if (_selectedIndex >= 0 && _selectedIndex < _listButtons.Count)
                _listButtons[_selectedIndex].EnableButton();

            _selectedIndex = index;
            _listButtons[index].SetBackgroundAndTextColor(MenuData.Colors.ConfirmButton);
            _listButtons[index].Text.color = MenuData.Colors.BrightText;

            var scrollRect = _listContainer.GetComponentInParent<ScrollRect>();
            if (scrollRect != null && _listButtons.Count > 1)
                scrollRect.verticalNormalizedPosition = 1f - (float) index / (_listButtons.Count - 1);
        }

        public T AddListEntry<T>(T prefab)
            where T : Object
        {
            return Instantiate(prefab, _listContainer);
        }

        public void ClearList()
        {
            _listContainer.DestroyChildren();
            _listButtons.Clear();
            _selectedIndex = -1;
        }

        public override void ClearDialog()
        {
            base.ClearDialog();

            ClearList();
        }
    }
}
