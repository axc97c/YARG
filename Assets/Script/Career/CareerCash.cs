using System;
using System.Collections.Generic;
using YARG.Core;

namespace YARG.Career
{
    /// <summary>
    /// What a career pays, by the best result of each song. Nothing is saved but what was bought, so what is earned always follows
    /// from the scores.
    /// </summary>
    public class CareerCash
    {
        /// <summary>What a new career has.</summary>
        public int Start;
        /// <summary>For three, four and five stars. A difficulty that isn't here pays nothing.</summary>
        public Dictionary<Difficulty, int[]> Stars = new();
        /// <summary>For the first finished main tier, the second and so on.</summary>
        public int[] Tiers = Array.Empty<int>();

        /// <summary>What a finished song pays. In the original games it always had at least three stars.</summary>
        public int GetPay(Difficulty difficulty, int stars)
        {
            difficulty = difficulty switch
            {
                Difficulty.Beginner => Difficulty.Easy,
                Difficulty.ExpertPlus => Difficulty.Expert,
                _ => difficulty,
            };
            return Stars.TryGetValue(difficulty, out var amounts) ? amounts[Math.Clamp(stars, 3, 5) - 3] : 0;
        }
    }
}
