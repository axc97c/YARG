using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using RockHero.Sync;
using YARG.Localization;
using YARG.Online;
using YARG.Online.Progress;

namespace YARG.Menu.Updates
{
    /// <summary>The texts about updates.</summary>
    public static class UpdateText
    {
        private const string ROOT = "Menu.Updates.";
        private const string OTHER = "Files";
        private const int MAX_NOTICE_PARTS = 4;

        /// <summary>The groups on the server, in the order to show them.</summary>
        private static readonly (string Group, string Key)[] _kinds =
        {
            ("songs", "Songs"), ("venues", "Venues"), ("characters", "Characters"), ("instruments", "Instruments"),
            ("albums", "Albums"), ("challenges", "Challenges"), ("tours", "Tours"), ("sets", "Careers"),
            ("achievements", "Achievements"),
        };

        public static string Get(string key) => Localize.Key(ROOT + key);
        public static string Get<T>(string key, T value) => Localize.KeyFormat(ROOT + key, value);
        public static string Get<T1, T2>(string key, T1 first, T2 second) => Localize.KeyFormat(ROOT + key, first, second);
        private static string Get<T1, T2, T3>(string key, T1 first, T2 second, T3 third) =>
            Localize.KeyFormat(ROOT + key, first, second, third);

        private static string Count(string key, int count) => count == 1 ? Get(key + ".One") : Get(key + ".Many", count);

        /// <summary>In the units Windows shows: 1 GB is 1024 MB.</summary>
        public static string GetSize(long bytes) => bytes switch
        {
            >= 100L << 30 => $"{bytes / (double) (1L << 30):N0} GB",
            >= 1L << 30   => $"{bytes / (double) (1L << 30):N1} GB",
            >= 1L << 20   => $"{bytes / (double) (1L << 20):N0} MB",
            _             => $"{Math.Ceiling(bytes / 1024.0):N0} KB",
        };

        private static string GetTimeLeft(TimeSpan time) =>
            time.TotalSeconds < 60 ? Get("TimeLeft.Seconds")
            : time.TotalMinutes < 60 ? Count("Count.Minutes", (int) Math.Ceiling(time.TotalMinutes))
            : Get("TimeLeft.Hours", (int) time.TotalHours, time.Minutes);

        #region Notice

        /// <summary>One line for the main menu, such as "New version, 12 songs, 3 venues"; null if there is nothing to tell.</summary>
        public static string GetNotice(Updater updater)
        {
            switch (updater.Step)
            {
                case UpdateStep.Found or UpdateStep.Stopped:
                    return updater.HasUpdate ? GetNews(updater.Update) : null;
                case UpdateStep.Downloading:
                    return Get("Notice.Downloading", Localize.Percent(updater.Progress.GetStatus().Share));
                case UpdateStep.Downloaded:
                    return Get("Notice.Downloaded");
                case UpdateStep.Failed:
                    // Not after a check, which the player didn't see from here
                    return updater.HasUpdate ? Get("Notice.Failed") : null;
                default:
                    return null;
            }
        }

        public static string GetNews(UpdateSummary update)
        {
            var parts = new List<string>();
            if (UpdateRules.HasChanges(update.GamePlan))
            {
                parts.Add(Get("Notice.NewVersion"));
            }

            if (update.ContentPlan != null)
            {
                parts.AddRange(Sort(update.ContentPlan.New)
                    .Where(kind => kind.Key != OTHER)
                    .Select(kind => Count("Count." + kind.Key, kind.Names.Count)));
            }

            return parts.Count switch
            {
                0                   => Get("Notice.Changes"),
                <= MAX_NOTICE_PARTS => string.Join(", ", parts),
                _                   => Get("Notice.More", string.Join(", ", parts.Take(MAX_NOTICE_PARTS))),
            };
        }

        #endregion

        #region Page

        public static string GetTitle(Updater updater) =>
            Get("Title." + (updater is { Step: UpdateStep.UpToDate, Result: not null } ? "Unreadable" : updater.Step.ToString()));

        /// <summary>What the left side of the page says under its title.</summary>
        /// <param name="gameVersion">The version that is running.</param>
        public static string GetInfo(Updater updater, string gameVersion)
        {
            var update = updater.Update;
            var parts = new List<string>();
            if (updater.Result is { Problems: { Count: > 0 } problems })
            {
                parts.Add(string.Join("\n", problems.Take(3).Select(problem => $"{problem.Path}: {problem.Message}")
                    .Prepend(Count("Problems", problems.Count))));
            }

            switch (updater.Step)
            {
                case UpdateStep.Failed:
                    parts.Add(GetError(updater.Error));
                    break;
                case UpdateStep.Stopped:
                    parts.Add(Get("StoppedInfo"));
                    break;
                case UpdateStep.Downloading:
                    parts.Add(Get("SongInfo"));
                    break;
            }

            if (update == null || updater.Step == UpdateStep.Checking)
            {
                return string.Join("\n\n", parts);
            }

            if (UpdateRules.HasChanges(update.GamePlan))
            {
                parts.Add(Get("Game", update.Game.Version, GetSize(update.GamePlan.DownloadBytes)) + "\n" + Get("Restart"));
            }
            else
            {
                parts.Add(Get("Version", ServerConnection.Install?.GameVersion ?? gameVersion));
            }

            if (updater.HasUpdate && updater.Step == UpdateStep.Found)
            {
                parts.Add(update.DownloadBytes > 0 ? Get("Download", GetSize(update.DownloadBytes)) : Get("NoDownload"));
            }

            parts.AddRange(GetSpaceProblems(update).Select(need =>
                Get("Space", need.Folder, GetSize(need.Needed), GetSize(need.Free))));
            if (ServerConnection.Install?.GameUpdatesOnly == true)
            {
                parts.Add(Get("GameOnly"));
            }
            else
            {
                if (update.ContentProtected != null)
                {
                    parts.Add(update.ContentProtected);
                }

                if (!updater.IncludesSongs)
                {
                    parts.Add(Get("NoSongs", ServerConnection.Install?.SongsFolder));
                }
            }

            if (update.ContentPlan?.Kept.Count > 0)
            {
                parts.Add(Count("Kept", update.ContentPlan.Kept.Count));
            }

            if (UpdateRules.HasChanges(update.GamePlan) && !string.IsNullOrWhiteSpace(update.Game.Notes))
            {
                parts.Add(Get("Notes", update.Game.Version) + "\n" + update.Game.Notes.Trim());
            }

            return string.Join("\n\n", parts);
        }

        /// <summary>The line about progress and scores.</summary>
        /// <param name="syncedAt">The last time it worked, in UTC; null if it never did.</param>
        /// <param name="error">Why it didn't work the last time; null if it did.</param>
        public static string GetProgressInfo(DateTime? syncedAt, Exception error)
        {
            switch (error)
            {
                case OtherOwnerException other:
                    return Get("SyncInfo.OtherAccount", other.Owner);
                case NewerProgressException:
                    return Get("SyncInfo.Newer");
            }

            string time = syncedAt is { } utc
                ? Get("SyncInfo.Synced", DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("g"))
                : Get("SyncInfo.NotYet");
            return error == null ? time : $"{time} {Get("SyncInfo.Failed", GetError(error))}";
        }

        public static IEnumerable<SpaceNeed> GetSpaceProblems(UpdateSummary update) =>
            new[] { update.GamePlan, update.ContentPlan }.Where(plan => plan != null)
                .SelectMany(plan => plan.Space).Where(need => !need.IsEnough);

        /// <summary>A sentence about what went wrong.</summary>
        public static string GetError(Exception error) => error switch
        {
            SyncException { Kind: SyncErrorKind.KeyInvalid }     => Get("SignIn.Again"),
            SyncException { Kind: SyncErrorKind.AccountBlocked } => Get("Errors.Blocked"),
            SyncException { Path: { Length: > 0 } path } sync    => $"{sync.Message}\n{path}",
            SyncException sync                                   => sync.Message,
            FileNotFoundException                                => Get("Errors.NoInstaller"),
            DirectoryNotFoundException                           => Get("SignIn.NoSongsFolder"),
            _                                                    => Get("Errors.Other"),
        };

        /// <summary>"120 MB of 2.1 GB" and "8 MB per second, 4 minutes left"</summary>
        public static (string Amount, string Speed) GetProgress(DownloadStatus status)
        {
            var report = status.Report;
            if (report.Stage != SyncStage.Downloading)
            {
                return (report.FilesTotal > 0
                    ? Get("Progress", report.FilesDone.ToString("N0"), Count("Count.Files", report.FilesTotal))
                    : "", "");
            }

            return (Get("Progress", GetSize(status.Done), GetSize(status.Total)), report.WaitingForServer ? Get("WaitingInfo")
                : status.TimeLeft is { } time ? Get("Speed", GetSize((long) status.Speed), GetTimeLeft(time)) : "");
        }

        /// <summary>
        /// What is new, changed and removed by name, and the songs that this account doesn't get. Can have thousands of lines.
        /// </summary>
        public static List<(string Text, bool IsTitle)> GetList(UpdateSummary update)
        {
            var lines = new List<(string, bool)>();
            void Add(string key, IEnumerable<PlannedFile> files)
            {
                foreach (var (kind, names) in Sort(files))
                {
                    lines.Add((Get("List." + key, Count("Count." + kind, names.Count)), true));
                    // The names of these files say nothing
                    lines.AddRange(names.Where(_ => kind is not "Achievements" and not OTHER).Select(name => (name, false)));
                }
            }

            if (update.ContentPlan is { } plan)
            {
                Add("New", plan.New);
                Add("Changed", plan.Replaced.Concat(plan.Moved));
                Add("Removed", plan.Removed);
            }

            if (update.UnavailableSongs.Count > 0)
            {
                Add("Missing", update.UnavailableSongs.Select(path => new PlannedFile { Group = "songs", Path = path }));
            }

            return lines;
        }

        /// <summary>"12 songs, 3 venues, 4 other files", for the question whether they may be removed.</summary>
        public static string GetRemoved(SyncPlan plan)
        {
            var kinds = Sort(plan.Removed);
            var parts = kinds.Select(kind => Count("Count." + kind.Key, kind.Names.Count));
            int others = plan.Removed.Count - kinds.Sum(kind => kind.Names.Count);
            return string.Join(", ", others > 0 ? parts.Append(Count("Count.OtherFiles", others)) : parts);
        }

        /// <summary>
        /// Sorts files by kind and name. Leaves out what only belongs to something else, such as the picture of an album,
        /// unless there is nothing but such files.
        /// </summary>
        private static List<(string Key, List<string> Names)> Sort(IEnumerable<PlannedFile> files)
        {
            var all = files.ToList();
            var kinds = _kinds
                .Select(kind => (kind.Key, Names: all.Where(file => file.Group == kind.Group && IsMainFile(file))
                    .Select(GetName)
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList()))
                .Where(kind => kind.Names.Count > 0).ToList();
            if (kinds.Count == 0 && all.Count > 0)
            {
                kinds.Add((OTHER, all.Select(file => file.Path).ToList()));
            }

            return kinds;
        }

        private static string GetName(PlannedFile file)
        {
            // Careers are all called career.json, in a folder with the name of the set
            string name = Path.GetFileNameWithoutExtension(file.Group == "sets" ? Path.GetDirectoryName(file.Path) + ".json" : file.Path);
            // Songs of an album are called "03 - Artist - Title"
            return file.Group == "songs" ? Regex.Replace(name, "^[0-9]{2} - (?=.+ - )", "") : name;
        }

        private static bool IsMainFile(PlannedFile file) => file.Group switch
        {
            "songs"                                   => HasExtension(file, ".sng") || HasExtension(file, ".yargsong"),
            "albums" or "challenges" or "achievements" => HasExtension(file, ".json"),
            // The others there are the rules of all tours
            "tours"                                   => HasExtension(file, ".json") && file.Path.Contains("/tours/"),
            "sets"                                    => file.Path.EndsWith("/career.json", StringComparison.OrdinalIgnoreCase),
            _                                         => true,
        };

        private static bool HasExtension(PlannedFile file, string extension) =>
            file.Path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);

        #endregion
    }
}
