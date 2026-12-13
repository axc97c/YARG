using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace YARG.Menu.Filters
{
    /// <summary>
    /// Pure helpers for the song-folder filter. A folder node is a path relative to a song root,
    /// using '/' separators and capped at a maximum depth, e.g. "1 Official/Guitar Hero 2/Bonus".
    /// A node is enabled when any of its descendants is enabled, so selecting one leaf keeps its
    /// ancestors on, and a song passes the filter when its own (deepest) node is enabled.
    /// </summary>
    public static class FolderFilterTree
    {
        public const char Separator = '/';

        private static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

        /// <summary>
        /// Returns the folder node containing a song, or an empty string when the song sits directly
        /// in a song root or outside every root (such songs are never filtered out).
        /// </summary>
        /// <param name="songLocation">The song's file (.sng, CON) or folder (song.ini) location.</param>
        public static string GetFolderKey(string songLocation, IReadOnlyList<string> songRoots, int maxDepth)
        {
            string container = Normalize(Path.GetDirectoryName(songLocation) ?? string.Empty);

            // Prefer the longest root in case one song folder is nested inside another.
            string bestRoot = null;
            foreach (var root in songRoots)
            {
                string normalizedRoot = Normalize(root);
                if (normalizedRoot.Length == 0 || (bestRoot != null && normalizedRoot.Length <= bestRoot.Length))
                    continue;

                bool isInside = container.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
                    container.StartsWith(normalizedRoot + Separator, StringComparison.OrdinalIgnoreCase);
                if (isInside)
                    bestRoot = normalizedRoot;
            }

            if (bestRoot == null || container.Length == bestRoot.Length)
                return string.Empty;

            var segments = container.Substring(bestRoot.Length + 1).Split(Separator);
            return string.Join(Separator.ToString(), segments.Take(maxDepth));
        }

        /// <summary>Returns every node and its ancestors, ordered so each parent precedes its children.</summary>
        public static List<string> BuildNodes(IEnumerable<string> folderKeys)
        {
            var nodes = new HashSet<string>(Comparer);
            foreach (var key in folderKeys)
            {
                for (string node = key; !string.IsNullOrEmpty(node); node = GetParent(node))
                {
                    if (!nodes.Add(node))
                        break;
                }
            }

            var list = nodes.ToList();
            list.Sort(CompareNodes);
            return list;
        }

        /// <summary>Counts songs per node, including songs in descendant folders.</summary>
        public static Dictionary<string, int> CountSongs(IEnumerable<string> folderKeys)
        {
            var counts = new Dictionary<string, int>(Comparer);
            foreach (var key in folderKeys)
            {
                for (string node = key; !string.IsNullOrEmpty(node); node = GetParent(node))
                {
                    counts.TryGetValue(node, out int count);
                    counts[node] = count + 1;
                }
            }

            return counts;
        }

        /// <summary>
        /// Drops nodes that no longer exist and gives new nodes their parent's value (or on, at the top level),
        /// so a newly added folder follows the selection of the folder it was added to.
        /// </summary>
        /// <param name="nodes">All nodes, parents before children (as returned by <see cref="BuildNodes"/>).</param>
        public static void EnsureDefaults(Dictionary<string, bool> enabled, IReadOnlyList<string> nodes)
        {
            var known = new HashSet<string>(nodes, Comparer);
            foreach (var stale in enabled.Keys.Where(k => !known.Contains(k)).ToList())
                enabled.Remove(stale);

            foreach (var node in nodes)
            {
                if (enabled.ContainsKey(node))
                    continue;

                string parent = GetParent(node);
                enabled[node] = parent == null || !enabled.TryGetValue(parent, out bool parentValue) || parentValue;
            }
        }

        /// <summary>Sets a node and all its descendants, then updates its ancestors.</summary>
        public static void SetNode(Dictionary<string, bool> enabled, string node, bool value)
        {
            foreach (var key in enabled.Keys.ToList())
            {
                if (IsSelfOrDescendant(key, node))
                    enabled[key] = value;
            }

            for (string parent = GetParent(node); parent != null; parent = GetParent(parent))
            {
                int childDepth = GetDepth(parent) + 1;
                enabled[parent] = enabled.Any(kvp =>
                    kvp.Value && GetDepth(kvp.Key) == childDepth && IsSelfOrDescendant(kvp.Key, parent));
            }
        }

        /// <summary>True when some descendant of the node has a different value from the node itself.</summary>
        public static bool IsPartial(Dictionary<string, bool> enabled, string node)
        {
            if (!enabled.TryGetValue(node, out bool value))
                return false;

            return enabled.Any(kvp => kvp.Value != value && IsDescendant(kvp.Key, node));
        }

        /// <summary>True when every ancestor of the node is expanded.</summary>
        public static bool IsVisible(string node, ISet<string> expanded)
        {
            for (string parent = GetParent(node); parent != null; parent = GetParent(parent))
            {
                if (!expanded.Contains(parent))
                    return false;
            }

            return true;
        }

        public static int GetDepth(string node)
        {
            return node.Count(c => c == Separator);
        }

        public static string GetName(string node)
        {
            return node.Substring(node.LastIndexOf(Separator) + 1);
        }

        /// <summary>Returns the parent node, or null for a top-level node.</summary>
        public static string GetParent(string node)
        {
            int index = node.LastIndexOf(Separator);
            return index < 0 ? null : node.Substring(0, index);
        }

        public static bool IsDescendant(string node, string ancestor)
        {
            return node.Length > ancestor.Length + 1 &&
                node[ancestor.Length] == Separator &&
                node.StartsWith(ancestor, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsSelfOrDescendant(string node, string ancestor)
        {
            return Comparer.Equals(node, ancestor) || IsDescendant(node, ancestor);
        }

        private static string Normalize(string path)
        {
            return path.Replace('\\', Separator).TrimEnd(Separator);
        }

        // Compares segment by segment so "A/B" sorts before "A-Z", keeping children directly after their parent.
        private static int CompareNodes(string a, string b)
        {
            var aSegments = a.Split(Separator);
            var bSegments = b.Split(Separator);
            for (int i = 0; i < Math.Min(aSegments.Length, bSegments.Length); i++)
            {
                int result = Comparer.Compare(aSegments[i], bSegments[i]);
                if (result != 0)
                    return result;
            }

            return aSegments.Length.CompareTo(bSegments.Length);
        }
    }
}
