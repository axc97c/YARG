using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using RockHero.Sync;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.BaseGames;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Menu.BaseGame;
using YARG.Menu.Data;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.Tour;
using YARG.Online;
using YARG.Online.Progress;
using YARG.Settings;

namespace YARG.Menu.Updates
{
    /// <summary>
    /// Shows what is new and gets it, or lets the player sign in first. The page follows the step of the
    /// <see cref="Updater"/>, which goes on while other menus are open.
    /// </summary>
    public class UpdatesMenu : MonoBehaviour
    {
        private const float PROGRESS_SECONDS = 0.25f;

        [SerializeField]
        private TextMeshProUGUI _headerText;
        [SerializeField]
        private RectTransform _content;
        [SerializeField]
        private NavigationGroup _items;
        [SerializeField]
        private TourUi _ui;

        private RectTransform _page;
        /// <summary>The step and form that <see cref="_page"/> was made for.</summary>
        private (UpdateStep Step, bool IsSignIn) _shown;
        /// <summary>The page has to be made again although the step is the same, once the dialog has closed.</summary>
        private bool _hasNewText;
        private string _progress;
        private TextMeshProUGUI _title;
        private TextMeshProUGUI _info;
        private RectTransform _bar;
        private TextMeshProUGUI _amount;
        private TextMeshProUGUI _speed;
        private UpdateList _list;
        private float _nextProgress;

        private string _server;
        private string _name;
        private string _password;
        private string _signInMessage;
        private CancellationTokenSource _signingIn;
        private bool _isApproving;

        private static Updater Updater => GameUpdater.Updater;
        private static string ProgressInfo => UpdateText.GetProgressInfo(GameProgress.SyncedAt, GameProgress.Error);

        private static bool NeedsSignIn => !ServerConnection.IsConnected ||
            (Updater.Step == UpdateStep.Failed && Updater.Error is SyncException { Kind: SyncErrorKind.KeyInvalid });

        /// <summary>Why the server refuses this computer; null when that isn't what went wrong.</summary>
        private static SyncException Refusal =>
            Updater.Step == UpdateStep.Failed && Updater.Error is SyncException { IsDeviceRefused: true } e ? e : null;

        /// <summary>The title and text on the page, for the remote control.</summary>
        public string Title => _title.text;
        public string Info => _info.text;

        private void Awake()
        {
            BaseGameBackground.Create(transform, 0.85f).Show(BaseGameLibrary.GetBackground(null));
        }

        private void OnEnable()
        {
            _server = ServerConnection.Account?.Server ?? ServerConnection.DEFAULT_SERVER;
            _name = ServerConnection.Account?.Name ?? "";
            _password = "";
            _signInMessage = null;
            if (!NeedsSignIn &&
                (Updater.Step is UpdateStep.None or UpdateStep.UpToDate or UpdateStep.Found || Refusal != null))
            {
                _ = Updater.Check();
            }

            Show();
        }

        private void OnDisable()
        {
            _signingIn?.Cancel();
            _password = "";
            ClosePage();
        }

        private void Update()
        {
            if (DialogManager.Instance.IsDialogShowing || LoadingScreen.IsActive || _isApproving)
            {
                return;
            }

            if (Refusal is { } refusal)
            {
                Approve(refusal, ServerConnection.Account.Server, Updater.HasUpdate ? StartUpdate : CheckAgain, GoBack).Forget();
                return;
            }

            if (_hasNewText || _progress != ProgressInfo || _shown != (Updater.Step, NeedsSignIn))
            {
                // The player is looking at it, so there is no need to ask
                bool goesOn = _shown.Step == UpdateStep.Downloading && Updater.Step == UpdateStep.Downloaded;
                Show();
                if (goesOn)
                {
                    Install().Forget();
                }
            }
            else if (_bar != null && Time.unscaledTime >= _nextProgress)
            {
                ShowProgress();
            }
        }

        private async UniTaskVoid Install()
        {
            await GameUpdater.Install();
            // It can end at the step where it began, with something new to tell
            _hasNewText = true;
        }

        /// <summary>Goes on with what was refused once the player has approved this computer.</summary>
        private async UniTaskVoid Approve(SyncException refusal, string server, Action goOn, Action goBack)
        {
            _isApproving = true;
            bool isApproved = await DeviceApprovalPage.Show(refusal, server);
            _isApproving = false;
            (isApproved ? goOn : goBack)();
        }

        /// <summary>The back button in the header calls it too.</summary>
        public void GoBack() => MenuManager.Instance.PopMenu();

        private void Show()
        {
            _shown = (Updater.Step, NeedsSignIn);
            _hasNewText = false;
            _progress = ProgressInfo;
            if (_shown.IsSignIn)
            {
                ShowSignIn();
            }
            else
            {
                ShowUpdate();
            }
        }

        #region Update

        private void ShowUpdate()
        {
            OpenPage(GetButtons(),
                new(MenuAction.Up, "Menu.Common.Up", _ => _list?.Scroll(-1), hide: true),
                new(MenuAction.Down, "Menu.Common.Down", _ => _list?.Scroll(1), hide: true),
                new(MenuAction.Left, "Menu.Common.Left", _ => _list?.ScrollPage(-1), hide: true),
                new(MenuAction.Right, "Menu.Common.Right", _ => _list?.ScrollPage(1), hide: true));

            var body = AddBody();
            var panel = AddPanel(body);
            _title = TourUi.Size(_ui.Heading(panel, UpdateText.GetTitle(Updater), 42f), 0, 52f, 1);
            if (Updater.Step is UpdateStep.Checking or UpdateStep.Downloading)
            {
                _bar = TourUi.Size(_ui.Bar(panel, 0f, MenuData.Colors.PrimaryText, 24f), height: 24f, flexWidth: 1);
                _amount = TourUi.Size(_ui.Body(panel, "", 26f), height: 40f, flexWidth: 1);
                _speed = TourUi.Size(_ui.Body(panel, "", 26f, TourUi.MUTED), height: 40f, flexWidth: 1);
                ShowProgress();
            }

            AddInfo(panel, UpdateText.GetInfo(Updater, GlobalVariables.Instance.CurrentVersion));
            var account = ServerConnection.Account;
            TourUi.Size(_ui.Body(panel, UpdateText.Get("Account", account.Name, account.Server), 22f, TourUi.MUTED),
                height: 30f, flexWidth: 1);
            TourUi.Size(_ui.Body(panel, _progress, 22f, TourUi.MUTED), height: 60f, flexWidth: 1);

            if (Updater.Update != null && Updater.Step != UpdateStep.Checking &&
                UpdateText.GetList(Updater.Update) is { Count: > 0 } lines)
            {
                var frame = AddPanel(body);
                _list = UpdateList.Create(_ui, frame, lines);
                TourUi.Size(_list, 0, 0, 1, 1);
            }
        }

        /// <summary>What the coloured buttons do on this page, for the help bar.</summary>
        private IEnumerable<NavigationScheme.Entry> GetButtons()
        {
            (string Name, Action Action)? green = Updater.Step switch
            {
                UpdateStep.UpToDate or UpdateStep.None => ("CheckAgain", CheckAgain),
                UpdateStep.Found when UpdateText.GetSpaceProblems(Updater.Update).Any() => ("CheckAgain", CheckAgain),
                UpdateStep.Found                       => ("Update", StartUpdate),
                UpdateStep.Downloading                 => ("Stop", Updater.Stop),
                UpdateStep.Stopped                     => ("Continue", StartUpdate),
                UpdateStep.Downloaded                  => ("Install", () => Install().Forget()),
                UpdateStep.Failed                      => ("TryAgain", Updater.HasUpdate ? StartUpdate : CheckAgain),
                _                                      => null,
            };
            if (green is { } button)
            {
                yield return new(MenuAction.Green, "Menu.Updates.Buttons." + button.Name, button.Action);
            }

            if (Updater.Step is UpdateStep.Checking or UpdateStep.Downloading or UpdateStep.Installing)
            {
                yield break;
            }

            if (!Updater.IncludesSongs)
            {
                yield return new(MenuAction.Blue, "Menu.Updates.Buttons.OpenSongs",
                    () => FileExplorerHelper.OpenFolder(ServerConnection.Install.SongsFolder));
            }

            if (GameProgress.Error is OtherOwnerException other)
            {
                string account = ServerConnection.Account.Name;
                yield return new(MenuAction.Yellow, "Menu.Updates.Buttons.AddProgress", () => Ask("AddProgressQuestion",
                    UpdateText.Get("AddProgressQuestion.Text", other.Owner, account), "AddProgress", GameProgress.AddToAccount));
            }

            yield return new(MenuAction.Orange, "Menu.Updates.Buttons.SignOut", () => Ask("SignOutQuestion",
                UpdateText.Get("SignOutQuestion.Text"), "SignOut", ServerConnection.SignOut));
        }

        private static void CheckAgain() => _ = Updater.Check();

        private void StartUpdate()
        {
            if (Updater.NeedsPermission)
            {
                string removed = UpdateText.GetRemoved(Updater.Update.ContentPlan);
                Ask("ManyRemovals", UpdateText.Get("ManyRemovals.Text", removed), "Remove", () =>
                {
                    Updater.AllowManyRemovals();
                    _ = Updater.Download();
                });
                return;
            }

            _ = Updater.Download();
        }

        private void ShowProgress()
        {
            _nextProgress = Time.unscaledTime + PROGRESS_SECONDS;
            var status = Updater.Progress.GetStatus();
            TourUi.SetBar(_bar, status.Share);
            (_amount.text, _speed.text) = UpdateText.GetProgress(status);
            _title.text = status.Report.WaitingForServer ? UpdateText.Get("Title.Waiting") : UpdateText.GetTitle(Updater);
        }

        private static void Ask(string question, string text, string confirm, Action confirmed)
        {
            var dialog = DialogManager.Instance.ShowMessage(UpdateText.Get(question + ".Title"), text);
            dialog.ClearButtons();
            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.BrightButton, DialogManager.Instance.ClearDialog);
            dialog.AddDialogButton("Menu.Updates.Buttons." + confirm, MenuData.Colors.CancelButton, () =>
            {
                DialogManager.Instance.ClearDialog();
                confirmed();
            });
        }

        #endregion

        #region Signing in

        private void ShowSignIn()
        {
            OpenPage(new[]
            {
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", () => _items.ConfirmSelection()),
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up", context => _items.SelectPrevious(context.IsRepeat)),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down", context => _items.SelectNext(context.IsRepeat)),
            });

            var body = AddBody();
            var panel = AddPanel(body);
            _title = TourUi.Size(_ui.Heading(panel, UpdateText.Get("Title.SignIn"), 42f), 0, 52f, 1);
            AddInfo(panel, _signInMessage ?? (ServerConnection.IsConnected
                ? UpdateText.GetError(Updater.Error)
                : UpdateText.Get("SignIn.Info")));

            var rows = TourUi.Size(TourUi.Column(body, 8f), 0, 0, 1, 1);
            AddField(rows, "Name", _name, text => _name = text);
            AddField(rows, "Password", _password, text => _password = text, isPassword: true);
            AddField(rows, "Server", _server, text => _server = text);
            AddRow(rows, UpdateText.Get("Buttons.SignIn"), "", () => SignIn().Forget());
            _items.SelectAt(_name.Length == 0 ? 0 : _password.Length == 0 ? 1 : 3);
        }

        private void AddField(Transform rows, string key, string value, Action<string> change, bool isPassword = false)
        {
            string label = UpdateText.Get("SignIn." + key);
            string shown = value.Length == 0 ? UpdateText.Get("SignIn.Empty") : isPassword ? new string('*', 8) : value;
            AddRow(rows, label, shown, () =>
            {
                var dialog = DialogManager.Instance.ShowRenameDialog(label, text =>
                {
                    change(text);
                    _hasNewText = true;
                });
                dialog.SetText(isPassword ? "" : value, isPassword);
            });
        }

        private void AddRow(Transform rows, string label, string value, Action confirm)
        {
            var row = _ui.ListRow(rows, 80f);
            TourUi.Size(_ui.Heading(row.transform, label, 30f), 220f);
            TourUi.Size(_ui.Body(row.transform, value, 28f, TourUi.MUTED, TextAlignmentOptions.Left), 0, flexWidth: 1);
            TourUi.MakeSelectable(_items, row, confirm, selected => _ui.ShowSelected(row, selected));
        }

        private async UniTaskVoid SignIn()
        {
            if (_signingIn != null)
            {
                return;
            }

            string songsFolder = ServerConnection.FindSongsFolder(SettingsManager.Settings.SongFolders);
            if (_name.Length == 0 || _password.Length == 0)
            {
                _info.text = UpdateText.Get("SignIn.Missing");
                return;
            }

            if (ServerConnection.OtherGame is { } other)
            {
                _info.text = UpdateText.Get("SignIn.OtherGame", other);
                return;
            }

            if (ServerConnection.Install == null && songsFolder == null)
            {
                _info.text = UpdateText.Get("SignIn.NoSongsFolder");
                return;
            }

            _info.text = UpdateText.Get("SignIn.Busy");
            using var cancel = _signingIn = new CancellationTokenSource();
            try
            {
                await ServerConnection.SignIn(_server, _name, _password, songsFolder, cancel.Token);
                _password = "";
                _signInMessage = null;
                if (isActiveAndEnabled)
                {
                    _ = Updater.Check();
                }
            }
            catch (Exception e)
            {
                if (cancel.IsCancellationRequested)
                {
                    return;
                }

                YargLogger.LogFormatInfo("Couldn't sign in: {0}", e.Message);
                if (e is SyncException { IsDeviceRefused: true } refusal)
                {
                    _info.text = UpdateText.Get("SignIn.Info");
                    Approve(refusal, ServerConnection.AddressOf(_server), () => SignIn().Forget(), () => { }).Forget();
                    return;
                }

                _signInMessage = e is ArgumentException ? UpdateText.Get("SignIn.BadServer") : UpdateText.GetError(e);
                _info.text = _signInMessage;
            }
            finally
            {
                _signingIn = null;
            }
        }

        #endregion

        #region Page parts

        private void OpenPage(IEnumerable<NavigationScheme.Entry> buttons, params NavigationScheme.Entry[] other)
        {
            ClosePage();
            _headerText.text = UpdateText.Get("Name");
            _page = TourUi.Stretch(TourUi.Column(_content));
            var entries = buttons.Concat(other).Append(new(MenuAction.Red, "Menu.Common.Back", GoBack)).ToList();
            // Without music, because an open song can't be replaced
            _ = Navigator.Instance.PushScheme(new NavigationScheme(entries, false));
        }

        private void ClosePage()
        {
            if (_page == null)
            {
                return;
            }

            _items.ClearNavigatables();
            (_bar, _list) = (null, null);
            // Destroying waits for the end of the frame
            _page.gameObject.SetActive(false);
            Destroy(_page.gameObject);
            _page = null;
            Navigator.Instance?.PopScheme();
        }

        private RectTransform AddBody() => TourUi.Size(TourUi.Row(_page, 32f, new RectOffset(56, 56, 40, 40), TextAnchor.UpperLeft),
            height: 0, flexWidth: 1, flexHeight: 1);

        private RectTransform AddPanel(Transform body)
        {
            var panel = TourUi.Size(_ui.Panel(body, TourUi.PANEL), 0, 0, 1, 1).rectTransform;
            return TourUi.Group<VerticalLayoutGroup>(panel, 14f, new RectOffset(40, 40, 32, 32), TextAnchor.UpperLeft);
        }

        private void AddInfo(Transform panel, string text)
        {
            _info = TourUi.Size(_ui.Body(panel, text, 28f), 0, 0, 1, 1);
            _info.enableAutoSizing = true; // only shrinks
            _info.fontSizeMin = 18f;
            _info.fontSizeMax = 28f;
        }

        #endregion
    }
}
