using Cysharp.Threading.Tasks;
using RockHero.Sync;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Input;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Navigation;
using YARG.Menu.Tour;
using YARG.Online;
using YARG.Player;

namespace YARG.Menu.Updates
{
    /// <summary>
    /// Lets the player approve this computer when the server refuses it, and closes by itself when that is done. It covers
    /// everything, also the loading screen. Only show it for something that the player asked for. The words are the same in
    /// all our apps and come from Spec-DeviceApproval.md of the Server repository.
    /// </summary>
    public class DeviceApprovalPage : MonoBehaviour
    {
        private const string TEXT = "Menu.DeviceApproval.";
        private const int SORTING_ORDER = 32002; // the loading screen and what is on it have the two before it
        private const float APPROVED_SECONDS = 1.5f;

        private static readonly Color BACKGROUND = new(0.02f, 0.02f, 0.05f);

        private static DeviceApprovalPage _open;

        private readonly UniTaskCompletionSource<bool> _closed = new();
        private DeviceApproval _approval;
        private System.IDisposable _inputBlocker;
        private float _approvedTime;

        private TextMeshProUGUI _title;
        private TextMeshProUGUI _code;
        private TextMeshProUGUI _browserFailed;
        private TextMeshProUGUI _offline;
        private GameObject _body;
        private GameObject _steps;
        private GameObject _noCode;
        private GameObject _blocked;

        /// <param name="refusal">An error with <see cref="SyncException.IsDeviceRefused"/>.</param>
        /// <param name="server">The address that refused.</param>
        /// <returns>True when this computer is approved, false when the player went back.</returns>
        public static UniTask<bool> Show(SyncException refusal, string server)
        {
            if (_open == null)
            {
                _open = new GameObject("Device Approval", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster))
                    .AddComponent<DeviceApprovalPage>();
                DontDestroyOnLoad(_open.gameObject);
                _open.Open(new DeviceApproval(server, ServerConnection.Device, refusal));
            }

            return _open._closed.Task;
        }

        private void Open(DeviceApproval approval)
        {
            _approval = approval;
            Build();
            Refresh();
            // The menus get no input behind a loading screen, and this page can be in front of one
            _inputBlocker = Navigator.Instance.PushInputBlocker();
            InputManager.MenuInput += OnMenuInput;
        }

        private void Close(bool isApproved)
        {
            _open = null;
            Destroy(gameObject);
            InputManager.MenuInput -= OnMenuInput;
            _inputBlocker.Dispose();
            _approval.Dispose();
            _closed.TrySetResult(isApproved);
        }

        private void Update()
        {
            if (!_approval.IsApproved)
            {
                _approval.Update(Application.isFocused);
                Refresh();
            }
            else if (_approvedTime == 0f)
            {
                _approvedTime = Time.unscaledTime;
                _title.text = Get("Approved");
                _body.SetActive(false);
            }
            else if (Time.unscaledTime - _approvedTime >= APPROVED_SECONDS)
            {
                Close(true);
            }
        }

        private void OnMenuInput(YargPlayer player, ref GameInput input)
        {
            if (!input.Button || _approval.IsApproved || player?.Profile.CanControlMenus == false)
            {
                return;
            }

            switch ((MenuAction) input.Action)
            {
                case MenuAction.Green when _approval.Link != null:
                    OpenBrowser();
                    break;
                case MenuAction.Red:
                    Close(false);
                    break;
            }
        }

        private void OpenBrowser()
        {
            Application.OpenURL(_approval.Link);
            // Unity doesn't tell whether it worked, but then this game would no longer be in front
            CheckBrowser().Forget();
        }

        private async UniTaskVoid CheckBrowser()
        {
            await UniTask.Delay(3000, ignoreTimeScale: true);
            if (this != null && Application.isFocused)
            {
                _browserFailed.gameObject.SetActive(true);
            }
        }

        private void Refresh()
        {
            string code = _approval.ShownCode;
            _title.text = Get(_approval.IsBlocked ? "Blocked" : "Title");
            _steps.SetActive(code != null);
            _noCode.SetActive(code == null && !_approval.IsBlocked);
            _blocked.SetActive(_approval.IsBlocked);
            _offline.gameObject.SetActive(_approval.IsOffline);
            _code.text = $"<mspace=0.7em>{code}</mspace>";
        }

        #region Page parts

        private void Build()
        {
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SORTING_ORDER;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            // Also keeps the mouse away from what is behind it
            TourUi.Stretch(TourUi.Child(transform, "Background")).gameObject.AddComponent<Image>().color = BACKGROUND;

            var page = TourUi.Stretch(TourUi.Column(transform, 32f, new RectOffset(240, 240, 90, 60)));
            _title = AddText(page, "", 68f, isHeading: true);
            var body = TourUi.Size(TourUi.Column(page, 32f), flexWidth: 1, flexHeight: 1);
            _body = body.gameObject;

            string first = $"<b>{Get("First")}</b>";
            var steps = TourUi.Column(body, 32f);
            _steps = steps.gameObject;
            AddText(steps, $"{first} {Get("NotBroken")}");
            var list = TourUi.Column(steps, 10f);
            AddText(list, Get("Step1"));
            AddText(list, Get("Step2"));
            AddText(list, Get("Step3"));
            AddButton(steps, MenuAction.Green, Get("Approve"), TourUi.DARK_GREEN, OpenBrowser);
            _browserFailed = AddText(steps, Localize.KeyFormat(TEXT + "BrowserFailed", DeviceApproval.Page));
            _browserFailed.gameObject.SetActive(false);
            var codeRow = TourUi.Row(steps, 24f);
            AddText(codeRow, Get("Code"));
            _code = AddText(codeRow, "", 76f, isHeading: true);
            AddText(steps, Get("GoesAway"));
            AddText(steps, Get("Stuck"), color: TourUi.MUTED);

            var noCode = TourUi.Column(body, 32f);
            _noCode = noCode.gameObject;
            AddText(noCode, first);
            AddText(noCode, Get("Ask"));

            _blocked = AddText(body, Get("BlockedInfo")).gameObject;

            AddText(body, Localize.KeyFormat(TEXT + "Device", ServerConnection.Device.Name), color: TourUi.MUTED);
            _offline = AddText(body, Get("Offline"), color: TourUi.GOLD);

            TourUi.Size(TourUi.Child(body, "Space"), flexHeight: 1);
            AddButton(body, MenuAction.Red, Localize.Key("Menu.Common.Back"), TourUi.EMPTY, () => Close(false));
        }

        private static string Get(string key) => Localize.Key(TEXT + key);

        /// <summary>In the fonts of the loading screen, which is always there.</summary>
        private static TextMeshProUGUI AddText(Transform parent, string text, float size = 36f, bool isHeading = false,
            Color? color = null)
        {
            var label = TourUi.Child(parent, "Text").gameObject.AddComponent<TextMeshProUGUI>();
            label.font = (isHeading ? LoadingScreen.Instance.LoadingPhrase : LoadingScreen.Instance.SubPhrase).font;
            label.fontSize = size;
            label.color = color ?? Color.white;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        /// <param name="color">Dark enough for white text.</param>
        private static void AddButton(Transform parent, MenuAction action, string text, Color color,
            UnityEngine.Events.UnityAction press)
        {
            var row = TourUi.Row(parent, 20f, new RectOffset(28, 36, 16, 16));
            row.gameObject.AddComponent<Image>().color = color;
            row.gameObject.AddComponent<Button>().onClick.AddListener(press);
            TourUi.Icon(row, MenuData.NavigationIcons.GetIcon(action), 40f, MenuData.NavigationIcons.GetColor(action));
            AddText(row, text);
        }

        #endregion
    }
}
