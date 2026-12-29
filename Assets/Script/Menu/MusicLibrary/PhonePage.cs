using RockHero.Sync;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Core.Song;
using YARG.Core.Utility;
using YARG.Input;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.Tour;
using YARG.Player;
using static YARG.Menu.Updates.DeviceApprovalPage;

namespace YARG.Menu.MusicLibrary
{
    /// <summary>
    /// Shows the QR code that lets everyone in the room pick songs, see <see cref="PhonePicks"/>. It stays open after a pick,
    /// so that others can still scan it; the library behind it is on the song already.
    /// </summary>
    public class PhonePage : MonoBehaviour
    {
        private const string TEXT = "Menu.MusicLibrary.Phone.";

        private System.IDisposable _inputBlocker;
        private Texture2D _qrCode;
        private TextMeshProUGUI _picked;
        private SongEntry _pickedBefore;

        public static void Show()
        {
            if (PhonePicks.Link == null)
            {
                ToastManager.ToastWarning(Localize.Key(TEXT + "Offline"));
                return;
            }

            Create<PhonePage>("Phone Page").Open();
        }

        private void Open()
        {
            Build();
            _pickedBefore = MusicLibraryMenu.PickedSong;
            _inputBlocker = Navigator.Instance.PushInputBlocker();
            InputManager.MenuInput += OnMenuInput;
        }

        private void OnDestroy()
        {
            InputManager.MenuInput -= OnMenuInput;
            _inputBlocker?.Dispose();
            Destroy(_qrCode);
        }

        private void Update()
        {
            var song = MusicLibraryMenu.PickedSong;
            if (song != _pickedBefore)
            {
                _pickedBefore = song;
                _picked.text = Localize.KeyFormat(TEXT + "Picked", RichTextUtils.StripRichTextTags(song.Name),
                    RichTextUtils.StripRichTextTags(song.Artist));
            }
        }

        private void OnMenuInput(YargPlayer player, ref GameInput input)
        {
            if (input.Button && (MenuAction) input.Action == MenuAction.Red && player?.Profile.CanControlMenus != false)
            {
                Close();
            }
        }

        private void Close() => Destroy(gameObject);

        private void Build()
        {
            var page = TourUi.Stretch(TourUi.Column(transform, 24f, new RectOffset(120, 120, 60, 40)));
            AddText(page, Get("Title"), 68f, isHeading: true);
            var ways = TourUi.Row(page, 60f, align: TextAnchor.UpperLeft);

            var texts = TourUi.Size(TourUi.Column(ways, 24f), width: 1120f);
            AddText(texts, Get("Scan"));
            AddText(texts, Get("Tap"));
            AddText(texts, Get("Start"));
            AddText(texts, Get("Everyone"));
            AddText(texts, Get("Until"), color: TourUi.MUTED);
            _picked = AddText(texts, "", 44f, color: TourUi.GOLD);

            _qrCode = Picture(QrCode.Draw(PhonePicks.Link));
            var picture = TourUi.Child(ways, "QR Code").gameObject.AddComponent<RawImage>();
            picture.texture = _qrCode;
            picture.raycastTarget = false;
            TourUi.Size(picture, QR_CODE_SIZE, QR_CODE_SIZE);

            TourUi.Size(TourUi.Child(page, "Space"), flexHeight: 1);
            AddButton(page, MenuAction.Red, Localize.Key("Menu.Common.Back"), TourUi.EMPTY, Close);
        }

        private static string Get(string key) => Localize.Key(TEXT + key);
    }
}
