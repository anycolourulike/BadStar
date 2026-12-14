using UnityEngine;

namespace Rambler.Anim
{
    /// <summary>Optional abilities: what this character's animation set can show. Callers skip what is missing.</summary>
    public enum AnimFeature
    {
        LocoSpeed, LocoSet, Aiming, AimSet, AimPlayback,
        CoverLow, CoverLeft, CoverRight, CoverPeekLeft, CoverPeekRight, CoverPistol, CoverVariant, CoverLowFire, CoverWeapon,
        Social, WeaponPose, PackOverlay, PackShootPose,
        /// <summary>Rifles have their own weapon set (Pro Rifle Pack), held in the hand by Final IK (Fighter.PackAnimSet 4).</summary>
        RifleSet
    }

    //The one way gameplay code animates a character body. Gameplay scripts (Mover, Fighter, CoverUser, CoverKneelAim,
    //GrenadeThrower, Health, GuardSocial, EnemyAI, PlayerController, AIController, ActiveWeapon) say WHAT is happening;
    //the implementation decides how it is shown:
    //  MecanimCharacterAnimation  drives the character's Animator Controller parameters (the original setup);
    //  (next) an Animancer version that plays the clips from animation-set assets directly.
    //A character without one gets the Mecanim version added on first use (For).
    public abstract class CharacterAnimation : MonoBehaviour
    {
        /// <summary>This character's animation, adding the Mecanim one if it has none (null if it has no Animator).</summary>
        public static CharacterAnimation For(Component c)
        {
            if (c == null) return null;
            var a = c.GetComponent<CharacterAnimation>();
            if (a == null && c.GetComponent<Animator>() != null) a = c.gameObject.AddComponent<MecanimCharacterAnimation>();
            return a;
        }

        public abstract bool Has(AnimFeature feature);

        // ---------- Locomotion (Mover, every frame) ----------
        /// <summary>Playback rate of the walk/run clips (speed matching).</summary>
        public abstract void SetLocomotionPlayback(float playback);
        /// <summary>Which walk/run set: 0 unarmed, else the pack set of the gun in hand.</summary>
        public abstract void SetLocomotionSet(int set);
        /// <summary>Ground speed in the clips' own scale, blended over dampTime.</summary>
        public abstract void SetForwardSpeed(float speed, float dampTime);
        /// <summary>Sneaking (crouched idle / walk) with what's in hand (0 nothing or a blade, 1 pistol / SMG, 2 rifle / shotgun).
        /// Returns the crouch walk's speed in the clips' own scale, or 0 if this character has no sneak clips (it walks as normal).</summary>
        public virtual float SetSneaking(bool on, int hands) => 0f;
        /// <summary>Which aim-movement set (the gun's pack set).</summary>
        public abstract void SetAimSet(int set);
        /// <summary>Moving (or standing) while aiming: the directional aim set instead of plain locomotion.</summary>
        public abstract void SetAiming(bool aiming);
        /// <summary>Movement relative to the facing while aiming (x right, y forward), and its playback rate.</summary>
        public abstract void SetAimMove(Vector2 move, float playback);

        // ---------- Cover (CoverUser) ----------
        public abstract void SetCoverVariant(int variant);
        public abstract void SetCoverLowFire(bool kneelFire);
        /// <summary>Hiding low / hiding at a tall edge (left or right) / leaning out to shoot (left or right).</summary>
        public abstract void SetCoverPose(bool low, bool hideLeft, bool hideRight, bool shootLeft, bool shootRight);
        /// <summary>Which weapon's cover clips (pack set, 0 = own clips) and whether it is one-handed.</summary>
        public abstract void SetCoverWeapon(int set, bool pistol);

        // ---------- Pack shoot / reload overlays (CoverKneelAim) ----------
        /// <summary>One shot on the upper body: 0 standing, 1 leaning round a right edge, 2 a left edge.</summary>
        public abstract void PackShoot(int pose);
        public abstract void PackReload();
        /// <summary>Draws a gun of this pack set on the upper body. Returns false if there is no draw clip; otherwise the
        /// real seconds until the hand is at the holster (swap the gun then) and until the gun is up and ready.</summary>
        public virtual bool PackDraw(int packSet, out float grabDelay, out float readyDelay) { grabDelay = readyDelay = 0f; return false; }
        /// <summary>Keeps the overlay layer faded in while a shot or reload plays (every frame).</summary>
        public abstract void UpdatePackOverlay(float deltaTime);
        /// <summary>Is the body in (or heading into) one of these states?</summary>
        public abstract bool InState(int[] stateHashes);
        /// <summary>Leaning out to shoot: 0 no, 1 round a right edge, 2 round a left edge.</summary>
        public abstract int CornerShot();
        /// <summary>Is the body playing a TacticalMoves pack clip?</summary>
        public abstract bool PlayingPackClip();

        // ---------- Actions ----------
        public abstract void Hit();
        public abstract void CancelHit();
        /// <summary>One of the three deaths (1..3).</summary>
        public abstract void Die(int variant);
        public abstract void SetPlaybackSpeed(float speed);
        public abstract void EmpAttack();
        public abstract void Melee();
        /// <summary>Plays the throw; false if this character has no throw.</summary>
        public abstract bool Throw(string trigger);
        public abstract bool CanThrow(string trigger);
        /// <summary>A one-off has the arms (a grenade throw on the upper body): the gun IK, the lean and the shot and
        /// reload overlays leave them alone until it ends.</summary>
        public virtual bool UpperBodyBusy => false;
        /// <summary>Fades out a throw that is still playing (the thrower was cancelled, e.g. by death).</summary>
        public virtual void CancelThrow() { }
        public abstract void SetSocial(int activity);
        public abstract void SetWeaponPose(float pose);
        public abstract void Roll();
        public abstract void Use();
        public abstract void PickUp();
        public abstract void PickUpHead();
        public abstract void ReloadBody();
        /// <summary>A named one-off from level scripting (waypoint commands).</summary>
        public abstract void Command(string name);
        public abstract void PlayState(string state);

        // ---------- Controller and melee swing (Fighter) ----------
        /// <summary>The character's own controller (or null to keep the current one), with the punch swapped for this swing if any.</summary>
        public abstract void ApplyWeaponAnimations(RuntimeAnimatorController characterController, AnimationClip meleeSwing);

        // ---------- Weapon rig (Animation Rigging; goes when the rigs do) ----------
        public abstract void RigEquip(string weaponTitle);
        public abstract void RigTrigger(string trigger);
    }
}
