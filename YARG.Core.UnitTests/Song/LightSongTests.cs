using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using YARG.Core.Audio;
using YARG.Core.Song;
using YARG.Core.Song.Cache;

namespace YARG.Core.UnitTests.Song;

[TestFixture]
[NonParallelizable]
public class LightSongTests
{
    private const string CHART = "[Song]\n{\n  Resolution = 192\n}\n[SyncTrack]\n{\n  0 = TS 4\n  0 = B 120000\n}\n" +
        "[ExpertSingle]\n{\n  768 = N 0 0\n  960 = N 1 0\n}\n";

    private static readonly string FullHash = new('a', 64);

    private string _root = null!;
    private string? _originalChart;

    [SetUp]
    public void CreateRoot()
    {
        _originalChart = null;
        _root = Path.Combine(Path.GetTempPath(), $"yarg-light-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_root, "library"));
    }

    [TearDown]
    public void DeleteRoot()
    {
        FullSong.Source = null;
        Directory.Delete(_root, true);
    }

    [Test]
    public void LightSong_IsTheSameSongAsTheFullOne()
    {
        WriteSng("library/full.sng", ("notes.chart", CHART), ("song.ogg", "sound"));
        var full = Scan(quick: false).Single();
        File.Delete(Path.Combine(_root, "library/full.sng"));
        WriteSng("library/light.sng", ("notes.chart", CHART), (FullSong.FILE_NAME, $"{FullHash} 1234"));

        foreach (bool quick in new[] { false, true, false })
        {
            var light = Scan(quick).Single();
            Assert.That(light.Hash, Is.EqualTo(full.Hash));
            Assert.That(light.FullSong?.Sha256, Is.EqualTo(FullHash));
            Assert.That(light.FullSong?.Size, Is.EqualTo(1234));
        }

        Assert.That(full.FullSong, Is.Null);
    }

    [Test]
    public void NewVersionOfAChart_IsStillTheSameSong()
    {
        WriteSng("library/a.sng", ("notes.chart", CHART), ("song.ogg", "sound"));
        var original = Scan(quick: false).Single().Hash;

        _originalChart = original.ToString().ToLowerInvariant();
        WriteSng("library/a.sng", ("notes.chart", CHART + "[ExpertDrums]\n{\n  768 = N 0 0\n}\n"), ("song.ogg", "sound"));
        foreach (bool quick in new[] { false, true })
        {
            var song = Scan(quick).Single();
            Assert.That(song.Hash, Is.EqualTo(original));
            Assert.That(song.HasInstrument(Instrument.FourLaneDrums), Is.True);
        }
    }

    [TestCase("")]
    [TestCase("abc")]
    [TestCase("zz1b2c3d4e5f60718293a4b5c6d7e8f901234567")]
    public void UnusableOriginalChart_IsIgnored(string originalChart)
    {
        WriteSng("library/a.sng", ("notes.chart", CHART), ("song.ogg", "sound"));
        var hash = Scan(quick: false).Single().Hash;

        _originalChart = originalChart;
        WriteSng("library/a.sng", ("notes.chart", CHART), ("song.ogg", "sound"));
        Assert.That(Scan(quick: false).Single().Hash, Is.EqualTo(hash));
    }

    [TestCase("")]
    [TestCase("abc 12")]
    [TestCase("abc")]
    public void SongWithoutSoundOrAUsableLink_IsBad(string link)
    {
        WriteSng("library/a.sng", ("notes.chart", CHART), (link == "" ? "other.txt" : FullSong.FILE_NAME, link + "."));
        Assert.That(Scan(quick: false), Is.Empty);
    }

    [Test]
    public void FilesComeFromTheFullSongOnceItIsHere()
    {
        WriteSng("library/light.sng", ("notes.chart", CHART), (FullSong.FILE_NAME, $"{FullHash} 1234"));
        WriteSng("cache.sng", ("notes.chart", CHART), ("song.ogg", "sound"), ("lipsync.milo", "milo"));
        var song = Scan(quick: false).Single();
        Assert.That(song.LoadMiloData(), Is.Null);

        var source = new Source();
        FullSong.Source = source;
        Assert.That(song.LoadMiloData(), Is.Null);
        source.Path = Path.Combine(_root, "cache.sng");
        using var milo = song.LoadMiloData();
        Assert.That(Encoding.ASCII.GetString(milo!.ReadOnlySpan), Is.EqualTo("milo"));
    }

    [Test]
    public void PreviewComesFromTheServerUntilTheFullSongIsHere()
    {
        WriteSng("library/light.sng", ("notes.chart", CHART), (FullSong.FILE_NAME, $"{FullHash} 1234"));
        WriteSng("cache.sng", ("notes.chart", CHART), ("song.ogg", "sound"));
        var song = Scan(quick: false).Single();
        var source = new Source();
        FullSong.Source = source;

        song.LoadPreviewAudio(1, true);
        Assert.That(source.Asked, Is.EqualTo(new[] { (FullHash, true) }));
        source.Path = Path.Combine(_root, "cache.sng");
        // The test has no sound, so this ends without a mixer
        try { song.LoadPreviewAudio(1, true); } catch (System.Exception) { }
        Assert.That(source.Asked, Has.Count.EqualTo(1));
    }

    private sealed class Source : IFullSongs
    {
        public string? Path;
        public readonly List<(string, bool)> Asked = new();

        public string? Find(string sha256) => sha256 == FullHash ? Path : null;

        public Stream? OpenPreview(string sha256, bool clean)
        {
            Asked.Add((sha256, clean));
            return null;
        }
    }

    private SongEntry[] Scan(bool quick) =>
        CacheHandler.RunScan(quick, Path.Combine(_root, "songcache.bin"), Path.Combine(_root, "badsongs.txt"), false,
                new() { Path.Combine(_root, "library") })
            .Entries.Values.SelectMany(entries => entries).ToArray();

    private void WriteSng(string path, params (string Name, string Content)[] files)
    {
        using var stream = File.Create(Path.Combine(_root, path));
        using var writer = new BinaryWriter(stream);
        writer.Write(Encoding.ASCII.GetBytes("SNGPKG"));
        writer.Write(1u);
        writer.Write(new byte[16]);

        var metadata = new MemoryStream();
        using (var fields = new BinaryWriter(metadata, Encoding.UTF8, true))
        {
            var texts = new List<string> { "name", "Song", "artist", "Artist", "song_length", "60000" };
            if (_originalChart != null)
            {
                texts.AddRange(new[] { "original_chart", _originalChart });
            }

            fields.Write((ulong) texts.Count / 2);
            foreach (string text in texts)
            {
                fields.Write(text.Length);
                fields.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        writer.Write(metadata.Length);
        writer.Write(metadata.ToArray());

        long indexLength = 8 + files.Sum(file => 1 + file.Name.Length + 16);
        writer.Write(indexLength);
        writer.Write((ulong) files.Length);
        long position = stream.Position + indexLength;
        foreach (var (name, content) in files)
        {
            writer.Write((byte) name.Length);
            writer.Write(Encoding.UTF8.GetBytes(name));
            writer.Write((long) content.Length);
            writer.Write(position);
            position += content.Length;
        }

        writer.Write(files.Sum(file => (long) file.Content.Length));
        foreach (var (_, content) in files)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(content);
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] ^= (byte) i;
            }

            writer.Write(bytes);
        }
    }
}
