using System.Collections.Generic;
using Animancer;
using UnityEngine;

namespace Rambler.Anim
{
    //CharacterAnimation on Animancer: plays the clips in a CharacterAnimationProfile (and its WeaponAnimationSets)
    //directly, with no Animator Controller. It keeps the old controllers' rules so the body behaves the same:
    //  - one-offs (deaths, hits, use, throw...) play straight away and hand back at their exit time;
    //  - held poses (low cover, tall cover hide / lean shot, kneeling fire, social idles) play while their flag is set,
    //    in the controllers' Any State priority order, and fade back to moving when it clears;
    //  - moving is a speed mixer per walk set; aiming on the move a directional mixer per weapon set;
    //  - shot and reload overlays play on an upper-body layer that fades out near the end of the clip.
    //Gameplay values (speeds, flags, variants) arrive through the CharacterAnimation calls, damped like Animator floats.
    [DefaultExecutionOrder(1000)] //After the gameplay scripts that set the values, before the animation is evaluated
    [RequireComponent(typeof(Animator))]
    [DisallowMultipleComponent]
    public class AnimancerCharacterAnimation : CharacterAnimation
    {
        [Tooltip("This character's animations (Assets/_Animations/Sets/Profiles).")]
        public CharacterAnimationProfile profile;
        [Tooltip("Crossfade when the walk set changes (e.g. drawing a different gun).")]
        public float setChangeFade = 0.15f;
        [Tooltip("Crossfade when a held pose changes clip (cover variant or weapon).")]
        public float poseChangeFade = 0.2f;
        [Tooltip("Grenade throw on the upper body only: the legs keep their idle / walk (and its foot IK), so they don't skid " +
                 "into the throw clip's stance. Needs an upper-body mask with the legs off; otherwise the throw plays full body.")]
        public bool throwOnUpperBody = true;

        enum Body { None, Locomotion, Aim, CoverLow, HideLeft, HideRight, ShootLeft, ShootRight, LowFire, Social, Action, Dead }

        AnimancerComponent animancer;
        AnimancerLayer baseLayer, upperLayer;
        Animator rig;
        bool ready;

        Body body = Body.None;
        AnimancerState bodyState;
        ActionClip action;            //The one-off playing (Body.Action)
        ActionClip afterAction;       //What it chains into (kneel down -> kneeling)
        AnimancerState overlayState;
        bool throwOverlay;            //The overlay playing is the grenade throw (nothing else may replace it)

        //Values from gameplay
        float forwardTarget, forwardSpeed, forwardVel, forwardDamp;
        float locoPlayback = 1f;
        int locoSet, aimSet;
        bool aiming;
        Vector2 moveTarget, move, moveVel;
        float aimPlaybackTarget = 1f, aimPlayback = 1f, aimPlaybackVel;
        bool coverLow, hideLeft, hideRight, shootLeft, shootRight, lowFire;
        int coverWeapon, coverVariant, social;
        bool coverPistol;
        float weaponPose;
        AnimationClip meleeSwing;
        LinearMix sneakMix; //Sneaking: the crouched idle / walk in place of the normal locomotion

        //Blade cuts: which one is next, and the one playing (its hit not yet landed while swingHit >= 0)
        int swingIndex;
        float swingDoneAt = -10f;
        SwingClip swing;
        float swingHit = -1f;
        const float SwingChainGap = 1.2f; //Seconds after a cut within which the next one follows on in the chain

        //One-offs asked for since the last update (like Animator triggers)
        bool wantMelee, wantHit, wantUse, wantPickUp, wantPickUpHead, wantRoll, wantEmp, wantThrow, wantKneel, wantStandUp, wantShield, wantDrone;
        int wantDeath;

        readonly Dictionary<object, AnimancerState> mixers = new Dictionary<object, AnimancerState>();
        static bool warnedMirror;

        static readonly int LocomotionHash = Animator.StringToHash("locomotion");
        static readonly int AimHash = Animator.StringToHash("Aim Locomotion");
        static readonly int CoverLowHash = Animator.StringToHash("Cover Low");
        static readonly int HideLeftHash = Animator.StringToHash("Stand Corner Hide L");
        static readonly int HideRightHash = Animator.StringToHash("Stand Corner Hide R");
        static readonly int ShootLeftHash = Animator.StringToHash("Corner Shoot L");
        static readonly int ShootRightHash = Animator.StringToHash("Corner Shoot R");
        static readonly int LowFireHash = Animator.StringToHash("Cover Low Fire");

        void Awake() => Setup();

        void Setup()
        {
            if (ready || profile == null) return;
            var animator = GetComponent<Animator>();
            animator.runtimeAnimatorController = null; //Animancer drives the Animator from here on
            animancer = GetComponent<AnimancerComponent>();
            if (animancer == null) animancer = gameObject.AddComponent<AnimancerComponent>();
            animancer.Animator = animator;
            baseLayer = animancer.Layers[0];
            upperLayer = animancer.Layers[1];
            if (profile.upperBodyMask != null) upperLayer.Mask = profile.upperBodyMask;
            upperLayer.Weight = 0f;
            ready = true;
            GoLocomotion(0f);
        }

        // ---------- capabilities ----------

        public override bool Has(AnimFeature feature)
        {
            if (profile == null) return false;
            switch (feature)
            {
                case AnimFeature.Social: return profile.socialTalk.IsSet || profile.socialListen.IsSet || profile.socialSmoke.IsSet;
                case AnimFeature.WeaponPose: return profile.ownPistol.IsSet || profile.ownRifle.IsSet;
                case AnimFeature.PackOverlay: return true;
                case AnimFeature.RifleSet: return profile.rifleSet != null && profile.rifleSet.aimMove.IsSet;
                default: return true; //Speed matching, walk sets, aiming, every cover pose, kneeling fire, lean shots
            }
        }

        // ---------- values from gameplay ----------

        public override void SetLocomotionPlayback(float playback) => locoPlayback = playback;
        public override void SetLocomotionSet(int set) => locoSet = set;
        public override void SetForwardSpeed(float speed, float dampTime) { forwardTarget = speed; forwardDamp = dampTime; }
        public override float SetSneaking(bool on, int hands)
        {
            sneakMix = on && profile != null ? profile.Sneak(hands) : null;
            if (sneakMix == null) return 0f;
            var t = sneakMix.thresholds;
            return t != null && t.Length > 0 ? t[t.Length - 1] : 0f;
        }
        public override void SetAimSet(int set) => aimSet = set;
        public override void SetAiming(bool on) => aiming = on;
        public override void SetAimMove(Vector2 m, float playback) { moveTarget = m; aimPlaybackTarget = playback; }

        public override void SetCoverVariant(int variant) => coverVariant = variant;
        public override void SetCoverLowFire(bool kneelFire) => lowFire = kneelFire;
        public override void SetCoverPose(bool low, bool hideL, bool hideR, bool shootL, bool shootR)
        {
            coverLow = low; hideLeft = hideL; hideRight = hideR; shootLeft = shootL; shootRight = shootR;
        }
        public override void SetCoverWeapon(int set, bool pistol) { coverWeapon = set; coverPistol = pistol; }

        public override void Hit() => wantHit = true;
        public override void CancelHit() => wantHit = false;
        public override void Die(int variant) { wantDeath = Mathf.Clamp(variant, 1, 3); SetPlaybackSpeed(2.5f); }
        public override void SetPlaybackSpeed(float speed) { Setup(); if (animancer != null) animancer.Graph.Speed = speed; }
        public override void EmpAttack() => wantEmp = true;
        public override void Melee() => wantMelee = true;
        public override bool CanThrow(string trigger) => profile != null && profile.throwGrenade.IsSet;

        public override bool Throw(string trigger) { if (!CanThrow(trigger)) return false; wantThrow = true; return true; }
        public override bool UpperBodyBusy => throwOverlay && overlayState != null;
        public override void CancelThrow() { wantThrow = false; if (UpperBodyBusy) FadeOverlayOut(0.2f); }

        //The throw goes on the upper body when the mask really leaves the legs to the body layer
        bool ThrowOnUpper => throwOnUpperBody && profile != null && profile.upperBodyMask != null &&
                             !profile.upperBodyMask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg) &&
                             !profile.upperBodyMask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg);

        //The throw as an overlay: fades in like the one-off did, and out from its exit time over its fade-out
        void PlayThrowOverlay()
        {
            var a = profile.throwGrenade;
            float len = Mathf.Max(0.01f, a.anim.clip.length);
            float speed = a.anim.speed > 0.01f ? a.anim.speed : 1f;
            float outStart = a.exitTime > 0f ? a.exitTime : 0.85f;
            PlayOverlay(a.anim, 0f, outStart, a.fadeOut * speed / len, a.fadeIn);
            throwOverlay = true;
        }

        //Starts the overlay's fade-out now, over this many real seconds
        void FadeOverlayOut(float seconds)
        {
            if (overlayState == null) return;
            float len = Mathf.Max(0.01f, overlayState.Length);
            float speed = Mathf.Max(0.01f, Mathf.Abs(overlayState.Speed));
            overlayOutStart = Mathf.Min(overlayOutStart, overlayState.NormalizedTime);
            overlayOutLen = Mathf.Max(0.001f, seconds * speed / len);
        }
        public override void SetSocial(int activity) => social = activity;
        public override void SetWeaponPose(float pose) => weaponPose = pose;
        public override void Roll() => wantRoll = true;
        public override void Use() => wantUse = true;
        public override void PickUp() => wantPickUp = true;
        public override void PickUpHead() => wantPickUpHead = true;
        public override void ReloadBody() { } //No body reload state in the controllers (the trigger was never used)
        public override void Command(string name)
        {
            switch (name)
            {
                case "use": wantUse = true; break;
                case "pickUp": wantPickUp = true; break;
                case "Roll": wantRoll = true; break;
                case "Crouch": wantKneel = true; break;
                case "StandUp": wantStandUp = true; break;
                case "ShieldsUp": wantShield = true; break;
                case "LaunchDrone": wantDrone = true; break;
            }
        }
        public override void PlayState(string state)
        {
            if (state == "Crouch" || state == "Crouching") Play(Body.Action, profile.kneelIdle);
        }

        public override void ApplyWeaponAnimations(RuntimeAnimatorController characterController, AnimationClip swing) => meleeSwing = swing;

        // ---------- overlays ----------

        WeaponAnimationSet SetFor(int set, bool oneHanded) => profile != null ? profile.ForPackSet(set, oneHanded) : null;

        public override void PackShoot(int pose)
        {
            if (UpperBodyBusy) return;
            var set = SetFor(aimSet, false);
            if (set != null) PlayOverlay(set.Shoot(pose));
        }

        public override void PackReload()
        {
            if (UpperBodyBusy) return;
            //The gun's own reload first (each weapon can have one), else its set's shared one
            if (reloadFighter == null) reloadFighter = GetComponent<Rambler.Combat.Fighter>();
            var w = reloadFighter != null ? reloadFighter.weaponConfig : null;
            if (w != null && w.reloadClip != null) { PlayOverlay(AnimClip.Of(w.reloadClip, w.reloadSpeed > 0.01f ? w.reloadSpeed : 1f)); return; }
            var set = SetFor(aimSet, false);
            if (set != null) PlayOverlay(set.reload);
        }
        Rambler.Combat.Fighter reloadFighter;

        /// <summary>A blade is in hand and the profile has a melee walk / run for it.</summary>
        public bool HasMeleeLocomotion
        {
            get
            {
                if (profile == null || profile.meleeLocomotion == null || !profile.meleeLocomotion.IsSet) return false;
                if (reloadFighter == null) reloadFighter = GetComponent<Rambler.Combat.Fighter>();
                return reloadFighter != null && reloadFighter.weaponConfig != null && reloadFighter.weaponConfig.isMelee;
            }
        }

        /// <summary>The melee mix's walk and run speeds (its 2nd and last thresholds), for Mover's speed matching.</summary>
        public Vector2 MeleeWalkTop
        {
            get
            {
                var t = profile.meleeLocomotion.thresholds;
                return new Vector2(t.Length > 1 ? t[1] : 1f, t[t.Length - 1]);
            }
        }

        public override bool PackDraw(int packSet, out float grabDelay, out float readyDelay)
        {
            grabDelay = readyDelay = 0f;
            Setup();
            var d = ready && profile != null && !UpperBodyBusy ? profile.DrawFor(packSet) : null;
            if (d == null) return false;
            float len = Mathf.Max(0.01f, d.anim.clip.length);
            float speed = d.anim.speed > 0.01f ? d.anim.speed : 1f;
            //Fades out over fadeOut real seconds from the ready time; stops once faded
            float outStart = d.ready / len, outLen = d.fadeOut * speed / len;
            PlayOverlay(d.anim, d.start / len, outStart, outLen, d.fadeIn);
            grabDelay = d.GrabDelay;
            readyDelay = d.ReadyDelay;
            return true;
        }

        //The overlay's shape: where (normalized) it starts fading out, over how much, and how fast it fades in
        float overlayOutStart = 0.78f, overlayOutLen = 0.12f, overlayFadeIn = 0.06f;

        void PlayOverlay(AnimClip c, float from = 0f, float outStart = 0.78f, float outLen = 0.12f, float fadeIn = 0.06f)
        {
            Setup();
            if (!ready || !c.IsSet) return;
            float w = upperLayer.Weight;
            overlayState = upperLayer.Play(c.clip);
            throwOverlay = false;
            overlayState.Speed = c.speed > 0.01f ? c.speed : 1f;
            overlayState.NormalizedTime = from;
            overlayOutStart = outStart; overlayOutLen = Mathf.Max(0.001f, outLen); overlayFadeIn = Mathf.Max(0.01f, fadeIn);
            upperLayer.Weight = w; //Fades in from where it was (UpdatePackOverlay)
        }

        public override void UpdatePackOverlay(float deltaTime)
        {
            if (!ready) return;
            lastOverlayUpdate = Time.frameCount;
            float target = 0f, fade = 0.06f;
            if (overlayState != null && overlayState.IsPlaying)
            {
                float t = overlayState.NormalizedTime;
                if (t >= Mathf.Min(0.999f, overlayOutStart + overlayOutLen + 0.05f)) { overlayState.Stop(); overlayState = null; throwOverlay = false; }
                else
                {
                    target = t < overlayOutStart ? 1f : Mathf.Clamp01(1f - (t - overlayOutStart) / overlayOutLen);
                    if (target >= 1f) fade = overlayFadeIn;
                }
            }
            upperLayer.Weight = Mathf.MoveTowards(upperLayer.Weight, target, deltaTime / fade);
        }

        // ---------- queries ----------

        int BodyHash()
        {
            switch (body)
            {
                case Body.Locomotion: return LocomotionHash;
                case Body.Aim: return AimHash;
                case Body.CoverLow: return CoverLowHash;
                case Body.HideLeft: return HideLeftHash;
                case Body.HideRight: return HideRightHash;
                case Body.ShootLeft: return ShootLeftHash;
                case Body.ShootRight: return ShootRightHash;
                case Body.LowFire: return LowFireHash;
            }
            return 0;
        }

        public override bool InState(int[] stateHashes) => System.Array.IndexOf(stateHashes, BodyHash()) >= 0;
        public override int CornerShot() => body == Body.ShootRight ? 1 : body == Body.ShootLeft ? 2 : 0;

        //A clip made for holding the gun: TacticalMoves ("Anim_", incl. the RifleLegs merges) or the Pro Rifle Pack ("Rifle ")
        public override bool PlayingPackClip()
        {
            var clip = HeaviestClip(bodyState);
            return clip != null && (clip.name.StartsWith("Anim_") || clip.name.StartsWith("Rifle "));
        }

        static AnimationClip HeaviestClip(AnimancerState s)
        {
            if (s == null) return null;
            if (s.ChildCount == 0) return s.Clip;
            AnimancerState best = null;
            for (int i = 0; i < s.ChildCount; i++)
            {
                var c = s.GetChild(i);
                if (c != null && (best == null || c.Weight > best.Weight)) best = c;
            }
            return best != null ? best.Clip : null;
        }

        // ---------- the body each frame ----------

        void Update()
        {
            if (!ready) { Setup(); if (!ready) return; }
            float dt = Time.deltaTime;
            forwardSpeed = forwardDamp > 0f ? Mathf.SmoothDamp(forwardSpeed, forwardTarget, ref forwardVel, forwardDamp, Mathf.Infinity, dt) : forwardTarget;
            move = Vector2.SmoothDamp(move, moveTarget, ref moveVel, 0.1f, Mathf.Infinity, dt);
            aimPlayback = Mathf.SmoothDamp(aimPlayback, aimPlaybackTarget, ref aimPlaybackVel, 0.1f, Mathf.Infinity, dt);

            if (body != Body.Dead) Decide();
            LandSwing();
            Drive();
        }

        //The old controllers' transitions, in their Any State order
        void Decide()
        {
            var p = profile;
            if (wantDeath > 0) { var d = p.Death(wantDeath); wantDeath = 0; ClearWants(); FadeOverlayOut(0.15f); if (d != null && d.IsSet) { Play(Body.Dead, d); return; } }

            //The throw on the upper body: the body carries on deciding (and the legs on moving / standing)
            if (wantThrow && ThrowOnUpper) { wantThrow = false; PlayThrowOverlay(); }

            if (Take(ref wantUse, p.use)) return;
            if (Take(ref wantEmp, p.empAttack)) return;
            if (Take(ref wantShield, p.shield)) return;
            if (Take(ref wantPickUpHead, p.pickUpHead)) return;
            //Running flat out drops out of any one-off (squad controller)
            //(but not out of a blade cut: the AI swings as it closes in, and the cut is short; nor out of a grenade throw:
            //the thrower stops the character for it, but arriving at a run the speed is still above the line as it starts)
            bool throwing = body == Body.Action && action == p.throwGrenade;
            if (forwardSpeed > p.sprintBreakOut && !aiming && body != Body.Locomotion && !Swinging && !throwing) { GoLocomotion(0.19f); return; }
            if (Take(ref wantRoll, p.roll)) return;
            if (Take(ref wantPickUp, p.pickUp)) return;
            if (Take(ref wantDrone, p.launchDrone)) return;
            if (Take(ref wantThrow, p.throwGrenade)) return;
            if (wantKneel) { wantKneel = false; if (p.kneelDown.IsSet) { Play(Body.Action, p.kneelDown); afterAction = p.kneelIdle; return; } }
            if (wantHit && p.hitAlt != null && p.hitAlt.IsSet && Random.value < 0.5f) { if (Take(ref wantHit, p.hitAlt)) return; }
            if (Take(ref wantHit, p.hit)) return;

            //Held poses: entered from anywhere while their flag is set (not re-entered while already in them)
            if (Hold(coverLow, Body.CoverLow, p.coverFadeIn)) return;
            if (Hold(hideLeft, Body.HideLeft, p.coverFadeIn)) return;
            if (Hold(hideRight, Body.HideRight, p.coverFadeIn)) return;
            if (Hold(shootLeft, Body.ShootLeft, p.cornerShootFadeIn)) return;
            if (Hold(shootRight, Body.ShootRight, p.cornerShootFadeIn)) return;
            if (social >= 1 && social <= 3 && body != Body.Social)
            {
                var s = social == 1 ? p.socialTalk : social == 2 ? p.socialListen : p.socialSmoke;
                if (s.IsSet) { Play(Body.Social, s, p.socialFade); return; }
            }
            if (Hold(lowFire, Body.LowFire, p.lowFireFadeIn)) return;

            //A held pose whose flag cleared goes back to moving
            switch (body)
            {
                case Body.CoverLow: if (!coverLow) { GoLocomotion(p.coverFadeOut); return; } break;
                case Body.HideLeft: if (!hideLeft) { GoLocomotion(p.coverFadeOut); return; } break;
                case Body.HideRight: if (!hideRight) { GoLocomotion(p.coverFadeOut); return; } break;
                case Body.ShootLeft: if (!shootLeft) { GoLocomotion(p.cornerShootFadeOut); return; } break;
                case Body.ShootRight: if (!shootRight) { GoLocomotion(p.cornerShootFadeOut); return; } break;
                case Body.LowFire: if (!lowFire) { GoLocomotion(p.lowFireFadeOut); return; } break;
                case Body.Social: if (social < 1 || social > 3 || bodyState == null) { GoLocomotion(p.socialFade); return; } break;
            }

            //Kneeling waits for the stand-up
            if (body == Body.Action && action == p.kneelIdle && wantStandUp)
            {
                wantStandUp = false;
                if (p.standUp.IsSet) { Play(Body.Action, p.standUp); return; }
                GoLocomotion(0.25f); return;
            }

            //A one-off hands back at its exit time
            if (body == Body.Action && action != null && action.exitTime > 0f && bodyState != null && bodyState.NormalizedTime >= action.exitTime)
            {
                var next = afterAction; afterAction = null;
                if (next != null && next.IsSet) { Play(Body.Action, next); return; }
                GoLocomotion(action.fadeOut); return;
            }

            //A blade: its own cuts, in turn (an attack asked for mid-cut waits for it to hand back)
            if (wantMelee && meleeSwing != null && HasSwings && body == Body.Locomotion)
            {
                wantMelee = false;
                PlaySwing();
                return;
            }

            //Melee only starts from moving (like the controllers' locomotion -> Attack)
            if (wantMelee && body == Body.Locomotion)
            {
                wantMelee = false;
                var m = p.melee;
                if (meleeSwing != null && m.IsSet)
                    m = new ActionClip { anim = AnimClip.Of(meleeSwing, m.anim.speed), fadeIn = m.fadeIn, exitTime = m.exitTime, fadeOut = m.fadeOut, footIK = m.footIK };
                if (m.IsSet) { Play(Body.Action, m); return; }
            }

            if (body == Body.Locomotion && aiming) { GoAim(p.aimFadeIn); return; }
            if (body == Body.Aim && !aiming) { GoLocomotion(p.aimFadeOut); return; }
            if (body == Body.None) GoLocomotion(0f);
        }

        bool Take(ref bool want, ActionClip a)
        {
            if (!want) return false;
            want = false;
            if (a == null || !a.IsSet) return false;
            afterAction = null;
            Play(Body.Action, a);
            return true;
        }

        bool Hold(bool flag, Body pose, float fade)
        {
            if (!flag || body == pose) return false;
            var s = PoseState(pose);
            if (s == null) return false;
            Go(pose, s, fade, PoseFootIK(pose));
            return true;
        }

        void ClearWants()
        {
            wantMelee = wantHit = wantUse = wantPickUp = wantPickUpHead = wantRoll = wantEmp = wantThrow = wantKneel = wantStandUp = wantShield = wantDrone = false;
        }

        //Keeps the playing state's mixer values and clip choice up to date
        void Drive()
        {
            switch (body)
            {
                case Body.Locomotion:
                {
                    var s = LocomotionState();
                    if (s != null && s != bodyState) Go(Body.Locomotion, s, setChangeFade, profile.locomotionFootIK);
                    if (bodyState is LinearMixerState lin) { lin.Parameter = forwardSpeed; lin.Speed = locoPlayback; }
                    break;
                }
                case Body.Aim:
                {
                    var s = AimState();
                    if (s != null && s != bodyState) Go(Body.Aim, s, setChangeFade, profile.aimFootIK);
                    if (bodyState is DirectionalMixerState dir) { dir.Parameter = move; dir.Speed = aimPlayback; }
                    break;
                }
                case Body.CoverLow: case Body.HideLeft: case Body.HideRight: case Body.ShootLeft: case Body.ShootRight: case Body.LowFire:
                {
                    var s = PoseState(body);
                    if (s != null && s != bodyState) Go(body, s, poseChangeFade, PoseFootIK(body));
                    break;
                }
            }
            if (Time.frameCount - lastOverlayUpdate > 1) UpdatePackOverlay(Time.deltaTime); //No CoverKneelAim updating it
        }

        //CoverKneelAim normally updates the overlay layer each frame; characters without it still need the fade-out
        int lastOverlayUpdate = -10;

        // ---------- states ----------

        void GoLocomotion(float fade)
        {
            var s = LocomotionState();
            action = null;
            if (s != null) Go(Body.Locomotion, s, fade, profile != null && profile.locomotionFootIK);
        }

        void GoAim(float fade)
        {
            var s = AimState();
            if (s != null) Go(Body.Aim, s, fade, profile.aimFootIK);
        }

        void Play(Body b, ActionClip a, float fadeOverride = -1f)
        {
            var s = ClipStateFor(a.anim);
            if (s == null) return;
            action = a;
            float fade = fadeOverride >= 0f ? fadeOverride : a.fadeIn;
            if (s == bodyState) s.NormalizedTime = 0f; //Replaying the same one-off restarts it
            Go(b, s, fade, a.footIK);
            s.NormalizedTime = 0f;
        }

        // ---------- blade cuts ----------

        ActionClip swingAction; //The cut playing, as a one-off (so the usual exit-time hand-back ends it)

        bool HasSwings => profile != null && profile.bladeSwings != null && profile.bladeSwings.Length > 0;
        bool Swinging => body == Body.Action && swingAction != null && action == swingAction;

        void PlaySwing()
        {
            var cuts = profile.bladeSwings;
            //A pause in the attacks starts the chain again from its first cut
            swingIndex = Time.time - swingDoneAt > SwingChainGap ? 0 : (swingIndex + 1) % cuts.Length;
            var w = cuts[swingIndex];
            var s = w != null ? ClipStateFor(w.anim) : null;
            if (s == null || s.Length <= 0f) return;
            float len = s.Length;
            swing = w;
            swingAction = new ActionClip { anim = w.anim, fadeIn = w.fadeIn, exitTime = Mathf.Clamp01(w.end / len), fadeOut = w.fadeOut, footIK = false };
            action = swingAction;
            //A combo clip's next cut follows straight on from where the last one ended (same state, still playing)
            bool followsOn = s == bodyState || s.Weight > 0.01f;
            followsOn &= Mathf.Abs(s.Time - w.start) < 0.3f;
            Go(Body.Action, s, followsOn ? 0.05f : w.fadeIn, false);
            if (!followsOn) s.Time = w.start;
            //The hit lands at the measured strike time, unless the clip has its own MeleeEvent (Sword Slash), which fires itself
            swingHit = ClipHasEvent(w.anim.clip, "MeleeEvent") ? -1f : w.hit;
            swingDoneAt = Time.time + Mathf.Max(0f, w.end - w.start) / Mathf.Max(0.01f, w.anim.speed);
        }

        //The blade strikes: the hit lands now (Fighter.MeleeEvent, as the punch's animation event does)
        void LandSwing()
        {
            if (swingHit < 0f) return;
            if (!Swinging) { swingHit = -1f; return; } //Interrupted (hit, death...) before it struck
            if (bodyState == null || bodyState.Time < swingHit) return;
            swingHit = -1f;
            //Sent where the clips' own animation events go: the Animator's object
            (rig != null ? rig.gameObject : gameObject).SendMessage("MeleeEvent", SendMessageOptions.DontRequireReceiver);
        }

        static readonly Dictionary<AnimationClip, bool> clipEvents = new Dictionary<AnimationClip, bool>();
        static bool ClipHasEvent(AnimationClip clip, string function)
        {
            if (clip == null) return false;
            if (clipEvents.TryGetValue(clip, out bool has)) return has;
            has = false;
            foreach (var e in clip.events) if (e.functionName == function) { has = true; break; }
            clipEvents[clip] = has;
            return has;
        }

        void Go(Body b, AnimancerState s, float fade, bool footIK)
        {
            if (!ready || s == null) return;
            body = b;
            if (b != Body.Action && b != Body.Dead && b != Body.Social) action = null;
            bodyState = baseLayer.Play(s, Mathf.Max(0f, fade));
            bodyState.ApplyFootIK = footIK;
        }

        AnimancerState LocomotionState()
        {
            if (profile == null) return null;
            if (sneakMix != null) return Linear(sneakMix);
            var set = locoSet > 0 ? SetFor(locoSet, false) : null;
            var mix = set != null && set.locomotion.IsSet ? set.locomotion
                    : HasMeleeLocomotion ? profile.meleeLocomotion
                    : profile.OwnLocomotion(Mathf.RoundToInt(weaponPose));
            return Linear(mix);
        }

        AnimancerState AimState()
        {
            var set = aimSet > 0 ? SetFor(aimSet, false) : null;
            var mix = set != null && set.aimMove.IsSet ? set.aimMove : profile.unarmedAim;
            return Directional(mix);
        }

        AnimancerState PoseState(Body pose)
        {
            var set = SetFor(coverWeapon, coverPistol);
            if (set == null) return null;
            AnimClip c;
            switch (pose)
            {
                case Body.CoverLow: c = set.LowCoverHide(coverVariant); break;
                case Body.HideLeft: c = set.HighCoverHide(true, coverVariant); break;
                case Body.HideRight: c = set.HighCoverHide(false, coverVariant); break;
                case Body.ShootLeft: c = set.HighCoverShoot(true); break;
                case Body.ShootRight: c = set.HighCoverShoot(false); break;
                case Body.LowFire: c = set.LowCoverFire(coverVariant); break;
                default: return null;
            }
            return ClipStateFor(c);
        }

        static bool PoseFootIK(Body pose) => false; //The controllers' cover states had foot IK off

        AnimancerState ClipStateFor(AnimClip c)
        {
            if (!ready || !c.IsSet) return null;
            WarnMirror(c);
            var s = baseLayer.GetOrCreateState(c.clip);
            s.Speed = c.speed;
            return s;
        }

        AnimancerState Linear(LinearMix mix)
        {
            if (!ready || mix == null || !mix.IsSet) return null;
            if (mixers.TryGetValue(mix, out var found)) return found;
            var m = new LinearMixerState { ExtrapolateSpeed = false }; //Blend trees don't speed clips up past the last threshold
            baseLayer.GetOrCreateState(m);
            for (int i = 0; i < mix.clips.Length; i++)
            {
                if (!mix.clips[i].IsSet) continue;
                WarnMirror(mix.clips[i]);
                var child = m.Add(mix.clips[i].clip, mix.thresholds[i]);
                child.Speed = mix.clips[i].speed;
            }
            mixers[mix] = m;
            return m;
        }

        AnimancerState Directional(DirectionalMix mix)
        {
            if (!ready || mix == null || !mix.IsSet) return null;
            if (mixers.TryGetValue(mix, out var found)) return found;
            AnimancerState result;
            if (mix.clips.Length == 1) result = ClipStateFor(mix.clips[0]); //A single aim pose
            else
            {
                var m = new DirectionalMixerState();
                baseLayer.GetOrCreateState(m);
                for (int i = 0; i < mix.clips.Length; i++)
                {
                    if (!mix.clips[i].IsSet) continue;
                    WarnMirror(mix.clips[i]);
                    var child = m.Add(mix.clips[i].clip, mix.positions[i]);
                    child.Speed = mix.clips[i].speed;
                }
                result = m;
            }
            mixers[mix] = result;
            return result;
        }

        static void WarnMirror(AnimClip c)
        {
            if (!c.mirror || warnedMirror) return;
            warnedMirror = true;
            Debug.LogWarning("[Animancer] Mirrored clips play unmirrored (" + c.clip.name + "): Playables cannot mirror; needs a mirrored copy.");
        }

        // ---------- weapon rig (goes when the rigs do) ----------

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
