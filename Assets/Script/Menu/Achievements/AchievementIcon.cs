using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using YARG.Achievements;

namespace YARG.Menu.Achievements
{
    /// <summary>
    /// The picture of an achievement: grey until it is unlocked, a question mark for a secret, and a star when there is
    /// no picture.
    /// </summary>
    public class AchievementIcon : MonoBehaviour
    {
        private static readonly Color LOCKED_COLOR = new(0.8f, 0.8f, 0.8f);

        [SerializeField]
        private RawImage _picture;
        [SerializeField]
        private Image _fallback;
        [SerializeField]
        private GameObject _questionMark;
        [SerializeField]
        private Material _greyMaterial;

        private AchievementStatus _status;

        public void Show(AchievementStatus status)
        {
            _status = status;
            _picture.enabled = false;
            _fallback.enabled = false;
            _questionMark.SetActive(status.IsHidden);
            if (!status.IsHidden)
            {
                LoadPicture(status).Forget();
            }
        }

        private async UniTaskVoid LoadPicture(AchievementStatus status)
        {
            var texture = await AchievementIcons.Load(status.Achievement.Icon);
            // Rows are reused while scrolling, so this may have to show something else by now
            if (this == null || _status != status)
            {
                return;
            }

            _picture.texture = texture;
            var graphic = texture != null ? (Graphic) _picture : _fallback;
            graphic.enabled = true;
            graphic.material = status.IsUnlocked ? null : _greyMaterial;
            graphic.color = status.IsUnlocked ? Color.white : LOCKED_COLOR;
        }
    }
}
