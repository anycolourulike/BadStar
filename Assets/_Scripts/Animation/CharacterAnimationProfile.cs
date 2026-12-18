using UnityEngine;

namespace Rambler.Anim
{
    //Everything about one kind of character's body animation that is not tied to a weapon: its own walks, unarmed aiming,
    //one-off actions, deaths and social idles, which weapon sets it uses, and how long its crossfades take.
    //A character with its own style (e.g. Hayes's walk) gets its own profile; the rest share one per group.
    //Generated from the Animator Controllers (and override controllers) by Tools > Animation > Build Animation Sets.
    [CreateAssetMenu(fileName = "Character Animation Profile", menuName = "Rambler/Animation/Character Animation Profile")]
    public class CharacterAnimationProfile : ScriptableObject
    {
        [Tooltip("The controller this was generated from (for reference).")]
        public RuntimeAnimatorController source;
        [Tooltip("Bones the upper-body layer (shoot / reload overlays) drives.")]
        public AvatarMask upperBodyMask;

        [Header("Moving")]
        [Tooltip("Idle / walk / sprint without a pack gun, by ground speed.")]
        public LinearMix unarmed = new LinearMix();
        [Tooltip("Guards: walking with their own pistol (WeaponPose 1). Empty: unarmed.")]
        public LinearMix ownPistol = new LinearMix();
        [Tooltip("Guards: walking with their own rifle (WeaponPose 2). Empty: unarmed.")]
        public LinearMix ownRifle = new LinearMix();
        [Tooltip("With a blade (melee weapon) in hand: idle / walk / run, by ground speed. Its run should be a real run near " +
                 "running pace (the unarmed sprint moves only 3.26 m/s, so at a 6 m/s run the feet slid). Empty: unarmed.")]
        public LinearMix meleeLocomotion = new LinearMix();
        [Tooltip("Aiming without a pack gun (fists, or a single aim pose).")]
        public DirectionalMix unarmedAim = new DirectionalMix();
        [Tooltip("Sneaking (a stealth plan): crouched idle / walk with empty hands, by ground speed.")]
        public LinearMix sneakUnarmed = new LinearMix();
        [Tooltip("Sneaking with a pistol or SMG.")]
        public LinearMix sneakPistol = new LinearMix();
        [Tooltip("Sneaking with a rifle or shotgun.")]
        public LinearMix sneakRifle = new LinearMix();
        public bool locomotionFootIK;
        public bool aimFootIK = true;

        [Header("Weapon sets")]
        public WeaponAnimationSet ownRifleSet;
        public WeaponAnimationSet ownPistolSet;
        public WeaponAnimationSet pistolSet;
        public WeaponAnimationSet smgSet;
        public WeaponAnimationSet shotgunSet;
        [Tooltip("Rifles (Pro Rifle Pack), pack set 4.")]
        public WeaponAnimationSet rifleSet;

        [Header("Crossfades (seconds)")]
        public float aimFadeIn = 0.2f;
        public float aimFadeOut = 0.2f;
        public float coverFadeIn = 0.25f;
        public float coverFadeOut = 0.25f;
        public float cornerShootFadeIn = 0.2f;
        public float cornerShootFadeOut = 0.2f;
        public float lowFireFadeIn = 0.2f;
        public float lowFireFadeOut = 0.2f;
        public float socialFade = 0.35f;
        [Tooltip("Running faster than this (clip scale) drops out of any one-off back to locomotion.")]
        public float sprintBreakOut = 4.5f;

        [Header("One-offs")]
        public ActionClip melee = new ActionClip();
        public ActionClip hit = new ActionClip();
        [Tooltip("A second hit reaction, picked at random half the time (empty: always the first).")]
        public ActionClip hitAlt = new ActionClip();
        public ActionClip[] deaths = new ActionClip[0];
        public ActionClip use = new ActionClip();
        public ActionClip shield = new ActionClip();
        public ActionClip pickUp = new ActionClip();
        public ActionClip pickUpHead = new ActionClip();
        public ActionClip roll = new ActionClip();
        public ActionClip throwGrenade = new ActionClip();
        public ActionClip empAttack = new ActionClip();
        public ActionClip launchDrone = new ActionClip();
        public ActionClip kneelDown = new ActionClip();
        public ActionClip kneelIdle = new ActionClip();
        public ActionClip standUp = new ActionClip();

        [Header("Drawing a gun (upper body, on a weapon change)")]
        [Tooltip("Rifles and shotguns: grabbed from the side.")]
        public DrawClip drawLong = new DrawClip();
        [Tooltip("Pistols and SMGs: drawn from the holster.")]
        public DrawClip drawShort = new DrawClip();

        [Header("Blade (a melee weapon with its own swing)")]
        [Tooltip("Cuts played in turn while the attacks keep coming; a pause starts again from the first.")]
        public SwingClip[] bladeSwings = new SwingClip[0];

        [Header("Guard social idles")]
        public ActionClip socialTalk = new ActionClip();
        public ActionClip socialListen = new ActionClip();
        public ActionClip socialSmoke = new ActionClip();

        /// <summary>The weapon set for Fighter.PackAnimSet (0 = own clips, one- or two-handed; 4 = rifle).</summary>
        public WeaponAnimationSet ForPackSet(int set, bool oneHanded)
        {
            switch (set)
            {
                case 1: return pistolSet;
                case 2: return smgSet;
                case 3: return shotgunSet;
                case 4: return rifleSet;
                default: return oneHanded ? ownPistolSet : ownRifleSet;
            }
        }

        /// <summary>The character's own walk for a guard WeaponPose (0 unarmed, 1 pistol, 2 rifle).</summary>
        /// <summary>The sneak walk for what's in hand (0 nothing or a blade, 1 pistol / SMG, 2 rifle / shotgun). Null if none.</summary>
        public LinearMix Sneak(int hands)
        {
            var m = hands == 1 && sneakPistol.IsSet ? sneakPistol : hands == 2 && sneakRifle.IsSet ? sneakRifle : sneakUnarmed;
            return m.IsSet ? m : null;
        }

        public LinearMix OwnLocomotion(int weaponPose) =>
            weaponPose == 1 && ownPistol.IsSet ? ownPistol : weaponPose == 2 && ownRifle.IsSet ? ownRifle : unarmed;

        /// <summary>The draw for a pack set (3 shotgun / 4 rifle: long; 1 pistol / 2 SMG: short). Null if none.</summary>
        public DrawClip DrawFor(int packSet)
        {
            var d = packSet >= 3 ? drawLong : packSet >= 1 ? drawShort : null;
            return d != null && d.IsSet ? d : null;
        }

        public ActionClip Death(int variant) =>
            deaths == null || deaths.Length == 0 ? null : deaths[Mathf.Clamp(variant - 1, 0, deaths.Length - 1)];
    }
}
