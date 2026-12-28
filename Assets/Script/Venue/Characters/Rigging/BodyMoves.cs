using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Experimental.Animations;
using UnityEngine.Playables;
using YARG.Venue.Instruments;

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// Plays the original games' moves on the body of a band member, in time with the song. The hands of guitarists stay
    /// with the animator and the IK, which holds on to the guitar. Singers hold the microphone at their mouth, or have it on a
    /// stand.
    /// </summary>
    public class BodyMoves : MonoBehaviour
    {
        private const float CHANGE_TIME = 0.5f; // from one move to the next, in seconds

        // How far the wrist is from the head when the hand is moved to be just as far as it was in the capture, for a body with
        // a human scale of 1. The arm is left alone when it is farther away.
        private const float SINGING_WRIST = 0.45f, FREE_WRIST = 0.6f;

        private const int FIRST_FINGER = 55; // in HumanTrait.MuscleName

        private const string STAND_PREFAB_PATH = "Animations/Vocals/MicrophoneStand";

        /// <summary>Between the animator's own output and that of the rig, which comes at 1000.</summary>
        private const ushort OUTPUT_ORDER = 500;

        /// <summary>Where a hand has to be, seen from the head or else in the world.</summary>
        private struct Wrist
        {
            public bool    IsFromHead;
            public Vector3 Place;
            public float   Weight;
        }

        private struct PoseJob : IAnimationJob
        {
            [ReadOnly] public NativeArray<float>        Pose;
            [ReadOnly] public NativeArray<MuscleHandle> Muscles;

            // Moved here and not on its transform, as the rig wouldn't see that and leave the hands where it was
            public TransformStreamHandle Instrument;
            public Vector3               InstrumentPlace;
            public Quaternion            InstrumentTurn;

            // For singers, whose arms are not as long as those of the captured one
            public bool                  HasWrists;
            public Wrist                 LeftWrist, RightWrist;
            public TransformStreamHandle Head;

            public void ProcessRootMotion(AnimationStream stream)
            {
            }

            public void ProcessAnimation(AnimationStream stream)
            {
                var human = stream.AsHuman();
                for (int i = 0; i < Muscles.Length; i++)
                {
                    human.SetMuscle(Muscles[i], Pose[i]);
                }

                int at = Muscles.Length;
                human.bodyLocalPosition = new Vector3(Pose[at], Pose[at + 1], Pose[at + 2]);
                human.bodyLocalRotation = new Quaternion(Pose[at + 3], Pose[at + 4], Pose[at + 5], Pose[at + 6]);

                if (Instrument.IsValid(stream))
                {
                    Instrument.SetLocalPosition(stream, InstrumentPlace);
                    Instrument.SetLocalRotation(stream, InstrumentTurn);
                }

                if (HasWrists)
                {
                    // The goals are still those of the animation below, which has its feet and hands elsewhere
                    for (var goal = AvatarIKGoal.LeftFoot; goal <= AvatarIKGoal.RightHand; goal++)
                    {
                        human.SetGoalPosition(goal, human.GetGoalPositionFromPose(goal));
                        human.SetGoalRotation(goal, human.GetGoalRotationFromPose(goal));
                        human.SetGoalWeightPosition(goal, 0f);
                        human.SetGoalWeightRotation(goal, 0f);
                    }

                    Reach(stream, human, AvatarIKGoal.LeftHand, LeftWrist);
                    Reach(stream, human, AvatarIKGoal.RightHand, RightWrist);
                    human.SolveIK();
                }
            }

            private void Reach(AnimationStream stream, AnimationHumanStream human, AvatarIKGoal hand, Wrist wrist)
            {
                human.SetGoalPosition(hand, wrist.IsFromHead
                    ? Head.GetPosition(stream) + Head.GetRotation(stream) * wrist.Place
                    : wrist.Place);
                human.SetGoalWeightPosition(hand, wrist.Weight);
            }
        }

        private List<(double Time, BandMove Move)> _moves;
        private BandShow                           _show;

        private PlayableGraph             _graph;
        private AnimationScriptPlayable   _playable;
        private NativeArray<float>        _pose;
        private NativeArray<MuscleHandle> _muscles;

        private BandMove.Layout _values;
        private float[]         _current;
        private float[]         _previous;
        private float[]         _scratch;

        private Transform  _instrument;
        private Vector3    _instrumentPlace;
        private Quaternion _instrumentTurn;
        private Quaternion _hipsInTPose;
        private float      _instrumentScale;

        private Transform              _microphone;
        private Transform              _stand;
        private Transform              _standPole; // one unit long, from the foot up
        private Transform[]            _hands; // left and right
        private CharacterRigController _rig;
        private float                  _humanScale;

        /// <summary>Adds the component. Must be called once the character is complete.</summary>
        public static BodyMoves AddTo(VenueCharacter character, BandShow show, List<(double Time, BandMove Move)> moves)
        {
            var body = character.gameObject.AddComponent<BodyMoves>();
            body.Initialize(character, show, moves);
            return body;
        }

        private void Initialize(VenueCharacter character, BandShow show, List<(double Time, BandMove Move)> moves)
        {
            _show = show;
            _moves = moves;
            foreach (var (_, move) in moves)
            {
                move.Load();
            }

            _values = moves[0].Move.Values; // the same for all
            _current = new float[_values.Count];
            _previous = new float[_values.Count];
            _scratch = new float[_values.Count];

            var animator = character.GetComponent<Animator>();
            _rig = character.RigController;
            _humanScale = animator.humanScale;
            var handles = new MuscleHandle[MuscleHandle.muscleHandleCount];
            MuscleHandle.GetMuscleHandles(handles);
            _pose = new NativeArray<float>(_values.Count, Allocator.Persistent);
            _muscles = new NativeArray<MuscleHandle>(_values.Muscles
                .Select(i => handles.First(handle => handle.name == GetHandleName(i))).ToArray(), Allocator.Persistent);

            _microphone = character.Microphone;
            _hands = new[]
            {
                animator.GetBoneTransform(HumanBodyBones.LeftHand), animator.GetBoneTransform(HumanBodyBones.RightHand),
            };
            if (_values.Stand >= 0)
            {
                _stand = Instantiate(Resources.Load<GameObject>(STAND_PREFAB_PATH), transform).transform;
                _standPole = _stand.Find("Pole");
            }

            var instrument = character.GetComponentInChildren<GuitarInstrumentAnchors>();
            if (instrument != null)
            {
                var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                _instrument = instrument.transform;
                _instrumentPlace = _instrument.localPosition;
                _instrumentTurn = _instrument.localRotation;
                _hipsInTPose = _rig.HipsInTPose;
                _instrumentScale = _humanScale * transform.lossyScale.y / hips.lossyScale.y;
            }

            _graph = PlayableGraph.Create($"{name} moves");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            _playable = AnimationScriptPlayable.Create(_graph, new PoseJob
            {
                Pose = _pose,
                Muscles = _muscles,
                Instrument = _instrument != null ? animator.BindStreamTransform(_instrument) : default,
                HasWrists = _values.InHand >= 0 || _values.Wrists >= 0,
                Head = animator.BindStreamTransform(animator.GetBoneTransform(HumanBodyBones.Head)),
            });
            var output = AnimationPlayableOutput.Create(_graph, "Moves", animator);
            output.SetAnimationStreamSource(AnimationStreamSource.PreviousInputs);
            output.SetSortingOrder(OUTPUT_ORDER);
            output.SetSourcePlayable(_playable);
            SetPose(0);
            _graph.Play();
        }

        /// <summary>Muscles of fingers have another name here: "Left Index 1 Stretched" is "LeftHand.Index.1 Stretched".</summary>
        private static string GetHandleName(int muscle)
        {
            string name = HumanTrait.MuscleName[muscle];
            if (muscle < FIRST_FINGER)
            {
                return name;
            }

            string[] words = name.Split(' ', 3);
            return $"{words[0]}Hand.{words[1]}.{words[2]}";
        }

        /// <summary>Sets the pose for a time in the song. Nothing depends on what was before, so it can be any.</summary>
        public void SetPose(double time)
        {
            int index = Math.Max(_moves.FindLastIndex(move => move.Time <= time), 0);
            Sample(index, time, _current);
            float change = (float) (time - _moves[index].Time) / CHANGE_TIME;
            if (index > 0 && change < 1f)
            {
                Sample(index - 1, time, _previous);
                BandMove.Blend(_previous, _current, Mathf.SmoothStep(0f, 1f, change), _values);
            }

            foreach (int turn in _values.Turns)
            {
                var normal = TurnAt(turn).normalized;
                (_current[turn], _current[turn + 1], _current[turn + 2], _current[turn + 3]) = (normal.x, normal.y, normal.z, normal.w);
            }

            _pose.CopyFrom(_current);
            var job = _playable.GetJobData<PoseJob>();
            MoveInstrument(ref job);
            MoveWrists(ref job);
            _playable.SetJobData(job);
        }

        private Vector3 PlaceAt(int at) => new(_current[at], _current[at + 1], _current[at + 2]);

        private Quaternion TurnAt(int at) => new(_current[at], _current[at + 1], _current[at + 2], _current[at + 3]);

        /// <summary>The place in the world of something about the stand.</summary>
        private Vector3 StandPlaceAt(int at) =>
            transform.TransformPoint(PlaceAt(at) * _humanScale + Vector3.up * _rig.HeadHeightInTPose);

        private void MoveWrists(ref PoseJob job)
        {
            if (_values.Wrists >= 0)
            {
                int right = _values.Wrists + 4;
                job.LeftWrist = new Wrist { Place = StandPlaceAt(_values.Wrists), Weight = _current[_values.Wrists + 3] };
                job.RightWrist = new Wrist { Place = StandPlaceAt(right), Weight = _current[right + 3] };
            }
            else if (_values.InHand >= 0)
            {
                var place = PlaceAt(_values.InHand + 7);
                var wrist = new Wrist
                {
                    IsFromHead = true,
                    Place = Quaternion.Inverse(_rig.HeadInTPose) * place * (_humanScale * transform.lossyScale.y),
                    Weight = Mathf.InverseLerp(FREE_WRIST, SINGING_WRIST, place.magnitude),
                };
                bool isRight = _current[_values.InHand + 10] > 0.5f;
                job.LeftWrist = isRight ? default : wrist;
                job.RightWrist = isRight ? wrist : default;
            }
        }

        // Once the body is posed
        private void LateUpdate()
        {
            if (_stand != null)
            {
                var foot = transform.TransformPoint(PlaceAt(_values.Stand + 7) * _humanScale);
                var pole = StandPlaceAt(_values.Stand + 10) - foot;
                _stand.SetPositionAndRotation(foot, Quaternion.FromToRotation(Vector3.up, pole));
                _standPole.localScale = new Vector3(1f, pole.magnitude / _stand.lossyScale.y, 1f);
            }

            if (_microphone == null)
            {
                return;
            }

            if (_values.Stand >= 0)
            {
                _microphone.SetPositionAndRotation(StandPlaceAt(_values.Stand), transform.rotation * TurnAt(_values.Stand + 3));
            }
            else if (_values.InHand >= 0)
            {
                // It goes along with whichever hand has it
                bool isRight = _current[_values.InHand + 10] > 0.5f;
                var hand = _hands[isRight ? 1 : 0];
                var calibration = isRight ? _rig.RightHandCalibration : _rig.LeftHandCalibration;
                var turn = calibration.ToCanonicalRotation(hand.rotation);
                _microphone.SetPositionAndRotation(hand.position + turn * PlaceAt(_values.InHand) * calibration.PalmLength,
                    turn * TurnAt(_values.InHand + 3));
            }
        }

        private void Sample(int index, double time, float[] pose)
        {
            var (start, move) = _moves[index];
            move.Sample(move.Tempo > 0 ? _show.GetMoveTime(move.Tempo, start, time) : time - start, pose, _scratch);
        }

        private void MoveInstrument(ref PoseJob job)
        {
            if (_instrument == null)
            {
                return;
            }

            var toHips = Quaternion.Inverse(_hipsInTPose);
            var turn = toHips * TurnAt(_values.Guitar + 3) * _hipsInTPose;
            job.InstrumentPlace = turn * _instrumentPlace + toHips * PlaceAt(_values.Guitar) * _instrumentScale;
            job.InstrumentTurn = turn * _instrumentTurn;
        }

        private void OnDestroy()
        {
            _graph.Destroy();
            _pose.Dispose();
            _muscles.Dispose();
        }
    }
}
