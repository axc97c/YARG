using System;
using System.Collections.Generic;
using System.Linq;

namespace YARG.Career
{
    /// <summary>Which texts of a career's story can be read, and which ones are next. All of them are optional.</summary>
    public static class CareerStory
    {
        public readonly struct Card
        {
            public readonly string Title;
            public readonly string Text;
            /// <summary>The tier whose picture belongs to it.</summary>
            public readonly int TierIndex;

            public Card(string title, string text, int tierIndex)
            {
                Title = title;
                Text = text;
                TierIndex = tierIndex;
            }
        }

        /// <summary>The story of a tier, after the opening of the career if it is the first one.</summary>
        public static List<Card> GetStart(CareerPreset career, int tierIndex)
        {
            var cards = new List<Card>();
            if (tierIndex == 0)
                Add(cards, career.Name, career.Story, 0);
            Add(cards, career.Tiers[tierIndex].Name, career.Tiers[tierIndex].Story, tierIndex);
            return cards;
        }

        /// <summary>Everything that can be read about a tier by now.</summary>
        public static List<Card> GetCards(CareerPreset career, CareerEvaluation evaluation, int tierIndex)
        {
            var cards = new List<Card>();
            if (!evaluation.Tiers[tierIndex].Unlocked)
                return cards;

            cards.AddRange(GetStart(career, tierIndex));
            if (evaluation.Tiers[tierIndex].Passed)
                Add(cards, career.Tiers[tierIndex].Name, career.Tiers[tierIndex].Closing, tierIndex);
            if (tierIndex == GetLastMainTier(career) && IsFinished(evaluation))
                Add(cards, career.Name, career.Ending, tierIndex);
            return cards;
        }

        /// <summary>The closing lines of the tiers that were finished between two evaluations, and the ending if that was the last one.</summary>
        public static List<Card> GetClosings(CareerPreset career, CareerEvaluation before, CareerEvaluation now)
        {
            var cards = new List<Card>();
            var unfinished = before.Tiers.Where(tier => !tier.Passed).Select(tier => tier.TierId).ToHashSet();
            var finished = now.Tiers.Where(tier => tier.Passed && unfinished.Contains(tier.TierId)).ToList();
            foreach (var tier in finished)
                Add(cards, career.Tiers[tier.TierIndex].Name, career.Tiers[tier.TierIndex].Closing, tier.TierIndex);
            if (finished.Any(tier => !tier.IsBonus) && IsFinished(now))
                Add(cards, career.Name, career.Ending, GetLastMainTier(career));
            return cards;
        }

        /// <summary>Whether the story of an open tier still has to be told: nobody has read it, and none of its songs is finished.</summary>
        /// <param name="seen">The tiers whose story has been shown.</param>
        public static bool IsNew(CareerPreset career, CareerEvaluation evaluation, int tierIndex, ICollection<Guid> seen)
        {
            var tier = evaluation.Tiers[tierIndex];
            return tier.Unlocked && tier.CompletedSongs == 0 && !seen.Contains(tier.TierId) && GetStart(career, tierIndex).Count > 0;
        }

        /// <summary>
        /// The tiers whose story the career page tells by itself. Tiers can open long before the ones before them are finished, so a
        /// main tier waits for those, to keep the plot in order. A bonus tier stands on its own, and is told when it opens.
        /// </summary>
        /// <param name="opened">The tiers that have just opened.</param>
        public static List<int> GetNext(CareerPreset career, CareerEvaluation evaluation, ICollection<Guid> seen, ICollection<Guid> opened) =>
            Enumerable.Range(0, career.Tiers.Count).Where(index => IsNew(career, evaluation, index, seen) &&
                (career.Tiers[index].IsBonus
                    ? opened.Contains(career.Tiers[index].Id)
                    : evaluation.Tiers.Take(index).All(tier => tier.IsBonus || tier.Passed))).ToList();

        private static bool IsFinished(CareerEvaluation evaluation) => evaluation.Tiers.All(tier => tier.IsBonus || tier.Passed);

        private static int GetLastMainTier(CareerPreset career) =>
            Enumerable.Range(0, career.Tiers.Count).LastOrDefault(index => !career.Tiers[index].IsBonus);

        private static void Add(List<Card> cards, string title, string text, int tierIndex)
        {
            if (!string.IsNullOrWhiteSpace(text))
                cards.Add(new Card(title, text, tierIndex));
        }
    }
}
