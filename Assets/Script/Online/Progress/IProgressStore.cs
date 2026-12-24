using System;
using System.Collections.Generic;

namespace YARG.Online.Progress
{
    /// <summary>How far this copy is with the server.</summary>
    public class ProgressState
    {
        /// <summary>The account this copy's progress belongs to; null before the first sync.</summary>
        public string    Owner    { get; set; }
        /// <summary>The id of that account's progress on the server.</summary>
        public string    Store    { get; set; }
        /// <summary>Everything up to this change has been brought in.</summary>
        public long      Revision { get; set; }
        public DateTime? SyncedAt { get; set; }
    }

    /// <summary>What the server has of an item, as far as this copy knows.</summary>
    public class SyncedItem
    {
        public string Key      { get; set; }
        public long   Revision { get; set; }
        /// <summary>Of the content here that is the same as on the server; empty if this copy has something to send.</summary>
        public string Hash     { get; set; }
    }

    /// <summary>The progress in this copy's saves. Only used by one thread at a time.</summary>
    public interface IProgressStore
    {
        ProgressState State { get; }
        void SaveState();

        SyncedItem GetSynced(string key);
        void SetSynced(IEnumerable<SyncedItem> items);
        /// <summary>Forgets what the server has, so that everything is compared again.</summary>
        void ClearSynced();

        /// <summary>
        /// Everything that may have to be sent. What never changes any more (<see cref="ProgressData.IsFixed"/>) can be left out
        /// if the server has it.
        /// </summary>
        List<ProgressData> GetCandidates();

        /// <summary>The item in this copy; null if there is none.</summary>
        /// <param name="like">Any version of it.</param>
        ProgressData Find(ProgressData like);
        /// <summary>Adds an item or changes the one that is there.</summary>
        void Save(ProgressData data);
        /// <summary>Adds songs and tiers to the save of a career that is played now, whatever its number.</summary>
        void AddToCareer(CareerData missed);

        void RunInTransaction(Action action);
    }
}
