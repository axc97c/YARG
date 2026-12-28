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
    /// with the animator and the IK, which holds on to the guitar. Singers hold the microphone at their mouth.
    /// </summary>
    public class BodyMoves : MonoBehaviour
    {
        private const float CHANGE_TIME = 0.5f; // from one move to the next, in seconds

        // How far the wrist is from the head when the hand is moved to be just as far as it was in the capture, for a body with
        // a human scale of 1. The arm is left alone when it is farther away.
        private const float SINGING_WRIST = 0.45f, FREE_WRIST = 0.6f;

        private const int FIRST_FINGER = 55; // in HumanTrait.MuscleName

        /// <summary>Between the animator's own output and that of the rig, which comes at 1000.</summary>
        private const ushort OUTPUT_ORDER = 500;

        private struct PoseJob : IAnimationJob
        {
            [ReadOnly] public NativeArray<float>        Pose;
            [ReadOnly] public NativeArray<MuscleHandle> Muscles;

            // Moved here and not on its transform, as the rig wouldn't see that and leave the hands where it was
            public TransformStreamHandle Instrument;
            public Vector3               InstrumentPlace;
            public Quaternion            InstrumentTurn;

            // For singers, whose arms are not as long as those of the captured one
            public TransformStreamHandle Head;
            public AvatarIKGoal          Hand;
            public Vector3               WristFromHead;
            public float                 WristWeight;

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

                if (Head.IsValid(stream))
                {
                    // The goals are still those of the animation below, which has its feet and hands elsewhere
                    for (var goal = AvatarIKGoal.LeftFoot; goal <= AvatarIKGoal.RightHand; goal++)
                    {
                        human.SetGoalPosition(goal, human.GetGoalPositionFromPose(goal));
                        human.SetGoalRotation(goal, human.GetGoalRotationFromPose(goal));
                        human.SetGoalWeightPosition(goal, 0f);
                        human.SetGoalWeightRotation(goal, 0f);
                    }

                    human.SetGoalPosition(Hand, Head.GetPosition(stream) + Head.GetRotation(stream) * WristFromHead);
                    human.SetGoalWeightPosition(Hand, WristWeight);
                    human.SolveIK();
                }
            }
        }

        private List<(double Time, BandMove Move)> _moves;
        private BandShow                           _show;

        private PlayableGraph             _graph;
        private AnimationScriptPlayable   _playable;
        private NativeArray<float>        _pose;
        private NativeArray<MuscleHandle> _muscles;

        private bool    _isSinger;
        private int     _held; // where the values about the guitar or microphone start
        private float[] _current;
        private float[] _previous;
        private float[] _scratch;

        private Transform  _instrument;
        private Vector3    _instrumentPlace;
        private Quaternion _instrumentTurn;
        private Quaternion _hipsInTPose;
        private float      _instrumentScale;

        private Transform              _microphone;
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

            _isSinger = character.Type == VenueCharacter.CharacterType.Vocals;
            int[] muscles = BandMove.GetMuscles(_isSinger);
            int values = BandMove.GetValueCount(_isSinger);
            _held = muscles.Length + 7;
            _current = new float[values];
            _previous = new float[values];
            _scratch = new float[values];

            var animator = character.GetComponent<Animator>();
            _rig = character.RigController;
            _humanScale = animator.humanScale;
            var handles = new MuscleHandle[MuscleHandle.muscleHandleCount];
            MuscleHandle.GetMuscleHandles(handles);
            _pose = new NativeArray<float>(values, Allocator.Persistent);
            _muscles = new NativeArray<MuscleHandle>(muscles
                .Select(i => handles.First(handle => handle.name == GetHandleName(i))).ToArray(), Allocator.Persistent);

            if (_isSinger)
            {
                _microphone = character.Microphone;
                _hands = new[]
                {
                    animator.GetBoneTransform(HumanBodyBones.LeftHand), animator.GetBoneTransform(HumanBodyBones.RightHand),
                };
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
                Head = _isSinger ? animator.BindStreamTransform(animator.GetBoneTransform(HumanBodyBones.Head)) : default,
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
                BandMove.Blend(_previous, _current, Mathf.SmoothStep(0f, 1f, change), _current, _isSinger);
            }

            Normalize(_current, _held - 4);
            Normalize(_current, _held + 3);
            _pose.CopyFrom(_current);
            MoveInstrument();
            MoveSingingHand();
        }

        private void MoveSingingHand()
        {
            if (!_isSinger)
            {
                return;
            }

            var wrist = new Vector3(_current[_held + 7], _current[_held + 8], _current[_held + 9]);
            var job = _playable.GetJobData<PoseJob>();
            job.Hand = _current[_held + 10] > 0.5f ? AvatarIKGoal.RightHand : AvatarIKGoal.LeftHand;
            job.WristFromHead = Quaternion.Inverse(_rig.HeadInTPose) * wrist * (_humanScale * transform.lossyScale.y);
            job.WristWeight = Mathf.InverseLerp(FREE_WRIST, SINGING_WRIST, wrist.magnitude);
            _playable.SetJobData(job);
        }

        // The microphone goes along with whichever hand has it, once the body is posed
        private void LateUpdate()
        {
            if (_microphone == null)
            {
                return;
            }

            bool isRight = _current[_held + 10] > 0.5f;
            var hand = _hands[isRight ? 1 : 0];
            var calibration = isRight ? _rig.RightHandCalibration : _rig.LeftHandCalibration;
            var turn = calibration.ToCanonicalRotation(hand.rotation);
            var place = new Vector3(_current[_held], _current[_held + 1], _current[_held + 2]);
            _microphone.SetPositionAndRotation(hand.position + turn * place * calibration.PalmLength, turn *
                new Quaternion(_current[_held + 3], _current[_held + 4], _current[_held + 5], _current[_held + 6]));
        }

        private void Sample(int index, double time, float[] pose)
        {
            var (start, move) = _moves[index];
            move.Sample(move.Tempo > 0 ? _show.GetMoveTime(move.Tempo, start, time) : time - start, pose, _scratch);
        }

        private void MoveInstrument()
        {
            if (_instrument == null)
            {
                return;
            }

            int at = _held;
            var move = new Vector3(_current[at], _current[at + 1], _current[at + 2]);
            var turn = new Quaternion(_current[at + 3], _current[at + 4], _current[at + 5], _current[at + 6]);
            var toHips = Quaternion.Inverse(_hipsInTPose);
            turn = toHips * turn * _hipsInTPose;
            var job = _playable.GetJobData<PoseJob>();
            job.InstrumentPlace = turn * _instrumentPlace + toHips * move * _instrumentScale;
            job.InstrumentTurn = turn * _instrumentTurn;
            _playable.SetJobData(job);
        }

        private static void Normalize(float[] pose, int at)
        {
            var turn = new Quaternion(pose[at], pose[at + 1], pose[at + 2], pose[at + 3]).normalized;
            (pose[at], pose[at + 1], pose[at + 2], pose[at + 3]) = (turn.x, turn.y, turn.z, turn.w);
        }

        private void OnDestroy()
        {
            _graph.Destroy();
            _pose.Dispose();
            _muscles.Dispose();
        }
    }
}
