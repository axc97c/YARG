using System.Linq;
using NUnit.Framework;
using YARG.Achievements;
using YARG.Core;

namespace YARG.Tests.EditMode.Achievements
{
    public class AchievementConfigTests
    {
        private static AchievementConfig Parse(string achievements, string groups = "{ \"name\": \"Skill\" }") =>
            AchievementConfig.Parse($"{{ \"format\": 1, \"groups\": [{groups}], \"achievements\": [{achievements}] }}");

        private static AchievementConfig ParseOne(string fields) => Parse(
            $"{{ \"id\": \"a\", \"name\": \"A\", \"group\": \"Skill\", \"level\": \"Early\", \"text\": \"Do it\", {fields} }}");

        [Test]
        public void ReadsAnAchievement()
        {
            var config = Parse(@"{
                ""id"": ""big-four"", ""name"": ""The Big Four"", ""group"": ""Skill"", ""level"": ""Tough"", ""icon"": ""big-four.png"",
                ""text"": ""4 stars on a song by each"", ""count"": ""artists"",
                ""artists"": [""Metallica"", ""Megadeth"", ""Slayer"", ""Anthrax""], ""stars"": 4,
                ""steps"": [ { ""target"": 4 }, { ""target"": 4, ""difficulty"": ""hard"", ""text"": ""On Hard"" } ] }");

            Assert.That(config.Errors, Is.Empty);
            var achievement = config.Achievements.Single();
            Assert.That(achievement.Name, Is.EqualTo("The Big Four"));
            Assert.That(achievement.Group.Name, Is.EqualTo("Skill"));
            Assert.That(achievement.Level, Is.EqualTo(AchievementLevel.Tough));
            Assert.That(achievement.Steps[0].Text, Is.EqualTo("4 stars on a song by each"));
            Assert.That(achievement.Steps[0].Rule.Difficulty, Is.Null);
            Assert.That(achievement.Steps[1].Text, Is.EqualTo("On Hard"));
            Assert.That(achievement.Steps[1].Rule.Difficulty, Is.EqualTo(Difficulty.Hard));
            Assert.That(achievement.Steps[1].Rule.Stars, Is.EqualTo(4));
            Assert.That(achievement.Steps[1].Rule.Artists, Has.Count.EqualTo(4));
        }

        [Test]
        public void AStepCanReplaceOrRemoveWhatIsShared()
        {
            var steps = ParseOne(@"""count"": ""songs"", ""target"": 1, ""minutes"": 8, ""stars"": 4,
                ""steps"": [ {}, { ""minutes"": 10 }, { ""minutes"": 20, ""stars"": null } ]").Achievements.Single().Steps;

            Assert.That(steps.Select(step => step.Rule.Minutes), Is.EqualTo(new[] { 8, 10, 20 }));
            Assert.That(steps.Select(step => step.Rule.Stars), Is.EqualTo(new int?[] { 4, 4, null }));
        }

        [Test]
        public void WithoutStepsThereIsOne()
        {
            Assert.That(ParseOne(@"""count"": ""plays"", ""target"": 1").Achievements.Single().Steps, Has.Count.EqualTo(1));
        }

        [TestCase(@"""count"": ""plays"", ""target"": 1, ""starz"": 4", "\"starz\" is not a known field")]
        [TestCase(@"""count"": ""plays"", ""steps"": [{ ""target"": 1, ""starz"": 4 }]", "\"starz\" is not a known field")]
        [TestCase(@"""count"": ""plays"", ""target"": ""many""", "\"target\" has a value that doesn't fit")]
        [TestCase(@"""count"": ""shoes"", ""target"": 1", "\"count\" has a value that doesn't fit")]
        [TestCase(@"""target"": 1", "\"count\" is missing")]
        [TestCase(@"""count"": ""plays""", "\"target\" should be a number above 0")]
        [TestCase(@"""count"": ""plays"", ""target"": 0", "\"target\" should be a number above 0")]
        [TestCase(@"""count"": ""careerSongs"", ""target"": 5", "has no target")]
        [TestCase(@"""count"": ""best"", ""target"": 5", "needs a \"stat\"")]
        [TestCase(@"""count"": ""best"", ""stat"": ""height"", ""target"": 5", "\"height\" is not a known stat")]
        [TestCase(@"""count"": ""plays"", ""target"": 1, ""min"": { ""height"": 2 }", "\"height\" is not a known stat")]
        [TestCase(@"""count"": ""plays"", ""target"": 1, ""instruments"": [""flute""]", "\"flute\" is not a known instrument")]
        [TestCase(@"""count"": ""plays"", ""target"": 1, ""difficulty"": ""Brutal""", "\"difficulty\" has a value that doesn't fit")]
        [TestCase(@"""count"": ""artists"", ""target"": 3, ""artists"": [""Queen"", ""Rush""]", "The target is 3, but there are only 2")]
        [TestCase(@"""count"": ""artists"", ""target"": 1, ""artists"": []", "A list is empty")]
        [TestCase(@"""count"": ""events"", ""target"": 1", "needs an \"event\"")]
        [TestCase(@"""count"": ""careers"", ""target"": 1, ""within"": ""song""", "\"within\" can't be \"song\"")]
        [TestCase(@"""count"": ""plays"", ""target"": 1, ""within"": ""week""", "\"within\" can't be \"week\"")]
        [TestCase(@"""count"": ""plays"", ""steps"": []", "at least one step")]
        [TestCase(@"""count"": ""plays"", ""steps"": [3]", "Each step should be")]
        public void ExplainsAMistake(string fields, string expected)
        {
            var config = ParseOne(fields);

            Assert.That(config.Achievements, Is.Empty);
            Assert.That(config.Errors.Single(), Does.StartWith("a (line 1): ").And.Contain(expected));
        }

        [Test]
        public void AMistakeOnlyLosesThatAchievement()
        {
            const string GOOD = @"""name"": ""A"", ""group"": ""Skill"", ""level"": ""Early"", ""text"": ""Do it"", ""count"": ""plays"", ""target"": 1 }";
            var config = Parse($"{{ \"id\": \"one\", {GOOD}, {{ \"id\": \"two\", \"name\": \"B\" }}, {{ \"id\": \"three\", {GOOD}, " +
                $"{{ \"id\": \"one\", {GOOD}, 5, null");

            Assert.That(config.Achievements.Select(achievement => achievement.Id), Is.EqualTo(new[] { "one", "three" }));
            Assert.That(config.Errors, Has.Count.EqualTo(4));
        }

        [Test]
        public void NamesAnUnknownGroup()
        {
            var config = Parse(@"{ ""id"": ""a"", ""name"": ""A"", ""group"": ""Skil"", ""level"": ""Early"", ""text"": ""x"",
                ""count"": ""plays"", ""target"": 1 }");
            Assert.That(config.Errors.Single(), Does.Contain("\"Skil\" is not in the list of groups"));
        }

        [Test]
        public void SecretsNeedAHint()
        {
            var config = Parse(@"{ ""id"": ""a"", ""name"": ""A"", ""group"": ""Secrets"", ""level"": ""Early"", ""text"": ""x"",
                ""count"": ""plays"", ""target"": 1 }", @"{ ""name"": ""Secrets"", ""secret"": true }");
            Assert.That(config.Errors.Single(), Does.Contain("\"hint\" is missing"));
        }

        [TestCase("")]
        [TestCase("{")]
        [TestCase("[]")]
        [TestCase("null")]
        [TestCase("hello")]
        [TestCase("{}")]
        [TestCase("{ \"format\": \"one\" }")]
        [TestCase("{ \"format\": 1 }")]
        [TestCase("{ \"format\": 1, \"groups\": 3, \"achievements\": {} }")]
        [TestCase("{ \"format\": 1, \"format\": 1, \"groups\": [], \"achievements\": [] }")]
        [TestCase("{ \"format\": 1, \"groups\": [], \"achievements\": [] } }")]
        [TestCase("{ \"format\": 2, \"groups\": [], \"achievements\": [] }")]
        [TestCase("{ \"format\": 1, \"groups\": [], \"achievements\": [], \"extra\": 1 }")]
        [TestCase("{ \"format\": 1, \"groups\": [null], \"achievements\": [] }")]
        public void ABrokenFileGivesAMessage(string json)
        {
            var config = AchievementConfig.Parse(json);
            Assert.That(config.Achievements, Is.Empty);
            Assert.That(config.Errors, Is.Not.Empty);
            Assert.That(config.Errors, Has.All.Not.Empty);
        }

        [Test]
        public void ABrokenFileSaysWhere()
        {
            var config = AchievementConfig.Parse("{\n  \"format\": 1,\n  \"groups\": [ { \"name\": \"Skill\" \n  \"achievements\": []\n}");
            Assert.That(config.Errors.Single(), Does.Contain("line 4"));
        }
    }
}
