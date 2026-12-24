using YARG.Core.Chart;
using YARG.Core.Engine.Guitar;
using YARG.Localization;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Tour;

namespace YARG.Gameplay
{
    public partial class GameManager
    {
        /// <summary>
        /// The run this song is played for; null in practice and replays. Kept here because the global state has already
        /// moved on when the scene is torn down.
        /// </summary>
        public TourRun Tour { get; private set; }

        /// <summary>Health and the objective during this song; null outside a tour, and until the player is created.</summary>
        public TourPerformance TourPerformance { get; private set; }

        /// <summary>The health bar, crowd meter, score and streak have to stay off the screen.</summary>
        public bool HidesHud { get; private set; }

        /// <summary>The song has no result yet, so leaving it counts as failing.</summary>
        private bool _tourSongOpen;

        private void LoadTour()
        {
            Tour = GlobalVariables.State.CurrentTour;
            if (Tour == null)
            {
                return;
            }

            _tourSongOpen = true;
            HidesHud = Tour.Effects.Has(TourEffectType.HideHud);
            // Perks change the engine, which a replay wouldn't know about
            ReplaySaveInhibited = true;
        }

        private void SetTourCrowdMeter(YargPlayer player)
        {
            var effects = Tour.Effects;
            player.AdjustRockMeter(
                effects.Has(TourEffectType.CrowdMeterStart) ? effects.Sum(TourEffectType.CrowdMeterStart) : null,
                effects.Multiplier(TourEffectType.CrowdMeterDrop));
        }

        /// <summary>Starts following the player's engine.</summary>
        public void BeginTourSong(GuitarEngine engine, InstrumentDifficulty<GuitarNote> track)
        {
            TourPerformance = new TourPerformance(Tour, engine, track, Chart.SyncTrack, Chart.Sections);
            TourPerformance.HealthEmpty += OnSongFailed;
            TourPerformance.HealthRevived += () =>
            {
                // Saved at once, so that closing the game doesn't bring it back
                Tour.Revived = true;
                TourSession.Save();
                ToastManager.ToastSuccess(
                    Localize.KeyFormat("Gameplay.Tour.Revived", TourSongText.GetHealth(TourPerformance.Health)));
            };
        }

        /// <summary>
        /// Counts the song as failed, which may end the run. Does nothing if it already has a result.
        /// </summary>
        private void FailTourSong()
        {
            if (!_tourSongOpen)
            {
                return;
            }

            _tourSongOpen = false;
            // There is no performance if the song couldn't be loaded
            Tour.FailSong(TourPerformance?.LowestHealth ?? Tour.Health, TourPerformance?.Revived ?? false);
            TourSession.Save();
        }

        private void FinishTourSong()
        {
            _tourSongOpen = false;
            Tour.FinishSong(TourPerformance.GetStats(fullCrowdMeter: EngineManager.Happiness >= 1f));
            TourSession.Save();
        }

        /// <summary>Plays the song from the start. In a tour that counts as failing it, and uses a retry.</summary>
        public void RestartSong()
        {
            if (Tour == null)
            {
                GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
                return;
            }

            FailTourSong();
            if (Tour.Phase == TourPhase.Failed)
            {
                TourSession.RetrySong();
            }
            else
            {
                ForceQuitSong();
            }
        }
    }
}
