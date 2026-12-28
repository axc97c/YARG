using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UniVRM10;

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// Lets the hair and loose clothes of converted characters swing, which the original games simulated too. They collide
    /// only with the character's own body.
    /// </summary>
    [DefaultExecutionOrder(100)] // the body has its final pose by then
    public class HairPhysics : MonoBehaviour
    {
        /// <summary>
        /// The bones of hair and loose clothes in the games' models. Guitar Hero has spare bones that take the role each
        /// model needs: Robert Trujillo's rear braids are Bone_ACC_Torso and Bone_ACC_Legs. In Guitar Hero 3 they are only
        /// known by the checksums of their names, bone_acc_01 to bone_acc_15. bone_hair is the scalp, which stays put.
        /// </summary>
        private static readonly Regex LOOSE = new(@"^(bone_acc_.*|bip01 ponytail\d+|bone_(torso|legs)[-_].*" +
            @"|bone_(?!hair$).*(hair|bang|beard|chain|necklace|scarf|earring|lantern|skirt|coat|jacket|sleeve|bell|wing|cloak|hem_).*" +
            "|b8ca856b|21c3d4d1|56c4e447|c8a071e4|bfa74172|26ae10c8|51a9205e|c1163dcf|b6110d59|d6d684bc|a1d1b42a" +
            "|38d8e590|4fdfd506|d1bb40a5|a6bc7033)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The same in Lego Rock Band, where such a bone directly on the head is the wig as a whole.</summary>
        private static readonly Regex LOOSE_LEGO = new(@"^(joint[A-D]?\d*|.*_J[A-D](Rt|Lf|Rf)?_\d+|.*halehair_\d+[a-d])$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private const float GRAVITY = 9.81f;
        private const float AIR_DRAG = 2f;        // share of the speed lost per second, as an exponent
        private const float CONTACT_DRAG = 8f;    // the same, on top, while lying on the body
        private const float STIFFNESS = 12f;      // how hard a kink between two bones is pulled straight, per second squared
        // How hard shaped parts are pulled back to their shape. Long ones are softer, so that gravity can take over.
        private const float SHAPE_STIFFNESS = 4f;
        private const float MAX_SHAPE_STIFFNESS = 40f;
        private const float MAX_BEND = 70f;       // how far they can get from it, in degrees
        private const float LONG_HAIR = 0.5f;
        private const float MIN_REACH = 0.02f;    // from a bone to the middle of what it moves. Less has nothing to swing,
        private const float MAX_REACH = 0.5f;     // and with more the bone was never put in its place
        private const float PULL = 0.9f;          // share of the pull of what hangs on it that a point feels. The loss keeps it stable
        private const float MAX_STEP = 1f / 90f;
        private const float MAX_FRAME = 0.1f;     // after a hitch the hair goes on slowly rather than wildly
        private const float SETTLE_TIME = 1.5f;
        private const float TELEPORT_DISTANCE = 0.5f;
        private const float HAIR_THICKNESS = 0.02f;
        private const float OUTLIERS = 0.03f;

        private static readonly HumanBodyBones[] BODY =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
            HumanBodyBones.Neck, HumanBodyBones.Head, HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm,
            HumanBodyBones.RightLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
        };

        private static readonly (HumanBodyBones From, HumanBodyBones To)[] LIMBS =
        {
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm),
            (HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
            (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm),
            (HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
            (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg),
            (HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
            (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg),
            (HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot),
        };

        private class Strand
        {
            public Transform[]  Bones;
            public Quaternion[] RestRotations;
            /// <summary>From each bone to the next one, or to the tip, in the bone's own space.</summary>
            public Vector3[]    ToNext;
            public float[]      Lengths;
            /// <summary>Where the bones and the tip are, in the world. The first one is fixed to the body.</summary>
            public Vector3[]    Points;
            public Vector3[]    Velocities;

            /// <summary>
            /// Whether it hangs down whatever its model looks like, as long braids do, which are modelled sticking out.
            /// Everything else swings around the shape it was modelled in.
            /// </summary>
            public bool         Hangs;
            /// <summary>Which way each bone pointed when it was modelled, seen from the bone that the strand is on.</summary>
            public Vector3[]    Modelled;
            /// <summary>
            /// What kept each bone from falling then, as a share of gravity, seen from the same bone. The modelled shape already
            /// is what gravity made of it. A bone that hung down keeps the gravity along it, or a coat would not hang down when
            /// the body tilts. Zero for hair that points down, as a lot of it is modelled standing off.
            /// </summary>
            public Vector3[]    Support;
            /// <summary>How hard each bone is pulled back to that, per second squared.</summary>
            public float[]      Stiffness;
            /// <summary>
            /// How near each point, and the middle of the stretch before it, may come to each capsule: as near as it was
            /// modelled, if that is inside. Empty if it hangs.
            /// </summary>
            public float[]      Room, MiddleRoom;
        }

        /// <summary>A capsule between two points that are each fixed to a bone.</summary>
        private struct Capsule
        {
            public Transform StartBone, EndBone;
            public Vector3   LocalStart, LocalEnd;
            public float     LocalRadius;

            public Vector3 Start, Along;
            public float   Radius;
        }

        private readonly List<Strand>  _strands = new();
        private readonly List<Capsule> _body    = new();
        private readonly List<int>     _near    = new(); // the ones that the strand being moved can reach

        private bool _settled;

        /// <summary>
        /// Adds the component if the character has such parts. Must be called in T-pose, from which the body is measured.
        /// </summary>
        public static void AddTo(Animator animator)
        {
            if (animator.GetComponent<Vrm10Instance>() != null)
            {
                return; // a VRM model has physics of its own
            }

            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            var loose = new Dictionary<Transform, Vector4>();
            foreach (var bone in animator.GetComponentsInChildren<Transform>())
            {
                if (LOOSE.IsMatch(bone.name) || (LOOSE_LEGO.IsMatch(bone.name) && bone.parent != head))
                {
                    loose[bone] = default;
                }
            }

            if (loose.Count == 0)
            {
                return;
            }

            var hair = animator.gameObject.AddComponent<HairPhysics>();
            hair.MeasureBody(animator, loose);
            foreach (var bone in new List<Transform>(loose.Keys))
            {
                if (!loose.ContainsKey(bone.parent))
                {
                    hair.AddStrands(bone, loose, head);
                }
            }

            hair.enabled = hair._strands.Count > 0;
        }

        /// <summary>
        /// Makes a strand of the longest line of bones from the given one, and then of what branches off it, so that each
        /// strand comes after the one it is on.
        /// </summary>
        private void AddStrands(Transform root, Dictionary<Transform, Vector4> loose, Transform head)
        {
            var bones = new List<Transform>();
            for (var bone = root; bone != null;)
            {
                bones.Add(bone);
                Transform next = null;
                foreach (Transform child in bone)
                {
                    if (loose.ContainsKey(child) && (next == null || Depth(child, loose) > Depth(next, loose)))
                    {
                        next = child;
                    }
                }

                bone = next;
            }

            var branches = new List<Transform>();
            for (int i = 0; i < bones.Count; i++)
            {
                foreach (Transform child in bones[i])
                {
                    if (loose.ContainsKey(child) && (i == bones.Count - 1 || child != bones[i + 1]))
                    {
                        branches.Add(child);
                    }
                }
            }

            // Nothing shows where the last bone points but the middle of what it moves
            var last = bones[^1];
            var tip = (Vector3) loose[last] / Mathf.Max(loose[last].w, 0.001f);
            float reach = last.TransformVector(tip).magnitude / transform.lossyScale.y;
            var along = last.position - root.position;
            // Rock Band's hair is on a scalp and not on the head itself, and has a natural shape to keep
            bool isHangingHair = root.IsChildOf(head) && along.y < 0f;
            bool hangs = isHangingHair && root.parent == head &&
                along.magnitude * bones.Count / Mathf.Max(bones.Count - 1, 1) > LONG_HAIR * transform.lossyScale.y;
            if (hangs)
            {
                tip = last.InverseTransformVector(last.position - bones[^2].position);
            }
            else if (loose[last].w < 1f || reach is < MIN_REACH or > MAX_REACH)
            {
                bones.RemoveAt(bones.Count - 1);
                tip = last.localPosition;
            }

            // Some models have bones that were never put in their place
            bool isPlaced = bones.Count > 0 && tip != Vector3.zero;
            for (int i = 1; i < bones.Count; i++)
            {
                isPlaced &= bones[i].localPosition != Vector3.zero;
            }

            if (isPlaced)
            {
                _strands.Add(MakeStrand(bones, tip, hangs, isHangingHair));
            }

            foreach (var branch in branches)
            {
                AddStrands(branch, loose, head);
            }
        }

        private static int Depth(Transform bone, Dictionary<Transform, Vector4> loose)
        {
            int depth = 0;
            foreach (Transform child in bone)
            {
                if (loose.ContainsKey(child))
                {
                    depth = Mathf.Max(depth, Depth(child, loose));
                }
            }

            return depth + 1;
        }

        private Strand MakeStrand(List<Transform> bones, Vector3 tip, bool hangs, bool isHangingHair)
        {
            int count = bones.Count;
            var strand = new Strand
            {
                Bones = bones.ToArray(),
                RestRotations = new Quaternion[count],
                ToNext = new Vector3[count],
                Lengths = new float[count],
                Points = new Vector3[count + 1],
                Velocities = new Vector3[count + 1],
                Hangs = hangs,
            };
            for (int i = 0; i < count; i++)
            {
                strand.RestRotations[i] = bones[i].localRotation;
                strand.ToNext[i] = i < count - 1 ? bones[i + 1].localPosition : tip;
            }

            if (!hangs)
            {
                strand.Modelled = new Vector3[count];
                strand.Support = new Vector3[count];
                strand.Stiffness = new float[count];
                strand.Room = new float[(count + 1) * _body.Count];
                strand.MiddleRoom = new float[(count + 1) * _body.Count];
                PlaceCapsules();
                float scale = transform.lossyScale.y;
                float reach = 0f;
                for (int i = 1; i <= count; i++)
                {
                    var start = bones[i - 1].position;
                    var end = bones[i - 1].TransformPoint(strand.ToNext[i - 1]);
                    var toAnchor = Quaternion.Inverse(bones[0].parent.rotation);
                    strand.Modelled[i - 1] = toAnchor * (end - start).normalized;
                    var down = toAnchor * Vector3.down;
                    strand.Support[i - 1] = isHangingHair
                        ? Vector3.zero
                        : down - strand.Modelled[i - 1] * Mathf.Max(Vector3.Dot(down, strand.Modelled[i - 1]), 0f);
                    reach += (end - start).magnitude / scale;
                    strand.Stiffness[i - 1] = Mathf.Min(SHAPE_STIFFNESS / reach, MAX_SHAPE_STIFFNESS) / reach;
                    for (int c = 0; c < _body.Count; c++)
                    {
                        strand.Room[i * _body.Count + c] = FromAxis(end, _body[c]).magnitude / scale;
                        strand.MiddleRoom[i * _body.Count + c] = FromAxis((start + end) / 2f, _body[c]).magnitude / scale;
                    }
                }
            }

            return strand;
        }

        /// <summary>
        /// Fits capsules to the parts of the body that the hair can reach. All measures are in the character's own space.
        /// </summary>
        private void MeasureBody(Animator animator, Dictionary<Transform, Vector4> loose)
        {
            var parts = new Dictionary<HumanBodyBones, List<Vector3>>();
            var owners = new Dictionary<Transform, HumanBodyBones>();
            foreach (var bone in BODY)
            {
                parts[bone] = new List<Vector3>();
                if (animator.GetBoneTransform(bone) is { } found)
                {
                    owners[found] = bone;
                }
            }

            foreach (var skin in GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                CollectVertices(skin, owners, parts, loose);
            }

            Vector3 Joint(HumanBodyBones bone) =>
                transform.InverseTransformPoint(animator.GetBoneTransform(bone).position);

            var skull = Extent(parts[HumanBodyBones.Head]);
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            float radius = skull.extents.x;
            var upright = Vector3.up * Mathf.Max(skull.extents.y - radius, 0.01f);
            AddCapsule(head, skull.center - upright, head, skull.center + upright, radius);

            var torso = parts[HumanBodyBones.Spine];
            torso.AddRange(parts[HumanBodyBones.Chest]);
            torso.AddRange(parts[HumanBodyBones.UpperChest]);
            var trunk = Extent(torso);
            var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            var chest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
            chest = chest != null ? chest : animator.GetBoneTransform(HumanBodyBones.Chest);
            chest = chest != null ? chest : animator.GetBoneTransform(HumanBodyBones.Spine);
            radius = trunk.extents.z * 0.55f;
            foreach (var corner in new[] { (-1, -1), (-1, 1), (1, -1), (1, 1) }) // four, as a chest is rather flat
            {
                float x = trunk.center.x + corner.Item1 * Mathf.Max(trunk.extents.x - radius, 0f);
                float z = trunk.center.z + corner.Item2 * (trunk.extents.z - radius);
                AddCapsule(hips, new Vector3(x, Joint(HumanBodyBones.Hips).y, z),
                    chest, new Vector3(x, trunk.max.y - radius, z), radius);
            }

            foreach (var (from, to) in LIMBS)
            {
                var start = Joint(from);
                var end = Joint(to);
                AddCapsule(animator.GetBoneTransform(from), start, animator.GetBoneTransform(to), end,
                    Thickness(parts[from], start, end));
            }

            var left = Joint(HumanBodyBones.LeftUpperArm);
            var right = Joint(HumanBodyBones.RightUpperArm);
            AddCapsule(animator.GetBoneTransform(HumanBodyBones.LeftUpperArm), left,
                animator.GetBoneTransform(HumanBodyBones.RightUpperArm), right, (left - right).magnitude * 0.2f);
        }

        /// <summary>
        /// Sorts the vertices by the part of the body that moves them. For the loose parts it adds up where they are, seen
        /// from their bone, and their weight (w).
        /// </summary>
        private void CollectVertices(SkinnedMeshRenderer skin, Dictionary<Transform, HumanBodyBones> owners,
            Dictionary<HumanBodyBones, List<Vector3>> parts, Dictionary<Transform, Vector4> loose)
        {
            var mesh = skin.sharedMesh;
            var vertices = mesh.vertices;
            var weights = mesh.boneWeights;
            var bindPoses = mesh.bindposes;
            var bones = skin.bones;
            var lists = new List<Vector3>[bones.Length];
            var toCharacter = new Matrix4x4[bones.Length];
            var sums = new Vector4[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                var bone = bones[i];
                while (bone != null && !loose.ContainsKey(bone) && !owners.ContainsKey(bone))
                {
                    bone = bone.parent;
                }

                if (bone != null && owners.TryGetValue(bone, out var owner))
                {
                    lists[i] = parts[owner];
                    toCharacter[i] = transform.worldToLocalMatrix * bones[i].localToWorldMatrix * bindPoses[i];
                }
            }

            for (int i = 0; i < weights.Length; i++)
            {
                int bone = weights[i].boneIndex0;
                lists[bone]?.Add(toCharacter[bone].MultiplyPoint3x4(vertices[i]));

                AddUp(weights[i].boneIndex0, weights[i].weight0, vertices[i]);
                AddUp(weights[i].boneIndex1, weights[i].weight1, vertices[i]);
                AddUp(weights[i].boneIndex2, weights[i].weight2, vertices[i]);
                AddUp(weights[i].boneIndex3, weights[i].weight3, vertices[i]);
            }

            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] != null && loose.TryGetValue(bones[i], out var sum))
                {
                    var middle = bindPoses[i].MultiplyPoint3x4(sums[i] / Mathf.Max(sums[i].w, 0.001f)) * sums[i].w;
                    loose[bones[i]] = sum + new Vector4(middle.x, middle.y, middle.z, sums[i].w);
                }
            }

            void AddUp(int bone, float weight, Vector3 vertex) =>
                sums[bone] += new Vector4(vertex.x * weight, vertex.y * weight, vertex.z * weight, weight);
        }

        /// <summary>The space the vertices take up, without the outermost ones.</summary>
        private static Bounds Extent(List<Vector3> vertices)
        {
            Vector3 low = default, high = default;
            for (int axis = 0; axis < 3 && vertices.Count > 0; axis++)
            {
                var sorted = vertices.ConvertAll(v => v[axis]);
                sorted.Sort();
                low[axis] = sorted[(int) (sorted.Count * OUTLIERS)];
                high[axis] = sorted[(int) (sorted.Count * (1f - OUTLIERS))];
            }

            var extent = new Bounds();
            extent.SetMinMax(low, high);
            return extent;
        }

        private static float Thickness(List<Vector3> vertices, Vector3 start, Vector3 end)
        {
            float total = 0f;
            foreach (var vertex in vertices)
            {
                total += Vector3.Cross(vertex - start, (end - start).normalized).magnitude;
            }

            return vertices.Count > 0 ? total / vertices.Count : 0f;
        }

        private void AddCapsule(Transform startBone, Vector3 start, Transform endBone, Vector3 end, float radius)
        {
            _body.Add(new Capsule
            {
                StartBone = startBone, LocalStart = startBone.InverseTransformPoint(transform.TransformPoint(start)),
                EndBone = endBone, LocalEnd = endBone.InverseTransformPoint(transform.TransformPoint(end)),
                LocalRadius = radius + HAIR_THICKNESS,
            });
        }

        private void OnEnable() => _settled = false;

        private void LateUpdate()
        {
            if (Time.deltaTime > 0f)
            {
                Simulate(Mathf.Min(Time.deltaTime, MAX_FRAME));
            }
        }

        private void Simulate(float time)
        {
            PlaceCapsules();
            float scale = transform.lossyScale.y;
            foreach (var strand in _strands)
            {
                if (!_settled || (strand.Bones[0].position - strand.Points[0]).magnitude > TELEPORT_DISTANCE * scale)
                {
                    StartFromRestPose(strand);
                    Move(strand, SETTLE_TIME, scale);
                }

                Move(strand, time, scale);
                PoseBones(strand);
            }

            _settled = true;
        }

        private void PlaceCapsules()
        {
            float scale = transform.lossyScale.y;
            for (int i = 0; i < _body.Count; i++)
            {
                var capsule = _body[i];
                capsule.Start = capsule.StartBone.TransformPoint(capsule.LocalStart);
                capsule.Along = capsule.EndBone.TransformPoint(capsule.LocalEnd) - capsule.Start;
                capsule.Radius = capsule.LocalRadius * scale;
                _body[i] = capsule;
            }
        }

        private static void StartFromRestPose(Strand strand)
        {
            for (int i = 0; i < strand.Bones.Length; i++)
            {
                var bone = strand.Bones[i];
                bone.localRotation = strand.RestRotations[i];
                strand.Points[i] = bone.position;
                strand.Points[i + 1] = bone.TransformPoint(strand.ToNext[i]);
                strand.Lengths[i] = (strand.Points[i + 1] - strand.Points[i]).magnitude;
                strand.Velocities[i + 1] = Vector3.zero;
            }
        }

        private void Move(Strand strand, float time, float scale)
        {
            var points = strand.Points;
            var from = points[0];
            var to = strand.Bones[0].position;
            int steps = Mathf.CeilToInt(time / MAX_STEP);
            float step = time / steps;
            float keptInAir = Mathf.Exp(-AIR_DRAG * step);
            float keptOnBody = Mathf.Exp(-CONTACT_DRAG * step);
            var anchorVelocity = (to - from) / time;
            var anchor = strand.Bones[0].parent.rotation;
            float fall = GRAVITY * scale * step;

            float reach = (to - from).magnitude;
            foreach (float length in strand.Lengths)
            {
                reach += length;
            }

            _near.Clear();
            for (int c = 0; c < _body.Count; c++)
            {
                if (FromAxis(to, _body[c]).magnitude < _body[c].Radius + reach)
                {
                    _near.Add(c);
                }
            }

            for (int s = 1; s <= steps; s++)
            {
                points[0] = Vector3.Lerp(from, to, (float) s / steps);
                for (int i = 1; i < points.Length; i++)
                {
                    var before = points[i];
                    float length = strand.Lengths[i - 1];
                    var velocity = strand.Velocities[i];
                    var modelled = Vector3.zero;
                    if (!strand.Hangs)
                    {
                        // Pulled to its place on the body and not in line with the bone before, whose swing would add up.
                        // The drag is against moving other than the body does, and at half of what stops all swinging.
                        float stiffness = strand.Stiffness[i - 1];
                        modelled = anchor * strand.Modelled[i - 1];
                        velocity = anchorVelocity + (velocity - anchorVelocity) * Mathf.Exp(-Mathf.Sqrt(stiffness) * step) +
                            (Vector3.down - anchor * strand.Support[i - 1]) * fall + (points[i - 1] + modelled * length - before) * (stiffness * step);
                    }
                    else
                    {
                        velocity = velocity * keptInAir + Vector3.down * fall;
                        if (i > 1)
                        {
                            var straight = points[i - 1] + (points[i - 1] - points[i - 2]).normalized * length;
                            velocity += (straight - before) * (STIFFNESS * step);
                        }
                    }

                    var goal = before + velocity * step;
                    var point = AtLength(points[i - 1], goal, length);
                    if (i > 1)
                    {
                        // What it takes to hold a point pulls at the one before, or long strands whip themselves up
                        strand.Velocities[i - 1] -= (point - goal) * (PULL / step);
                    }

                    bool touches = PushOut(ref point, strand.Room, i, scale);
                    // Or the stretch between two points could cut through a shoulder
                    var middle = (points[i - 1] + point) / 2f;
                    var free = middle;
                    if (PushOut(ref free, strand.MiddleRoom, i, scale))
                    {
                        point += (free - middle) * 2f;
                        touches = true;
                    }

                    if (!strand.Hangs)
                    {
                        point = points[i - 1] + Vector3.RotateTowards(modelled, point - points[i - 1],
                            MAX_BEND * Mathf.Deg2Rad, 0f);
                    }

                    point = AtLength(points[i - 1], point, length);

                    points[i] = point;
                    // The body only stops the hair. Being pushed out of it must not fling the hair away.
                    strand.Velocities[i] = touches
                        ? Vector3.ClampMagnitude((point - before) / step, velocity.magnitude) * keptOnBody
                        : (point - before) / step;
                }
            }
        }

        private static Vector3 AtLength(Vector3 from, Vector3 to, float length) => from + (to - from).normalized * length;

        private bool PushOut(ref Vector3 point, float[] room, int index, float scale)
        {
            bool touches = false;
            foreach (int c in _near)
            {
                var capsule = _body[c];
                float radius = room == null
                    ? capsule.Radius
                    : Mathf.Min(capsule.Radius, room[index * _body.Count + c] * scale);
                var away = FromAxis(point, capsule);
                if (away.sqrMagnitude < radius * radius)
                {
                    point += away.normalized * (radius - away.magnitude);
                    touches = true;
                }
            }

            return touches;
        }

        private static Vector3 FromAxis(Vector3 point, in Capsule capsule)
        {
            float t = Vector3.Dot(point - capsule.Start, capsule.Along) / capsule.Along.sqrMagnitude;
            return point - capsule.Start - capsule.Along * Mathf.Clamp01(t);
        }

        private static void PoseBones(Strand strand)
        {
            for (int i = 0; i < strand.Bones.Length; i++)
            {
                var bone = strand.Bones[i];
                bone.localRotation = strand.RestRotations[i];
                bone.rotation = Quaternion.FromToRotation(bone.TransformVector(strand.ToNext[i]),
                    strand.Points[i + 1] - strand.Points[i]) * bone.rotation;
            }
        }
    }
}
