using System.Collections.Generic;
using System.Linq;

namespace YARG.Tour
{
    /// <summary>All effects that apply at some moment, added up.</summary>
    public class TourEffects
    {
        private readonly List<TourEffect> _effects;

        public TourEffects(IEnumerable<TourEffect> effects)
        {
            _effects = effects.ToList();
        }

        public bool Has(TourEffectType type) => _effects.Any(effect => effect.Type == type);

        public IEnumerable<TourEffect> Get(TourEffectType type) => _effects.Where(effect => effect.Type == type);

        public float Sum(TourEffectType type) => Get(type).Sum(effect => effect.Value);

        public int Count(TourEffectType type) => (int) Sum(type);

        /// <summary>What to multiply by for effects that are a share: 15% less twice is 0.85 x 0.85.</summary>
        public float Multiplier(TourEffectType type) =>
            Get(type).Aggregate(1f, (total, effect) => total * (1 + effect.Value));
    }
}
