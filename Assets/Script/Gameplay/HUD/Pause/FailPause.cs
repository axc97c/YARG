using Cysharp.Threading.Tasks;
using UnityEngine;
using YARG.Challenges;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Settings;
using YARG.Tour;

namespace YARG.Gameplay.HUD
{
    public class FailPause : GenericPause
    {
        [SerializeField]
        private GameObject[] _separators;

        protected override void OnEnable()
        {
            if (GameManager.Challenge != null)
            {
                SetChallengeOptions();
            }
            else if (GameManager.Tour != null)
            {
                SetTourOptions();
            }

            HandleNavigationScheme();
        }

        // The fail is already saved, so unlike in the pause menu there is no cost left to warn about.
        protected override void SetChallengeOptions()
        {
            var context = GameManager.Challenge;
            var limits = context.Challenge.Limits;
            var progress = GameManager.GetChallengeStatus().Progress;

            string restart = null;
            if (ChallengeMessages.CanRestart(context.Challenge, context.SongIndex, progress))
            {
                restart = limits.Retries is { } retries
                    ? Localize.KeyFormat("Menu.Pause.Challenge.RetryWithLeft", retries - progress.RetriesUsed)
                    : Localize.Key("Menu.Pause.Challenge.Retry");
            }
            else if (!progress.Ended)
            {
                restart = Localize.Key("Menu.Pause.Challenge.NextSong");
            }
            else
            {
                _title.text = Localize.Key("Gameplay.Challenge", progress.GoalMet ? "RunComplete" : "RunOver");
            }

            SetOptions(restart, Localize.Key("Menu.Pause.Challenge.Back"));
        }

        protected override void SetTourOptions()
        {
            var run = GameManager.Tour;
            if (run.Phase == TourPhase.Failed)
            {
                SetOptions(Localize.KeyFormat("Menu.Pause.Challenge.RetryWithLeft", run.Retries),
                    Localize.Key("Menu.Pause.Tour.EndRun"));
                return;
            }

            _title.text = Localize.Key("Gameplay.Challenge.RunOver");
            SetOptions(null, Localize.Key("Menu.Common.Continue"));
        }

        /// <summary>Leaves only these two options. Null hides one.</summary>
        private void SetOptions(string restart, string back)
        {
            SetOption("Menu.Pause.Fail.EnableNoFailandResume", null);
            SetOption("Menu.Pause.Fail.EnableNoFailandRestart", null);
            SetOption("Menu.Pause.Generic.Practice", null);
            SetOption("Menu.Pause.Generic.Restart", restart);
            SetOption("Menu.Pause.Generic.BackToLibrary", back);
            foreach (var separator in _separators)
            {
                separator.SetActive(false);
            }
        }

        /// <summary>Plays the song again, or in a run that goes on after a fail the one after it.</summary>
        public override void Restart()
        {
            if (GameManager.Challenge is { } context)
            {
                var status = GameManager.GetChallengeStatus();
                if (!ChallengeMessages.CanRestart(context.Challenge, context.SongIndex, status.Progress))
                {
                    ChallengeContext.ContinueRun(context.Challenge, status.Run, status.Progress.NextSong);
                    return;
                }
            }

            base.Restart();
        }

        /// <summary>In a tour this ends the run, if it wasn't over yet.</summary>
        public override void BackToLibrary()
        {
            if (GameManager.Tour != null)
            {
                GameManager.Tour.GiveUp();
                TourSession.Save();
            }

            base.BackToLibrary();
        }

        private async void HandleNavigationScheme()
        {
            await UniTask.WaitForSeconds(0.5f, true, cancellationToken: this.GetCancellationTokenOnDestroy());
            if (!isActiveAndEnabled || Navigator.Instance == null)
            {
                return;
            }

            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                NavigationScheme.Entry.NavigateSelect,
                NavigationScheme.Entry.NavigateUp,
                NavigationScheme.Entry.NavigateDown,
            }, false));
            HasNavigationScheme = true;
        }
        public void EnableNoFail(bool resume)
        {
            // It feels a bit icky reaching down into the settings like this
            SettingsManager.Settings.NoFail.SetValueWithoutNotify(NoFailMode.On);
            if (resume)
            {
                // UnfailSong already resumes, don't do it twice by calling Back()
                PauseMenuManager.PopAllMenus();
                GameManager.UnfailSong();
            }
            else
            {
                Restart();
            }
        }
    }
}