using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RockHero.Sync;

namespace YARG.Online.Progress
{
    /// <summary>This copy's progress belongs to another account than the one that is signed in.</summary>
    public class OtherOwnerException : Exception
    {
        public readonly string Owner;

        public OtherOwnerException(string owner) : base("This progress belongs to another account.") => Owner = owner;
    }

    /// <summary>
    /// Makes the progress of this copy and the server the same. Call it on the thread of the saves: they are read and written
    /// there in short steps, and everything else happens in the background. See docs/progress-sync.md.
    /// </summary>
    public class ProgressSync
    {
        private const int MAX_ROUNDS = 5;
        /// <summary>Saved at once, so that a long list doesn't stop the menus for long.</summary>
        private const int ITEMS_AT_ONCE = 50;
        private const int MAX_ITEMS_SENT = 500;
        /// <summary>In characters. The server accepts 4 MB, but a slow connection needs less at a time.</summary>
        private const int MAX_SIZE_SENT = 500_000;

        private readonly IProgressStore _store;

        public ProgressSync(IProgressStore store) => _store = store;

        /// <summary>The keys of what the last <see cref="Run"/> added or changed here, also if it didn't finish.</summary>
        public List<string> Received { get; } = new();

        /// <summary>Which version of everyone's scores the server has.</summary>
        public string ScoresVersion { get; private set; }

        /// <exception cref="OtherOwnerException"/>
        /// <exception cref="NewerProgressException"/>
        /// <exception cref="SyncException">The server is away or refuses.</exception>
        public async Task Run(IProgressClient client, string owner, CancellationToken ct)
        {
            Received.Clear();
            var state = _store.State;
            if (state.Owner != null && !string.Equals(state.Owner, owner, StringComparison.OrdinalIgnoreCase))
            {
                throw new OtherOwnerException(state.Owner);
            }

            // Another round is only needed when another copy syncs at the same moment
            for (int round = 0; round < MAX_ROUNDS; round++)
            {
                await Receive(client, owner, ct);
                try
                {
                    if (await Send(client, ct))
                    {
                        break;
                    }
                }
                catch (SyncException e) when (e.Kind == SyncErrorKind.StoreChanged)
                {
                    // Receiving finds out too, and starts anew
                }
            }

            state.SyncedAt = DateTime.UtcNow;
            _store.SaveState();
        }

        #region Receiving

        private async Task Receive(IProgressClient client, string owner, CancellationToken ct)
        {
            var state = _store.State;
            var items = new List<(ProgressItem Item, ProgressData Data)>();
            long after = state.Revision;
            ProgressPage page;
            do
            {
                page = await client.GetProgress(after, ct);
                if (page.Store != state.Store || page.Revision < state.Revision)
                {
                    // New to this server, or it lost or forgot something. Everything is compared again.
                    _store.RunInTransaction(() =>
                    {
                        _store.ClearSynced();
                        (state.Owner, state.Store, state.Revision) = (owner, page.Store, 0);
                        _store.SaveState();
                    });
                    items.Clear();
                    if (after != 0)
                    {
                        after = 0;
                        page.More = true;
                        continue;
                    }
                }

                var received = page.Items;
                items.AddRange(await Task.Run(() => Parse(received), ct));
                after = received.Count > 0 ? received[^1].Revision : page.Revision;
            } while (page.More);

            ScoresVersion = page.Scores;
            await Save(items, ct);
            state.Revision = Math.Max(state.Revision, after);
            _store.SaveState();
        }

        /// <summary>Leaves out the kinds that only a newer game knows.</summary>
        private static List<(ProgressItem Item, ProgressData Data)> Parse(IEnumerable<ProgressItem> items) => items
            .Select(item => (Item: item, Data: ProgressData.Parse(item.Key, item.Data)))
            .Where(item => item.Data != null)
            .ToList();

        private async Task Save(IReadOnlyCollection<(ProgressItem Item, ProgressData Data)> items, CancellationToken ct)
        {
            // Such as the player before the songs they played
            var sorted = items.OrderBy(item => ProgressData.GetOrder(item.Item.Key))
                .ThenBy(item => (item.Data as CareerData)?.Number ?? 0).ToList();
            for (int i = 0; i < sorted.Count; i += ITEMS_AT_ONCE)
            {
                ct.ThrowIfCancellationRequested();
                var part = sorted.Skip(i).Take(ITEMS_AT_ONCE).ToList();
                _store.RunInTransaction(() => _store.SetSynced(part.Select(item => Save(item.Item, item.Data)).ToList()));
                await Task.Yield();
            }
        }

        private SyncedItem Save(ProgressItem item, ProgressData remote)
        {
            var local = _store.Find(remote);
            var merged = remote;
            if (local == null)
            {
                _store.Save(remote);
                Received.Add(item.Key);
            }
            else if (ProgressRules.CanDiffer(remote))
            {
                string hash = local.GetHash();
                merged = ProgressRules.Merge(local, remote, _store.GetSynced(item.Key)?.Hash != hash);
                if (merged.GetHash() != hash)
                {
                    _store.Save(merged);
                    Received.Add(item.Key);
                }

                if (local is CareerData career && ProgressRules.GetMissedByRestart(career, (CareerData) remote) is { } missed)
                {
                    _store.AddToCareer(missed);
                }
            }

            return new SyncedItem
            {
                Key = item.Key,
                Revision = item.Revision,
                // Of what the saves have now, which don't keep every detail
                Hash = !ProgressRules.CanDiffer(remote) ? remote.GetHash()
                    : merged.GetHash() == remote.GetHash() ? _store.Find(remote).GetHash() : "",
            };
        }

        #endregion

        #region Sending

        /// <returns>False if another copy was faster with something, which is merged now and has to be sent again.</returns>
        private async Task<bool> Send(IProgressClient client, CancellationToken ct)
        {
            var state = _store.State;
            var changed = new List<(ProgressData Data, string Hash)>();
            var candidates = _store.GetCandidates();
            var hashes = await Task.Run(() => candidates.Select(data => data.GetHash()).ToList(), ct);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (_store.GetSynced(candidates[i].Key)?.Hash != hashes[i])
                {
                    changed.Add((candidates[i], hashes[i]));
                }
            }

            bool isDone = true;
            var revisions = new HashSet<long>();
            int next = 0;
            while (next < changed.Count)
            {
                ct.ThrowIfCancellationRequested();
                var batch = new List<ProgressItem>();
                int first = next;
                for (int size = 0; next < changed.Count && batch.Count < MAX_ITEMS_SENT && size < MAX_SIZE_SENT; next++)
                {
                    var json = changed[next].Data.ToJson();
                    size += json.ToString(Newtonsoft.Json.Formatting.None).Length;
                    string key = changed[next].Data.Key;
                    batch.Add(new ProgressItem { Key = key, Revision = _store.GetSynced(key)?.Revision ?? 0, Data = json });
                }

                var answer = await Task.Run(() => client.SendProgress(state.Store, batch, ct), ct);
                var hashByKey = Enumerable.Range(first, next - first).ToDictionary(i => changed[i].Data.Key, i => changed[i].Hash);
                _store.RunInTransaction(() => _store.SetSynced(answer.Items.Where(item => item.Data == null).Select(item =>
                    new SyncedItem { Key = item.Key, Revision = item.Revision, Hash = hashByKey[item.Key] }).ToList()));
                revisions.UnionWith(answer.Items.Where(item => item.Data == null).Select(item => item.Revision));
                ScoresVersion = answer.Scores;

                var conflicts = answer.Items.Where(item => item.Data != null).ToList();
                if (conflicts.Count > 0)
                {
                    isDone = false;
                    await Save(await Task.Run(() => Parse(conflicts), ct), ct);
                }
            }

            // What was just sent doesn't have to come back the next time, unless another copy's changes are in between
            while (revisions.Contains(state.Revision + 1))
            {
                state.Revision++;
            }

            _store.SaveState();
            return isDone;
        }

        #endregion
    }
}
