using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Core.Song;

namespace YARG.Career
{
    // Identifies the career context for an in-progress game. Carried from the career menu through
    // gameplay to the score-save path, so a score can be linked to a committed career completion.
    // The save itself is resolved at commit time from the set of players who actually played, so no
    // save ID is carried here.
    public class CareerContext
    {
        public Guid CareerId;
        public Guid TierId;
        public int TierIndex;
        public string VenueHint;
        public Guid CareerSongId;
        public int SongIndex;

        public SongEntry Song;
        /// <inheritdoc cref="CareerPreset.Instruments"/>
        public Instrument[] Instruments;
        /// <summary>All songs of the tier being played as one set, in order; null for a single song.</summary>
        public List<CareerContext> Set;

        /// <summary>The context of the next song of the set, or null if that isn't one of the career.</summary>
        public CareerContext GetNext(SongEntry song) => Set?.FirstOrDefault(context => context.Song == song);
    }
}
