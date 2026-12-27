using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace YARG.Tests.EditMode
{
    /// <summary>The game puts its own crowd in converted venues, where the venue's flat one stands.</summary>
    public class LiveCrowdTests
    {
        private const string VENUE = "RB2_Club_Band.yarground";

        private static readonly Type _liveCrowd = ProductionObjects.Find("YARG.Venue.LiveCrowd");

        private GameObject   _venue;
        private MeshRenderer _flatCrowd;
        private Component    _crowd;

        [SetUp]
        public void SetUp() => _venue = new GameObject("Venue");

        [TearDown]
        public void TearDown()
        {
            if (_crowd != null) ProductionObjects.Call(_crowd, "Release");
            _crowd = null;
            Object.DestroyImmediate(_flatCrowd.sharedMaterial);
            Object.DestroyImmediate(_flatCrowd.GetComponent<MeshFilter>().sharedMesh);
            Object.DestroyImmediate(_venue);
        }

        [TestCase("Standard")]
        [TestCase("Full")]
        public void EverybodyInTheFlatCrowdIsReplaced(string detail)
        {
            AddFlatCrowd(new Vector3(0f, 1.25f, 5f), new Vector3(2f, 1.25f, 6f), new Vector3(-3f, 4.25f, 9f));

            AddCrowd(VENUE, detail);

            Assert.That(_flatCrowd.enabled, Is.False);
            Assert.That(Feet().Select(f => f.y), Is.EqualTo(new[] { 0.15f, 0.15f, 3.15f }).Within(0.001f));
        }

        [TestCase(VENUE, "Simple")]
        [TestCase("LRB_Club_Band.yarground", "Full")]
        public void TheFlatCrowdStaysInSimpleModeAndInLegoVenues(string venue, string detail)
        {
            AddFlatCrowd(new Vector3(0f, 1.25f, 5f));

            AddCrowd(venue, detail);

            Assert.That(_crowd, Is.Null);
            Assert.That(_flatCrowd.enabled, Is.True);
        }

        [Test]
        public void PeopleInTheSameSpotMoveApartButNotFar()
        {
            var middles = Enumerable.Range(0, 40).Select(i => new Vector3(i / 2 * 0.3f, 1.25f, 5f)).ToArray();
            AddFlatCrowd(middles);

            AddCrowd(VENUE, "Full");

            var feet = Feet();
            for (int i = 0; i < feet.Length; i++)
            {
                Assert.That(Vector2.Distance(Flat(feet[i]), Flat(middles[i])), Is.LessThan(0.251f));
                float nearest = feet.Where((_, other) => other != i).Min(other => Vector2.Distance(Flat(other), Flat(feet[i])));
                Assert.That(nearest, Is.GreaterThan(0.15f));
            }
        }

        [Test]
        public void NeighboursAreDifferentPeople()
        {
            AddFlatCrowd(Enumerable.Range(0, 100).Select(i => new Vector3(i % 10, 1.25f, 5f + i / 10)).ToArray());

            AddCrowd(VENUE, "Full");

            var people = ((Array) ProductionObjects.GetMember(_crowd, "_movers")).Cast<object>().Select(m => ProductionObjects.GetMember(m, "Person")).ToArray();
            var dancers = Places().Select(p => people[(int) ProductionObjects.GetMember(p, "Dancer")]).ToArray();
            for (int i = 0; i < 90; i++)
            {
                Assert.That(dancers[i], Is.Not.SameAs(dancers[i + 10]));
                if (i % 10 < 9) Assert.That(dancers[i], Is.Not.SameAs(dancers[i + 1]));
            }
        }

        [Test]
        public void VenuesGetTheGamesOwnShadersAndKeepTheirDrawingOrder()
        {
            AddFlatCrowd(new Vector3(0f, 1.25f, 5f));
            _flatCrowd.sharedMaterial.renderQueue = 3150;

            ProductionObjects.Call(ProductionObjects.Find("YARG.Helpers.BackgroundHelper"), "UseOwnShaders", _venue);

            Assert.That(_flatCrowd.sharedMaterial.shader, Is.EqualTo(Shader.Find("YARG/Venue/NeversoftVenue")));
            Assert.That(_flatCrowd.sharedMaterial.renderQueue, Is.EqualTo(3150));
        }

        private static Vector2 Flat(Vector3 v) => new(v.x, v.z);

        private object[] Places() => ((Array) ProductionObjects.GetMember(_crowd, "_places")).Cast<object>().ToArray();

        private Vector3[] Feet() => Places().Select(p => (Vector3) ProductionObjects.GetMember(p, "Feet")).ToArray();

        private void AddCrowd(string venue, string detail) => _crowd = (Component) ProductionObjects.Call(_liveCrowd, "AddTo", _venue, venue,
            Enum.Parse(ProductionObjects.Find("YARG.Venue.CrowdDetail"), detail));

        /// <summary>Cards of 2.5 metres, as the converters make them.</summary>
        private void AddFlatCrowd(params Vector3[] middles)
        {
            var corners = new[] { new Vector3(0.6f, 1.25f), new Vector3(0.6f, -1.25f), new Vector3(-0.6f, -1.25f), new Vector3(-0.6f, 1.25f) };
            var mesh = new Mesh();
            mesh.SetVertices(middles.SelectMany(m => corners.Select(c => m + c)).ToArray());
            mesh.SetNormals(middles.SelectMany(m => Enumerable.Repeat(m, 4)).ToArray());
            mesh.SetColors(middles.SelectMany(_ => Enumerable.Repeat(Color.gray, 4)).ToArray());
            mesh.SetIndices(Enumerable.Range(0, middles.Length * 4).ToArray(), MeshTopology.Quads, 0);

            var go = new GameObject("Sprite Crowd", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(_venue.transform);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            _flatCrowd = go.GetComponent<MeshRenderer>();
            _flatCrowd.sharedMaterial = new Material(Shader.Find("YARG/Venue/NeversoftVenue"));
            _flatCrowd.sharedMaterial.SetFloat("_Billboard", 2f);
        }
    }
}
