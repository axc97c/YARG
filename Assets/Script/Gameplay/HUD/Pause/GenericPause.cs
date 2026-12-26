using System;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Challenges;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Replays;

namespace YARG.Gameplay.HUD
{
    public class GenericPause : GameplayBehaviour
    {
        // Only set in the menus a challenge or tour can open
        [SerializeField]
        protected TextMeshProUGUI _title;

        protected bool HasNavigationScheme { get; set; }
        protected override bool DisableUntilSongStarts => false;

        protected PauseMenuManager PauseMenuManager { get; private set; }

        protected override void GameplayAwake()
        {
            PauseMenuManager = FindAnyObjectByType<PauseMenuManager>();
        }

        protected virtual void OnEnable()
        {
            // The quick settings are opened from these menus, and have none of the options below
            bool hasOptions = _title != null;
            if (hasOptions && GameManager.Challenge != null)
            {
                SetChallengeOptions();
            }
            else if (hasOptions && GameManager.Tour != null)
            {
                SetTourOptions();
            }

            if (Navigator.Instance == null)
            {
                return;
            }

            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                NavigationScheme.Entry.NavigateSelect,
                new NavigationScheme.Entry(
                    MenuAction.Red,
                    "Menu.Common.Back",
                    Back,
                    allowsRestrictedPlayers: true
                ),
                new NavigationScheme.Entry(
                    MenuAction.Start,
                    "Menu.Pause.Generic.Resume",
                    Back,
                    hide: true,
                    allowsRestrictedPlayers: true
                ),
                NavigationScheme.Entry.NavigateUp,
                NavigationScheme.Entry.NavigateDown,
            }, false));
            HasNavigationScheme = true;
        }

        protected virtual void OnDisable()
        {
            if (HasNavigationScheme)
            {
                if (Navigator.Instance != null)
                {
                    Navigator.Instance.PopScheme();
                }

                HasNavigationScheme = false;
            }
        }

        /// <summary>
        /// Leaves out what the challenge being played doesn't allow, and makes Restart and Quit say what they cost.
        /// </summary>
        protected virtual void SetChallengeOptions()
        {
            var context = GameManager.Challenge;
            var before = GameManager.ChallengeProgressBefore;
            var after = GameManager.GetChallengeStatus().Progress;
            var cost = ChallengeMessages.GetLeaveCost(before, after);

            string restart = null;
            if (ChallengeMessages.CanRestart(context.Challenge, context.SongIndex, after))
            {
                restart = cost == ChallengeLeaveCost.Retry
                    ? GetRetryText("Menu.Pause.Challenge.RestartUsesRetry")
                    : Localize.Key("Menu.Pause.Generic.Restart");
            }

            string quit = cost switch
            {
                ChallengeLeaveCost.Run    => Localize.Key("Menu.Pause.Challenge.QuitEndsRun"),
                ChallengeLeaveCost.Strike => Localize.Key("Menu.Pause.Challenge.QuitCountsAsStrike"),
                ChallengeLeaveCost.Retry  => GetRetryText("Menu.Pause.Challenge.QuitUsesRetry"),
                _                         => Localize.Key("Menu.Pause.Challenge.Back"),
            };

            _title.text = Localize.Key("Menu.Pause.Challenge.Title");
            SetOption("Menu.Pause.Generic.Practice", null);
            SetOption("Menu.Pause.Generic.Restart", restart);
            SetOption("Menu.Pause.Generic.BackToLibrary", quit);

            string GetRetryText(string key)
            {
                int left = (context.Challenge.Limits.Retries ?? 0) - before.RetriesUsed;
                return left == 1 ? Localize.Key(key, "One") : Localize.KeyFormat((key, "Many"), left);
            }
        }

        /// <summary>The same for a tour, where leaving the song in any way counts as failing it.</summary>
        protected virtual void SetTourOptions()
        {
            int retries = GameManager.Tour.Retries;
            string GetRetryText(string key) =>
                retries == 1 ? Localize.Key(key, "One") : Localize.KeyFormat((key, "Many"), retries);

            _title.text = Localize.Key("Menu.Pause.Tour.Title");
            SetOption("Menu.Pause.Generic.Practice", null);
            SetOption("Menu.Pause.Quickplay.SaveReplay", null);
            SetOption("Menu.Pause.Generic.Restart",
                retries == 0 ? null : GetRetryText("Menu.Pause.Challenge.RestartUsesRetry"));
            SetOption("Menu.Pause.Generic.BackToLibrary", retries == 0
                ? Localize.Key("Menu.Pause.Challenge.QuitEndsRun")
                : GetRetryText("Menu.Pause.Challenge.QuitUsesRetry"));
        }

        /// <summary>
        /// Changes the text of the option with <paramref name="localizationKey"/>, if this menu has it. Null hides it.
        /// </summary>
        protected void SetOption(string localizationKey, string text)
        {
            var option = GetComponentsInChildren<GenericPauseOption>(true)
                .FirstOrDefault(option => option.LocalizationKey == localizationKey);
            if (option == null)
            {
                return;
            }

            if (text != null)
            {
                option.SetText(text);
                return;
            }

            // Navigation skips inactive options, but one that is still selected could be confirmed.
            option.GetComponent<NavigatableBehaviour>().SetSelected(false, SelectionOrigin.Programmatically);
            option.gameObject.SetActive(false);
        }

        public virtual void Back()
        {
            PauseMenuManager.PopAllMenusWithResume();
        }

        public virtual void Restart()
        {
            PauseMenuManager.Restart();
        }

        public void TogglePractice()
        {
            GlobalVariables.State.IsPractice = !GlobalVariables.State.IsPractice;
            GlobalVariables.State.SavedInputTime = GlobalVariables.State.IsPractice ? GameManager.InputTime : null;
            PauseMenuManager.Restart();
        }

        public void SaveReplay()
        {
            bool succeeded = false;
            try
            {
                succeeded = GameManager.SaveReplay(GameManager.InputTime, ReplayContainer.ReplayDirectory) != null;
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to save replay mid-song");
            }

            if (succeeded)
            {
                DialogManager.Instance.ShowMessage("Replay Saved",
                    "The replay was successfully saved mid-song. This replay can be accessed in the " +
                    "\"Imported Songs\" tab in the \"History\" menu.");
            }
            else
            {
                DialogManager.Instance.ShowMessage("Failed to Save Replay",
                    "The replay was unable to be saved mid-song. This could be because the replay only had bots " +
                    "or an error occurred. Please check the logs for more info.");
            }
        }

        public virtual void BackToLibrary()
        {
            PauseMenuManager.Quit();
        }

        public void OpenQuickSettings()
        {
            PauseMenuManager.PushMenu(PauseMenuManager.Menu.QuickSettings);
        }
    }
}
