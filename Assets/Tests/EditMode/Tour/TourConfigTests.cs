using System.IO;
using System.Linq;
using NUnit.Framework;

namespace YARG.Tour.Tests
{
    public class TourConfigTests
    {
        private TourTestFiles _files;

        [SetUp]
        public void SetUp() => _files = new TourTestFiles();

        [TearDown]
        public void TearDown() => _files.Dispose();

        private TourConfig Load() => TourConfig.Load(_files.Folder);

        private static void AssertError(TourConfig config, string file, string message)
        {
            Assert.That(config.Errors.Select(error => error.ToString()),
                Has.Some.StartsWith(file + ": ").And.Some.Contains(message), string.Join("\n", config.Errors));
        }

        [Test]
        public void TheRealFilesHaveNoMistakes()
        {
            var config = Load();

            Assert.That(config.Errors, Is.Empty, string.Join("\n", config.Errors));
            Assert.That(config.Tours.Where(tour => tour.Group == null).Select(tour => tour.GigCount),
                Is.EqualTo(new[] { 4, 6, 8, 10, 12, 14, 16, 20, 8 }));
            Assert.That(config.Tours.Where(tour => tour.Group != null).GroupBy(tour => tour.Group).Select(group => group.Count()),
                Is.EqualTo(new[] { 5, 5, 10 }), "Rock Band 1, 2 and 3");
            Assert.That(config.Objectives, Has.Count.EqualTo(14));
            Assert.That(config.Perks, Has.Count.EqualTo(20));
            Assert.That(config.Twists, Has.Count.EqualTo(8));
            Assert.That(config.Goals.Sum(goal => goal.Steps.Count), Is.EqualTo(43));
            Assert.That(config.Goals.SelectMany(goal => goal.Steps).Sum(step => step.Fans), Is.EqualTo(900));
            Assert.That(config.Rules.Upgrades.Sum(upgrade => upgrade.Levels), Is.EqualTo(config.Rules.Ranks.Count));
        }

        [Test]
        public void EditsCountTheNextTime()
        {
            _files.Replace("tours/garage-days.json", "\"damage\": 7.5", "\"damage\": 3");
            _files.Replace("tours/garage-days.json", "\"GH3_Party\"", "\"GH3_Hell\"");
            _files.Replace("rules.json", "\"retries\": 1", "\"retries\": 5");

            var config = Load();

            Assert.That(config.Errors, Is.Empty);
            Assert.That(config.Tours[0].Damage, Is.EqualTo(3));
            Assert.That(config.Tours[0].Stops[0].Venues, Contains.Item("GH3_Hell"));
            Assert.That(config.Rules.Start.Retries, Is.EqualTo(5));
        }

        [Test]
        public void ANewTourNeedsNoCode()
        {
            _files.Write("tours/new.json", _files.Read("tours/garage-days.json").Replace("garage-days", "new"));
            _files.Write("songs/new.json", _files.Read("songs/garage-days.json"));

            Assert.That(Load().Tours.Select(tour => tour.Id), Contains.Item("new"));
        }

        [Test]
        public void ATourWithAMistakeIsLeftOutAndTheOthersStay()
        {
            _files.Replace("tours/west-coast.json", "\"damage\": 6,", "\"damage\": 6");

            var config = Load();

            Assert.That(config.Tours, Has.Count.EqualTo(28));
            Assert.That(config.Tours.Select(tour => tour.Id), Has.No.Member("west-coast"));
            Assert.That(config.Errors, Has.Count.EqualTo(1));
            AssertError(config, "tours/west-coast.json", "line");
        }

        [TestCase("\"damage\"", "\"damgae\"", "damgae")]
        [TestCase("\"rank\": 3,", "", "rank")]
        [TestCase("\"rank\": 3,", "\"rank\": 99,", "highest rank is 20")]
        [TestCase("\"twists\": 1", "\"twists\": 3", "not enough stops")]
        [TestCase("\"twists\": 1", "\"twists\": 1, \"objectives\": [\"streakmani\"]", "streakmani")]
        [TestCase("\"twists\": 1", "\"twists\": 1, \"twistPool\": []", "not enough")]
        [TestCase("\"twists\": 1", "\"twists\": 1, \"after\": \"nowhere\"", "nowhere")]
        [TestCase("\"twists\": 1", "\"twists\": 1, \"after\": [\"garage-days\", \"nowhere\"]", "nowhere")]
        [TestCase("\"twists\": 1", "\"twists\": 1, \"after\": {}", "after")]
        [TestCase("\"twists\": 1", "\"twists\": 1, \"medalTips\": [10, 5, 20]", "medalTips")]
        [TestCase("\"gigs\": [2, 2]", "\"gigs\": [2, 9]", "0 to 6")]
        [TestCase("\"gigs\": [2, 2]", "\"gigs\": []", "at least one gig")]
        [TestCase("\"id\": \"west-coast\"", "\"id\": \"east-coast\"", "same as the file name")]
        public void AMistakeInATourIsExplained(string from, string to, string message)
        {
            _files.Replace("tours/west-coast.json", from, to);

            var config = Load();

            Assert.That(config.Tours.Select(tour => tour.Id), Has.None.EqualTo("west-coast").And.Some.EqualTo("garage-days"));
            AssertError(config, "tours/west-coast.json", message);
        }

        [Test]
        public void AnUnknownNameIsShownWithItsLine()
        {
            _files.Replace("tours/west-coast.json", "\"damage\"", "\"dammage\"");
            AssertError(Load(), "tours/west-coast.json", "line");
        }

        [Test]
        public void ATourWithoutASongListIsLeftOut()
        {
            File.Delete(Path.Combine(_files.Folder, "songs", "west-coast.json"));

            AssertError(Load(), "tours/west-coast.json", "songs/west-coast.json");
        }

        [Test]
        public void AWrongPerkIsLeftOutAndTheOthersStay()
        {
            _files.Replace("perks.json", "\"streak\": 50", "\"streak\": 0");
            _files.Replace("perks.json", "\"id\": \"roadie\"", "\"id\": \"thick-skin\"");

            var config = Load();

            Assert.That(config.Perks, Has.Count.EqualTo(18));
            Assert.That(config.Tours, Has.Count.EqualTo(29));
            AssertError(config, "perks.json", "\"in-the-zone\"");
            AssertError(config, "perks.json", "used twice");
        }

        [Test]
        public void AnUnknownEffectIsExplained()
        {
            _files.Replace("perks.json", "\"type\": \"revive\"", "\"type\": \"immortal\"");

            var config = Load();

            Assert.That(config.Tours, Is.Empty);
            AssertError(config, "perks.json", "immortal");
        }

        [TestCase("objectives.json", "\"notes\": 50, ", "", "needs \"notes\"")]
        [TestCase("objectives.json", "\"zeroAt\": 5, \"fullAt\": 1", "\"zeroAt\": 1, \"fullAt\": 1", "can't be the same")]
        [TestCase("goals.json", "\"accuracy\": 85,", "", "needs \"accuracy\"")]
        [TestCase("goals.json", "\"target\": 50,", "\"target\": 5,", "higher than the one before")]
        [TestCase("rules.json", "\"hard\": 1, ", "", "Hard is missing")]
        [TestCase("rules.json", "[80, 240,", "[240, 80,", "ranks")]
        [TestCase("rules.json", "\"tipsPerGig\": 7", "\"tipsPerGig\": 9", "medals")]
        [TestCase("rules.json", "\"choices\": 3,\n    \"safe\"", "\"choices\": 0,\n    \"safe\"", "songs.choices")]
        [TestCase("rules.json", "\"levels\": 4", "\"levels\": 0", "stamina")]
        public void OtherMistakesAreExplained(string file, string from, string to, string message)
        {
            _files.Write(file, _files.Read(file).Replace("\r\n", "\n"));
            _files.Replace(file, from, to);

            AssertError(Load(), file, message);
        }

        [Test]
        public void WithoutRulesThereAreNoTours()
        {
            File.Delete(Path.Combine(_files.Folder, "rules.json"));

            var config = Load();

            Assert.That(config.Tours, Is.Empty);
            AssertError(config, "rules.json", "missing");
        }

        [TestCase("rules.json", "\"medals\": [", "\"medals\": [,")]
        [TestCase("perks.json", "[{ \"type\": \"revive\"", "[null, { \"type\": \"revive\"")]
        [TestCase("tours/west-coast.json", "\"stops\": [", "\"stops\": [,")]
        [TestCase("songs/west-coast.json", "[{", "[,{")]
        public void AnEntryWithNothingInItIsExplained(string file, string from, string to)
        {
            _files.Replace(file, from, to);
            AssertError(Load(), file, "nothing");
        }

        [Test]
        public void ATourAfterOneThatIsLeftOutIsLeftOutToo()
        {
            _files.Write("tours/new.json",
                _files.Read("tours/hall-of-fame.json").Replace("world-tour", "hall-of-fame").Replace("\"id\": \"hall-of-fame\"", "\"id\": \"new\""));
            _files.Write("songs/new.json", _files.Read("songs/hall-of-fame.json"));
            int count = Load().Tours.Count;

            _files.Replace("tours/world-tour.json", "\"damage\"", "\"dammage\"");

            var config = Load();
            Assert.That(config.Tours, Has.Count.EqualTo(count - 3));
            AssertError(config, "tours/new.json", "after");
        }

        [TestCase("onlySongChoices", "\"value\": 0")]
        [TestCase("onlySongChoices", "\"minStars\": 1")]
        [TestCase("songSpeed", "\"value\": -1")]
        public void AnEffectThatWouldStopTheRunIsExplained(string effect, string value)
        {
            _files.Replace("twists.json", "[\n  {", "[\n  { \"id\": \"bad\", \"name\": \"Bad\", \"text\": \"Bad\", \"tips\": 2, " +
                $"\"effects\": [{{ \"type\": \"{effect}\", {value} }}] }},\n  {{");
            AssertError(Load(), "twists.json", effect);
        }

        [Test]
        public void AnEmptyFileAndAMissingFolderAreExplained()
        {
            _files.Write("twists.json", "");
            AssertError(Load(), "twists.json", "empty");
            AssertError(TourConfig.Load(Path.Combine(_files.Folder, "nothing")), "Data/tours", "missing");
        }
    }
}
