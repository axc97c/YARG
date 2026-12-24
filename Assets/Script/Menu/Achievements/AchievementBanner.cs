using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using UnityEngine;
using YARG.Achievements;
using YARG.Core.Audio;
using YARG.Menu.Persistent;

namespace YARG.Menu.Achievements
{
    /// <summary>
    /// Shows new achievements one after another at the top of the screen, over the score screen and the menus, without
    /// getting in the way. What is still waiting when a song starts comes after it.
    /// </summary>
    public class AchievementBanner : MonoBehaviour
    {
        private const string PREFAB = "AchievementBanner";
        private const float SECONDS = 4f;
        /// <summary>How long each stays when more are waiting.</summary>
        private const float SECONDS_IN_ROW = 2.5f;
        private const float SLIDE_SECONDS = 0.35f;
        /// <summary>Leaving the screen sooner than this means nobody could read it, so it comes back later.</summary>
        private const float SECONDS_TO_READ = 1f;

        [SerializeField]
        private CanvasGroup _canvasGroup;
        [SerializeField]
        private RectTransform _panel;
        // The two things it can show; one is active at a time
        [SerializeField]
        private GameObject _unlocked;
        [SerializeField]
        private AchievementUnlockView _unlockView;
        [SerializeField]
        private GameObject _moved;
        [SerializeField]
        private AchievementMovedView _movedView;

        // Show shows one thing, or returns false if it isn't needed any more. Seen is called once it could be read.
        private static readonly Queue<(Func<AchievementBanner, bool> Show, Action Seen)> Waiting = new();
        private static AchievementBanner _instance;

        /// <summary>Never during a song or while loading.</summary>
        private static bool CanShow => !LoadingScreen.IsActive &&
            GlobalVariables.Instance.CurrentScene is SceneIndex.Menu or SceneIndex.Score;

        /// <summary>
        /// Shows what has been unlocked since the last time, such as by a failed song, which has no score screen, or by
        /// something outside a song.
        /// </summary>
        public static void ShowNew()
        {
            // The menus open before everything is loaded. What loading unlocks is for the achievements page.
            if (!LoadingScreen.IsActive)
            {
                Show(AchievementContainer.Update().Unlocked);
            }
        }

        public static void Show(IEnumerable<(AchievementStatus Status, AchievementUnlock Unlock)> unlocks)
        {
            foreach (var steps in unlocks.GroupBy(item => item.Status, item => item.Unlock))
            {
                Add(banner =>
                {
                    // The achievements page may have been opened first
                    if (steps.All(unlock => unlock.Shown))
                    {
                        return false;
                    }

                    banner._unlocked.SetActive(true);
                    banner._moved.SetActive(false);
                    banner._unlockView.Show(steps.Key, steps);
                    GlobalAudioHandler.PlaySoundEffect(SfxSample.StarGold);
                    return true;
                }, () => AchievementContainer.MarkShown(steps));
            }
        }

        /// <summary>Shows achievements that came closer, for a score screen without room for a list of them.</summary>
        public static void ShowMoved(IEnumerable<AchievementStatus> moved, AchievementOverview before)
        {
            var now = AchievementContainer.Overview;
            foreach (var status in moved)
            {
                Add(banner =>
                {
                    // Only worth saying about the song that was just played
                    if (GlobalVariables.Instance.CurrentScene != SceneIndex.Score || AchievementContainer.Overview != now)
                    {
                        return false;
                    }

                    banner._unlocked.SetActive(false);
                    banner._moved.SetActive(true);
                    banner._movedView.Show(status, before);
                    return true;
                }, () => { });
            }
        }

        private static void Add(Func<AchievementBanner, bool> show, Action seen)
        {
            Waiting.Enqueue((show, seen));
            if (_instance == null)
            {
                _instance = Instantiate(Resources.Load<AchievementBanner>(PREFAB));
                DontDestroyOnLoad(_instance.gameObject);
                _instance.StartCoroutine(_instance.ShowWaiting());
            }
        }

        private IEnumerator ShowWaiting()
        {
            float hiddenY = _panel.rect.height;
            float shownY = _panel.anchoredPosition.y;
            _canvasGroup.alpha = 0f;
            while (true)
            {
                yield return null;
                if (Waiting.Count == 0 || !CanShow)
                {
                    continue;
                }

                var item = Waiting.Dequeue();
                if (!item.Show(this))
                {
                    continue;
                }

                _canvasGroup.alpha = 1f;
                _panel.DOAnchorPosY(shownY, SLIDE_SECONDS).From(new Vector2(0f, hiddenY)).SetEase(Ease.OutCubic).SetLink(gameObject);
                float time = 0f;
                for (; CanShow && time < (Waiting.Count > 0 ? SECONDS_IN_ROW : SECONDS); time += Time.unscaledDeltaTime)
                {
                    yield return null;
                }

                if (time >= SECONDS_TO_READ)
                {
                    item.Seen();
                }
                else
                {
                    Waiting.Enqueue(item);
                }

                if (CanShow)
                {
                    yield return _panel.DOAnchorPosY(hiddenY, SLIDE_SECONDS).SetEase(Ease.InCubic).SetLink(gameObject)
                        .WaitForCompletion();
                }

                _canvasGroup.alpha = 0f;
            }
        }
    }
}
