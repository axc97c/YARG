using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using YARG.Core.Parsing;
using YARG.Gameplay;
using YARG.Venue.VenueCamera;
using static YARG.Venue.CrowdPlaces;
using Mood = YARG.Venue.CrowdPeople.Mood;
using Random = UnityEngine.Random;

namespace YARG.Venue
{
    public enum CrowdDetail
    {
        Simple,   // the flat cards of the venue, with a short ready-made loop
        Standard, // cards that show the animated people
        Full      // also 3D people near the camera, light from the stage and phones
    }

    /// <summary>The light of the stage at a moment, as far as it is on the crowd too.</summary>
    public struct StageLight
    {
        public Color Left, Center, Right; // with their brightness
        public float Level;               // of the light baked into the venue
    }

    /// <summary>
    /// The crowd of a converted venue, done as the original games did: some 3D people are animated and drawn into one
    /// picture while playing, which all the cards of the crowd show. Near the camera, the people themselves stand in for
    /// their cards. They move to the beat, in the games' own moves for how well the band plays. The venue only says where
    /// they stand, with the flat cards that it has itself.
    /// </summary>
    public class LiveCrowd : GameplayBehaviour
    {
        public struct Wish
        {
            public Mood Mood;
            public int Tempo;
            public bool Clap, Phone;
        }

        public const int COLUMNS = 16, ROWS = 4; // of dancers in the picture

        private const int PICTURE = 4096, ROW_HEIGHT = PICTURE / ROWS / 2;
        private const int CLAP = 1, FIST = 2; // hands
        private const int MOST_NEAR = 100;
        private const float NEAR = 12f, CHEST = 1.1f;
        private const float PHONES = 0.6f; // of those whose dancer holds one up
        private const string LEGO = "LRB_";

        private static readonly int _poses = Shader.PropertyToID("_Poses"), _bones = Shader.PropertyToID("_Bones"),
            _hand = Shader.PropertyToID("_Hand"), _moveA = Shader.PropertyToID("_MoveA"), _moveB = Shader.PropertyToID("_MoveB"),
            _cell = Shader.PropertyToID("_Cell"), _behind = Shader.PropertyToID("_Behind"), _light = Shader.PropertyToID("_Light"),
            _clothes = Shader.PropertyToID("_Clothes"), _baseMap = Shader.PropertyToID("_BaseMap"), _nearby = Shader.PropertyToID("_Nearby"),
            _phoneAt = Shader.PropertyToID("_PhoneAt"), _billboard = Shader.PropertyToID("_Billboard"),
            _crowdLevel = Shader.PropertyToID("_CrowdLevel"), _crowdEdges = Shader.PropertyToID("_CrowdEdges"), _crowdStage = Shader.PropertyToID("_CrowdStage");

        private class Mover
        {
            public CrowdPeople.Person Person;
            public Spirit Spirit;
            public CrowdPeople.Kind Kind;
            public bool Claps;
            public int Move = -1, Old, Next;
            public double Beat, OldBeat;
            public float? Arrive;
            public float Leave, Blend = 1f, Wait;
            public Wish Doing, Wanted;
            public readonly MaterialPropertyBlock Block = new();
        }

        private CrowdPeople _people;
        private Place[] _places;
        private bool _full;
        private Mover[] _movers;
        private Mesh _cards, _phones;
        private Material _cardMaterial, _phoneMaterial;
        private CrowdBeams _beams;
        private readonly List<MeshRenderer> _near = new();
        private readonly List<(float distance, int place)> _close = new();
        private readonly List<int> _choices = new();
        private readonly Vector4[] _phonesAt = new Vector4[COLUMNS * ROWS];
        private RenderTexture _drawn, _row, _picture;
        private CommandBuffer _commands;
        private MaterialPropertyBlock _nearBlock;
        private CameraManager _cameras;
        private LightManager _lights;
        private double _lastBeat;
        private float _lastRate;

        protected override bool DisableUntilSongStarts => false;

        /// <summary>
        /// Replaces the flat crowd of a converted venue. Leaves other venues alone, and those of Lego Rock Band, where the
        /// people have to be minifigures.
        /// </summary>
        /// <returns>The crowd, or <c>null</c> if the venue keeps its own.</returns>
        public static LiveCrowd AddTo(GameObject venue, string venueName, CrowdDetail detail)
        {
            if (detail == CrowdDetail.Simple || venueName != null && venueName.StartsWith(LEGO)) return null;

            var flat = venue.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.sharedMaterial != null
                && r.sharedMaterial.HasFloat(_billboard) && r.sharedMaterial.GetFloat(_billboard) > 1f).ToArray();
            var places = flat.SelectMany(r => Read(r.GetComponent<MeshFilter>().sharedMesh)).ToArray();
            if (places.Length == 0) return null;

            var go = new GameObject("Live Crowd") { layer = flat[0].gameObject.layer };
            go.transform.SetParent(venue.transform, false);
            var crowd = go.AddComponent<LiveCrowd>();
            crowd.Prepare(places, flat[0].sharedMaterial, detail == CrowdDetail.Full);
            foreach (var r in flat) r.enabled = false;
            return crowd;
        }

        private void Start()
        {
            _cameras = transform.root.GetComponentInChildren<CameraManager>();
            _lights = transform.root.GetComponentInChildren<LightManager>();
        }

        private void Update()
        {
            var chart = GameManager.Chart;
            if (chart == null || GameManager.BeatEventHandler == null) return;

            double time = GameManager.VisualTime;
            float tempo = 120f;
            foreach (var t in chart.SyncTrack.Tempos)
            {
                if (t.Time > time && t.Time > 0) break;
                tempo = (float) t.BeatsPerMinute;
            }

            float happiness = GameManager.EngineManager?.Happiness ?? 1f;
            var events = GameManager.CrowdEventHandler;
            var limit = chart.CrowdEvents.Count == 0 ? Mood.Great : events?.CrowdState switch
            {
                CrowdState.Realtime => Mood.Idle,
                CrowdState.Mellow   => Mood.Bad,
                CrowdState.Normal   => Mood.Ok,
                _                   => Mood.Great
            };
            var mood = happiness > 0.666f ? Mood.Great : happiness > 0.333f ? Mood.Ok : happiness > 0.15f ? Mood.Bad : Mood.Boo;
            bool playing = time >= 0 && time <= GameManager.LastNoteTime + 0.5;
            if (time < 0) mood = Mood.Idle;
            else if (!playing) mood = happiness > 0.333f ? Mood.Cheer : Mood.Boo;
            else if (mood != Mood.Boo && mood > limit) mood = limit;

            var light = _lights != null ? _lights.StageLight : new StageLight { Left = Color.white, Center = Color.white, Right = Color.white, Level = 1f };
            var wish = new Wish
            {
                Mood = mood,
                Clap = GameManager.StarPowerActivations > 0 && events is { ClapState: ClapState.Clap },
                // In slow songs, and the quiet parts of others, while the lights are low
                Phone = _full && playing && happiness > 0.333f && light.Level < 0.4f && tempo < (limit <= Mood.Bad ? 110f : 90f)
            };
            Step(GameManager.Paused ? 0f : Time.deltaTime, GameManager.BeatEventHandler.Visual.QuarterNote.CurrentProgress, tempo / 60f, wish, light,
                _cameras != null && _cameras.CurrentCamera != null ? _cameras.CurrentCamera : null);
        }

        /// <summary>Moves everybody on and draws them.</summary>
        /// <param name="beat">Of the song, from its start.</param>
        /// <param name="rate">Beats per second of the song.</param>
        public void Step(float seconds, double beat, float rate, Wish wish, StageLight light, Camera view)
        {
            // Very fast songs are danced to at half the speed, very slow ones at double.
            float times = rate > 3.6f ? 0.5f : rate < 1.1f ? 2f : 1f;
            rate *= times;
            beat *= times;
            int tempo = rate < 1.8f ? 0 : rate < 2.55f ? 1 : 2;
            double beats = beat - _lastBeat;
            bool jumped = beats is < 0 or > 1.5 || !Mathf.Approximately(times, _lastRate);
            (_lastBeat, _lastRate) = (beat, times);

            for (int i = 0; i < _movers.Length; i++)
            {
                var m = _movers[i];
                var wanted = WishOf(m, wish, tempo);
                if (m.Move < 0)
                {
                    m.Doing = m.Wanted = wanted;
                    Begin(m, Pick(m, wanted), null, beat);
                    m.Blend = 1f;
                    // Not everybody at the start of a move
                    var first = m.Kind.clips[m.Move];
                    m.Beat += Mathf.Floor(Random.value * (first.lastBeat - first.firstBeat - 3f));
                    PlanNext(m);
                }

                if (!wanted.Equals(m.Wanted)) (m.Wanted, m.Wait) = (wanted, Random.value * 1.2f);

                Advance(m.Kind.clips[m.Move], ref m.Beat, seconds, jumped ? 0 : beats);
                if (m.Blend < 1f)
                {
                    Advance(m.Kind.clips[m.Old], ref m.OldBeat, seconds, jumped ? 0 : beats);
                    m.Blend = Mathf.Min(1f, m.Blend + seconds * rate);
                }
                if (jumped && m.Kind.clips[m.Move].tempo >= 0) m.Beat = OnBeat(m.Beat, beat);

                if (!m.Wanted.Equals(m.Doing) && (m.Wait -= seconds) <= 0f && m.Blend >= 1f)
                {
                    m.Doing = m.Wanted;
                    Begin(m, Pick(m, m.Doing), null, beat);
                }
                else if (m.Beat >= m.Leave && m.Blend >= 1f)
                {
                    Begin(m, m.Next, m.Arrive + (m.Beat - m.Leave), beat);
                }

                SetPose(m, m.Block);
                _phonesAt[i] = PhoneOf(m);
            }

            DrawPicture();
            SetLight(light, beat);
            PlaceNear(view);
        }

        private void Prepare(Place[] places, Material flat, bool full)
        {
            _places = places;
            _full = full;
            _people = CrowdPeople.Load();
            // Everybody at least twice, in different spirits
            int people = _people.people.Length;
            var dancers = Enumerable.Range(0, COLUMNS * ROWS).Select(i => new Dancer
            {
                Person = (i < 16 ? i * 2 : i < 48 ? i - 16 : (i - 48) * 2 + 1) % people,
                Spirit = i < 16 ? Spirit.Keen : i < 48 ? Spirit.Normal : Spirit.Casual
            }).ToArray();
            Fill(_places, dancers);
            _movers = dancers.Select((dancer, i) =>
            {
                var person = _people.people[dancer.Person];
                return new Mover { Person = person, Kind = _people.kinds[person.kind], Spirit = dancer.Spirit, Claps = i % 2 == 0 };
            }).ToArray();

            _commands = new CommandBuffer { name = "Live Crowd" };
            _nearBlock = new MaterialPropertyBlock();
            _drawn = new RenderTexture(PICTURE, ROW_HEIGHT, GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormat.D32_SFloat) { antiAliasing = 4 };
            _row = new RenderTexture(PICTURE, ROW_HEIGHT, GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormat.None);
            _picture = new RenderTexture(PICTURE, PICTURE, GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormat.None)
            {
                useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp
            };

            _cards = MakeCards(_places);
            _cardMaterial = new Material(Shader.Find("YARG/Venue/LiveCrowdCards"));
            _cardMaterial.SetTexture(_baseMap, _picture);
            Add("Cards", _cards, _cardMaterial);
            float brightness = flat.GetColor("_BaseColor").linear.maxColorComponent * (1f + flat.GetFloat("_Glow"));
            Shader.SetGlobalFloat("_CrowdBrightness", brightness);
            if (!_full) return;

            _phones = MakeCards(_places.Where(p => p.Chance < PHONES).ToArray());
            _phoneMaterial = new Material(Shader.Find("YARG/Venue/LiveCrowdPhones"));
            Add("Phones", _phones, _phoneMaterial);
            _beams = new CrowdBeams(transform, _places);
        }

        private void Add(string part, Mesh mesh, Material material)
        {
            var go = new GameObject(part, typeof(MeshFilter), typeof(MeshRenderer)) { layer = gameObject.layer };
            go.transform.SetParent(transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
        }

        /// <summary>Four corners at the feet of each, which the shaders pull apart.</summary>
        private static Mesh MakeCards(Place[] places)
        {
            var mesh = new Mesh { name = "Live Crowd", indexFormat = IndexFormat.UInt32 };
            var corners = new[] { new Vector2(-1f, 0f), new Vector2(-1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
            mesh.SetVertices(places.SelectMany(p => Enumerable.Repeat(p.Feet, 4)).ToArray());
            mesh.SetUVs(0, places.SelectMany(p => corners.Select(c => new Vector4(c.x, c.y, p.Mirrored ? -p.Size : p.Size, p.Dancer))).ToArray());
            mesh.SetUVs(1, places.SelectMany(p => Enumerable.Repeat(LightOf(p), 4)).ToArray());
            mesh.SetUVs(2, places.SelectMany(p => Enumerable.Repeat(p.Clothes, 4)).Select(c => new Vector2(c, 0f)).ToArray());
            mesh.SetIndices(Enumerable.Range(0, places.Length * 4).ToArray(), MeshTopology.Quads, 0);
            var bounds = mesh.bounds;
            bounds.Expand(6f);
            mesh.bounds = bounds;
            return mesh;
        }

        private static Vector4 LightOf(in Place p) => new(p.FeetLight, p.TopLight, p.Crowded, Mathf.Lerp(0.6f, 1.15f, p.Chance));

        private static Wish WishOf(Mover m, in Wish wish, int tempo)
        {
            var own = Own(wish.Mood, m.Spirit);
            bool phone = wish.Phone && !m.Claps;
            return new Wish
            {
                Mood = own,
                Tempo = phone || own is Mood.Bad or Mood.Ok or Mood.Great or Mood.Cheer ? tempo : -1,
                Clap = !phone && wish.Clap && m.Claps && own is Mood.Ok or Mood.Great,
                Phone = phone
            };
        }

        private static void Advance(in CrowdPeople.Move move, ref double at, float seconds, double beats) =>
            at = Math.Min(move.lastBeat, at + (move.tempo < 0 ? seconds * move.beatsPerSecond : beats));

        // The nearest place that is as far into a beat as the song is
        private static double OnBeat(double at, double beat) => at + Math.IEEERemainder(beat - at, 1);

        private static float FrameOf(in CrowdPeople.Move move, double beat) =>
            Mathf.Clamp01((float) (beat - move.firstBeat) / (move.lastBeat - move.firstBeat)) * (move.frames - 1);

        private static Vector4 Frames(in CrowdPeople.Move move, double beat, float weight)
        {
            float frame = FrameOf(move, beat);
            int first = Mathf.Min((int) frame, move.frames - 2);
            return new Vector4(move.start + first, move.start + first + 1, frame - first, weight);
        }

        // Not everybody is as easily carried away.
        private static Mood Own(Mood mood, Spirit spirit) => (spirit, mood) switch
        {
            (Spirit.Keen, Mood.Boo)     => Mood.Bad,
            (Spirit.Keen, Mood.Bad)     => Mood.Ok,
            (Spirit.Keen, Mood.Ok)      => Mood.Great,
            (Spirit.Casual, Mood.Great) => Mood.Ok,
            (Spirit.Casual, Mood.Ok)    => Mood.Bad,
            _                           => mood
        };

        private static bool Suits(in CrowdPeople.Move move, in Wish wanted) =>
            wanted.Phone ? move.phone.Length > 0
            : wanted.Clap ? move.hand == CLAP && move.Mood is Mood.Ok or Mood.Great && move.tempo == wanted.Tempo
            : wanted.Mood == Mood.Cheer ? move.Mood == Mood.Cheer || move.Mood == Mood.Great && move.tempo == wanted.Tempo
            : move.Mood == wanted.Mood && move.tempo == wanted.Tempo;

        private int Pick(Mover m, Wish wanted)
        {
            var moves = m.Kind.clips;
            _choices.Clear();
            for (int i = 0; i < moves.Length; i++)
            {
                if (i != m.Move && Suits(moves[i], wanted)) _choices.Add(i);
            }
            if (_choices.Count > 0) return _choices[Random.Range(0, _choices.Count)];
            if (!wanted.Clap) return Mathf.Max(m.Move, 0);
            wanted.Clap = false;
            return Pick(m, wanted);
        }

        private void Begin(Mover m, int move, double? at, double beat)
        {
            (m.Old, m.OldBeat, m.Blend) = (Mathf.Max(m.Move, 0), m.Beat, 0f);
            m.Move = move;
            var started = m.Kind.clips[move];
            m.Beat = at ?? started.firstBeat;
            if (started.tempo >= 0) m.Beat = OnBeat(m.Beat, beat);
            if (m.Beat < started.firstBeat) m.Beat += 1;
            PlanNext(m);
        }

        /// <summary>Chooses what comes after a move: one that the game knew a good change to, or else any that suits.</summary>
        private void PlanNext(Mover m)
        {
            var moves = m.Kind.clips;
            var move = moves[m.Move];
            int found = 0;
            foreach (var c in move.next)
            {
                if (c.leave > m.Beat + 2 && c.leave <= move.lastBeat && c.arrive < moves[c.clip].lastBeat - 3f && Suits(moves[c.clip], m.Doing)
                    && Random.Range(0, ++found) == 0)
                {
                    (m.Next, m.Leave, m.Arrive) = (c.clip, c.leave, c.arrive);
                }
            }
            if (found == 0) (m.Next, m.Leave, m.Arrive) = (Pick(m, m.Doing), move.lastBeat - 1f, null);
        }

        private static void SetPose(Mover m, MaterialPropertyBlock block)
        {
            var (old, move) = (m.Kind.clips[m.Old], m.Kind.clips[m.Move]);
            float blend = Mathf.SmoothStep(0f, 1f, m.Blend);
            block.SetTexture(_poses, m.Kind.Poses);
            block.SetFloat(_bones, m.Kind.bones);
            block.SetVector(_moveB, Frames(move, m.Beat, blend));
            block.SetVector(_moveA, Frames(old, m.OldBeat, 1f - blend));
            block.SetFloat(_hand, m.Person.hands[m.Doing.Phone ? FIST : blend < 0.5f ? old.hand : move.hand]);
        }

        /// <summary>Where the phone of a dancer is, relative to the feet, and how bright.</summary>
        private static Vector4 PhoneOf(Mover m)
        {
            var move = m.Kind.clips[m.Move];
            if (!m.Doing.Phone || move.phone.Length == 0) return Vector4.zero;
            float frame = FrameOf(move, m.Beat);
            int first = Mathf.Min((int) frame, move.frames - 2);
            Vector4 at = Vector3.Lerp(move.phone[first], move.phone[first + 1], frame - first);
            at.w = Mathf.InverseLerp(0.6f, 1f, m.Blend); // only once the arm is up
            return at;
        }

        // Row by row, as smoothing the edges of the whole picture at once would take a lot of memory.
        private void DrawPicture()
        {
            _commands.Clear();
            for (int row = 0; row < ROWS * 2; row++)
            {
                _commands.SetRenderTarget(_drawn);
                _commands.ClearRenderTarget(true, true, Color.clear);
                for (int column = 0; column < COLUMNS; column++)
                {
                    var m = _movers[row % ROWS * COLUMNS + column];
                    m.Block.SetVector(_cell, new Vector4((column + 0.5f) * 2f / COLUMNS - 1f, 0f, 1f / COLUMNS, 1f));
                    m.Block.SetFloat(_behind, row / ROWS);
                    for (int part = 0; part < m.Person.Materials.Length; part++)
                    {
                        _commands.DrawMesh(m.Person.Mesh, Matrix4x4.identity, m.Person.Materials[part], part, 0, m.Block);
                    }
                }
                _commands.Blit(_drawn, _row);
                _commands.CopyTexture(_row, 0, 0, 0, 0, PICTURE, ROW_HEIGHT, _picture, 0, 0, 0, PICTURE - (row + 1) * ROW_HEIGHT);
            }
            _commands.GenerateMips(_picture);
            Graphics.ExecuteCommandBuffer(_commands);
        }

        private void SetLight(in StageLight light, double beat)
        {
            Shader.SetGlobalFloat(_crowdLevel, light.Level);
            Vector4 stage = transform.position;
            stage.w = _full ? 1f : 0f; // whether people keep the light off each other
            Shader.SetGlobalVector(_crowdStage, stage);
            Shader.SetGlobalVector(_crowdEdges, _full ? (light.Left.linear + light.Center.linear + light.Right.linear) / 3f : Color.clear);
            if (_full) _beams.Update(light, beat);
            else CrowdBeams.Clear();
        }

        private void PlaceNear(Camera view)
        {
            Vector3 eye = view != null ? view.transform.position : Vector3.zero;
            float reach = 0f;
            _close.Clear();
            if (view != null && _full)
            {
                Vector3 local = transform.InverseTransformPoint(eye) + Vector3.down * CHEST, ahead = transform.InverseTransformDirection(view.transform.forward);
                for (int i = 0; i < _places.Length; i++)
                {
                    var to = _places[i].Feet - local;
                    float distance = to.sqrMagnitude;
                    if (distance < NEAR * NEAR && Vector3.Dot(to, ahead) > -1.5f) _close.Add((Mathf.Sqrt(distance), i));
                }
                reach = NEAR;
                if (_close.Count > MOST_NEAR)
                {
                    _close.Sort();
                    reach = (_close[MOST_NEAR - 1].distance + _close[MOST_NEAR].distance) / 2f;
                    _close.RemoveRange(MOST_NEAR, _close.Count - MOST_NEAR);
                }
            }

            var nearby = new Vector4(eye.x, eye.y - CHEST, eye.z, reach);
            _cardMaterial.SetVector(_nearby, nearby);
            if (_full)
            {
                _phoneMaterial.SetVector(_nearby, nearby);
                _phoneMaterial.SetVectorArray(_phoneAt, _phonesAt);
            }

            while (_near.Count < _close.Count)
            {
                var go = new GameObject("Near Person", typeof(MeshFilter), typeof(MeshRenderer)) { layer = gameObject.layer };
                go.transform.SetParent(transform, false);
                var r = go.GetComponent<MeshRenderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                _near.Add(r);
            }
            for (int i = 0; i < _near.Count; i++)
            {
                _near[i].enabled = i < _close.Count;
                if (i < _close.Count) Show(_near[i], _places[_close[i].place]);
            }
        }

        private void Show(MeshRenderer shown, in Place place)
        {
            var m = _movers[place.Dancer];
            var filter = shown.GetComponent<MeshFilter>();
            if (filter.sharedMesh != m.Person.Mesh || shown.sharedMaterial != m.Person.Materials[0])
            {
                filter.sharedMesh = m.Person.Mesh;
                shown.sharedMaterials = m.Person.Materials;
            }
            var t = shown.transform;
            t.localPosition = place.Feet;
            // LiveCrowdPhones.shader turns them the same way.
            var fromStage = new Vector3(place.Feet.x, 0f, place.Feet.z);
            t.localRotation = Quaternion.LookRotation(fromStage.sqrMagnitude > 0.01f ? fromStage : Vector3.forward);
            t.localScale = new Vector3(place.Mirrored ? -place.Size : place.Size, place.Size, place.Size);

            SetPose(m, _nearBlock);
            _nearBlock.SetVector(_light, LightOf(place));
            _nearBlock.SetFloat(_clothes, place.Clothes);
            shown.SetPropertyBlock(_nearBlock);
        }

        protected override void GameplayDestroy() => Release();

        /// <summary>Frees what the crowd made; only needed outside the game.</summary>
        public void Release()
        {
            if (_people == null) return;
            _people.Destroy();
            _people = null;
            _beams?.Destroy();
            _commands.Release();
            foreach (var made in new UnityEngine.Object[] { _cards, _phones, _cardMaterial, _phoneMaterial, _drawn, _row, _picture })
            {
                if (made != null) DestroyImmediate(made);
            }
        }
    }
}
