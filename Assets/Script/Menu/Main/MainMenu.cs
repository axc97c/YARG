using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.BaseGames;
using YARG.Core.IO;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Core.Input;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.Settings;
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
        private RawImage _background;
        private Texture2D _backgroundTexture;
        private string _backgroundPath;
        private CancellationTokenSource _backgroundCts;

        private void Awake()
        {
            _socialsBaseY = _socials.anchoredPosition.y;
            _baseGameLabel = GetComponentsInChildren<NavigatableButton>(true)
                .FirstOrDefault(button => button.name == "Base Game")?
                .GetComponentInChildren<TextMeshProUGUI>(true);
            // The label shows the selected game, so stop the entry's LocalizeText from overwriting it.
            if (_baseGameLabel != null)
                Destroy(_baseGameLabel.GetComponent<LocalizeText>());
            CreateBackground();
        }

        private void OnDestroy()
        {
            _backgroundCts?.Cancel();
            if (_backgroundTexture != null)
                Destroy(_backgroundTexture);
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
                new NavigationScheme.Entry(MenuAction.Select, "Menu.Main.GoToCurrentlyPlaying", CurrentlyPlaying)
            }, true));

            SettingsManager.Settings.ShowOvershell.OnChange += OnOvershellSettingChanged;
            PlaceSocials();

            BaseGameLibrary.Changed += RefreshBaseGame;
            RefreshBaseGame();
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

        /// <summary>
        /// Lets the player pick which base game the library and careers show, or "Everything".
        /// </summary>
        public void BaseGame()
        {
            var dialog = DialogManager.Instance.ShowListWithSettings(Localize.Key("Menu.Main.BaseGame.Title"));

            dialog.AddListButton(Localize.Key("Menu.Main.BaseGame.Everything"), () => BaseGameLibrary.Select(null));
            var gameButtons = new List<(ColoredButton Button, BaseGame Game)>();
            foreach (var game in BaseGameLibrary.Games)
                gameButtons.Add((dialog.AddListButton(GetGameLabel(game), () => BaseGameLibrary.Select(game)), game));

            // Game names show whether their DLC is included, so refresh them when it changes.
            var dlcToggle = dialog.AddToggleSetting(Localize.Key("Menu.Main.BaseGame.IncludeDlc"),
                BaseGameLibrary.IncludeDlc, value =>
                {
                    BaseGameLibrary.IncludeDlc = value;
                    foreach (var (button, game) in gameButtons)
                        button.Text.text = GetGameLabel(game);
                });
            dialog.ShowSettingsBelowList();
            dialog.AddNavigationAction(MenuAction.Blue, "Menu.Main.BaseGame.IncludeDlc",
                () => dlcToggle.Toggled = !dlcToggle.Toggled);
        }

        /// <summary>A game's name, marked when its DLC is included.</summary>
        private static string GetGameLabel(BaseGame game)
        {
            return BaseGameLibrary.IncludeDlc && game.DlcFolder != null
                ? Localize.KeyFormat("Menu.Main.BaseGame.WithDlc", game.Name)
                : game.Name;
        }

        private void RefreshBaseGame()
        {
            var game = BaseGameLibrary.Selected;
            if (_baseGameLabel != null)
            {
                _baseGameLabel.text = Localize.KeyFormat("Menu.Main.BaseGame.Current",
                    game != null ? GetGameLabel(game) : Localize.Key("Menu.Main.BaseGame.Everything"));
            }

            MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full);

            var path = BaseGameLibrary.GetBackground(game);
            if (path == _backgroundPath)
                return;

            _backgroundPath = path;
            _backgroundCts?.Cancel();
            _backgroundCts = new CancellationTokenSource();
            LoadBackground(path, _backgroundCts.Token).Forget();
        }

        /// <summary>
        /// Adds a full-screen image behind the menu, drawn over the animated 3D backdrop.
        /// </summary>
        private void CreateBackground()
        {
            var root = new GameObject("Base Game Background", typeof(RectTransform), typeof(Canvas));
            var rootRect = (RectTransform) root.transform;
            rootRect.SetParent(transform, false);
            rootRect.SetAsFirstSibling();
            rootRect.anchorMin = Vector2.zero;
            rootRect.anchorMax = Vector2.one;
            rootRect.offsetMin = rootRect.offsetMax = Vector2.zero;

            // Its own canvas, sorted below the menu, so the buttons stay on top.
            var canvas = root.GetComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = -1;

            var image = new GameObject("Image", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
            image.transform.SetParent(rootRect, false);
            _background = image.GetComponent<RawImage>();
            _background.raycastTarget = false;
            var fitter = image.GetComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;

            // Darken the art so the menu text stays readable.
            var shade = new GameObject("Shade", typeof(RectTransform), typeof(RawImage));
            var shadeRect = (RectTransform) shade.transform;
            shadeRect.SetParent(rootRect, false);
            shadeRect.anchorMin = Vector2.zero;
            shadeRect.anchorMax = Vector2.one;
            shadeRect.offsetMin = shadeRect.offsetMax = Vector2.zero;
            var shadeImage = shade.GetComponent<RawImage>();
            shadeImage.color = new Color(0f, 0f, 0f, 0.55f);
            shadeImage.raycastTarget = false;

            root.SetActive(false);
        }

        private async UniTaskVoid LoadBackground(string path, CancellationToken token)
        {
            Texture2D texture = null;
            if (path != null)
            {
                try
                {
                    // Decoding goes through the native image library, so keep it off the main thread.
                    using var image = await UniTask.RunOnThreadPool(() => YARGImage.Load(path));
                    texture = image?.LoadTexture(true);
                }
                catch (System.Exception e)
                {
                    YARG.Core.Logging.YargLogger.LogException(e, $"Failed to load background {path}!");
                }
            }

            if (token.IsCancellationRequested || this == null)
            {
                if (texture != null)
                    Destroy(texture);
                return;
            }

            if (_backgroundTexture != null)
                Destroy(_backgroundTexture);
            _backgroundTexture = texture;

            _background.texture = texture;
            if (texture != null)
            {
                // Decoded textures come out flipped.
                _background.uvRect = new Rect(0, 0, 1, -1);
                _background.GetComponent<AspectRatioFitter>().aspectRatio = (float) texture.width / texture.height;
            }

            _background.transform.parent.gameObject.SetActive(texture != null);
        }

        public void GameModes()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.GameModes);
        }

        public void Profiles()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.ProfileList);
        }

        public void Content()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.Content);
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
