using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using RockHero.Sync;

namespace YARG.Online.Progress
{
    /// <summary>Somebody's best score on a song.</summary>
    public class PersonScore
    {
        public string Name;
        public bool   You;
        public string Difficulty;
        public int    Score;
        public int    Stars;
        /// <summary>0-100.</summary>
        public double Percent;
        public bool   FullCombo;
        /// <summary>1 for the most points. The same amount gets the same place.</summary>
        public int    Place;
    }

    /// <summary>The best scores of everyone with an account, as they were at the last sync. Kept in a file.</summary>
    public class EveryoneScores
    {
        private readonly string _file;
        private ScoreList _list;

        public EveryoneScores(string file)
        {
            _file = file;
            try
            {
                _list = JsonConvert.DeserializeObject<ScoreList>(File.ReadAllText(file));
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                // The next sync gets it again
            }
        }

        public bool IsEmpty => _list == null;

        /// <summary>False if the server has a newer list, or this one was made for another account.</summary>
        public bool IsCurrent(string version, string account) => _list != null && _list.Version == version &&
            _list.People.Exists(person => person.You && string.Equals(person.Name, account, StringComparison.OrdinalIgnoreCase));

        public async Task Update(IProgressClient client, CancellationToken ct)
        {
            _list = await client.GetScores(ct);
            var list = _list;
            await Task.Run(() => File.WriteAllText(_file, JsonConvert.SerializeObject(list)), ct);
        }

        /// <summary>One score for each person, best first.</summary>
        /// <param name="song">The hash of the song.</param>
        /// <param name="part">For vocals: which chart was sung.</param>
        /// <param name="own">The best score on this PC, which the server may not know yet; null without one.</param>
        public List<PersonScore> Get(string song, IReadOnlyCollection<string> instruments, string part, PersonScore own)
        {
            var scores = (_list?.Songs.GetValueOrDefault(song.ToLowerInvariant()) ?? new List<SongScore>())
                .Where(score => instruments.Contains(score.Instrument) && score.Part == part)
                .Select(score => new PersonScore
                {
                    Name = _list.People[score.Person].Name,
                    You = _list.People[score.Person].You,
                    Difficulty = score.Difficulty,
                    Score = score.Score,
                    Stars = score.Stars,
                    Percent = score.Percent,
                    FullCombo = score.FullCombo,
                });
            if (own != null)
            {
                scores = scores.Append(own);
            }

            var best = scores.GroupBy(score => score.You ? null : score.Name)
                .Select(person => person.OrderByDescending(score => score.Score).First())
                .OrderByDescending(score => score.Score).ThenBy(score => score.Name).ToList();
            foreach (var score in best)
            {
                score.Place = best.FindIndex(other => other.Score == score.Score) + 1;
            }

            return best;
        }
    }
}
