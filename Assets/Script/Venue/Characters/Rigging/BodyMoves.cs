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
    /// with the animator and the IK, which holds on to the guitar, unless they let go of it after a song. Singers hold the
    /// microphone at their mouth, or have it on a stand. Drummers only have moves when they don't play.
    /// </summary>
    public class BodyMoves : MonoBehaviour
    {
        private const float CHANGE_TIME = 0.5f; // from one move to the next, in seconds

        // How far the wrist is from the head when the hand is moved to be just as far as it was in the capture, for a body with
        // a human scale of 1. The arm is left alone when it is farther away.
        private const float SINGING_WRIST = 0.45f, FREE_WRIST = 0.6f;

        private const int FIRST_FINGER = 55; // in HumanTrait.MuscleName
        private const int FIRST_LEG = 15, FIRST_ARM = 31; // in BandMove.Layout.Muscles

        // How high the hips of the captured drummer were on the stool, for a body with a human scale of 1, and how much higher
        // they are when the feet can't be on the pedals any more
        private const float SEAT_HEIGHT = 0.548f, STANDING = 0.25f;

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

        /// <summary>A hand or foot, and what the rig ties it to: for a drummer a stick or pedal.</summary>
        private struct Limb
        {
            public TransformStreamHandle Tip, Target;
            public Quaternion            Grip; // of the tip, seen from the target

            /// <summary>Moves the target to where the pose has the limb, by this share, so that the rig leaves it there.</summary>
            public void Release(AnimationStream stream, float share, bool turns)
            {
                if (share <= 0f || !Target.IsValid(stream))
                {
                    return;
                }

                Target.SetPosition(stream, Vector3.Lerp(Target.GetPosition(stream), Tip.GetPosition(stream), share));
                if (turns)
                {
                    Target.SetRotation(stream, Quaternion.Slerp(Target.GetRotation(stream),
                        Tip.GetRotation(stream) * Quaternion.Inverse(Grip), share));
                }
            }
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

            // For drummers, how much of the body and of the hips and legs is from the move
            public bool                  HasSeat;
            public float                 Weight, WholeWeight;
            public Vector3               FromSeat;     // where the hips go
            public float                 SeatHeight;   // which that is for, and how much it counts instead of the stool here
            public float                 Standing;
            public Quaternion            BodyTurn;
            public TransformStreamHandle Hips;
            public Limb                  LeftHand, RightHand, LeftFoot, RightFoot;

            public void ProcessRootMotion(AnimationStream stream)
            {
            }

            public void ProcessAnimation(AnimationStream stream)
            {
                var human = stream.AsHuman();
                if (HasSeat)
                {
                    PoseDrummer(stream, human);
                    return;
                }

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

            private void PoseDrummer(AnimationStream stream, AnimationHumanStream human)
            {
                if (Weight <= 0f)
                {
                    return;
                }

                var hips = Hips.GetPosition(stream);
                var hipsTurn = Hips.GetRotation(stream);
                for (int i = 0; i < Muscles.Length; i++)
                {
                    float weight = i is >= FIRST_LEG and < FIRST_ARM ? WholeWeight : Weight;
                    human.SetMuscle(Muscles[i], Mathf.Lerp(human.GetMuscle(Muscles[i]), Pose[i], weight));
                }

                // The body is placed by its centre of mass, so the hips have moved along with the arms
                var kept = hipsTurn * Quaternion.Inverse(Hips.GetRotation(stream)) * human.bodyRotation;
                human.bodyRotation = Quaternion.Slerp(kept, BodyTurn, WholeWeight);
                var place = FromSeat + Vector3.up * ((SeatHeight - hips.y) * Standing);
                human.bodyPosition += hips + place * WholeWeight - Hips.GetPosition(stream);

                LeftHand.Release(stream, Weight, true);
                RightHand.Release(stream, Weight, true);
                LeftFoot.Release(stream, WholeWeight * Standing, false);
                RightFoot.Release(stream, WholeWeight * Standing, false);
            }

            private void Reach(AnimationStream stream, AnimationHumanStream human, AvatarIKGoal hand, Wrist wrist)
            {
                human.SetGoalPosition(hand, wrist.IsFromHead
                    ? Head.GetPosition(stream) + Head.GetRotation(stream) * wrist.Place
                    : wrist.Place);
                human.SetGoalWeightPosition(hand, wrist.Weight);
            }
        }

        private List<(double Time, BandMove Move)> _moves; // null where the animator does it
        private BandMove                           _losing;
        private BandShow                           _show;

        private PlayableGraph             _graph;
        private AnimationScriptPlayable   _playable;
        private NativeArray<float>        _pose;
        private NativeArray<MuscleHandle> _muscles;

        private BandMove.Layout _values;
        private float[]         _current;
        private float[]         _next;
        private float[]         _scratch;
        private float           _weight; // of the moves, against the animator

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
        public static BodyMoves AddTo(VenueCharacter character, BandShow show, List<(double Time, BandMove Move)> moves,
            BandMove losing)
        {
            var body = character.gameObject.AddComponent<BodyMoves>();
            body._losing = losing;
            body.Initialize(character, show, moves);
            return body;
        }

        private void Initialize(VenueCharacter character, BandShow show, List<(double Time, BandMove Move)> moves)
        {
            _show = show;
            _moves = moves;
            foreach (var (_, move) in moves)
            {
                move?.Load();
            }

            _losing.Load();
            _values = _losing.Values; // the same for all
            _current = new float[_values.Count];
            _next = new float[_values.Count];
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
            if (instrument != null && _values.Guitar >= 0)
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
                HasSeat = _values.Seat >= 0,
                Hips = animator.BindStreamTransform(animator.GetBoneTransform(HumanBodyBones.Hips)),
                LeftHand = Bind(_rig.LeftArm),
                RightHand = Bind(_rig.RightArm),
                LeftFoot = Bind(_rig.LeftLeg),
                RightFoot = Bind(_rig.RightLeg),
            });
            var output = AnimationPlayableOutput.Create(_graph, "Moves", animator);
            output.SetAnimationStreamSource(AnimationStreamSource.PreviousInputs);
            output.SetSortingOrder(OUTPUT_ORDER);
            output.SetSourcePlayable(_playable);
            SetPose(0);
            _graph.Play();
            return;

            Limb Bind((Transform Tip, Transform Target) limb) => _values.Seat < 0 || limb.Target == null ? default : new Limb
            {
                Tip = animator.BindStreamTransform(limb.Tip),
                Target = animator.BindStreamTransform(limb.Target.parent),
                Grip = limb.Target.localRotation,
            };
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

        /// <summary>
        /// Sets the pose for a time in the song, and for how long ago it was failed if it was. Nothing depends on what was
        /// before, so it can be any.
        /// </summary>
        public void SetPose(double time, double? failedFor = null)
        {
            int index = Math.Max(_moves.FindLastIndex(move => move.Time <= time), 0);
            float change = index > 0 ? Change(time - _moves[index].Time) : 1f;
            _weight = 0f;
            if (change < 1f)
            {
                Play(_moves[index - 1], time, 1f);
            }

            Play(_moves[index], time, change);
            if (failedFor != null)
            {
                Add(_losing, failedFor.Value, Change(failedFor.Value));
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
            MoveDrummer(ref job);
            if (_values.Holds >= 0)
            {
                _rig.SetHolds(_current[_values.Holds], _current[_values.Holds + 1]);
            }

            _playable.SetJobData(job);
        }

        private static float Change(double seconds) => Mathf.SmoothStep(0f, 1f, (float) seconds / CHANGE_TIME);

        private void Play((double Time, BandMove Move) played, double time, float share) => Add(played.Move,
            played.Move?.Tempo > 0 ? _show.GetMoveTime(played.Move.Tempo, played.Time, time) : time - played.Time, share);

        /// <summary>Plays a move, or the animator if there is none, with this share of what is there already.</summary>
        private void Add(BandMove move, double time, float share)
        {
            if (move == null)
            {
                _weight *= 1f - share;
                return;
            }

            move.Sample(time, _next, _scratch);
            if (_weight > 0f)
            {
                BandMove.Blend(_current, _next, share, _values);
            }

            (_current, _next) = (_next, _current);
            _weight = Mathf.Lerp(_weight, 1f, share);
        }

        private void MoveDrummer(ref PoseJob job)
        {
            if (_values.Seat < 0)
            {
                return;
            }

            var place = PlaceAt(_values.Seat);
            job.Weight = _weight;
            job.WholeWeight = _weight * _current[_values.Seat + 7];
            job.FromSeat = transform.TransformVector(place * _humanScale);
            job.SeatHeight = transform.TransformPoint(Vector3.up * (SEAT_HEIGHT * _humanScale)).y;
            job.Standing = Mathf.SmoothStep(0f, 1f, place.y / STANDING);
            job.BodyTurn = transform.rotation * TurnAt(_values.Seat + 3);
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
