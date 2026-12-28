using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Core.Song;
using LipsyncType = YARG.Core.Chart.LipsyncEvent.LipsyncType;
using Random = UnityEngine.Random;

namespace YARG.Venue.Characters
{
    /// <summary>The faces a band member makes when not singing.</summary>
    public enum FaceMood
    {
        Relaxed,
        /// <summary>The hard ones in turn.</summary>
        Rocking,
        Frown, HardFrown, Teeth, OpenMouth, Happy, EyesClosed
    }
}

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// Moves the faces of converted characters: the words of the song, blinking, looking around, and a mood in between.
    /// </summary>
    /// <remarks>
    /// The shapes are in Resources/Band/faces.json, made by Tools/band/faces.py. The way they are mixed is after rb_face.cpp of
    /// GXNova Launcher, Copyright (c) 2026 Gustavo Garcia, MIT License. See Assets/StreamingAssets/GXNova-License.txt.
    /// </remarks>
    public class FaceAnimator : MonoBehaviour
    {
        private enum Kind
        {
            // The second one closes the mouth, which other shapes may not have opened
            Mouth, Closes, Brows, Lids
        }

        [Serializable]
        private class Shape
        {
            public string  name;
            public Kind    kind;
            public float   opening, closing;
            public float[] turns, moves; // three for each bone
        }

        [Serializable]
        private class ShapeSet
        {
            public string   name;
            public bool     turnsInParent;
            public string[] bones;
            public Shape[]  shapes;
        }

        [Serializable]
        private class ShapeSets
        {
            public ShapeSet[] sets;
        }

        private const float LIPS_PRESSED = -0.0035f;    // as far as they go into each other, in metres
        private const float MOOD_SPEED = 4f;            // to and from a face, per second
        private const float WORD_SPEED = 6f;
        private const float ROCKING_CHANGE = 3.5f;
        private const float BLINK_FRAME = 1f / 30f;
        private const float NO_BLINK_TIME = 7f;         // after which the song is taken to have none of its own
        private static readonly float[] BLINK = { 0.5f, 1f, 1f, 0.7f, 0.35f };

        private static readonly FaceMood[] ROCKING_MOODS =
        {
            FaceMood.Frown, FaceMood.Teeth, FaceMood.OpenMouth, FaceMood.HardFrown
        };

        private static readonly Dictionary<FaceMood, (LipsyncType Shape, float Amount)[]> MOODS = new()
        {
            [FaceMood.Relaxed]    = Array.Empty<(LipsyncType, float)>(),
            [FaceMood.Frown]      = new[] { (LipsyncType.Brow_aggressive, 0.9f), (LipsyncType.Squint, 0.3f) },
            [FaceMood.HardFrown]  = new[]
            {
                (LipsyncType.Brow_aggressive, 1f), (LipsyncType.Blink, 0.85f), (LipsyncType.exp_banger_teethgrit_01, 0.3f)
            },
            [FaceMood.Teeth]      = new[] { (LipsyncType.exp_banger_teethgrit_01, 0.9f), (LipsyncType.Brow_aggressive, 0.4f) },
            [FaceMood.OpenMouth]  = new[] { (LipsyncType.exp_banger_slackjawed_01, 0.8f), (LipsyncType.Brow_aggressive, 0.8f) },
            [FaceMood.Happy]      = new[] { (LipsyncType.exp_rocker_smile_mellow_01, 0.9f) },
            [FaceMood.EyesClosed] = new[] { (LipsyncType.Blink, 1f) },
        };

        private static ShapeSets _sets;

        private ShapeSet     _set;
        private Transform[]  _bones;
        private Quaternion[] _restTurns;
        private Vector3[]    _restPlaces;
        private Vector3[]    _turns, _moves, _closingTurns, _closingMoves;
        private float[]      _words, _mood, _weights;
        private readonly Dictionary<LipsyncType, int[]> _shapesOfType = new();
        private int[]        _eyes;

        private FaceMood _currentMood;
        private float    _singing;        // how much the mouth does for the song, smoothed
        private float    _sinceSongBlink = NO_BLINK_TIME;
        private float    _nextBlink, _nextGaze;
        private Vector2  _gaze;

        /// <summary>
        /// Adds the component if the character has a face that can move. Must be called before anything has moved it.
        /// </summary>
        /// <returns>null if it does not, as in Lego Rock Band and the first Guitar Hero.</returns>
        public static FaceAnimator AddTo(VenueCharacter character)
        {
            var bones = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            foreach (var bone in character.GetComponentsInChildren<Transform>())
            {
                bones.TryAdd(bone.name, bone);
            }

            string name = bones.ContainsKey("Bone_Eyelid_Upper_L") ? "neversoft"
                : !bones.ContainsKey("bone_L-lid") ? null
                : character.CharacterGender == VocalGender.Female ? "harmonix_female" : "harmonix_male";
            if (name == null || !bones.ContainsKey("bone_jaw"))
            {
                return null;
            }

            var face = character.gameObject.AddComponent<FaceAnimator>();
            _sets ??= JsonUtility.FromJson<ShapeSets>(Resources.Load<TextAsset>("Band/faces").text);
            face.Initialize(_sets.sets.First(set => set.name == name), bones);
            return face;
        }

        private void Initialize(ShapeSet set, Dictionary<string, Transform> bones)
        {
            _set = set;
            _bones = set.bones.Select(bone => bones.GetValueOrDefault(bone)).ToArray();
            _restTurns = _bones.Select(bone => bone != null ? bone.localRotation : default).ToArray();
            _restPlaces = _bones.Select(bone => bone != null ? bone.localPosition : default).ToArray();
            _turns = new Vector3[_bones.Length];
            _moves = new Vector3[_bones.Length];
            _closingTurns = new Vector3[_bones.Length];
            _closingMoves = new Vector3[_bones.Length];
            _words = new float[set.shapes.Length];
            _mood = new float[set.shapes.Length];
            _weights = new float[set.shapes.Length];
            _eyes = new[] { Array.IndexOf(set.bones, "Bone_Eye_L"), Array.IndexOf(set.bones, "Bone_Eye_R") }
                .Where(eye => eye >= 0).ToArray();
            foreach (LipsyncType type in Enum.GetValues(typeof(LipsyncType)))
            {
                _shapesOfType[type] = Enumerable.Range(0, set.shapes.Length)
                    .Where(i => set.shapes[i].name == type.ToString()).ToArray();
            }

            _nextBlink = Random.Range(1f, 4f);
            _nextGaze = Random.Range(0.7f, 1.6f);
        }

        /// <summary>Sets how much of a shape the song asks for. It stays until it is set again.</summary>
        public void SetShape(LipsyncType type, float amount)
        {
            foreach (int shape in _shapesOfType[type])
            {
                _words[shape] = amount;
            }

            if (type == LipsyncType.Blink && amount > 0f)
            {
                _sinceSongBlink = 0f;
            }
        }

        public void ResetShapes() => Array.Clear(_words, 0, _words.Length);

        public void SetMood(FaceMood mood) => _currentMood = mood;

        private void LateUpdate() => Animate(Time.deltaTime);

        private void Animate(float deltaTime)
        {
            MixShapes(deltaTime);
            Blink(deltaTime);

            Array.Clear(_turns, 0, _turns.Length);
            Array.Clear(_moves, 0, _moves.Length);
            Array.Clear(_closingTurns, 0, _closingTurns.Length);
            Array.Clear(_closingMoves, 0, _closingMoves.Length);

            // Two shapes that each close the eyes only close them once
            float closing = 0f;
            for (int i = 0; i < _weights.Length; i++)
            {
                if (_set.shapes[i].kind == Kind.Lids)
                {
                    closing += Mathf.Max(0f, _weights[i] * _set.shapes[i].closing);
                }
            }

            float opening = 0f, mouthClosing = 0f;
            for (int i = 0; i < _weights.Length; i++)
            {
                var shape = _set.shapes[i];
                float weight = _weights[i];
                if (weight < 0.001f)
                {
                    continue;
                }

                if (shape.kind == Kind.Closes)
                {
                    mouthClosing += weight * shape.opening;
                    Add(shape, weight, _closingTurns, _closingMoves);
                    continue;
                }

                opening += weight * shape.opening;
                Add(shape, shape.kind == Kind.Lids && closing > 1f ? weight / closing : weight, _turns, _moves);
            }

            // A closed mouth is closed and no more
            float closed = mouthClosing < 0f && opening + mouthClosing < LIPS_PRESSED
                ? Mathf.Clamp01((LIPS_PRESSED - opening) / mouthClosing)
                : 1f;
            LookAround(deltaTime);
            for (int i = 0; i < _bones.Length; i++)
            {
                if (_bones[i] == null)
                {
                    continue;
                }

                var turn = Vector3.ClampMagnitude(_turns[i] + closed * _closingTurns[i], 0.95f);
                var rotation = new Quaternion(turn.x, turn.y, turn.z, Mathf.Sqrt(1f - turn.sqrMagnitude));
                _bones[i].localRotation = _set.turnsInParent ? rotation * _restTurns[i] : _restTurns[i] * rotation;
                _bones[i].localPosition = _restPlaces[i] + _moves[i] + closed * _closingMoves[i];
            }
        }

        /// <summary>The mouth and brows of a mood give way to those of the song.</summary>
        private void MixShapes(float deltaTime)
        {
            float singing = 0f;
            for (int i = 0; i < _words.Length; i++)
            {
                if (_set.shapes[i].kind is Kind.Mouth or Kind.Closes)
                {
                    singing += _words[i];
                }
            }

            _singing = Mathf.MoveTowards(_singing, Mathf.Clamp01(singing * 3f), WORD_SPEED * deltaTime);
            var mood = _currentMood == FaceMood.Rocking
                ? ROCKING_MOODS[(int) (Time.time / ROCKING_CHANGE + GetInstanceID() % 7 + 7) % ROCKING_MOODS.Length]
                : _currentMood;
            float step = Mathf.Min(MOOD_SPEED * deltaTime, 1f);
            for (int i = 0; i < _mood.Length; i++)
            {
                _mood[i] -= _mood[i] * step;
            }

            foreach (var (type, amount) in MOODS[mood])
            {
                foreach (int shape in _shapesOfType[type])
                {
                    _mood[shape] += amount * step;
                }
            }

            for (int i = 0; i < _weights.Length; i++)
            {
                bool isLids = _set.shapes[i].kind == Kind.Lids;
                _weights[i] = _words[i] + _mood[i] * (isLids ? 1f - 0.5f * _singing : 1f - _singing);
            }
        }

        private void Blink(float deltaTime)
        {
            _sinceSongBlink += deltaTime;
            _nextBlink -= deltaTime;
            if (_nextBlink > 0f || _sinceSongBlink < NO_BLINK_TIME)
            {
                return;
            }

            int frame = (int) (-_nextBlink / BLINK_FRAME);
            if (frame >= BLINK.Length)
            {
                _nextBlink = Random.Range(2f, 5f);
                return;
            }

            foreach (int shape in _shapesOfType[LipsyncType.Blink])
            {
                _weights[shape] = Mathf.Max(_weights[shape], BLINK[frame]);
            }
        }

        /// <summary>The eyes look ahead, and now and then a little aside.</summary>
        private void LookAround(float deltaTime)
        {
            _nextGaze -= deltaTime;
            if (_nextGaze <= 0f)
            {
                _nextGaze = Random.Range(1f, 2.8f);
                _gaze = Random.value < 0.55f ? Vector2.zero : new Vector2(Random.Range(-0.1f, 0.1f), Random.Range(-0.03f, 0.03f));
            }

            foreach (int eye in _eyes)
            {
                _turns[eye] += new Vector3(_gaze.x, 0f, _gaze.y);
            }
        }

        private static void Add(Shape shape, float weight, Vector3[] turns, Vector3[] moves)
        {
            for (int i = 0; i < turns.Length; i++)
            {
                turns[i] += weight * new Vector3(shape.turns[3 * i], shape.turns[3 * i + 1], shape.turns[3 * i + 2]);
                moves[i] += weight * new Vector3(shape.moves[3 * i], shape.moves[3 * i + 1], shape.moves[3 * i + 2]);
            }
        }
    }
}
