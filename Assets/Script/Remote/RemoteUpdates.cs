using System;
using System.Linq;
using RockHero.Sync;
using YARG.Menu;
using YARG.Menu.Updates;
using YARG.Online;

namespace YARG.Remote
{
    /// <summary>What <c>GET /state</c> says about updates.</summary>
    public static class RemoteUpdates
    {
        private const int MAX_LINES = 20;

        public static object GetState()
        {
            var updater = GameUpdater.Updater;
            var status = updater.Progress.GetStatus();
            var (amount, speed) = UpdateText.GetProgress(status);
            var lines = updater.Update != null ? UpdateText.GetList(updater.Update) : null;
            var page = MenuManager.Instance != null ? MenuManager.Instance.GetComponentInChildren<UpdatesMenu>() : null;
            return new
            {
                connected = ServerConnection.IsConnected,
                server = ServerConnection.Account?.Server,
                account = ServerConnection.Account?.Name,
                step = updater.Step.ToString(),
                notice = UpdateText.GetNotice(updater),
                error = updater.Error != null ? UpdateText.GetError(updater.Error) : null,
                progress = updater.Step is UpdateStep.Checking or UpdateStep.Downloading or UpdateStep.Paused ? new
                {
                    stage = status.Report.Stage.ToString(),
                    share = Math.Round(status.Share, 3),
                    waiting = status.Report.WaitingForServer,
                    amount,
                    speed,
                } : null,
                progressSync = new
                {
                    syncing = GameProgress.IsSyncing,
                    syncedAt = GameProgress.SyncedAt,
                    info = UpdateText.GetProgressInfo(GameProgress.SyncedAt, GameProgress.Error),
                },
                page = page != null ? new { title = page.Title, info = page.Info } : null,
                lineCount = lines?.Count ?? 0,
                lines = lines?.Take(MAX_LINES).Select(line => line.Text).ToArray(),
            };
        }
    }
}
