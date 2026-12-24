using System.Linq;
using TMPro;
using UnityEngine;
using YARG.BaseGames;
using YARG.Localization;
using YARG.Core.Input;
using YARG.Menu.BaseGame;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.Settings;
using YARG.Menu.Updates;
using YARG.Settings;

namespace YARG.Menu.Main
{
    public class MainMenu : MonoBehaviour
    {
        private const float SOCIALS_OVERSHELL_OFFSET = 30f;

        private static bool _antiPiracyDialogShown;

        [SerializeField]
        private TextMeshProUGUI _versionText;
        [SerializeField]
        private RectTransform _socials;

        private float _socialsBaseY;

        private TextMeshProUGUI _baseGameLabel;
        private BaseGameBackground _background;

        private void Awake()
        {
            _socialsBaseY = _socials.anchoredPosition.y;
            _baseGameLabel = GetComponentsInChildren<NavigatableButton>(true)
                .FirstOrDefault(button => button.name == "Base Game")?
                .GetComponentInChildren<TextMeshProUGUI>(true);
            // The label shows the selected game, so stop the entry's LocalizeText from overwriting it.
            if (_baseGameLabel != null)
                Destroy(_baseGameLabel.GetComponent<LocalizeText>());
            _background = BaseGameBackground.Create(transform);
            UpdateNotice.Create(transform, _versionText.font, Updates);
        }

        private void Start()
        {
            _versionText.text = GlobalVariables.Instance.CurrentVersion;

            // Show the anti-piracy dialog if it hasn't been shown already
            // Also only show it once per game launch
            if (!_antiPiracyDialogShown && SettingsManager.Settings.ShowAntiPiracyDialog)
            {
                DialogManager.Instance.ShowOneTimeMessage(
                    "Menu.Dialog.AntiPiracy",
                    () =>
                    {
                        SettingsManager.Settings.ShowAntiPiracyDialog = false;
                        SettingsManager.SaveSettings();
                    });

                _antiPiracyDialogShown = true;
            }

            if (SettingsMenu.ConsumeOpenOnNextMenuLoad())
            {
                SettingsMenu.Instance.gameObject.SetActive(true);
            }
        }

        private void OnEnable()
        {
            // Set navigation scheme
            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                NavigationScheme.Entry.NavigateSelect,
                NavigationScheme.Entry.NavigateUp,
                NavigationScheme.Entry.NavigateDown,
                new NavigationScheme.Entry(MenuAction.Select, "Menu.Main.GoToCurrentlyPlaying", CurrentlyPlaying),
                new NavigationScheme.Entry(MenuAction.Blue, "Menu.Updates.Name", Updates)
            }, true));

            SettingsManager.Settings.ShowOvershell.OnChange += OnOvershellSettingChanged;
            PlaceSocials();

            BaseGameLibrary.Changed += RefreshBaseGame;
            RefreshBaseGame();

            GameUpdater.OnMainMenu();
        }

        private void OnDisable()
        {
            SettingsManager.Settings.ShowOvershell.OnChange -= OnOvershellSettingChanged;
            BaseGameLibrary.Changed -= RefreshBaseGame;
            Navigator.Instance?.PopScheme();
        }

        private void OnOvershellSettingChanged(OvershellMode _)
        {
            PlaceSocials();
        }

        /// <summary>
        /// Raises the social links above the overshell join strip while the overshell is shown,
        /// otherwise keeps them just above the nav bar.
        /// </summary>
        private void PlaceSocials()
        {
            float y = _socialsBaseY;
            if (MenuManager.IsOvershellEverywhere)
            {
                y += SOCIALS_OVERSHELL_OFFSET;
            }

            _socials.anchoredPosition = new Vector2(_socials.anchoredPosition.x, y);
        }

        public void CurrentlyPlaying()
        {
            MusicLibraryMenu.RequestGoToCurrentlyPlaying(MusicPlayer.NowPlaying);
            QuickPlay();
        }

        public void QuickPlay()
        {
            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.MusicLibrary, false);

            MusicLibraryMenu.LibraryMode = MusicLibraryMode.QuickPlay;

            menu.gameObject.SetActive(true);
        }

        public void BaseGame()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.BaseGame);
        }

        private void RefreshBaseGame()
        {
            var game = BaseGameLibrary.Selected;
            if (_baseGameLabel != null)
            {
                _baseGameLabel.text = Localize.KeyFormat("Menu.Main.BaseGame.Current",
                    game != null ? BaseGameLibrary.GetDisplayName(game) : Localize.Key("Menu.Main.BaseGame.Everything"));
            }

            MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full);

            _background.Show(BaseGameLibrary.GetBackground(game));
        }

        public void GameModes()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.GameModes);
        }

        public void Achievements()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.Achievements);
        }

        public void Profiles()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.ProfileList);
        }

        public void Content()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.Content);
        }

        private void Updates()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.Updates);
        }

        public void Credits()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.Credits);
        }

        public void Settings()
        {
            SettingsMenu.Instance.gameObject.SetActive(true);
        }

        public void Exit()
        {
#if UNITY_EDITOR

            UnityEditor.EditorApplication.isPlaying = false;

#else
			Application.Quit();

#endif
        }

        public void OpenDiscord()
        {
            Application.OpenURL("https://discord.gg/sqpu4R552r");
        }

        public void OpenTwitter()
        {
            Application.OpenURL("https://twitter.com/YARGGame");
        }

        public void OpenGithub()
        {
            Application.OpenURL("https://github.com/YARC-Official/YARG");
        }
    }
}
