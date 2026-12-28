using System.Collections.Generic;
using UnityEngine;

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// Lets the braids and long hair of converted Guitar Hero characters hang and swing, which the original games left
    /// to Havok. The hair collides only with the character's own body.
    /// </summary>
    [DefaultExecutionOrder(100)] // the body has its final pose by then
    public class HairPhysics : MonoBehaviour
    {
        /// <summary>
        /// The games' spare bones, which take the role each model needs. Those that start at the head are hair, whatever
        /// they are called: Robert Trujillo's rear braids are Bone_ACC_Torso and Bone_ACC_Legs.
        /// </summary>
        private const string SPARE_BONE = "Bone_ACC_";

        private const float GRAVITY = 9.81f;
        private const float AIR_DRAG = 2f;        // share of the speed lost per second, as an exponent
        private const float CONTACT_DRAG = 8f;    // the same, on top, while lying on the body
        private const float STIFFNESS = 12f;      // how hard a kink between two bones is pulled straight, per second squared
        private const float MAX_STEP = 1f / 90f;
        private const float MAX_FRAME = 0.1f;     // after a hitch the hair goes on slowly rather than wildly
        private const float SETTLE_TIME = 1.5f;
        private const float TELEPORT_DISTANCE = 0.5f;
        private const float HAIR_THICKNESS = 0.02f;
        private const float OUTLIERS = 0.03f;

        // The hair bones are children of the head, but anything on them is left out
        private static readonly HumanBodyBones[] BODY =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
            HumanBodyBones.Neck, HumanBodyBones.Head, HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm,
            HumanBodyBones.RightLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
        };

        private static readonly (HumanBodyBones From, HumanBodyBones To)[] LIMBS =
        {
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm),
            (HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
            (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm),
            (HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
        };

        private class Strand
        {
            public Transform[]  Bones;
            public Quaternion[] RestRotations;
            /// <summary>From each bone to the next one, or to the tip, in the bone's own space.</summary>
            public Vector3[]    ToNext;
            public float[]      Lengths;
            /// <summary>Where the bones and the tip are, in the world. The first one is fixed to the head.</summary>
            public Vector3[]    Points;
            public Vector3[]    Velocities;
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

        private bool _settled;

        /// <summary>
        /// Adds the component if the character has such hair. Must be called in T-pose, from which the body is measured.
        /// </summary>
        public static void AddTo(Animator animator)
        {
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            var strands = new List<Strand>();
            foreach (Transform child in head)
            {
                if (IsSpare(child) && MakeStrand(child) is { } strand)
                {
                    strands.Add(strand);
                }
            }

            if (strands.Count == 0)
            {
                return;
            }

            var hair = animator.gameObject.AddComponent<HairPhysics>();
            hair._strands.AddRange(strands);
            hair.MeasureBody(animator);
        }

        private static bool IsSpare(Transform bone) =>
            bone.name.StartsWith(SPARE_BONE, System.StringComparison.OrdinalIgnoreCase);

        private static Strand MakeStrand(Transform root)
        {
            var bones = new List<Transform>();
            for (var bone = root; bone != null;)
            {
                bones.Add(bone);
                Transform next = null;
                foreach (Transform child in bone)
                {
                    if (IsSpare(child))
                    {
                        next = child;
                        break;
                    }
                }

                bone = next;
            }

            if (bones.Count < 2)
            {
                return null; // no way to tell where it points
            }

            int count = bones.Count;
            var strand = new Strand
            {
                Bones = bones.ToArray(),
                RestRotations = new Quaternion[count],
                ToNext = new Vector3[count],
                Lengths = new float[count],
                Points = new Vector3[count + 1],
                Velocities = new Vector3[count + 1],
            };
            for (int i = 0; i < count; i++)
            {
                strand.RestRotations[i] = bones[i].localRotation;
                // The last bone has nothing to point at, so its part is taken to go on like the one before
                strand.ToNext[i] = i < count - 1
                    ? bones[i + 1].localPosition
                    : bones[i].InverseTransformVector(bones[i].position - bones[i - 1].position);
            }

            return strand;
        }

        /// <summary>
        /// Fits capsules to the parts of the body that the hair can reach. All measures are in the character's own space.
        /// </summary>
        private void MeasureBody(Animator animator)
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
                CollectVertices(skin, owners, parts);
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

        /// <summary>Sorts the vertices by the part of the body that moves them. Loose parts such as hair do not count.</summary>
        private void CollectVertices(SkinnedMeshRenderer skin, Dictionary<Transform, HumanBodyBones> owners,
            Dictionary<HumanBodyBones, List<Vector3>> parts)
        {
            var mesh = skin.sharedMesh;
            var vertices = mesh.vertices;
            var weights = mesh.boneWeights;
            var bindPoses = mesh.bindposes;
            var bones = skin.bones;
            var lists = new List<Vector3>[bones.Length];
            var toCharacter = new Matrix4x4[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                var bone = bones[i];
                while (bone != null && !IsSpare(bone) && !owners.ContainsKey(bone))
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
            }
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
            float scale = transform.lossyScale.y;
            for (int i = 0; i < _body.Count; i++)
            {
                var capsule = _body[i];
                capsule.Start = capsule.StartBone.TransformPoint(capsule.LocalStart);
                capsule.Along = capsule.EndBone.TransformPoint(capsule.LocalEnd) - capsule.Start;
                capsule.Radius = capsule.LocalRadius * scale;
                _body[i] = capsule;
            }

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
            var fall = Vector3.down * (GRAVITY * scale * step);

            for (int s = 1; s <= steps; s++)
            {
                points[0] = Vector3.Lerp(from, to, (float) s / steps);
                for (int i = 1; i < points.Length; i++)
                {
                    var before = points[i];
                    float length = strand.Lengths[i - 1];
                    var velocity = strand.Velocities[i] * keptInAir + fall;
                    if (i > 1)
                    {
                        var straight = points[i - 1] + (points[i - 1] - points[i - 2]).normalized * length;
                        velocity += (straight - before) * (STIFFNESS * step);
                    }

                    var point = AtLength(points[i - 1], before + velocity * step, length);
                    bool touches = PushOut(ref point);
                    // Or the stretch between two points could cut through a shoulder
                    var middle = (points[i - 1] + point) / 2f;
                    var free = middle;
                    if (PushOut(ref free))
                    {
                        point += (free - middle) * 2f;
                        touches = true;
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

        private bool PushOut(ref Vector3 point)
        {
            bool touches = false;
            foreach (var capsule in _body)
            {
                float t = Vector3.Dot(point - capsule.Start, capsule.Along) / capsule.Along.sqrMagnitude;
                var nearest = capsule.Start + capsule.Along * Mathf.Clamp01(t);
                var away = point - nearest;
                if (away.sqrMagnitude < capsule.Radius * capsule.Radius)
                {
                    point = nearest + away.normalized * capsule.Radius;
                    touches = true;
                }
            }

            return touches;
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
