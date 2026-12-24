using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using RockHero.Sync;
using YARG.Core.Logging;

namespace YARG.Online
{
    public enum UpdateStep
    {
        /// <summary>Nothing new is known.</summary>
        None,
        Checking,
        UpToDate,
        Found,
        Downloading,
        /// <summary>For a song. The download goes on after it.</summary>
        Paused,
        /// <summary>By the player.</summary>
        Stopped,
        /// <summary>Everything is on the disk, but nothing has been changed yet.</summary>
        Downloaded,
        Installing,
        Failed,
    }

    /// <summary>
    /// Finds, downloads and installs updates for this copy. Downloads change nothing that the game uses, so they can go on
    /// in every menu; <see cref="InstallContent"/> puts everything in place at a moment when no files are open. The
    /// methods belong on one thread, the work happens on others.
    /// </summary>
    public class Updater
    {
        private const string INSTALLER = "Updater/RockHeroSetup.exe";
        private const int MAX_NEW_PLANS = 3;

        private readonly Func<IServerClient> _createClient;
        private readonly string _buildFile;
        private readonly Func<string[]> _songFolders;
        private readonly SyncOptions _options;

        /// <summary>The task that uses the folders. The next one waits for it, as they can only be used by one.</summary>
        private Task _work = Task.CompletedTask;
        private CancellationTokenSource _cancel = new();
        private DateTime? _lastCheck;
        /// <summary>What was found needs another look at the disk and the server before it can be used.</summary>
        private bool _isOld;

        /// <param name="createClient">Makes a client for the account of this copy.</param>
        /// <param name="buildFile">
        /// A file in the game folder that every build writes. It tells when the game was built. Null: only update the content.
        /// </param>
        /// <param name="songFolders">Gets the ones in the settings, on any thread.</param>
        /// <param name="options">For tests.</param>
        public Updater(Func<IServerClient> createClient, string buildFile, Func<string[]> songFolders, SyncOptions options = null)
        {
            _createClient = createClient;
            _buildFile = buildFile;
            _songFolders = songFolders;
            _options = options;
        }

        public UpdateStep Step { get; private set; }

        /// <summary>What there is to do; null before the first check.</summary>
        public UpdateSummary Update { get; private set; }

        /// <summary>Whether the last complete check said that this account can download songs.</summary>
        public bool IncludesSongs { get; private set; } = true;

        /// <summary>Why it failed. A <see cref="SyncException"/> has a sentence for the player.</summary>
        public Exception Error { get; private set; }

        /// <summary>Of the last installation, or of a check that found files it can't read. Null when there is nothing to tell.</summary>
        public SyncResult Result { get; private set; }

        public DownloadMeter Progress { get; } = new(() => Stopwatch.GetTimestamp() / (double) Stopwatch.Frequency);

        /// <summary>The program that updates the game while it is closed.</summary>
        public static string InstallerPath => Path.Combine(ServerConnection.GameFolder, INSTALLER);

        public bool HasUpdate => Update != null &&
            (UpdateRules.HasChanges(Update.GamePlan) || UpdateRules.HasChanges(Update.ContentPlan));

        /// <summary>
        /// So many songs and so on would be removed that the player has to agree first. For files of the game itself the
        /// installer asks.
        /// </summary>
        public bool NeedsPermission => Update != null && IsRefused(Update.ContentPlan);

        private static bool IsRefused(SyncPlan plan) => plan is { HasManyRemovals: true, AllowManyRemovals: false };

        public void AllowManyRemovals() => Update.ContentPlan.AllowManyRemovals = true;

        /// <summary>Forgets everything, for another account.</summary>
        public void Reset()
        {
            _cancel.Cancel();
            _lastCheck = null;
            (Step, Update, Error, Result) = (UpdateStep.None, null, null, null);
        }

        #region Checking

        /// <summary>
        /// Looks for something new when the main menu appears, unless that was done a short time ago. Compares only
        /// lists, says nothing about errors, and never stands in the way of a download.
        /// </summary>
        public async Task CheckQuietly(DateTime now)
        {
            if (Step is not (UpdateStep.None or UpdateStep.UpToDate or UpdateStep.Found) || !_work.IsCompleted ||
                !UpdateRules.IsTimeToCheck(_lastCheck, now))
            {
                return;
            }

            _lastCheck = now;
            var task = Start(FindQuietly);
            var cancel = _cancel;
            try
            {
                var update = await task;
                if (update != null && !cancel.IsCancellationRequested)
                {
                    Update = update;
                    _isOld = true;
                    Step = HasUpdate ? UpdateStep.Found : UpdateStep.None;
                }
            }
            catch (OperationCanceledException)
            {
                // By a song. The next time in the menu counts as the first one.
                _lastCheck = null;
            }
            catch (Exception e)
            {
                YargLogger.LogFormatInfo("Couldn't check for updates: {0}", e.Message);
            }
        }

        /// <returns>Null if this copy isn't connected, has no Songs folder or the server is away.</returns>
        private async Task<UpdateSummary> FindQuietly(CancellationToken ct)
        {
            if (!ServerConnection.IsConnected || !ServerConnection.FollowSongsFolder(_songFolders()))
            {
                return null;
            }

            using var client = _createClient();
            var updater = new CopyUpdater(client, ServerConnection.Folders, _options);
            var install = ServerConnection.Install;
            var update = await updater.CheckQuietly(install, Platforms.Current, ct);
            if (update == null)
            {
                return null;
            }

            LeaveOutUnusableGame(update);
            if (update.HasGameUpdate)
            {
                // The files may be equal although the release has another name, so look at the disk before telling
                var game = await updater.CheckGame(install, Platforms.Current, false, null, ct);
                (update.Game, update.GamePlan) = (game.Game, game.GamePlan);
                (update.HasGameUpdate, update.Installer) = (game.HasGameUpdate, game.Installer);
                LeaveOutUnusableGame(update);
                await RecordEqualFiles(updater, update, true, ct);
            }

            return update;
        }

        /// <summary>Compares everything with the disk.</summary>
        public Task Check() => Do(UpdateStep.Checking, Find, found =>
        {
            Show(found);
            return HasUpdate ? UpdateStep.Found : UpdateStep.UpToDate;
        });

        private async Task<(UpdateSummary Update, bool IncludesSongs, SyncResult Unreadable)> Find(CancellationToken ct)
        {
            if (!ServerConnection.FollowSongsFolder(_songFolders()))
            {
                throw new DirectoryNotFoundException("The settings have no Songs folder that exists.");
            }

            using var client = _createClient();
            var updater = new CopyUpdater(client, ServerConnection.Folders, _options);
            var version = await client.GetVersion(Platforms.Current, ct);
            var update = await updater.Check(ServerConnection.Install, Platforms.Current, false, Progress, ct);
            LeaveOutUnusableGame(update);
            var unreadable = await RecordEqualFiles(updater, update, true, ct);
            unreadable = await RecordEqualFiles(updater, update, false, ct) ?? unreadable;
            return (update, version.Content.TryGetValue("songs", out var songs) && songs.Downloadable, unreadable);
        }

        private void Show((UpdateSummary Update, bool IncludesSongs, SyncResult Unreadable) found)
        {
            (Update, IncludesSongs, _) = found;
            // What is still to do can be what didn't work before
            Result = found.Unreadable ?? (HasUpdate ? Result : null);
            _isOld = false;
            _lastCheck = DateTime.UtcNow;
        }

        private void LeaveOutUnusableGame(UpdateSummary update)
        {
            if (update.Game != null && !IsUsable(update.Game))
            {
                (update.Game, update.GamePlan, update.HasGameUpdate) = (null, null, false);
                update.DownloadBytes = update.ContentPlan?.DownloadBytes ?? 0;
            }
        }

        /// <remarks>
        /// The installer in the game folder, which updates the game, only exists for Windows. In a game that was
        /// installed the time of a file only tells when it was downloaded.
        /// </remarks>
        private bool IsUsable(GameRelease release) => _buildFile != null && Platforms.Current == Platforms.Windows &&
            (CopyUpdater.IsInstalled(ServerConnection.GameFolder, _buildFile) || !UpdateRules.IsOlderThanGame(release,
                File.GetLastWriteTimeUtc(Path.Combine(ServerConnection.GameFolder, _buildFile))));

        /// <summary>
        /// When the right files are there already, only the lists have to know. That changes nothing for the player, so
        /// it isn't an update to him.
        /// </summary>
        /// <returns>The files that can't be read, so nobody knows whether they are right; null if there are none.</returns>
        private static async Task<SyncResult> RecordEqualFiles(CopyUpdater updater, UpdateSummary update, bool game,
            CancellationToken ct)
        {
            var plan = game ? update.GamePlan : update.ContentPlan;
            if (plan == null || plan.IsUpToDate || UpdateRules.HasChanges(plan))
            {
                return null;
            }

            var result = game ? await updater.ApplyGame(update, null, ct) : await updater.ApplyContent(update, null, ct);
            if (game)
            {
                (update.GamePlan, update.HasGameUpdate) = (null, false);
            }

            LogProblems(result);
            return result.Problems.Count > 0 ? result : null;
        }

        private static void LogProblems(SyncResult result)
        {
            foreach (var problem in result.Problems)
            {
                YargLogger.LogWarning($"Not updated: {problem.Path}: {problem.Message}");
            }
        }

        #endregion

        #region Downloading

        /// <summary>
        /// Downloads everything that was found, or goes on with it. Compares again first if time has passed since, and
        /// then goes back to <see cref="UpdateStep.Found"/> if the player has to agree to something new.
        /// </summary>
        public Task Download()
        {
            (UpdateSummary Update, bool IncludesSongs, SyncResult Unreadable) found = (Update, IncludesSongs, null);
            bool isOld = _isOld;
            _isOld = true;
            Progress.Begin(0, 0);
            return Do(UpdateStep.Downloading, ct => Download(found, isOld, ct), result =>
            {
                Show(result.Found);
                return result.IsComplete ? HasUpdate ? UpdateStep.Downloaded : UpdateStep.UpToDate : UpdateStep.Found;
            });
        }

        private async Task<((UpdateSummary Update, bool IncludesSongs, SyncResult Unreadable) Found, bool IsComplete)> Download(
            (UpdateSummary Update, bool IncludesSongs, SyncResult Unreadable) found, bool isOld, CancellationToken ct)
        {
            using var client = _createClient();
            for (int tries = 0; ; tries++)
            {
                if (isOld)
                {
                    var newer = await Find(ct);
                    UpdateRules.KeepPermission(found.Update.ContentPlan, newer.Update.ContentPlan);
                    found = newer;
                }

                var update = found.Update;
                if (IsRefused(update.ContentPlan))
                {
                    return (found, false);
                }

                Progress.Begin(update.ContentPlan?.DownloadBytes ?? 0, update.GamePlan?.DownloadBytes ?? 0);
                try
                {
                    if (update.ContentPlan != null)
                    {
                        await new SyncEngine(client, _options).Stage(update.ContentPlan, Progress, ct);
                    }
                }
                catch (SyncException e) when (e.Kind == SyncErrorKind.ChangedOnServer && tries < MAX_NEW_PLANS)
                {
                    // Something is being published right now
                    await Task.Delay(TimeSpan.FromSeconds(2), ct);
                    isOld = true;
                    continue;
                }

                Progress.NextPart();
                if (update.HasGameUpdate)
                {
                    var updater = new CopyUpdater(client, ServerConnection.Folders, _options);
                    await updater.StageGame(update, Progress, ct);
                    await RefreshInstaller(updater, update, ct);
                }

                return (found, true);
            }
        }

        /// <summary>The one that is there can do the update too, so only a missing one is an error.</summary>
        private static async Task RefreshInstaller(CopyUpdater updater, UpdateSummary update, CancellationToken ct)
        {
            try
            {
                if (update.Installer != null)
                {
                    await updater.RefreshInstaller(update.Installer, ServerConnection.GameFolder, ct);
                }
            }
            catch (SyncException e) when (File.Exists(InstallerPath))
            {
                YargLogger.LogFormatWarning("The installer wasn't updated: {0}", e.Message);
            }

            if (!File.Exists(InstallerPath))
            {
                throw new FileNotFoundException("The installer isn't in the game folder.");
            }
        }

        /// <summary>By the player. What has been downloaded is used when it goes on.</summary>
        public void Stop() => Interrupt(UpdateStep.Stopped);

        /// <summary>Nothing is checked or downloaded while a song is played.</summary>
        public void PauseForSong() => Interrupt(UpdateStep.Paused);

        private void Interrupt(UpdateStep step)
        {
            // What is being installed only takes seconds, and the player can't start a song meanwhile
            if (Step == UpdateStep.Installing)
            {
                return;
            }

            _cancel.Cancel();
            if (Step == UpdateStep.Downloading)
            {
                Step = step;
            }
            else if (Step == UpdateStep.Checking)
            {
                Step = UpdateStep.None;
            }
        }

        public Task ContinueAfterSong() => Step == UpdateStep.Paused ? Download() : Task.CompletedTask;

        #endregion

        /// <summary>
        /// Puts the downloaded songs, venues and so on in place, and removes what is gone. None of those files may be open.
        /// The game itself is left to the installer. If some files didn't work, it goes back to
        /// <see cref="UpdateStep.Downloaded"/> with only the game left, so that the player sees that before the game closes.
        /// </summary>
        /// <returns>Whether anything may have changed on the disk, also when it failed.</returns>
        public async Task<bool> InstallContent()
        {
            var update = Update;
            if (!UpdateRules.HasChanges(update.ContentPlan))
            {
                return false;
            }

            Progress.Begin(0, 0);
            await Do(UpdateStep.Installing, async ct =>
            {
                using var client = _createClient();
                return await new CopyUpdater(client, ServerConnection.Folders, _options).ApplyContent(update, Progress, ct);
            }, result =>
            {
                Result = result;
                LogProblems(result);
                if (result.Problems.Count == 0 || !update.HasGameUpdate)
                {
                    return UpdateStep.Installing;
                }

                update.ContentPlan = null;
                return UpdateStep.Downloaded;
            });
            return true;
        }

        /// <summary>
        /// Starts the program that updates the game itself and starts it again. It waits until this game has closed.
        /// </summary>
        /// <param name="dataFolder">The save folder of a copy that has its own, or null.</param>
        /// <param name="gameArguments">The arguments of this game, without the program itself.</param>
        /// <returns>False if it can't be started.</returns>
        public bool StartInstaller(string dataFolder, IEnumerable<string> gameArguments)
        {
            Step = UpdateStep.Installing;
            try
            {
                using var game = Process.GetCurrentProcess();
                // Without the shell the installer, and then the new game, would inherit the open sockets of this game.
                // With the shell Mono ignores ArgumentList.
                Process.Start(new ProcessStartInfo(InstallerPath)
                {
                    UseShellExecute = true, WorkingDirectory = ServerConnection.GameFolder,
                    Arguments = UpdateRules.Quote(UpdateRules.GetInstallerArguments(game.Id, dataFolder, gameArguments)),
                })?.Dispose();
                return true;
            }
            catch (Exception e)
            {
                Fail(e);
                return false;
            }
        }

        private void Fail(Exception error)
        {
            YargLogger.LogWarning($"Update failed while {Step}: {error}");
            Error = error;
            Step = UpdateStep.Failed;
        }

        /// <summary>Goes to a step, does work in the background, and goes to the step that follows from the result.</summary>
        private async Task Do<T>(UpdateStep step, Func<CancellationToken, Task<T>> work, Func<T, UpdateStep> finish)
        {
            Step = step;
            Error = null;
            if (step != UpdateStep.Checking)
            {
                Result = null;
            }

            var task = Start(work);
            var cancel = _cancel;
            try
            {
                var result = await task;
                if (!cancel.IsCancellationRequested)
                {
                    Step = finish(result);
                }
            }
            catch (Exception e)
            {
                // Whoever stopped it has decided about the step already
                if (!cancel.IsCancellationRequested)
                {
                    Fail(e);
                }
            }
        }

        /// <summary>Stops the work that is going on, and starts other work as soon as that has ended.</summary>
        private Task<T> Start<T>(Func<CancellationToken, Task<T>> work)
        {
            _cancel.Cancel();
            _cancel = new CancellationTokenSource();
            var ct = _cancel.Token;
            var before = _work;
            var task = Task.Run(async () =>
            {
                await Task.WhenAny(before);
                ct.ThrowIfCancellationRequested();
                return await work(ct);
            });
            _work = task;
            return task;
        }
    }
}
