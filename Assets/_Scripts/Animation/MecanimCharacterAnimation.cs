using System.Collections.Generic;
using UnityEngine;

namespace Rambler.Anim
{
    //CharacterAnimation on the character's Animator Controller: each call sets the same parameters the gameplay
    //scripts used to set themselves (Player Controller / MeatBot Law and their override controllers).
    [DisallowMultipleComponent]
    public class MecanimCharacterAnimation : CharacterAnimation
    {
        static readonly int LocoSpeedHash = Animator.StringToHash("LocoSpeed");
        static readonly int LocoSetHash = Animator.StringToHash("LocoSet");
        static readonly int ForwardSpeedHash = Animator.StringToHash("forwardSpeed");
        static readonly int AimingHash = Animator.StringToHash("Aiming");
        static readonly int AimSetHash = Animator.StringToHash("AimSet");
        static readonly int MoveXHash = Animator.StringToHash("MoveX");
        static readonly int MoveZHash = Animator.StringToHash("MoveZ");
        static readonly int AimPlaybackHash = Animator.StringToHash("AimPlayback");

        static readonly int InCoverLowHash = Animator.StringToHash("InCoverLow");
        static readonly int StandCoverLeftHash = Animator.StringToHash("StandCoverLeft");
        static readonly int StandCoverRightHash = Animator.StringToHash("StandCoverRight");
        static readonly int CoverPeekLeftHash = Animator.StringToHash("CoverPeekLeft");
        static readonly int CoverPeekRightHash = Animator.StringToHash("CoverPeekRight");
        static readonly int CoverPistolHash = Animator.StringToHash("CoverPistol");
        static readonly int CoverVariantHash = Animator.StringToHash("CoverVariant");
        static readonly int CoverLowFireHash = Animator.StringToHash("CoverLowFire");
        static readonly int CoverWeaponHash = Animator.StringToHash("CoverWeapon");

        static readonly int PackShootHash = Animator.StringToHash("PackShoot");
        static readonly int PackReloadHash = Animator.StringToHash("PackReload");
        static readonly int PackShootPoseHash = Animator.StringToHash("PackShootPose");
        static readonly int PackShootState = Animator.StringToHash("Pack Shoot");
        static readonly int PackReloadState = Animator.StringToHash("Pack Reload");
        static readonly int CornerShootR = Animator.StringToHash("Corner Shoot R");
        static readonly int CornerShootL = Animator.StringToHash("Corner Shoot L");

        static readonly int HitHash = Animator.StringToHash("HitAnim");
        static readonly int HitVariantHash = Animator.StringToHash("HitVariant");
        static readonly int EmpHash = Animator.StringToHash("EMPAttack");
        static readonly int MeleeHash = Animator.StringToHash("meleeAttack");
        static readonly int SocialHash = Animator.StringToHash("Social");
        static readonly int WeaponPoseHash = Animator.StringToHash("WeaponPose");
        static readonly int RollHash = Animator.StringToHash("Roll");
        static readonly int UseHash = Animator.StringToHash("use");
        static readonly int PickUpHash = Animator.StringToHash("pickUp");
        static readonly int PickUpHeadHash = Animator.StringToHash("PicKUPHead");
        static readonly int ReloadHash = Animator.StringToHash("Reload");
        static readonly int[] DieHashes = { Animator.StringToHash("Die1"), Animator.StringToHash("Die2"), Animator.StringToHash("Die3") };

        Animator anim;
        Animator rig;
        RuntimeAnimatorController scannedFor;
        readonly Dictionary<int, AnimatorControllerParameterType> parameters = new Dictionary<int, AnimatorControllerParameterType>();
        int upperLayer = -1;

        Animator Anim
        {
            get
            {
                if (anim == null) anim = GetComponent<Animator>();
                return anim;
            }
        }

        //The parameters of whatever controller is on the animator now (looked up again when it changes)
        void Scan()
        {
            var a = Anim;
            var c = a != null ? a.runtimeAnimatorController : null;
            if (c == scannedFor && parameters.Count > 0) return;
            scannedFor = c;
            parameters.Clear();
            upperLayer = -1;
            if (a == null || c == null) return;
            foreach (var p in a.parameters) parameters[p.nameHash] = p.type;
            upperLayer = a.GetLayerIndex("Pack Upper");
        }

        bool HasParam(int hash)
        {
            Scan();
            return parameters.ContainsKey(hash);
        }

        void SetTrigger(int hash) { if (HasParam(hash)) anim.SetTrigger(hash); }
        void SetBool(int hash, bool v) { if (HasParam(hash)) anim.SetBool(hash, v); }
        void SetFloat(int hash, float v) { if (HasParam(hash)) anim.SetFloat(hash, v); }

        public override bool Has(AnimFeature feature)
        {
            switch (feature)
            {
                case AnimFeature.LocoSpeed: return HasParam(LocoSpeedHash);
                case AnimFeature.LocoSet: return HasParam(LocoSetHash);
                case AnimFeature.Aiming: return HasParam(AimingHash);
                case AnimFeature.AimSet: return HasParam(AimSetHash);
                case AnimFeature.AimPlayback: return HasParam(AimPlaybackHash);
                case AnimFeature.CoverLow: return HasParam(InCoverLowHash);
                case AnimFeature.CoverLeft: return HasParam(StandCoverLeftHash);
                case AnimFeature.CoverRight: return HasParam(StandCoverRightHash);
                case AnimFeature.CoverPeekLeft: return HasParam(CoverPeekLeftHash);
                case AnimFeature.CoverPeekRight: return HasParam(CoverPeekRightHash);
                case AnimFeature.CoverPistol: return HasParam(CoverPistolHash);
                case AnimFeature.CoverVariant: return HasParam(CoverVariantHash);
                case AnimFeature.CoverLowFire: return HasParam(CoverLowFireHash);
                case AnimFeature.CoverWeapon: return HasParam(CoverWeaponHash);
                case AnimFeature.Social: return HasParam(SocialHash);
                case AnimFeature.WeaponPose: return HasParam(WeaponPoseHash);
                case AnimFeature.PackOverlay: Scan(); return upperLayer >= 0;
                case AnimFeature.PackShootPose: return HasParam(PackShootPoseHash);
            }
            return false;
        }

        // ---------- Locomotion ----------
        public override void SetLocomotionPlayback(float playback) => SetFloat(LocoSpeedHash, playback);
        public override void SetLocomotionSet(int set) => SetFloat(LocoSetHash, set);
        public override void SetForwardSpeed(float speed, float dampTime)
        {
            if (HasParam(ForwardSpeedHash)) anim.SetFloat(ForwardSpeedHash, speed, dampTime, Time.deltaTime);
        }
        public override void SetAimSet(int set) => SetFloat(AimSetHash, set);
        public override void SetAiming(bool aiming) => SetBool(AimingHash, aiming);
        public override void SetAimMove(Vector2 move, float playback)
        {
            if (HasParam(MoveXHash)) anim.SetFloat(MoveXHash, move.x, 0.1f, Time.deltaTime);
            if (HasParam(MoveZHash)) anim.SetFloat(MoveZHash, move.y, 0.1f, Time.deltaTime);
            if (HasParam(AimPlaybackHash)) anim.SetFloat(AimPlaybackHash, playback, 0.1f, Time.deltaTime);
        }

        // ---------- Cover ----------
        public override void SetCoverVariant(int variant) => SetFloat(CoverVariantHash, variant);
        public override void SetCoverLowFire(bool kneelFire) => SetBool(CoverLowFireHash, kneelFire);
        public override void SetCoverPose(bool low, bool hideLeft, bool hideRight, bool shootLeft, bool shootRight)
        {
            SetBool(InCoverLowHash, low);
            SetBool(StandCoverLeftHash, hideLeft);
            SetBool(StandCoverRightHash, hideRight);
            SetBool(CoverPeekLeftHash, shootLeft);
            SetBool(CoverPeekRightHash, shootRight);
        }
        public override void SetCoverWeapon(int set, bool pistol)
        {
            SetFloat(CoverWeaponHash, set);
            SetFloat(CoverPistolHash, pistol ? 1f : 0f);
        }

        // ---------- Pack overlays ----------
        public override void PackShoot(int pose)
        {
            SetFloat(PackShootPoseHash, pose);
            SetTrigger(PackShootHash);
        }
        public override void PackReload()
        {
            if (HasParam(PackShootHash)) anim.ResetTrigger(PackShootHash);
            SetTrigger(PackReloadHash);
        }
        public override void UpdatePackOverlay(float deltaTime)
        {
            Scan();
            if (upperLayer < 0) return;
            //The layer's resting state is empty (a default arms-down pose), so the layer fades out before the clip ends
            var st = anim.GetCurrentAnimatorStateInfo(upperLayer);
            bool overlay = st.shortNameHash == PackShootState || st.shortNameHash == PackReloadState;
            float t = st.normalizedTime;
            float target = !overlay ? 0f : t < 0.78f ? 1f : Mathf.Clamp01(1f - (t - 0.78f) / 0.12f);
            anim.SetLayerWeight(upperLayer, Mathf.MoveTowards(anim.GetLayerWeight(upperLayer), target, deltaTime / 0.06f));
        }

        //The state that is (or is becoming) current
        int TargetState()
        {
            var a = Anim;
            return a.IsInTransition(0) ? a.GetNextAnimatorStateInfo(0).shortNameHash : a.GetCurrentAnimatorStateInfo(0).shortNameHash;
        }
        public override bool InState(int[] stateHashes) => Anim != null && System.Array.IndexOf(stateHashes, TargetState()) >= 0;
        public override int CornerShot()
        {
            if (Anim == null) return 0;
            int s = TargetState();
            return s == CornerShootR ? 1 : s == CornerShootL ? 2 : 0;
        }
        //Is the heaviest clip on the base layer one of the TacticalMoves pack's (named Anim_...)?
        public override bool PlayingPackClip()
        {
            var a = Anim;
            if (a == null) return false;
            var infos = a.IsInTransition(0) ? a.GetNextAnimatorClipInfo(0) : a.GetCurrentAnimatorClipInfo(0);
            float best = 0f; string name = null;
            foreach (var ci in infos) if (ci.weight > best && ci.clip != null) { best = ci.weight; name = ci.clip.name; }
            return name != null && name.StartsWith("Anim_");
        }

        // ---------- Actions ----------
        //HitVariant picks one of the hit reactions (Melee_Hit_Fullbody_A or _C) when the controller has more than one
        public override void Hit()
        {
            if (HasParam(HitVariantHash)) anim.SetInteger(HitVariantHash, Random.Range(0, 2));
            SetTrigger(HitHash);
        }
        public override void CancelHit() { if (HasParam(HitHash)) anim.ResetTrigger(HitHash); }
        public override void Die(int variant)
        {
            if (Anim == null) return;
            anim.speed = 2.5f;
            SetTrigger(DieHashes[Mathf.Clamp(variant, 1, 3) - 1]);
        }
        public override void SetPlaybackSpeed(float speed) { if (Anim != null) anim.speed = speed; }
        public override void EmpAttack() => SetTrigger(EmpHash);
        public override void Melee() => SetTrigger(MeleeHash);
        public override bool CanThrow(string trigger) => !string.IsNullOrEmpty(trigger) && HasParam(Animator.StringToHash(trigger));
        public override bool Throw(string trigger)
        {
            if (!CanThrow(trigger)) return false;
            anim.SetTrigger(trigger);
            return true;
        }
        public override void SetSocial(int activity) { if (HasParam(SocialHash)) anim.SetInteger(SocialHash, activity); }
        public override void SetWeaponPose(float pose) => SetFloat(WeaponPoseHash, pose);
        public override void Roll() => SetTrigger(RollHash);
        public override void Use() => SetTrigger(UseHash);
        public override void PickUp() => SetTrigger(PickUpHash);
        public override void PickUpHead() => SetTrigger(PickUpHeadHash);
        public override void ReloadBody() => SetTrigger(ReloadHash);
        public override void Command(string name) { if (!string.IsNullOrEmpty(name)) SetTrigger(Animator.StringToHash(name)); }
        public override void PlayState(string state) { if (Anim != null) anim.Play(state); }

        // ---------- Controller and melee swing ----------
        //The character's own controller, and a copy of it with the punch swapped for the melee weapon's swing
        RuntimeAnimatorController baseController;
        AnimatorOverrideController swingController;
        AnimationClip swingClip;
        RuntimeAnimatorController swingBuiltFrom;

        public override void ApplyWeaponAnimations(RuntimeAnimatorController characterController, AnimationClip swing)
        {
            var animator = Anim;
            if (animator == null) return;
            if (characterController != null) baseController = characterController;
            else if (baseController == null || (animator.runtimeAnimatorController != swingController && animator.runtimeAnimatorController != null))
                baseController = animator.runtimeAnimatorController;
            if (baseController == null) return;

            RuntimeAnimatorController wanted = baseController;
            if (swing != null)
            {
                if (swingController == null || swingBuiltFrom != baseController)
                {
                    //Unity unwraps an override controller to its base, so the character's own overrides are copied across
                    var inner = baseController as AnimatorOverrideController;
                    swingController = new AnimatorOverrideController(inner != null ? inner.runtimeAnimatorController : baseController) { name = baseController.name + " (swing)" };
                    swingBuiltFrom = baseController;
                    swingClip = null;
                }
                if (swingClip != swing)
                {
                    var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                    var inner = baseController as AnimatorOverrideController;
                    if (inner != null) inner.GetOverrides(overrides);
                    else swingController.GetOverrides(overrides);
                    for (int i = 0; i < overrides.Count; i++)
                        if (IsPunch(overrides[i].Key)) overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(overrides[i].Key, swing);
                    swingController.ApplyOverrides(overrides);
                    swingClip = swing;
                }
                wanted = swingController;
            }
            if (animator.runtimeAnimatorController == wanted) return;
            SwapKeepingParameters(animator, wanted);
        }

        //The punch is the clip that lands the blow: the one carrying the MeleeEvent animation event
        static bool IsPunch(AnimationClip clip)
        {
            if (clip == null) return false;
            foreach (var e in clip.events) if (e.functionName == "MeleeEvent") return true;
            return false;
        }

        //Changing controller resets the animator, so its parameters are carried across
        static void SwapKeepingParameters(Animator animator, RuntimeAnimatorController controller)
        {
            bool had = animator.runtimeAnimatorController != null && animator.isActiveAndEnabled;
            var saved = new List<(int hash, AnimatorControllerParameterType type, float f, int i, bool b)>();
            if (had)
                foreach (var p in animator.parameters)
                {
                    if (p.type == AnimatorControllerParameterType.Trigger) continue;
                    saved.Add((p.nameHash, p.type,
                        p.type == AnimatorControllerParameterType.Float ? animator.GetFloat(p.nameHash) : 0f,
                        p.type == AnimatorControllerParameterType.Int ? animator.GetInteger(p.nameHash) : 0,
                        p.type == AnimatorControllerParameterType.Bool && animator.GetBool(p.nameHash)));
                }
            animator.runtimeAnimatorController = controller;
            if (!had || !animator.isActiveAndEnabled) return;
            foreach (var p in saved)
            {
                if (p.type == AnimatorControllerParameterType.Float) animator.SetFloat(p.hash, p.f);
                else if (p.type == AnimatorControllerParameterType.Int) animator.SetInteger(p.hash, p.i);
                else animator.SetBool(p.hash, p.b);
            }
        }

        // ---------- Weapon rig ----------
        Animator Rig
        {
            get
            {
                if (rig == null)
                {
                    var f = GetComponent<Rambler.Combat.Fighter>();
                    if (f != null) rig = f.rigController;
                }
                return rig;
            }
        }
        public override void RigEquip(string weaponTitle) { if (Rig != null) rig.Play("equip_" + weaponTitle); }
        public override void RigTrigger(string trigger) { if (Rig != null) rig.SetTrigger(trigger); }
    }
}
