using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using YARG.Core.Parsing;
using YARG.Gameplay;
using YARG.Venue.VenueCamera;
using Random = UnityEngine.Random;

namespace YARG.Venue
{
    /// <summary>
    /// The crowd of a converted venue, done as the original games did: some 3D people are animated and drawn into one
    /// picture while playing, which all the cards of the crowd show. Near the camera, the people themselves stand in for
    /// their cards. They move to the beat, in the games' own moves for how well the band plays.
    /// </summary>
    public class LiveCrowd : GameplayBehaviour
    {
        public enum Mood
        {
            Idle, Bad, Ok, Great, Boo, Cheer
        }

        /// <summary>From a beat of one move to that of another.</summary>
        [Serializable]
        public struct Change
        {
            public int Move;
            public float Leave, Arrive;
        }

        [Serializable]
        public struct Move
        {
            public Mood Mood;
            public int Tempo; // slow, medium, fast; -1 does not follow the beat
            public int Hand;
            public int Start, Frames;
            public float FirstBeat, LastBeat, BeatsPerSecond;
            public Change[] Changes;
        }

        /// <summary>People with the same skeleton and moves. The picture has three pixels for each bone in each frame.</summary>
        [Serializable]
        public class Kind
        {
            public Texture2D Poses;
            public int Bones;
            public Move[] Moves;
        }

        [Serializable]
        public class Person
        {
            public int Kind;
            public Mesh Mesh;
            public Material[] Materials;
            public int[] Hands; // the hand to show for each that a move asks for
        }

        public enum Spirit
        {
            Casual, Normal, Keen
        }

        /// <summary>One of the animated people. Each is on many cards.</summary>
        [Serializable]
        public struct Dancer
        {
            public int Person;
            public Spirit Spirit;
        }

        [Serializable]
        public struct Card
        {
            public Vector3 Middle;
            public int Dancer;
        }

        public Kind[] Kinds;
        public Person[] People;
        public Dancer[] Dancers; // in the picture from left to right and top to bottom, then all from behind
        public Card[] Cards;
        public MeshRenderer CardRenderer;
        public Vector4 Shade; // see LiveCrowd.shader

        public const int COLUMNS = 16, ROWS = 4; // of dancers

        private const int PICTURE = 4096, ROW_HEIGHT = PICTURE / ROWS / 2;
        private const int CLAP = 1; // hand
        private const int MOST_NEAR = 100;
        private const float NEAR = 12f;

        private static readonly int _poses = Shader.PropertyToID("_Poses"), _bones = Shader.PropertyToID("_Bones"),
            _hand = Shader.PropertyToID("_Hand"), _moveA = Shader.PropertyToID("_MoveA"), _moveB = Shader.PropertyToID("_MoveB"),
            _cell = Shader.PropertyToID("_Cell"), _behind = Shader.PropertyToID("_Behind"), _shade = Shader.PropertyToID("_Shade"),
            _clothes = Shader.PropertyToID("_Clothes"),
            _liveCrowd = Shader.PropertyToID("_LiveCrowd"), _baseMap = Shader.PropertyToID("_BaseMap");

        private class Mover
        {
            public Person Person;
            public Spirit Spirit;
            public Kind Kind;
            public bool Claps;
            public int Move = -1, Old, Next;
            public double Beat, OldBeat;
            public float? Arrive;
            public float Leave, Blend = 1f, Wait;
            public (Mood, int, bool) Doing, Wanted;
            public readonly MaterialPropertyBlock Block = new();
        }

        private Mover[] _movers;
        private readonly List<MeshRenderer> _near = new();
        private readonly List<(float distance, int card)> _close = new();
        private readonly List<int> _choices = new();
        private RenderTexture _drawn, _row, _picture;
        private CommandBuffer _commands;
        private MaterialPropertyBlock _cardBlock, _nearBlock;
        private CameraManager _cameras;
        private double _lastBeat;
        private float _lastRate;

        protected override bool DisableUntilSongStarts => false;

        private void Start() => _cameras = transform.root.GetComponentInChildren<CameraManager>();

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
            if (time < 0) mood = Mood.Idle;
            else if (time > GameManager.LastNoteTime + 0.5) mood = happiness > 0.333f ? Mood.Cheer : Mood.Boo;
            else if (mood != Mood.Boo && mood > limit) mood = limit;

            bool clap = GameManager.StarPowerActivations > 0 && events is { ClapState: ClapState.Clap };
            Step(GameManager.Paused ? 0f : Time.deltaTime, GameManager.BeatEventHandler.Visual.QuarterNote.CurrentProgress, tempo / 60f, mood, clap,
                _cameras != null && _cameras.CurrentCamera != null ? _cameras.CurrentCamera : null);
        }

        /// <summary>Moves everybody on and draws them.</summary>
        /// <param name="beat">Of the song, from its start.</param>
        /// <param name="rate">Beats per second of the song.</param>
        public void Step(float seconds, double beat, float rate, Mood mood, bool clap, Camera view)
        {
            if (_commands == null) Prepare();

            // Very fast songs are danced to at half the speed, very slow ones at double.
            float times = rate > 3.6f ? 0.5f : rate < 1.1f ? 2f : 1f;
            rate *= times;
            beat *= times;
            int tempo = rate < 1.8f ? 0 : rate < 2.55f ? 1 : 2;
            double beats = beat - _lastBeat;
            bool jumped = beats is < 0 or > 1.5 || !Mathf.Approximately(times, _lastRate);
            (_lastBeat, _lastRate) = (beat, times);

            foreach (var m in _movers)
            {
                var own = Own(mood, m.Spirit);
                var wanted = (own, own is Mood.Bad or Mood.Ok or Mood.Great or Mood.Cheer ? tempo : -1, clap && m.Claps && own is (Mood.Ok or Mood.Great));
                if (m.Move < 0)
                {
                    m.Doing = m.Wanted = wanted;
                    Begin(m, Pick(m, wanted), null, beat);
                    m.Blend = 1f;
                    // Not everybody at the start of a move
                    var first = m.Kind.Moves[m.Move];
                    m.Beat += Mathf.Floor(Random.value * (first.LastBeat - first.FirstBeat - 3f));
                    PlanNext(m);
                }

                if (wanted != m.Wanted) (m.Wanted, m.Wait) = (wanted, Random.value * 1.2f);

                Advance(m.Kind.Moves[m.Move], ref m.Beat, seconds, jumped ? 0 : beats);
                if (m.Blend < 1f)
                {
                    Advance(m.Kind.Moves[m.Old], ref m.OldBeat, seconds, jumped ? 0 : beats);
                    m.Blend = Mathf.Min(1f, m.Blend + seconds * rate);
                }
                if (jumped && m.Kind.Moves[m.Move].Tempo >= 0) m.Beat = OnBeat(m.Beat, beat);

                if (m.Wanted != m.Doing && (m.Wait -= seconds) <= 0f && m.Blend >= 1f)
                {
                    m.Doing = m.Wanted;
                    Begin(m, Pick(m, m.Doing), null, beat);
                }
                else if (m.Beat >= m.Leave && m.Blend >= 1f)
                {
                    Begin(m, m.Next, m.Arrive + (m.Beat - m.Leave), beat);
                }

                var block = m.Block;
                var move = m.Kind.Moves[m.Move];
                float blend = Mathf.SmoothStep(0f, 1f, m.Blend);
                block.SetTexture(_poses, m.Kind.Poses);
                block.SetFloat(_bones, m.Kind.Bones);
                block.SetVector(_moveB, Frames(move, m.Beat, blend));
                block.SetVector(_moveA, Frames(m.Kind.Moves[m.Old], m.OldBeat, 1f - blend));
                block.SetFloat(_hand, m.Person.Hands[blend < 0.5f ? m.Kind.Moves[m.Old].Hand : move.Hand]);
                block.SetVector(_shade, Shade);
            }

            DrawPicture();
            PlaceNear(view);
        }

        private void Prepare()
        {
            _commands = new CommandBuffer { name = "Live Crowd" };
            _cardBlock = new MaterialPropertyBlock();
            _nearBlock = new MaterialPropertyBlock();
            _movers = new Mover[Dancers.Length];
            for (int i = 0; i < _movers.Length; i++)
            {
                var person = People[Dancers[i].Person];
                _movers[i] = new Mover { Person = person, Kind = Kinds[person.Kind], Spirit = Dancers[i].Spirit, Claps = i % 2 == 0 };
            }

            _drawn = new RenderTexture(PICTURE, ROW_HEIGHT, GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormat.D32_SFloat) { antiAliasing = 4 };
            _row = new RenderTexture(PICTURE, ROW_HEIGHT, GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormat.None);
            _picture = new RenderTexture(PICTURE, PICTURE, GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormat.None)
            {
                useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp
            };
        }

        private static void Advance(in Move move, ref double at, float seconds, double beats) =>
            at = Math.Min(move.LastBeat, at + (move.Tempo < 0 ? seconds * move.BeatsPerSecond : beats));

        // The nearest place that is as far into a beat as the song is
        private static double OnBeat(double at, double beat) => at + Math.IEEERemainder(beat - at, 1);

        private static Vector4 Frames(in Move move, double beat, float weight)
        {
            float frame = Mathf.Clamp01((float) (beat - move.FirstBeat) / (move.LastBeat - move.FirstBeat)) * (move.Frames - 1);
            int first = Mathf.Min((int) frame, move.Frames - 2);
            return new Vector4(move.Start + first, move.Start + first + 1, frame - first, weight);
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

        private static bool Suits(in Move move, (Mood mood, int tempo, bool clap) wanted) =>
            wanted.clap ? move.Hand == CLAP && move.Mood is (Mood.Ok or Mood.Great) && move.Tempo == wanted.tempo
            : wanted.mood == Mood.Cheer ? move.Mood == Mood.Cheer || move.Mood == Mood.Great && move.Tempo == wanted.tempo
            : move.Mood == wanted.mood && move.Tempo == wanted.tempo;

        private int Pick(Mover m, (Mood mood, int tempo, bool clap) wanted)
        {
            var moves = m.Kind.Moves;
            _choices.Clear();
            for (int i = 0; i < moves.Length; i++)
            {
                if (i != m.Move && Suits(moves[i], wanted)) _choices.Add(i);
            }
            if (_choices.Count > 0) return _choices[Random.Range(0, _choices.Count)];
            return wanted.clap ? Pick(m, (wanted.mood, wanted.tempo, false)) : Mathf.Max(m.Move, 0);
        }

        private void Begin(Mover m, int move, double? at, double beat)
        {
            (m.Old, m.OldBeat, m.Blend) = (Mathf.Max(m.Move, 0), m.Beat, 0f);
            m.Move = move;
            var started = m.Kind.Moves[move];
            m.Beat = at ?? started.FirstBeat;
            if (started.Tempo >= 0) m.Beat = OnBeat(m.Beat, beat);
            if (m.Beat < started.FirstBeat) m.Beat += 1;
            PlanNext(m);
        }

        /// <summary>Chooses what comes after a move: one that the game knew a good change to, or else any that suits.</summary>
        private void PlanNext(Mover m)
        {
            var moves = m.Kind.Moves;
            var move = moves[m.Move];
            int found = 0;
            foreach (var c in move.Changes)
            {
                if (c.Leave > m.Beat + 2 && c.Leave <= move.LastBeat && c.Arrive < moves[c.Move].LastBeat - 3f && Suits(moves[c.Move], m.Doing)
                    && Random.Range(0, ++found) == 0)
                {
                    (m.Next, m.Leave, m.Arrive) = (c.Move, c.Leave, c.Arrive);
                }
            }
            if (found == 0) (m.Next, m.Leave, m.Arrive) = (Pick(m, m.Doing), move.LastBeat - 1f, null);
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

        private void PlaceNear(Camera view)
        {
            var cards = CardRenderer.transform;
            Vector3 eye = view != null ? view.transform.position : Vector3.zero;
            float reach = 0.01f;
            _close.Clear();
            if (view != null)
            {
                Vector3 local = cards.InverseTransformPoint(eye), ahead = cards.InverseTransformDirection(view.transform.forward);
                for (int i = 0; i < Cards.Length; i++)
                {
                    float distance = (Cards[i].Middle - local).sqrMagnitude;
                    bool seen = Vector3.Dot(Cards[i].Middle - local, ahead) > -1.5f;
                    if (seen && distance < NEAR * NEAR) _close.Add((Mathf.Sqrt(distance), i));
                }
                reach = NEAR;
                if (_close.Count > MOST_NEAR)
                {
                    _close.Sort();
                    reach = (_close[MOST_NEAR - 1].distance + _close[MOST_NEAR].distance) / 2f;
                    _close.RemoveRange(MOST_NEAR, _close.Count - MOST_NEAR);
                }
            }

            _cardBlock.SetTexture(_baseMap, _picture);
            _cardBlock.SetVector(_liveCrowd, new Vector4(eye.x, eye.y, eye.z, reach));
            CardRenderer.SetPropertyBlock(_cardBlock);

            while (_near.Count < _close.Count)
            {
                var go = new GameObject("Near Person", typeof(MeshFilter), typeof(MeshRenderer)) { layer = CardRenderer.gameObject.layer, hideFlags = HideFlags.DontSave };
                go.transform.SetParent(transform, false);
                var r = go.GetComponent<MeshRenderer>();
                r.shadowCastingMode = ShadowCastingMode.Off;
                _near.Add(r);
            }
            for (int i = 0; i < _near.Count; i++)
            {
                _near[i].enabled = i < _close.Count;
                if (i < _close.Count) Show(_near[i], Cards[_close[i].card], cards);
            }
        }

        private void Show(MeshRenderer shown, in Card card, Transform cards)
        {
            // Has to match the choices that NeversoftVenue.shader makes for a card.
            float seed = card.Middle.x * 7.31f + card.Middle.z * 3.17f;
            static float Fraction(float f) => f - Mathf.Floor(f);
            var (x, y, z) = (Fraction(seed), Fraction(seed * 5.3f), Fraction(seed * 11.9f));
            var m = _movers[card.Dancer];
            float brightness = Mathf.Lerp(0.5f, 1.2f, z), size = Mathf.Lerp(0.92f, 1.06f, x);

            var filter = shown.GetComponent<MeshFilter>();
            if (filter.sharedMesh != m.Person.Mesh || shown.sharedMaterial != m.Person.Materials[0])
            {
                filter.sharedMesh = m.Person.Mesh;
                shown.sharedMaterials = m.Person.Materials;
            }
            var t = shown.transform;
            t.position = cards.TransformPoint(card.Middle + Vector3.up * (Shade.w - Shade.z / 2f));
            Vector3 fromStage = t.position - cards.position;
            fromStage.y = 0f;
            t.rotation = Quaternion.LookRotation(fromStage.sqrMagnitude > 0.01f ? fromStage : Vector3.forward);
            t.localScale = new Vector3(y < 0.5f ? -size : size, size, size);

            var move = m.Kind.Moves[m.Move];
            float blend = Mathf.SmoothStep(0f, 1f, m.Blend);
            _nearBlock.SetTexture(_poses, m.Kind.Poses);
            _nearBlock.SetFloat(_bones, m.Kind.Bones);
            _nearBlock.SetVector(_moveB, Frames(move, m.Beat, blend));
            _nearBlock.SetVector(_moveA, Frames(m.Kind.Moves[m.Old], m.OldBeat, 1f - blend));
            _nearBlock.SetFloat(_hand, m.Person.Hands[blend < 0.5f ? m.Kind.Moves[m.Old].Hand : move.Hand]);
            _nearBlock.SetVector(_shade, new Vector4(Shade.x * brightness, Shade.y * brightness, Shade.z, Shade.w));
            _nearBlock.SetFloat(_clothes, Fraction(x * 13.7f + y));
            shown.SetPropertyBlock(_nearBlock);
        }

        protected override void GameplayDestroy() => Release();

        /// <summary>Frees what <see cref="Step"/> made; only needed outside the game.</summary>
        public void Release()
        {
            foreach (var r in _near)
            {
                if (r != null) DestroyImmediate(r.gameObject);
            }
            _near.Clear();
            if (CardRenderer != null) CardRenderer.SetPropertyBlock(null);
            if (_drawn != null) DestroyImmediate(_drawn);
            if (_row != null) DestroyImmediate(_row);
            if (_picture != null) DestroyImmediate(_picture);
            _commands?.Release();
            _commands = null;
        }
    }
}
