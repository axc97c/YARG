using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using RockHero.Sync;

namespace YARG.Online
{
    /// <summary>The decisions about updates that need nothing but their arguments.</summary>
    public static class UpdateRules
    {
        private const string DATA_FOLDER = "-persistent-data-path";

        private static readonly TimeSpan _checkInterval = TimeSpan.FromMinutes(10);

        /// <summary>Whether to ask the server again when the main menu appears.</summary>
        /// <param name="last">The last time that was done; null if never.</param>
        public static bool IsTimeToCheck(DateTime? last, DateTime now) =>
            last is not { } time || now < time || now - time >= _checkInterval;

        /// <summary>
        /// A game that was built on this PC after the release was published must not go back to that release.
        /// </summary>
        public static bool IsOlderThanGame(GameRelease release, DateTime gameBuiltAt) =>
            release.PublishedAt is { } published && published.UtcDateTime < gameBuiltAt.ToUniversalTime();

        /// <summary>
        /// False for a plan that only puts files on record that are there already, or that has only files that stay as
        /// they are.
        /// </summary>
        public static bool HasChanges(SyncPlan plan) => plan != null &&
            plan.New.Count + plan.Replaced.Count + plan.Removed.Count + plan.Moved.Count > 0;

        /// <summary>
        /// What the player agreed to still counts after comparing everything again, but only for files he was shown.
        /// </summary>
        public static void KeepPermission(SyncPlan old, SyncPlan newer)
        {
            if (old == null || newer == null)
            {
                return;
            }

            var shown = old.Removed.Select(file => (file.Folder, file.Path)).ToHashSet();
            newer.AllowManyRemovals = old.AllowManyRemovals &&
                newer.Removed.All(file => shown.Contains((file.Folder, file.Path)));
        }

        /// <summary>
        /// Lets the installer wait for this game, update it and start it again the way it was started now.
        /// </summary>
        /// <param name="dataFolder">The save folder of a copy that has its own, or null.</param>
        /// <param name="gameArguments">The arguments of this game, without the program itself.</param>
        public static List<string> GetInstallerArguments(int processId, string dataFolder, IEnumerable<string> gameArguments)
        {
            var arguments = new List<string> { "--update", "--wait-pid", processId.ToString(), "--start" };
            if (!string.IsNullOrWhiteSpace(dataFolder))
            {
                arguments.Add("--data-dir");
                arguments.Add(dataFolder);
            }

            // The installer adds the save folder by itself
            var others = gameArguments.ToList();
            int index = others.IndexOf(DATA_FOLDER);
            if (index >= 0)
            {
                others.RemoveRange(index, Math.Min(2, others.Count - index));
            }

            if (others.Count > 0)
            {
                arguments.Add("--");
                arguments.AddRange(others);
            }

            return arguments;
        }

        /// <summary>One command line for a Windows program, which gets back exactly these arguments.</summary>
        public static string Quote(IEnumerable<string> arguments) => string.Join(" ", arguments.Select(argument =>
            // Backslashes are only special before a quote, and one follows at the end
            '"' + Regex.Replace(Regex.Replace(argument, "(\\\\*)\"", "$1$1\\\""), @"(\\+)$", "$1$1") + '"'));
    }
}
