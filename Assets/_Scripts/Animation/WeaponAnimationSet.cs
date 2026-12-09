using UnityEngine;

namespace Rambler.Anim
{
    //Everything a body does with one kind of weapon: walking and running with it, aiming on the move, low and tall cover,
    //and the upper-body shot and reload. Pack sets (pistol, SMG, shotgun) come from the TacticalMoves pack; the two
    //"own" sets are the original cover clips used for guns the pack has no clips for (rifles) and its pistol variants.
    //Generated from the Animator Controllers by Tools > Animation > Build Animation Sets; safe to edit by hand afterwards.
    [CreateAssetMenu(fileName = "Weapon Animation Set", menuName = "Rambler/Animation/Weapon Animation Set")]
    public class WeaponAnimationSet : ScriptableObject
    {
        [Tooltip("Fighter.PackAnimSet this set is for: 0 own clips, 1 pistol, 2 SMG, 3 shotgun, 4 rifle (Pro Rifle Pack).")]
        public int packSet;
        [Tooltip("Own sets only: the one-handed (pistol) variants of the cover clips.")]
        public bool oneHanded;

        [Header("Moving")]
        [Tooltip("Idle / walk / run, by ground speed (empty for own sets: the character's own walk is used).")]
        public LinearMix locomotion = new LinearMix();
        [Tooltip("Moving while aiming, any direction relative to the facing.")]
        public DirectionalMix aimMove = new DirectionalMix();

        [Header("Low cover (by cover variant)")]
        public AnimClip[] lowCoverHide = new AnimClip[0];
        public AnimClip[] lowCoverFire = new AnimClip[0];

        [Header("Tall cover (by cover variant)")]
        [Tooltip("Hiding with the open edge to the left.")]
        public AnimClip[] highCoverHideLeft = new AnimClip[0];
        [Tooltip("Hiding with the open edge to the right.")]
        public AnimClip[] highCoverHideRight = new AnimClip[0];
        public AnimClip highCoverShootLeft;
        public AnimClip highCoverShootRight;

        [Header("Upper body")]
        public AnimClip shoot;
        [Tooltip("The shot while leaning round a tall cover's right edge.")]
        public AnimClip shootLeanRight;
        [Tooltip("The shot while leaning round a tall cover's left edge.")]
        public AnimClip shootLeanLeft;
        public AnimClip reload;

        static AnimClip Pick(AnimClip[] clips, int variant) =>
            clips == null || clips.Length == 0 ? default : clips[Mathf.Clamp(variant, 0, clips.Length - 1)];

        public AnimClip LowCoverHide(int variant) => Pick(lowCoverHide, variant);
        public AnimClip LowCoverFire(int variant) => Pick(lowCoverFire, variant);
        public AnimClip HighCoverHide(bool openLeft, int variant) => Pick(openLeft ? highCoverHideLeft : highCoverHideRight, variant);
        public AnimClip HighCoverShoot(bool left) => left ? highCoverShootLeft : highCoverShootRight;
        public AnimClip Shoot(int pose) => pose == 1 ? shootLeanRight : pose == 2 ? shootLeanLeft : shoot;
        /// <summary>Has lean-out shots round tall cover (the rifle set steps out instead).</summary>
        public bool HasLeanShots => highCoverShootLeft.IsSet || highCoverShootRight.IsSet;
    }
}
