using System;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace YARG.Tests.EditMode
{
    /// <summary>Converted venues have baked light and fixed band lights, which have to follow the song's cues too.</summary>
    public class VenueLightingTests
    {
        private GameObject _venue;
        private Component  _manager;
        private Light      _bandLight;
        private Light      _otherLight;
        private Material   _surface;
        private Material   _sign;

        private TemporarySettings _settings;

        [SetUp]
        public void SetUp()
        {
            _settings = new TemporarySettings();
            _venue = new GameObject("Venue");
            _venue.AddComponent(ProductionObjects.Find("YARG.Venue.BundleBackgroundManager"));
            _surface = AddSurface("Wall", 1f);
            _sign = AddSurface("Sign", 0f);
            _bandLight = AddLight("Band Light");
            _otherLight = AddLight("Lamp");

            var type = ProductionObjects.Find("YARG.Venue.LightManager");
            var go = new GameObject("Light Manager");
            go.transform.SetParent(_venue.transform);
            _manager = go.AddComponent(type);
            var locations = Enum.GetValues(ProductionObjects.Find("YARG.Venue.VenueLightLocation"));
            ProductionObjects.SetMember(_manager, "_lightStates",
                Array.CreateInstance(type.GetNestedType("LightState"), locations.Length));
            foreach (string gradient in new[] { "_warmGradient", "_coolGradient", "_dissonantGradient", "_harmoniousGradient" })
            {
                ProductionObjects.SetMember(_manager, gradient, new Gradient());
            }
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_venue);
            Object.DestroyImmediate(_surface);
            Object.DestroyImmediate(_sign);
            Shader.SetGlobalFloat("_VenueHaze", 0f);
            _settings.Dispose();
        }

        [TestCase("BigRockEnding", 1f, 1f)]
        [TestCase("Chorus", 0.49f, 0.7f)]
        [TestCase("WarmAutomatic", 0.25f, 0.5f)]
        [TestCase("Verse", 0.16f, 0.4f)]
        [TestCase("BlackoutFast", 0.05f, 0f)]
        [TestCase("BlackoutSlow", 0.05f, 0f)]
        [TestCase("BlackoutSpotlight", 0.05f, 0f)]
        [TestCase("Silhouettes", 0.05f, 0f)]
        public void BakedAndBandLightFollowTheCue(string cue, float baked, float band)
        {
            ProductionObjects.Call(_manager, "FindFixedLights");
            Play(cue);

            Assert.That(_surface.GetFloat("_BakedScale"), Is.EqualTo(3f * baked).Within(0.02f));
            Assert.That(_bandLight.intensity, Is.EqualTo(10f * band).Within(0.05f));
        }

        [Test]
        public void SignsAndOtherLightsStayOnInABlackout()
        {
            ProductionObjects.Call(_manager, "FindFixedLights");
            Play("BlackoutFast");

            Assert.That(_sign.GetFloat("_BakedScale"), Is.EqualTo(3f));
            Assert.That(_otherLight.intensity, Is.EqualTo(10f));
        }

        [Test]
        public void BakedLightDoesNotFlashWithStrobes()
        {
            ProductionObjects.Call(_manager, "FindFixedLights");
            Play("StrobeFast");
            float before = _surface.GetFloat("_BakedScale");
            ProductionObjects.SetMember(_manager, "<AnimationFrame>k__BackingField", 1);
            Play("StrobeFast");

            Assert.That(_surface.GetFloat("_BakedScale"), Is.EqualTo(before).Within(0.02f));
        }

        [TestCase("BigRockEnding", 1f)]
        [TestCase("Verse", 0.16f)]
        [TestCase("BlackoutFast", 0.05f)]
        public void TheCrowdGetsAsMuchBakedLightAsTheVenue(string cue, float level)
        {
            ProductionObjects.Call(_manager, "FindFixedLights");
            Play(cue);

            var light = ProductionObjects.GetMember(_manager, "StageLight");
            Assert.That((float) ProductionObjects.GetMember(light, "Level"), Is.EqualTo(level).Within(0.02f));
        }

        [Test]
        public void CueLightsAreDimmerInAVerse()
        {
            ProductionObjects.Call(_manager, "FindFixedLights");
            Play("Verse");

            Assert.That(CueLightIntensity(), Is.EqualTo(0.4f).Within(0.01f));
        }

        [Test]
        public void VenuesWithoutBakedLightKeepTheirOwnLevels()
        {
            _surface.SetFloat("_Lit", 0f);
            ProductionObjects.Call(_manager, "FindFixedLights");
            Play("Verse");

            Assert.That(CueLightIntensity(), Is.EqualTo(1f).Within(0.01f));
            Assert.That(_bandLight.intensity, Is.EqualTo(10f));
        }

        [Test]
        public void MaterialsGetTheirBrightnessBackAfterTheSong()
        {
            ProductionObjects.Call(_manager, "FindFixedLights");
            Play("BlackoutFast");
            ProductionObjects.Call(_manager, "RestoreBakedLight");

            Assert.That(_surface.GetFloat("_BakedScale"), Is.EqualTo(3f));
        }

        [TestCase(0, false, false, false)]
        [TestCase(1, true, false, false)]
        [TestCase(2, true, true, false)]
        [TestCase(8, true, true, true)]
        public void TheMostImportantLightsCastShadows(int most, bool side, bool overhead, bool low)
        {
            AddCueLight(_otherLight, "Left");
            var overheadLamp = AddLight("Band Light");
            overheadLamp.transform.rotation = Quaternion.Euler(80f, 0f, 0f);
            _bandLight.transform.rotation = Quaternion.Euler(30f, 0f, 0f);
            ProductionObjects.SetSetting(_settings.Current, "VenueShadows", most);
            ProductionObjects.Call(_manager, "FindFixedLights");

            Assert.That(_otherLight.shadows != LightShadows.None, Is.EqualTo(side));
            Assert.That(overheadLamp.shadows != LightShadows.None, Is.EqualTo(overhead));
            Assert.That(_bandLight.shadows != LightShadows.None, Is.EqualTo(low));
        }

        [TestCase(0, LightShadows.None)]
        [TestCase(1, LightShadows.Soft)]
        public void SpotlightsCastShadowsUnlessTheyAreOff(int most, LightShadows shadows)
        {
            ProductionObjects.SetMember(AddCueLight(_otherLight, "Front"), "<IsSpotlight>k__BackingField", true);
            ProductionObjects.SetSetting(_settings.Current, "VenueShadows", most);
            ProductionObjects.Call(_manager, "FindFixedLights");

            Assert.That(_otherLight.shadows, Is.EqualTo(shadows));
        }

        [Test]
        public void ShadowSettingsApplyDuringASong()
        {
            ProductionObjects.Call(_manager, "FindFixedLights");
            Assert.That(_bandLight.shadows, Is.EqualTo(LightShadows.Soft));

            ProductionObjects.SetSetting(_settings.Current, "VenueSoftShadows", false);
            Play("Verse");
            Assert.That(_bandLight.shadows, Is.EqualTo(LightShadows.Hard));

            ProductionObjects.SetSetting(_settings.Current, "VenueShadows", 0);
            Play("Verse");
            Assert.That(_bandLight.shadows, Is.EqualTo(LightShadows.None));
        }

        [Test]
        public void VenuesWithoutBakedLightKeepTheirOwnShadows()
        {
            _surface.SetFloat("_Lit", 0f);
            AddCueLight(_otherLight, "Left");
            ProductionObjects.Call(_manager, "FindFixedLights");
            Play("Verse");

            Assert.That(_otherLight.shadows, Is.EqualTo(LightShadows.None));
            Assert.That(_bandLight.shadows, Is.EqualTo(LightShadows.None));
        }

        [TestCase("Full", false, 1f)]
        [TestCase("Light", false, 0.5f)]
        [TestCase("Off", false, 0f)]
        [TestCase("Full", true, 0f)]
        public void HazeReplacesTheOldFog(string mode, bool lowQuality, float level)
        {
            var oldFog = AddOldFog();
            SetHaze(mode, lowQuality);
            ProductionObjects.Call(_manager, "FindFixedLights");
            ProductionObjects.Call(_manager, "CreateHaze");
            ProductionObjects.Call(_manager, "UpdateHaze", 0.02f);

            Assert.That(Shader.GetGlobalFloat("_VenueHaze"), Is.EqualTo(level));
            Assert.That(Haze().enabled, Is.EqualTo(level > 0f));
            Assert.That(oldFog.enabled, Is.EqualTo(level == 0f));
        }

        [Test]
        public void HazeSettingAppliesDuringASong()
        {
            var oldFog = AddOldFog();
            ProductionObjects.Call(_manager, "FindFixedLights");
            ProductionObjects.Call(_manager, "CreateHaze");
            ProductionObjects.Call(_manager, "UpdateHaze", 0.02f);
            SetHaze("Off", false);
            ProductionObjects.Call(_manager, "UpdateHaze", 0.02f);

            Assert.That(Haze().enabled, Is.False);
            Assert.That(oldFog.enabled, Is.True);
        }

        [Test]
        public void LowFogFollowsTheFogMachine()
        {
            var stage = _venue.AddComponent(ProductionObjects.Find("YARG.Venue.Stage.StageManager"));
            ProductionObjects.Call(_manager, "FindFixedLights");
            ProductionObjects.Call(_manager, "CreateFlames");
            ProductionObjects.Call(_manager, "CreateHaze");

            ProductionObjects.Call(stage, "StartFog");
            ProductionObjects.Call(_manager, "UpdateHaze", 10f);
            Assert.That(Haze().sharedMaterial.GetFloat("_StageFog"), Is.EqualTo(1f));

            ProductionObjects.Call(stage, "StopFog");
            ProductionObjects.Call(_manager, "UpdateHaze", 10f);
            Assert.That(Haze().sharedMaterial.GetFloat("_StageFog"), Is.EqualTo(0f));
        }

        [Test]
        public void VenuesWithoutBakedLightGetNoHaze()
        {
            _surface.SetFloat("_Lit", 0f);
            ProductionObjects.Call(_manager, "FindFixedLights");
            ProductionObjects.Call(_manager, "CreateHaze");
            ProductionObjects.Call(_manager, "UpdateHaze", 0.02f);

            Assert.That(Haze() == null, Is.True);
        }

        [Test]
        public void HazeStaysAtTheBandWhenThePlayersCharactersReplaceIt()
        {
            var performer = new GameObject("Singer");
            performer.transform.SetParent(_venue.transform);
            performer.transform.position = new Vector3(1f, 2f, 3f);
            performer.AddComponent(ProductionObjects.Find("YARG.Venue.Characters.VenueCharacter"));
            ProductionObjects.Call(_manager, "FindFixedLights");
            ProductionObjects.Call(_manager, "CreateHaze");
            Object.DestroyImmediate(performer);
            ProductionObjects.Call(_manager, "UpdateHaze", 0.02f);

            Assert.That((Vector3) Haze().sharedMaterial.GetVector("_HazeStage"), Is.EqualTo(new Vector3(1f, 2f, 3f)));
        }

        [Test]
        public void HazeCoversSeeThroughSurfacesInTheirOrder()
        {
            _surface.SetFloat("_ZWrite", 0f);
            _surface.renderQueue = 3150;
            _sign.SetFloat("_ZWrite", 0f);
            _sign.renderQueue = 3080;
            ProductionObjects.Call(_manager, "FindFixedLights");

            ProductionObjects.Call(_manager, "CreateHaze");

            Assert.That(_sign.renderQueue, Is.InRange(3001, 3049));
            Assert.That(_surface.renderQueue, Is.InRange(_sign.renderQueue + 1, 3049));
        }

        [Test]
        public void HazeSeesTheCrowd()
        {
            _surface.renderQueue = 3000;
            _surface.SetFloat("_ZWrite", 1f);
            _sign.renderQueue = 3000;
            _sign.SetFloat("_ZWrite", 0f);
            ProductionObjects.Call(_manager, "FindFixedLights");
            ProductionObjects.Call(_manager, "CreateHaze");

            Assert.That(_surface.renderQueue, Is.EqualTo(2500));
            Assert.That(_sign.renderQueue, Is.EqualTo(3000));
        }

        [Test]
        public void PyroLightsTheStageForAMoment()
        {
            AddStageElement("PyroLowL", "Pyro");
            AddStageElement("PyroL", "Pyro"); // hangs from the ceiling
            var stage = _venue.AddComponent(ProductionObjects.Find("YARG.Venue.Stage.StageManager"));
            ProductionObjects.Call(_manager, "FindFixedLights");
            ProductionObjects.Call(_manager, "CreateFlames");
            ProductionObjects.Call(_manager, "UpdateFlames", 0.1f);
            Assert.That(_manager.GetComponentsInChildren<Light>(), Is.Empty);

            ProductionObjects.Call(stage, "TriggerBonusFx", new object[] { null });
            ProductionObjects.Call(_manager, "UpdateFlames", 0.1f);
            Assert.That(_manager.GetComponentsInChildren<Light>(), Has.Length.EqualTo(1));

            ProductionObjects.Call(_manager, "UpdateFlames", 5f);
            Assert.That(_manager.GetComponentsInChildren<Light>(), Is.Empty);
        }

        [Test]
        public void FlamesRiseSlowlyWithReducedFlashing()
        {
            float before = 0f;
            for (float age = 0f; age < 4f; age += 0.1f)
            {
                float level = (float) ProductionObjects.Call(_manager.GetType(), "GetFlameLevel", age, true);
                Assert.That(level, Is.LessThanOrEqualTo(0.4f));
                Assert.That(Mathf.Abs(level - before), Is.LessThan(0.1f));
                before = level;
            }

            Assert.That(before, Is.Zero);
        }

        private MeshRenderer Haze() => (MeshRenderer) ProductionObjects.GetMember(_manager, "_haze");

        private void SetHaze(string mode, bool lowQuality)
        {
            ProductionObjects.SetSetting(_settings.Current, "VenueHaze",
                Enum.Parse(ProductionObjects.Find("YARG.VenueHazeMode"), mode));
            ProductionObjects.SetSetting(_settings.Current, "LowQuality", lowQuality);
        }

        private Renderer AddOldFog() => AddStageElement("Fog", "Fog").GetComponent<Renderer>();

        private Component AddStageElement(string name, string type)
        {
            var go = new GameObject(name, typeof(ParticleSystem));
            go.transform.SetParent(_venue.transform);
            var element = go.AddComponent(ProductionObjects.Find("YARG.Venue.Stage.StageElement"));
            ProductionObjects.SetMember(element, "ElementType",
                Enum.Parse(ProductionObjects.Find("YARG.Venue.Stage.StageElementType"), type));
            return element;
        }

        private static Component AddCueLight(Light light, string location)
        {
            var cueLight = light.gameObject.AddComponent(ProductionObjects.Find("YARG.Venue.VenueLight"));
            ProductionObjects.SetMember(cueLight, "<Location>k__BackingField",
                Enum.Parse(ProductionObjects.Find("YARG.Venue.VenueLightLocation"), location));
            return cueLight;
        }

        private float CueLightIntensity()
        {
            var state = ((Array) ProductionObjects.GetMember(_manager, "_lightStates")).GetValue(0);
            return (float) ProductionObjects.GetMember(state, "Intensity");
        }

        /// <summary>Runs a cue until the lights have settled.</summary>
        private void Play(string cue)
        {
            ProductionObjects.SetMember(_manager, "<Animation>k__BackingField",
                Enum.Parse(ProductionObjects.Find("YARG.Core.Chart.LightingType"), cue));
            for (int i = 0; i < 200; i++)
            {
                ProductionObjects.Call(_manager, "UpdateLightStates");
                ProductionObjects.Call(_manager, "UpdateFixedLights", 0.02f);
            }
        }

        private Material AddSurface(string name, float lit)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(_venue.transform);
            var material = new Material(Shader.Find("YARG/Venue/NeversoftVenue"));
            material.SetFloat("_Lit", lit);
            material.SetFloat("_BakedScale", 3f);
            go.GetComponent<Renderer>().sharedMaterial = material;
            return material;
        }

        private Light AddLight(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_venue.transform);
            var light = go.AddComponent<Light>();
            light.intensity = 10f;
            return light;
        }
    }
}
