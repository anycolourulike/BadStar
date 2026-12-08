using UnityEngine;

namespace Rambler.Combat
{
    //Directions in a humanoid's right hand that mean the same thing on every skeleton, whatever way its bones are rolled.
    //Read from the avatar's T-pose: palm down, arm out to the character's right, thumb forward.
    public static class HandFrame
    {
        /// <summary>The right hand's finger and thumb directions in the hand bone's own space.</summary>
        public static bool RightHandAxes(Animator anim, out Vector3 fingersLocal, out Vector3 thumbLocal)
        {
            fingersLocal = thumbLocal = Vector3.zero;
            if (anim == null || anim.avatar == null || !anim.isHuman) return false;
            Transform hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            if (hand == null) return false;
            var rest = new System.Collections.Generic.Dictionary<string, Quaternion>();
            foreach (var sb in anim.avatar.humanDescription.skeleton) rest[sb.name] = sb.rotation;
            if (!rest.ContainsKey(hand.name)) return false;
            //Hand rotation relative to the character root in the T-pose
            Quaternion q = Quaternion.identity;
            for (Transform t = hand; t != null && t != anim.transform; t = t.parent)
                q = (rest.TryGetValue(t.name, out var r) ? r : t.localRotation) * q;
            Quaternion inv = Quaternion.Inverse(q);
            fingersLocal = (inv * Vector3.right).normalized;
            thumbLocal = Vector3.ProjectOnPlane(inv * Vector3.forward, fingersLocal).normalized;
            return thumbLocal != Vector3.zero;
        }

        /// <summary>A point in the middle of the right palm (world space), scaled to this character's forearm.</summary>
        public static bool RightPalm(Animator anim, float along, float outward, out Vector3 palm)
        {
            palm = Vector3.zero;
            if (!RightHandAxes(anim, out Vector3 f, out Vector3 th)) return false;
            Transform hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            Transform lower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            if (lower == null) return false;
            float forearm = Vector3.Distance(lower.position, hand.position);
            Vector3 fingers = (hand.rotation * f).normalized;
            Vector3 palmSide = Vector3.Cross(fingers, (hand.rotation * th).normalized).normalized; //Right hand: fingers x thumb = palm
            palm = hand.position + fingers * (along * forearm) + palmSide * (outward * forearm);
            return true;
        }
    }
}
