using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// Moves the bones of Rock Band's characters that sleeves and gloves are attached to. They are next to the arm bones, not
    /// below them, as that game turned them itself: along with the arm, sharing out how far the hand or the arm is twisted.
    /// </summary>
    public class TwistBones : MonoBehaviour
    {
        private class Arm
        {
            public Transform  Upper, Fore, Hand;
            public Transform  Upper1, Upper2, Fore1, Fore2; // the upper ones can be missing
            public Quaternion UpperRest, HandRest, Upper1Rest, Upper2Rest, Fore2Rest;
        }

        private List<Arm> _arms;

        /// <summary>Does nothing for characters without such bones. Must be called while they are in T-pose.</summary>
        public static void AddTo(Animator animator)
        {
            var bones = animator.GetComponentsInChildren<Transform>().ToLookup(bone => bone.name);
            var arms = new List<Arm>();
            foreach (string side in new[] { "L", "R" })
            {
                Transform Find(string name) => bones[$"bone_{side}-{name}"].FirstOrDefault();
                var arm = new Arm
                {
                    Upper = Find("upperArm"), Fore = Find("foreArm"), Hand = Find("hand"),
                    Upper1 = Find("upperTwist1"), Upper2 = Find("upperTwist2"),
                    Fore1 = Find("foreTwist1"), Fore2 = Find("foreTwist2"),
                };
                if (arm.Fore1 == null || arm.Fore2 == null || arm.Fore == null || arm.Fore1.parent != arm.Fore.parent)
                {
                    continue;
                }

                arm.UpperRest = arm.Upper.localRotation;
                arm.HandRest = arm.Hand.localRotation;
                arm.Fore2Rest = arm.Fore2.localRotation;
                if (arm.Upper1 != null)
                {
                    arm.Upper1Rest = Quaternion.Inverse(arm.UpperRest) * arm.Upper1.localRotation;
                    arm.Upper2Rest = arm.Upper2.localRotation;
                }

                arms.Add(arm);
            }

            if (arms.Count > 0)
            {
                animator.gameObject.AddComponent<TwistBones>()._arms = arms;
            }
        }

        private void LateUpdate()
        {
            foreach (var arm in _arms)
            {
                var twist = GetTwist(arm.HandRest, arm.Hand.localRotation);
                var third = Quaternion.Slerp(Quaternion.identity, twist, 1f / 3f);
                arm.Fore1.localRotation = arm.Fore.localRotation * third;
                arm.Fore2.localRotation = arm.Fore2Rest * third;
                if (arm.Upper1 != null)
                {
                    twist = GetTwist(arm.UpperRest, arm.Upper.localRotation);
                    arm.Upper1.localRotation = arm.Upper.localRotation * Quaternion.Inverse(twist) * arm.Upper1Rest;
                    arm.Upper2.localRotation = arm.Upper2Rest * Quaternion.Slerp(Quaternion.identity, twist, 0.5f);
                }
            }
        }

        /// <summary>The part of the rotation that is about the length of the bone, which is x.</summary>
        private static Quaternion GetTwist(Quaternion from, Quaternion to)
        {
            var change = Quaternion.Inverse(from) * to;
            return new Quaternion(change.x, 0f, 0f, change.w).normalized;
        }
    }
}
