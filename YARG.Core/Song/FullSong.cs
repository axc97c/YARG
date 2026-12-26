using System;
using System.IO;
using System.Text;
using YARG.Core.IO;

namespace YARG.Core.Song
{
    /// <summary>
    /// The full version of a light song: a package with the chart and the album art, but without audio, video and
    /// backgrounds. A file in it says which full song on the Rock Hero server it belongs to.
    /// </summary>
    public readonly struct FullSong
    {
        public const string FILE_NAME = "rockhero-full.txt";

        /// <summary>As 64 lower-case hex characters.</summary>
        public readonly string Sha256;
        /// <summary>In bytes.</summary>
        public readonly long Size;

        public FullSong(string sha256, long size)
        {
            Sha256 = sha256;
            Size = size;
        }

        /// <summary>Where the full songs come from. Null in tools and tests, where a light song has no sound.</summary>
        public static IFullSongs? Source { get; set; }

        /// <returns>Null when the package isn't a light song.</returns>
        internal static FullSong? Read(in SngFile sng)
        {
            if (!sng.TryGetListing(FILE_NAME, out var listing))
            {
                return null;
            }

            using var data = sng.LoadAllBytes(in listing);
            string[] parts = Encoding.ASCII.GetString(data.ReadOnlySpan).Split(' ');
            return parts.Length == 2 && parts[0].Length == 64 && long.TryParse(parts[1], out long size) && size > 0
                ? new FullSong(parts[0], size) : null;
        }
    }

    public interface IFullSongs
    {
        /// <summary>The path of the full song; null while it isn't on this device.</summary>
        string? Find(string sha256);

        /// <summary>The song's preview from the server, about 30 seconds; null if that doesn't work. Waits for all of it.</summary>
        Stream? OpenPreview(string sha256, bool clean);
    }
}
