using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Achievements;

namespace YARG.Menu.Achievements
{
    /// <summary>The achievements that came closer with the last song, to the left of the score cards.</summary>
    public class AchievementScorePanel : MonoBehaviour
    {
        private const string PREFAB = "AchievementScorePanel";
        private const int MAX_MOVED = 3;
        // Beside a single card it is as far from it as the panel of Tour on the other side; two cards leave less room.
        private const float X_ONE_CARD = -560f;
        private const float X_TWO_CARDS = -703f;
        private const int MAX_CARDS = 2;

        [SerializeField]
        private List<AchievementMovedView> _views;

        /// <summary>Shows what the song did for the achievements: new ones as banners, and the ones that came closer.</summary>
        /// <param name="screen">The score screen, which is as large as a full HD screen.</param>
        public static void ShowResult(Transform screen, int cards)
        {
            var before = AchievementContainer.Overview;
            var update = AchievementContainer.Update();
            AchievementBanner.Show(update.Unlocked);

            var moved = update.Moved.Take(MAX_MOVED).ToList();
            if (moved.Count == 0)
            {
                return;
            }

            if (cards > MAX_CARDS)
            {
                // The cards take up the whole screen
                AchievementBanner.ShowMoved(moved, before);
                return;
            }

            var panel = Instantiate(Resources.Load<AchievementScorePanel>(PREFAB), screen);
            var rect = (RectTransform) panel.transform;
            rect.anchoredPosition = new Vector2(cards == 1 ? X_ONE_CARD : X_TWO_CARDS, rect.anchoredPosition.y);
            for (int i = 0; i < panel._views.Count; i++)
            {
                panel._views[i].gameObject.SetActive(i < moved.Count);
                if (i < moved.Count)
                {
                    panel._views[i].Show(moved[i], before);
                }
            }
        }
    }
}
