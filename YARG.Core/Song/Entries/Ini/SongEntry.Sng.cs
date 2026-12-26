using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YARG.Core.Audio;
using YARG.Core.Extensions;
using YARG.Core.IO;
using YARG.Core.Logging;
using YARG.Core.Song.Cache;
using YARG.Core.Venue;

namespace YARG.Core.Song
{
    internal sealed class SngEntry : IniSubEntry
    {
        private readonly uint _version;
        private FullSong? _fullSong;

        public override EntryType SubType => EntryType.Sng;

        public override FullSong? FullSong => _fullSong;

        /// <summary>
        /// The package with everything: the full song once it is on this device, otherwise the file in the library.
        /// The chart and the album art always come from the library.
        /// </summary>
        private string FullLocation => FindFullSong() ?? _location;

        private string? FindFullSong() => _fullSong is { } full ? Song.FullSong.Source?.Find(full.Sha256) : null;

        internal override void Serialize(MemoryStream stream, CacheWriteIndices indices)
        {
            // Validation block
            stream.Write(_chartLastWrite.ToBinary(), Endianness.Little);
            stream.Write(_version, Endianness.Little);
            stream.WriteByte((byte) _chartFormat);
            stream.Write(_fullSong?.Sha256 ?? string.Empty);
            stream.Write(_fullSong?.Size ?? 0, Endianness.Little);

            // Metadata block
            base.Serialize(stream, indices);
        }

        public override StemMixer? LoadAudio(float speed, double volume, bool enableCensoring, params SongStem[] ignoreStems)
        {
            using var sngFile = SngFile.TryLoadFromFile(FullLocation, false);
            if (!sngFile.IsLoaded)
            {
                YargLogger.LogFormatError("Failed to load sng file {0}", _location);
                return null;
            }

            return CreateAudioMixer(speed, volume, sngFile, enableCensoring, ignoreStems);
        }

        public override StemMixer? LoadPreviewAudio(float speed, bool enableCensoring)
        {
            if (_fullSong is { } full && Song.FullSong.Source is { } source && source.Find(full.Sha256) == null)
            {
                return LoadPreviewFile(source.OpenPreview(full.Sha256, enableCensoring), _location, speed);
            }

            using var sngFile = SngFile.TryLoadFromFile(FullLocation, false);
            if (!sngFile.IsLoaded)
            {
                YargLogger.LogFormatError("Failed to load sng file {0}", _location);
                return null;
            }
            foreach (var filename in enableCensoring ? CLEAN_PREVIEW_FILES : PREVIEW_FILES)
            {
                if (sngFile.TryGetListing(filename, out var listing))
                {
                    return LoadPreviewFile(sngFile.CreateStream(filename, in listing), Path.Combine(_location, filename), speed);
                }
            }

            return CreateAudioMixer(speed, 0, sngFile, enableCensoring, SongStem.Crowd);
        }

        private static StemMixer? LoadPreviewFile(Stream? stream, string name, float speed)
        {
            if (stream == null)
            {
                return null;
            }

            var mixer = GlobalAudioHandler.LoadCustomFile(name, stream, speed, 0, true, SongStem.Preview);
            if (mixer == null)
            {
                stream.Dispose();
                YargLogger.LogFormatError("Failed to load preview file {0}!", name);
            }
            return mixer;
        }

        public override YARGImage? LoadAlbumData()
        {
            using var sngFile = SngFile.TryLoadFromFile(_location, false);
            if (sngFile.IsLoaded)
            {
                if (!sngFile.TryGetListing(_cover, out var listing))
                {
                    foreach (string albumFile in ALBUMART_FILES)
                    {
                        if (sngFile.TryGetListing(albumFile, out listing))
                        {
                            break;
                        }
                    }
                }

                if (listing.Length > 0)
                {
                    using var file = sngFile.LoadAllBytes(in listing);
                    var image = YARGImage.Load(file);
                    if (image != null)
                    {
                        return image;
                    }
                    YargLogger.LogError("Failed to load SNG album art");
                }
            }
            return null;
        }

        public override BackgroundResult? LoadBackground(bool enableCensoring, bool excludeYarground = false)
        {
            using var sngFile = SngFile.TryLoadFromFile(FullLocation, false);
            string censorSuffix = enableCensoring ? CLEAN_BACKGROUND_SUFFIX : EXPLICIT_BACKGROUND_SUFFIX;
            if (!sngFile.IsLoaded)
            {
                return null;
            }

            if (sngFile.TryGetListing(YARGROUND_FULLNAME, out var listing))
            {
                return new BackgroundResult(BackgroundType.Yarground, sngFile.CreateStream(YARGROUND_FULLNAME, in listing));
            }

            string file = Path.ChangeExtension(_location, YARGROUND_EXTENSION);
            if (File.Exists(file) && !excludeYarground)
            {
                return new BackgroundResult(BackgroundType.Yarground, File.OpenRead(file));
            }

            if (sngFile.TryGetListing(_video, out listing))
            {
                return new BackgroundResult(BackgroundType.Video, sngFile.CreateStream(_video, in listing));
            }

            foreach (var stem in BACKGROUND_FILENAMES)
            {
                foreach (var format in VIDEO_EXTENSIONS)
                {
                    string censoredName = stem + censorSuffix + format;
                    if (sngFile.TryGetListing(censoredName, out listing))
                    {
                        return new BackgroundResult(BackgroundType.Video, sngFile.CreateStream(censoredName, in listing));
                    }
                    string name = stem + format;
                    if (sngFile.TryGetListing(name, out listing))
                    {
                        return new BackgroundResult(BackgroundType.Video, sngFile.CreateStream(name, in listing));
                    }
                }
            }

            foreach (var format in VIDEO_EXTENSIONS)
            {
                var censorSpecificPath = Path.ChangeExtension(_location + censorSuffix, format);
                if (File.Exists(censorSpecificPath))
                {
                    return new BackgroundResult(BackgroundType.Video, File.OpenRead(censorSpecificPath));
                }
                string path = Path.ChangeExtension(_location, format);
                if (File.Exists(path))
                {
                    return new BackgroundResult(BackgroundType.Video, File.OpenRead(path));
                }
            }

            if (sngFile.TryGetListing(_background, out listing) || TryGetRandomBackgroundImage(sngFile.Listings, enableCensoring, out listing))
            {
                using var data = sngFile.LoadAllBytes(in listing);
                var image = YARGImage.Load(data);
                if (image != null)
                {
                    return new BackgroundResult(image);
                }
                YargLogger.LogError("Failed to load SNG background image");
            }

            // Fallback to a potential external image mapped specifically to the sng
            foreach (var format in IMAGE_EXTENSIONS)
            {
                var censorSpecificPath = Path.ChangeExtension(_location + censorSuffix, format);
                string normalPath = Path.ChangeExtension(_location, format);
                string path;
                if (File.Exists(censorSpecificPath))
                {
                    path = censorSpecificPath;
                }
                else if (File.Exists(normalPath))
                {
                    path = normalPath;
                }
                else
                {
                    continue;
                }
                using var data = FixedArray.LoadFile(path);
                var image = YARGImage.Load(data);
                if (image != null)
                {
                    return new BackgroundResult(image);
                }
                YargLogger.LogFormatError("Failed to load background image {0}", censorSpecificPath);
            }
            return null;
        }

        public override FixedArray<byte>? LoadMiloData()
        {
            using var sng = SngFile.TryLoadFromFile(FullLocation, false);
            if (sng.IsLoaded)
            {
                foreach (var name in sng.Listings.Keys)
                {
                    if (name.EndsWith(".milo_xbox") || name.EndsWith(".milo"))
                    {
                        if (sng.TryGetListing(name, out var listing))
                        {
                            return sng.LoadAllBytes(in listing);
                        }
                    }
                }
            }

            return null;
        }
        // PLEASE do not do this in your charts
        public override FixedArray<byte>? LoadVocData()
        {
            using var sng = SngFile.TryLoadFromFile(FullLocation, false);
            if (sng.IsLoaded)
            {
                foreach (var name in sng.Listings.Keys)
                {
                    if (name.EndsWith(".voc"))
                    {
                        if (sng.TryGetListing(name, out var listing))
                        {
                            return sng.LoadAllBytes(in listing);
                        }
                    }
                }
            }
            return null;
        }

        protected override FixedArray<byte>? GetChartData(string filename)
        {
            var data = default(FixedArray<byte>);
            if (AbridgedFileInfo.Validate(_location, _chartLastWrite))
            {
                using var sng = SngFile.TryLoadFromFile(_location, false);
                if (sng.IsLoaded && sng.TryGetListing(filename, out var listing))
                {
                    data = sng.LoadAllBytes(in listing);
                }
            }
            return data;
        }

        private StemMixer? CreateAudioMixer(float speed, double volume, in SngFile sngFile, bool enableCensoring, params SongStem[] ignoreStems)
        {
            bool clampStemVolume = GlobalAudioHandler.CLAMPED_AUDIO_SOURCES.Contains(_metadata.Source.ToLowerInvariant());
            var mixer = GlobalAudioHandler.CreateMixer(ToString(), speed, volume, clampStemVolume: clampStemVolume,
                normalize: true);
            if (mixer == null)
            {
                YargLogger.LogError("Failed to create mixer");
                return null;
            }
            var addedCleanStems = new HashSet<SongStem>();
            if (enableCensoring)
            {
                foreach (var stem in IniAudio.SupportedCleanStems)
                {
                    var stemEnum = AudioHelpers.SupportedStems[stem];

                    if (ignoreStems.Contains(stemEnum))
                    {
                        continue;
                    }

                    if (TryLoadStem(stem, stemEnum, sngFile, mixer))
                    {
                        addedCleanStems.Add(stemEnum);
                    }
                }
            }

            foreach (var stem in IniAudio.SupportedStems)
            {
                var stemEnum = AudioHelpers.SupportedStems[stem];

                if (ignoreStems.Contains(stemEnum) || addedCleanStems.Contains(stemEnum))
                {
                    continue;
                }
                TryLoadStem(stem, stemEnum, sngFile, mixer);
            }

            if (!enableCensoring)
            {
                foreach (var stem in IniAudio.SupportedExplicitStems)
                {
                    var stemEnum = AudioHelpers.SupportedStems[stem];

                    if (ignoreStems.Contains(stemEnum))
                    {
                        continue;
                    }
                    TryLoadStem(stem, stemEnum, sngFile, mixer);
                }
            }

            if (mixer.Channels.Count == 0)
            {
                YargLogger.LogError("Failed to add any stems!");
                mixer.Dispose();
                return null;
            }

            if (GlobalAudioHandler.LogMixerStatus)
            {
                YargLogger.LogFormatInfo("Loaded {0} stems", mixer.Channels.Count);
            }
            return mixer;
        }

        private static bool TryLoadStem(string stem, SongStem stemEnum, SngFile sngFile, StemMixer mixer)
        {
            foreach (var format in IniAudio.SupportedFormats)
            {
                var file = stem + format;
                if (sngFile.TryGetListing(file, out var listing))
                {
                    var stream = sngFile.CreateStream(file, in listing);
                    if (mixer.AddChannel(stream, stemEnum))
                    {
                        // No duplicates
                        return true;
                    }
                    stream.Dispose();
                    YargLogger.LogFormatError("Failed to load stem file {0}", file);
                }
            }

            return false;
        }

        private void ReadFullSong(ref FixedArrayStream stream)
        {
            string sha256 = stream.ReadString();
            long size = stream.Read<long>(Endianness.Little);
            _fullSong = sha256.Length > 0 ? new FullSong(sha256, size) : null;
        }

        private SngEntry(uint version, string location, in DateTime lastWrite, ChartFormat format)
            : base(location, in lastWrite, format)
        {
            _version = version;
        }

        public static ScanExpected<SngEntry> ProcessNewEntry(in SngFile sng, in SngFileListing listing, FileInfo info, ChartFormat format, string defaultPlaylist)
        {
            var entry = new SngEntry(sng.Version, info.FullName, AbridgedFileInfo.NormalizedLastWrite(info), format);
            entry._metadata.Playlist = defaultPlaylist;
            // The package itself is the chart file.
            entry._lastModifiedTime = info.LastWriteTime;
            entry._fullSong = Song.FullSong.Read(in sng);

            using var file = sng.LoadAllBytes(in listing);
            var result = ScanChart(entry, file, sng.Modifiers);
            return result == ScanResult.Success ? entry : new ScanUnexpected(result);
        }

        public static SngEntry? TryDeserialize(string baseDirectory, ref FixedArrayStream stream, CacheReadStrings strings)
        {
            string relative = stream.ReadString();
            string location = Path.Combine(baseDirectory, relative);
            var lastWrite = DateTime.FromBinary(stream.Read<long>(Endianness.Little));
            if (!AbridgedFileInfo.Validate(location, lastWrite))
            {
                return null;
            }

            uint version = stream.Read<uint>(Endianness.Little);
            if (!SngFile.ValidateMatch(location, version))
            {
                return null;
            }

            var format = CHART_FILE_TYPES[stream.ReadByte()].Format;
            var entry = new SngEntry(version, location, in lastWrite, format);
            entry.ReadFullSong(ref stream);
            entry.Deserialize(ref stream, strings);
            return entry;
        }

        public static SngEntry ForceDeserialize(string baseDirectory, ref FixedArrayStream stream, CacheReadStrings strings)
        {
            string relative = stream.ReadString();
            string location = Path.Combine(baseDirectory, relative);
            var lastWrite = DateTime.FromBinary(stream.Read<long>(Endianness.Little));
            uint version = stream.Read<uint>(Endianness.Little);
            var format = CHART_FILE_TYPES[stream.ReadByte()].Format;
            var entry = new SngEntry(version, location, in lastWrite, format);
            entry.ReadFullSong(ref stream);
            entry.Deserialize(ref stream, strings);
            return entry;
        }
    }
}
