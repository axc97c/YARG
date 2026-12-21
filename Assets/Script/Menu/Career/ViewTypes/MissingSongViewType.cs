using System;
using YARG.Career;
using YARG.Localization;
using LibraryViewType = YARG.Menu.MusicLibrary.ViewType;

namespace YARG.Menu.Career
{
    /// <summary>
    /// A career song that was not found in the library. Listed so the tier reads complete, but it
    /// cannot be played.
    /// </summary>
    public class MissingSongViewType : LibraryViewType
    {
        public override BackgroundType Background => BackgroundType.Normal;

        public override string StableId => _stableId;

        private readonly CareerSong _song;
        private readonly string     _stableId;

        public MissingSongViewType(CareerSong song, Guid tierId, int songIndex)
        {
            _song = song;
            _stableId = $"CareerMissingSong:{tierId}:{songIndex}";
        }

        public override string GetPrimaryText(bool selected)
        {
            return FormatAs(Localize.Key("Menu.Career.SongMissing"), TextType.Primary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            return FormatAs(_song.Description ?? string.Empty, TextType.Secondary, selected);
        }
    }
}
