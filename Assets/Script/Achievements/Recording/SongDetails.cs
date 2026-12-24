using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Engine;

namespace YARG.Achievements
{
    /// <summary>Works out details of a play once the song is over.</summary>
    public static class SongDetails
    {
        /// <inheritdoc cref="AchievementPlay.WorstSolo"/>
        public static double? GetWorstSolo(IEnumerable<SoloSection> solos) =>
            solos.Min(solo => solo.NoteCount == 0 ? null : (double?) solo.NotesHit / solo.NoteCount * 100);

        /// <inheritdoc cref="AchievementPlay.PerfectSolo"/>
        public static int GetPerfectSolo(IEnumerable<SoloSection> solos) => solos
            .Where(solo => solo.NotesHit >= solo.NoteCount)
            .Select(solo => solo.NoteCount)
            .DefaultIfEmpty(0)
            .Max();

        /// <summary>
        /// The number of percussion sections of which every note was hit. A section is all percussion between two sung
        /// notes, as charts can cut one into any number of phrases.
        /// </summary>
        /// <param name="notes">All sung and percussion notes in order.</param>
        /// <param name="hit">The ticks of the percussion notes that were hit.</param>
        public static int CountPerfectPercussion(IEnumerable<(uint Tick, bool IsPercussion)> notes, HashSet<uint> hit)
        {
            int count = 0;
            bool inSection = false;
            bool isPerfect = false;
            foreach (var (tick, isPercussion) in notes)
            {
                if (isPercussion)
                {
                    isPerfect = (!inSection || isPerfect) && hit.Contains(tick);
                }
                else if (inSection && isPerfect)
                {
                    count++;
                }

                inSection = isPercussion;
            }

            return inSection && isPerfect ? count + 1 : count;
        }

        /// <inheritdoc cref="AchievementPlay.AccuracyGap"/>
        public static double? GetAccuracyGap(IEnumerable<AchievementPlay> players, AchievementPlay player) => players
            .Where(other => other != player && other.Stars >= player.Stars)
            .Min(other => (double?) Math.Abs(other.Accuracy.Value - player.Accuracy.Value));
    }
}
