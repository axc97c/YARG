using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using YARG.Core.Song;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Covers who gets to play in a venue. The code lives in Assembly-CSharp, which test assemblies cannot reference, so
    /// it is reached by reflection.
    /// </summary>
    public class BandChoiceTests
    {
        private const string METALLICA_VENUE = "GHM_Forum_Band.yarground";
        private const string OTHER_VENUE = "GH3_1_Party_PC_Band.yarground";
        private const string LEGO_VENUE = "LRB_Castle_Band.yarground";

        private static readonly Type Metadata = Production("YARG.Venue.Characters.CharacterPackageMetadata");
        private static readonly Type Core = Production("YARG.Helpers.ContentMetadataCore");
        private static readonly Type Role = Production("YARG.Venue.Characters.VenueCharacter+CharacterType");
        private static readonly Type Info = Production("YARG.Settings.CustomCharacterInfo");
        private static readonly Type Source = Production("YARG.Settings.CustomCharacterSource");

        private IDictionary _installed;

        [SetUp]
        public void SetUp()
        {
            _installed = (IDictionary) Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(Info, Metadata));
            Install("James", VocalGender.Male, "GHM", "Vocals", "Guitar");
            Install("Kirk", VocalGender.Male, "GHM", "Guitar");
            Install("Judy", VocalGender.Female, null, "Vocals", "Guitar");
        }

        [Test]
        public void BandMemberComesBeforePickAndRandomInItsOwnVenue()
        {
            Assert.AreEqual(new[] { "Kirk", "Mine", "Judy" }, Rank("Guitar", "Mine", METALLICA_VENUE));
        }

        [Test]
        public void PickComesBeforeBandMemberWhenItOverridesTheBand()
        {
            Assert.AreEqual(new[] { "Mine", "Kirk", "Judy" },
                Rank("Guitar", "Mine", METALLICA_VENUE, pickOverridesBand: true));
        }

        [Test]
        public void PickComesFirstOutsideBandVenues()
        {
            Assert.AreEqual("Mine", Rank("Guitar", "Mine", OTHER_VENUE)[0]);
            Assert.AreEqual("Mine", Rank("Guitar", "Mine", METALLICA_VENUE, useVenuesBand: false)[0]);
        }

        [Test]
        public void SongsSingerComesFirstExceptWhereTheBandHasItsOwn()
        {
            Assert.AreEqual("Hint", Rank("Vocals", "Mine", OTHER_VENUE, hint: "Hint")[0]);
            Assert.AreEqual(new[] { "James", "Mine", "Hint", "Judy" },
                Rank("Vocals", "Mine", METALLICA_VENUE, hint: "Hint"));
            Assert.AreEqual(new[] { "Mine", "James", "Hint", "Judy" },
                Rank("Vocals", "Mine", METALLICA_VENUE, pickOverridesBand: true, hint: "Hint"));
            Assert.IsFalse(Rank("Guitar", null, METALLICA_VENUE, hint: "Hint").Contains("Hint"));
        }

        [Test]
        public void NothingIsRandomWhenTurnedOff()
        {
            Assert.AreEqual(new[] { "Kirk" }, Rank("Guitar", null, METALLICA_VENUE, addRandom: false));
            Assert.IsEmpty(Rank("Guitar", null, OTHER_VENUE, addRandom: false));
        }

        [Test]
        public void RandomNeverDoublesACharacter()
        {
            Assert.AreEqual(new[] { "Kirk" }, Rank("Guitar", null, OTHER_VENUE, taken: new[] { "James", "Judy" }));
            Assert.IsEmpty(Rank("Guitar", null, OTHER_VENUE, taken: new[] { "James", "Judy", "Kirk" }));
        }

        [Test]
        public void RandomNeverDoublesAPersonInAnotherOutfit()
        {
            _installed.Clear();
            Install("Judy (tartan)", VocalGender.Female, null, "Guitar");
            Assert.IsEmpty(Rank("Guitar", null, OTHER_VENUE, taken: new[] { "Judy" }));
            Assert.AreEqual(new[] { "Judy (tartan)" }, Rank("Guitar", null, OTHER_VENUE, taken: new[] { "Jud" }));
        }

        [Test]
        public void OutfitOfAVenueOnlyPlaysThere()
        {
            Install("James (snow)", VocalGender.Male, "GHM_IceCave", "Vocals");
            Assert.AreEqual("Kirk", Rank("Guitar", null, "GHM_IceCave_Band.yarground")[0]);
            for (int i = 0; i < 20; i++)
            {
                Assert.AreEqual("James", Rank("Vocals", null, METALLICA_VENUE)[0]);
            }
        }

        [Test]
        public void RandomSuitsTheRole()
        {
            Assert.IsEmpty(Rank("Drums", null, OTHER_VENUE));

            Install("Anyone", VocalGender.Unspecified, null);
            Assert.AreEqual(new[] { "Anyone" }, Rank("Drums", null, OTHER_VENUE));
        }

        [Test]
        public void RandomSingerMatchesTheSongsGender()
        {
            Assert.AreEqual(new[] { "Judy" }, Rank("Vocals", null, OTHER_VENUE, gender: VocalGender.Female));
            Assert.AreEqual(new[] { "James" }, Rank("Vocals", null, OTHER_VENUE, gender: VocalGender.Male));
            Assert.IsEmpty(Rank("Vocals", null, OTHER_VENUE, gender: VocalGender.Other));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RandomIsLegoInLegoVenues(bool useVenuesBand)
        {
            Install("Brick", VocalGender.Male, null, "Guitar");
            InstallLego("Mini", VocalGender.Male, "Guitar");
            for (int i = 0; i < 20; i++)
            {
                Assert.AreEqual(new[] { "Mini" }, Rank("Guitar", null, LEGO_VENUE, useVenuesBand: useVenuesBand));
            }
        }

        [Test]
        public void RandomIsNormalInLegoVenuesWhenNoLegoCharacterSuits()
        {
            InstallLego("Mini", VocalGender.Male, "Guitar");
            Assert.AreEqual(new[] { "Judy" },
                Rank("Vocals", null, LEGO_VENUE, gender: VocalGender.Female));
            Assert.AreEqual(new[] { "Judy" },
                Rank("Guitar", null, LEGO_VENUE, taken: new[] { "Mini", "James", "Kirk" }));
        }

        [Test]
        public void RandomIsNeverLegoInOtherVenues()
        {
            _installed.Clear();
            InstallLego("Mini", VocalGender.Male, "Guitar");
            Assert.IsEmpty(Rank("Guitar", null, OTHER_VENUE));
            Assert.IsEmpty(Rank("Guitar", null, null));
        }

        [Test]
        public void RandomComesFromTheSetsGames()
        {
            Install("Pandora", "Guitar Hero 2", VocalGender.Female, null, new[] { "Guitar" });
            Install("Clive", "Guitar Hero 1", VocalGender.Male, null, new[] { "Guitar" });
            for (int i = 0; i < 20; i++)
            {
                Assert.AreEqual(new[] { "Pandora" }, Rank("Guitar", null, OTHER_VENUE, games: new[] { "Guitar Hero 2" }));
                CollectionAssert.Contains(new[] { "Pandora", "Clive" },
                    Rank("Guitar", null, OTHER_VENUE, games: new[] { "Guitar Hero 1", "Guitar Hero 2" }).Single());
            }
        }

        [Test]
        public void RandomIsNormalWhenNobodyFromTheSetsGamesSuits()
        {
            Install("Pandora", "Guitar Hero 2", VocalGender.Female, null, new[] { "Guitar", "Vocals" });
            var games = new[] { "Guitar Hero 2" };
            Assert.AreEqual(new[] { "James" }, Rank("Vocals", null, OTHER_VENUE, gender: VocalGender.Male, games: games));
            Assert.AreEqual(new[] { "Kirk" },
                Rank("Guitar", null, OTHER_VENUE, taken: new[] { "Pandora", "James", "Judy" }, games: games));
        }

        [Test]
        public void PickBandAndLegoVenueComeBeforeTheSetsGames()
        {
            Install("Pandora", "Guitar Hero 2", VocalGender.Female, null, new[] { "Guitar" });
            InstallLego("Mini", VocalGender.Male, "Guitar");
            var games = new[] { "Guitar Hero 2" };
            Assert.AreEqual(new[] { "Kirk", "Mine", "Pandora" }, Rank("Guitar", "Mine", METALLICA_VENUE, games: games));
            Assert.AreEqual(new[] { "Mini" }, Rank("Guitar", null, LEGO_VENUE, games: games));
        }

        [Test]
        public void RandomIsNeverLegoInOtherVenuesOfTheRockBandSets()
        {
            _installed.Clear();
            Install("Dee", "Rock Band 1", VocalGender.Male, null, new[] { "Guitar" });
            InstallLego("Mini", VocalGender.Male, "Guitar");
            var games = new[] { "Rock Band 1", "Lego Rock Band" };
            for (int i = 0; i < 20; i++)
            {
                Assert.AreEqual(new[] { "Dee" }, Rank("Guitar", null, OTHER_VENUE, games: games));
            }
        }

        [Test]
        public void PickedLegoCharacterPlaysAnywhere()
        {
            InstallLego("Mini", VocalGender.Male, "Guitar");
            Assert.AreEqual("Mini", Rank("Guitar", "Mini", OTHER_VENUE)[0]);
            Assert.AreEqual("Mini", Rank("Guitar", "Mini", LEGO_VENUE)[0]);
        }

        [Test]
        public void SongsBandComesBeforeItsSingerThePickAndTheVenuesBand()
        {
            Install("Kurt", VocalGender.Male, null, "Vocals", "Guitar");
            var band = new[] { "Kurt" };
            Assert.AreEqual(new[] { "Kurt", "Mine", "Hint", "Judy" },
                Rank("Vocals", "Mine", OTHER_VENUE, gender: VocalGender.Female, hint: "Hint", songsBand: band));
            Assert.AreEqual(new[] { "Kurt", "James", "Mine", "Hint", "Judy" },
                Rank("Vocals", "Mine", METALLICA_VENUE, hint: "Hint", songsBand: band));
            Assert.AreEqual(new[] { "Mine", "Kurt", "Hint" },
                Rank("Vocals", "Mine", OTHER_VENUE, pickOverridesBand: true, addRandom: false, hint: "Hint", songsBand: band));
        }

        [Test]
        public void SongsBandTakesOnlyTheFirstRoleOfEachAndTheRestIsRandom()
        {
            Install("Kurt", VocalGender.Male, null, "Vocals", "Guitar");
            Install("Dave", VocalGender.Male, null, "Drums");
            Install("Other", VocalGender.Male, null, "Drums", "Bass");
            var band = new[] { "Kurt", "Dave", "Missing" };
            for (int i = 0; i < 20; i++)
            {
                Assert.AreEqual("Dave", Rank("Drums", null, OTHER_VENUE, songsBand: band)[0]);
                Assert.AreEqual(new[] { "Other" }, Rank("Bass", null, OTHER_VENUE, songsBand: band));
                CollectionAssert.DoesNotContain(Rank("Guitar", null, OTHER_VENUE, songsBand: band), "Kurt");
            }
        }

        [Test]
        public void SongsBandStaysAwayWhenBandsAreTurnedOff()
        {
            Install("Dave", VocalGender.Male, null, "Drums");
            Assert.IsEmpty(Rank("Drums", null, OTHER_VENUE, addRandom: false, useVenuesBand: false, songsBand: new[] { "Dave" }));
        }

        [Test]
        public void NothingChangesWithoutInstalledCharacters()
        {
            _installed.Clear();
            Assert.IsEmpty(Rank("Vocals", null, METALLICA_VENUE));
            Assert.AreEqual(new[] { "Mine" }, Rank("Vocals", "Mine", METALLICA_VENUE));
        }

        private void Install(string name, VocalGender gender, string band, params string[] roles) =>
            Install(name, "", gender, band, roles);

        private void InstallLego(string name, VocalGender gender, params string[] roles) =>
            Install(name, "Lego Rock Band", gender, null, roles);

        private void Install(string name, string game, VocalGender gender, string band, string[] roles)
        {
            var parsed = Array.CreateInstance(Role, roles.Length);
            for (int i = 0; i < roles.Length; i++)
            {
                parsed.SetValue(Enum.Parse(Role, roles[i]), i);
            }

            _installed.Add(Character(name), Activator.CreateInstance(Metadata,
                Activator.CreateInstance(Core, name, "", game), null, gender, false, band, parsed, null));
        }

        private static object Character(string name)
        {
            var info = Activator.CreateInstance(Info);
            Info.GetField("Source").SetValue(info, Enum.Parse(Source, "File"));
            Info.GetField("Identifier").SetValue(info, name);
            return info;
        }

        private string[] Rank(string role, string pick, string venue, string[] taken = null,
            VocalGender gender = VocalGender.Unspecified, bool pickOverridesBand = false, bool addRandom = true,
            string hint = null, bool useVenuesBand = true, string[] games = null, string[] songsBand = null)
        {
            var choices = (IEnumerable) Production("YARG.Gameplay.BackgroundManager").GetMethod("RankCharacters")
                .Invoke(null, new[]
                {
                    Enum.Parse(Role, role), pick == null ? null : Character(pick), _installed,
                    new HashSet<string>(taken ?? Array.Empty<string>()), venue, hint, gender,
                    pickOverridesBand, addRandom, useVenuesBand, games ?? Array.Empty<string>(),
                    songsBand ?? Array.Empty<string>(),
                });
            return choices.Cast<object>().Select(choice => (string) Info.GetField("Identifier").GetValue(choice)).ToArray();
        }

        private static Type Production(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name)).First(type => type != null);
    }
}
