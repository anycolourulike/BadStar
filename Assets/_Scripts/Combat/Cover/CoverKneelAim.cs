using RootMotion.FinalIK;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using Rambler.Movement;

namespace Rambler.Combat
{
    //Holds a gun with its own animation set (Fighter.PackAnimSet > 0: TacticalMoves pistol, SMG, shotgun, and the
    //Pro Rifle Pack's rifle) the same way on every skeleton, with Final IK only:
    //  1. When the gun is equipped it is fitted into the right hand ONCE (Fighter calls FitGun): parented to the hand bone,
    //     turned the way the set's gun sits in this skeleton's hand (packBarrelInHand / packUpInHand etc., worked out by
    //     CharacterPipeline.PackHandMapping from the pack's exact pose; the rifle along the line between the hands of the
    //     rifle pack's aiming idle), its grip marker (RH_Pos) in the palm.
    //     From then on the clips' arms carry it: nothing twists the wrist each frame.
    //  2. While such a gun is held any old Animation Rigging weapon rigs are switched off (they would fight the clips).
    //  3. On top, in a fixed order after the animation (Final IK): firing, a light clamped spine aim brings the barrel onto
    //     the target; in the set's clips the left hand goes onto the gun's LH_Pos (it lets go to reload).
    //Guns without a set (on characters still on the Animator Controllers) keep the old weapon rigs and are not touched here.
    [DefaultExecutionOrder(100)] //After Mover, which sets the rig weights each Update
    public class CoverKneelAim : MonoBehaviour
    {
        [Tooltip("States that fire: the spine aims at the target.")]
        [SerializeField] string[] fireStates = { "Cover Low Fire", "Corner Shoot L", "Corner Shoot R" };
        [Tooltip("Out of cover, aiming (standing or strafing) counts as firing too, and plays the pack shoot / reload overlays.")]
        [SerializeField] bool packAimOutOfCover = true;
        [Tooltip("Seconds to blend the aim and the support hand in and out.")]
        [SerializeField] float blendTime = 0.2f;
        [Tooltip("Aim at this height on the target.")]
        [SerializeField] float targetHeight = 1.2f;
        [Range(0f, 1f)]
        [SerializeField] float spineAimWeight = 1f;
        [Tooltip("How far the aim may turn the spine away from the clip's pose (0 free, 1 none). The clip does most of the aiming.")]
        [Range(0f, 1f)] [SerializeField] float aimClamp = 0.5f;
        [Range(0f, 1f)]
        [SerializeField] float supportHandWeight = 1f;
        [Tooltip("How the left elbow bends while the left hand is pulled onto the gun. Animation keeps the clip's elbow; " +
                 "Arm picks the most natural, relaxed bend (use it where the clip's elbow flips up, e.g. Hayes).")]
        [SerializeField] IKSolverLimb.BendModifier leftElbowBend = IKSolverLimb.BendModifier.Animation;
        [Tooltip("The same for the right elbow while the pistol carry lowers the right hand. Arm where the clip's elbow stays " +
                 "up above the shoulder (e.g. Pervis).")]
        [SerializeField] IKSolverLimb.BendModifier rightElbowBend = IKSolverLimb.BendModifier.Animation;

        [Header("Leaning out round tall cover (pistol)")]
        [Tooltip("Degrees the spine tilts sideways when CoverUser leans the character out round the edge of tall cover.")]
        [SerializeField] float leanAngle = 24f;
        [Tooltip("Share of the tilt the head takes back, so it stays nearer upright.")]
        [Range(0f, 1f)] [SerializeField] float leanHeadLevel = 0.5f;
        [Tooltip("Seconds to lean out or back in.")]
        [SerializeField] float leanBlend = 0.25f;

        [Header("Pistol carry (walking, not aiming)")]
        [Tooltip("Lower the pistol while just walking or standing (locomotion, not aiming): the pack clips hold it up by the face.")]
        [SerializeField] bool lowerPistolCarry = true;
        [Tooltip("How far (m) the right hand comes down...")]
        [SerializeField] float carryDrop = 0.28f;
        [Tooltip("...and forward (m, negative back towards the body).")]
        [SerializeField] float carryForward = 0.08f;
        [Tooltip("Degrees the hand (and the gun in it) tips forward, muzzle down from pointing up.")]
        [SerializeField] float carryPitch = 55f;

        [Header("SMG carry (walking or standing, not firing)")]
        [Tooltip("Carry SMGs (set 2) at low ready while not firing: the pack clips hold them up across the face on some builds (Hayes, Pervis).")]
        [SerializeField] bool lowerSmgCarry = true;
        [Tooltip("How far (m) below the upper chest the right hand carries the gun...")]
        [SerializeField] float smgCarryDrop = 0.3f;
        [Tooltip("...how far in front of it (m)...")]
        [SerializeField] float smgCarryForward = 0.12f;
        [Tooltip("...and how far to the right (m).")]
        [SerializeField] float smgCarrySide = 0.16f;
        [Tooltip("Degrees the barrel points below level, forward.")]
        [SerializeField] float smgCarryPitch = 30f;
        [Tooltip("SMG carry and hip fire: the right hand reaches at most this share of the arm's length from the shoulder, so the elbow stays bent (1 = may straighten).")]
        [Range(0.5f, 1f)] [SerializeField] float smgArmReach = 0.8f;
        [Tooltip("How the right elbow bends in the SMG carry and hip fire. Arm: the relaxed bend, down and back (the clip's elbow winged out on Hayes).")]
        [SerializeField] IKSolverLimb.BendModifier smgElbowBend = IKSolverLimb.BendModifier.Arm;

        [Header("SMG hip fire (firing, not walking)")]
        [Tooltip("Fire SMGs (set 2) held low, hip to chest height, instead of at the shoulder as the pack clips hold them.")]
        [SerializeField] bool smgHipFire = true;
        [Tooltip("How far (m) the right hand (and the gun) comes down from the clip's shoulder hold while firing...")]
        [SerializeField] float hipDrop = 0.25f;
        [Tooltip("...and forward (m, negative back towards the body). The barrel is turned back onto the target from there.")]
        [SerializeField] float hipForward = -0.15f;

        [Header("Rifle shouldered (firing)")]
        [Tooltip("Fire rifles (set 4), and guns marked shoulderFire, shouldered: butt in the right shoulder, the eye looking down the top of the gun at the target.")]
        [SerializeField] bool rifleShoulder = true;
        [Tooltip("The right eye from the head bone (m): right, up, forward in the head's own frame.")]
        [SerializeField] Vector3 eyeOffset = new Vector3(0.035f, 0.08f, 0.10f);
        [Tooltip("How far (m) the top of the gun sits below the eye line.")]
        [SerializeField] float sightBelowEye = 0.045f;
        [Tooltip("Degrees the head tips sideways onto the stock (cheek weld).")]
        [SerializeField] float cheekTilt = 12f;
        [Tooltip("The shoulder pocket: this share of the way from the right shoulder joint in towards the upper chest.")]
        [Range(0f, 1f)] [SerializeField] float shoulderIn = 0.25f;

        [Header("Gun in the hand")]
        [Tooltip("Fit set guns (pack guns and rifles) into the hand when equipped (off: the held prefab's own offset under the hand socket).")]
        [SerializeField] bool fitGun = true;
        [Tooltip("Where the grip (RH_Pos) sits: this share of the forearm's length out from the wrist towards the fingers...")]
        [SerializeField] float gripAlong = 0.3f;
        [Tooltip("...and this share of it out of the palm.")]
        [SerializeField] float gripOut = 0.05f;

        [Header("TacticalMoves pack clips (set by the setup script)")]
        [Tooltip("The pack gun's barrel and up in this character's right-hand bone space.")]
        [SerializeField] Vector3 packBarrelInHand = Vector3.forward;
        [SerializeField] Vector3 packUpInHand = Vector3.up;
        [Tooltip("The same for the pack's SMG.")]
        [SerializeField] Vector3 packSmgBarrelInHand = Vector3.forward;
        [SerializeField] Vector3 packSmgUpInHand = Vector3.up;
        [Tooltip("The same for the pack's shotgun.")]
        [SerializeField] Vector3 packShotgunBarrelInHand = Vector3.forward;
        [SerializeField] Vector3 packShotgunUpInHand = Vector3.up;
        [Tooltip("The same for a rifle in the Pro Rifle Pack's hold (zero: not worked out yet, the rifle is not fitted).")]
        [SerializeField] Vector3 packRifleBarrelInHand = Vector3.zero;
        [SerializeField] Vector3 packRifleUpInHand = Vector3.zero;

        Animator anim;
        Fighter fighter;
        WeaponIK weaponIK;
        RigBuilder rigBuilder;
        float[] rigWeights; //Each rig layer's weight before a pack gun was held, given back after
        bool[] rigActive;   //And whether it was switched on
        readonly IKSolverAim aim = new IKSolverAim();
        readonly IKSolverLimb leftArm = new IKSolverLimb();
        readonly IKSolverLimb rightArm = new IKSolverLimb();
        float carryWeight, hipWeight, rifleWeight, smgCarryWeight;
        Vector3 headFwdLocal = Vector3.forward, headUpLocal = Vector3.up; //The head's look and up, in its own bone frame
        Transform rightShoulder, upperChest;
        //The gun's butt (rear end on the bore line) and sight (top of the gun above the grip), in gun-root space
        Vector3 gunButt, gunSight;
        bool gunShape;
        static readonly int[] carryStates = { Animator.StringToHash("locomotion") };
        bool ready;
        float holdWeight, aimWeight, handWeight;
        int[] fireHashes;
        bool firing, packClip;
        Transform[] spine; //Spine to upper chest
        Transform head;
        Vector3 leanWant, leanDir; //Which way to lean (zero: upright), and the last way it leaned (to straighten up from)
        float leanWeight;

        //The gun's barrel and up in its own rotation frame, worked out once per gun
        ActiveWeapon gunFor;
        Vector3 barrelLocal = Vector3.forward, upLocal = Vector3.up;
        Transform lhMarker;
        ActiveWeapon fitted; //The gun last fitted into the hand

        /// <summary>CoverUser: lean the upper body out this way (flat world direction) each frame; zero to stand upright.</summary>
        public void SetLean(Vector3 dir)
        {
            dir.y = 0f;
            leanWant = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.zero;
        }
        /// <summary>Fully leaned out.</summary>
        public bool Leaning => enabled && leanWeight > 0.95f;
        /// <summary>The top of the leaning spine (where a shot round the edge comes from).</summary>
        public Vector3 LeanChest => spine != null && spine.Length > 0 ? spine[spine.Length - 1].position : transform.position;

        /// <summary>A pack gun is held and this component is holding it (the weapon rigs are off).</summary>
        public bool Active => holdWeight > 0.001f;

        //Pack shoot / reload overlays on the upper body
        Rambler.Anim.CharacterAnimation anims; //All animation goes through this (Mecanim or Animancer)
        bool hasOverlay;
        [Tooltip("Seconds the pack reload takes (the left hand leaves the gun meanwhile).")]
        [SerializeField] float packReloadTime = 1.9f;
        float reloadUntil;
        ActiveWeapon hooked;
        bool Reloading => Time.time < reloadUntil;
        /// <summary>The pack reload is playing: no shots until it ends (the magazine may already be full again).</summary>
        public bool IsReloading => enabled && Reloading;

        //Drawing a gun on a weapon change (upper-body overlay): like a reload, no aim IK, no support hand, no shots
        float drawUntil;
        bool Drawing => Time.time < drawUntil;
        //A grenade throw on the upper body: the arms are the throw's (no aim IK, no support hand, no carry or lean)
        bool Throwing => anims != null && anims.UpperBodyBusy;
        bool Busy => Reloading || Drawing || Throwing;
        /// <summary>A reload, a draw or an upper-body throw is playing: no shots until it ends.</summary>
        public bool IsBusy => enabled && Busy;

        //---- No shot before the gun is up: out of a reload, out of a crouch, round a corner, on a fresh target ----
        [Header("Fire only once aimed")]
        [Tooltip("Hold every shot until the fire pose has played this long and the aim IK is fully in (seconds).")]
        [SerializeField] float aimSettleTime = 0.15f;
        [Tooltip("Hold the shot while the barrel points further than this off the target (degrees).")]
        [SerializeField] float fireWithinBarrel = 12f;
        [Tooltip("Backstop: after holding this long the shot goes anyway (a pose that never lines up must not jam the gun).")]
        [SerializeField] float maxAimHold = 1.5f;
        float firingFor, holdingSince = -1f, lastAsk = -10f;
        bool warnedBackstop;

        /// <summary>Fighter asks before each shot: true once the gun is held up in the fire pose and pointing at "at".
        /// Guns this component does not hold (no pack set, other rigs) are always ready.</summary>
        public bool ReadyToFire(Vector3 at)
        {
            if (!enabled || !ready || !hasOverlay || !PackGun || !packClip) return true;
            var gun = fighter.activeWeapon;
            if (gun == null) return true;
            //A fresh request (not asked last frame): the hold starts now
            if (Time.time - lastAsk > 0.25f) holdingSince = Time.time;
            lastAsk = Time.time;
            bool settled = !Busy && firing && firingFor >= aimSettleTime && aimWeight >= 0.95f;
            if (settled && fireWithinBarrel > 0f)
            {
                if (gun != gunFor) MeasureGun(gun);
                var muzzle = gun.MuzPos();
                Vector3 from = muzzle != null ? muzzle.position : gun.transform.position;
                Vector3 barrel = gun.transform.TransformDirection(barrelLocal);
                settled = Vector3.Angle(barrel, at - from) <= fireWithinBarrel;
            }
            if (settled) { holdingSince = Time.time; return true; }
            if (Busy) { holdingSince = Time.time; return false; } //Reloads and draws hold fire on their own; not a jam
            if (maxAimHold > 0f && Time.time - holdingSince > maxAimHold)
            {
                if (!warnedBackstop)
                {
                    warnedBackstop = true;
                    Debug.LogWarning($"{name}: fired without the aim settling after {maxAimHold}s (firePose={firing}, aim={aimWeight:F2}). Check its fire states.", this);
                }
                holdingSince = Time.time;
                return true;
            }
            return false;
        }

        /// <summary>Plays the draw for a pack set (Fighter calls this on a weapon change). Returns false if there is none;
        /// otherwise the real seconds until the hand is at the holster (swap the gun then) and until it is up and ready.</summary>
        public bool Draw(int packSet, out float grabDelay, out float readyDelay)
        {
            grabDelay = readyDelay = 0f;
            if (!ready || !enabled || !hasOverlay || anims == null || packSet <= 0) return false;
            if (!anims.PackDraw(packSet, out grabDelay, out readyDelay)) return false;
            reloadUntil = 0f; //A reload in progress is dropped with the old gun
            drawUntil = Time.time + readyDelay;
            return true;
        }

        void Awake()
        {
            anim = GetComponent<Animator>();
            fighter = GetComponent<Fighter>();
            weaponIK = GetComponent<WeaponIK>();
            fireHashes = System.Array.ConvertAll(fireStates, Animator.StringToHash);
            if (packAimOutOfCover)
            {
                System.Array.Resize(ref fireHashes, fireHashes.Length + 1);
                fireHashes[fireHashes.Length - 1] = Animator.StringToHash("Aim Locomotion");
            }
            rigBuilder = GetComponent<RigBuilder>();
        }

        void Start()
        {
            if (anim == null || !anim.isHuman) { enabled = false; return; }
            var chain = new System.Collections.Generic.List<Transform>();
            foreach (var b in new[] { anim.GetBoneTransform(HumanBodyBones.Spine), anim.GetBoneTransform(HumanBodyBones.Chest), anim.GetBoneTransform(HumanBodyBones.UpperChest) })
                if (b != null && !chain.Contains(b)) chain.Add(b);
            var la = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var lf = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            var lh = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            if (chain.Count == 0 || la == null || lf == null || lh == null) { enabled = false; return; }
            spine = chain.ToArray();
            head = anim.GetBoneTransform(HumanBodyBones.Head);
            aim.SetChain(chain.ToArray(), transform);
            aim.clampWeight = aimClamp;
            aim.maxIterations = 4;
            leftArm.SetChain(la, lf, lh, transform);
            leftArm.goal = AvatarIKGoal.LeftHand;
            leftArm.bendModifier = leftElbowBend; //Usually the clip's elbow
            var ra = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var rf = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            var rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
            if (ra != null && rf != null && rh != null)
            {
                rightArm.SetChain(ra, rf, rh, transform);
                rightArm.goal = AvatarIKGoal.RightHand;
                rightArm.bendModifier = rightElbowBend; //Usually the clip's elbow
            }
            if (head != null)
            {
                //Standing at start, the head looks the way the character faces
                headFwdLocal = Quaternion.Inverse(head.rotation) * transform.forward;
                headUpLocal = Quaternion.Inverse(head.rotation) * transform.up;
            }
            rightShoulder = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            upperChest = chain[chain.Count - 1];
            anims = Rambler.Anim.CharacterAnimation.For(this);
            if (anims == null) { enabled = false; return; }
            hasOverlay = anims.Has(Rambler.Anim.AnimFeature.PackOverlay);
            ready = true;
        }

        bool PackGun => fighter != null && fighter.PackAnimSet > 0;

        // ---------- 1. The gun in the hand ----------

        /// <summary>Fits a just-equipped pack gun into the right hand (Fighter calls this). Returns false if it is not one.</summary>
        public bool FitGun(Transform gunRoot, ActiveWeapon gun)
        {
            if (!fitGun || gunRoot == null || gun == null || anim == null || !anim.isHuman || !PackGun) return false;
            Transform hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            if (hand == null) return false;
            int set = fighter.PackAnimSet;
            Vector3 bH = set == 4 ? packRifleBarrelInHand : set == 3 ? packShotgunBarrelInHand : set == 2 ? packSmgBarrelInHand : packBarrelInHand;
            Vector3 uH = set == 4 ? packRifleUpInHand : set == 3 ? packShotgunUpInHand : set == 2 ? packSmgUpInHand : packUpInHand;
            if (bH.sqrMagnitude < 0.01f || uH.sqrMagnitude < 0.01f) return false;
            if (!GunAxes(gun, gunRoot, out Vector3 barrel, out Vector3 up, out Vector3 gripLocal)) return false;
            if (!HandFrame.RightPalm(anim, gripAlong, gripOut, out Vector3 palm)) return false;

            //Turn: the gun's barrel and up onto the pack gun's, in this hand. Place: its grip into the palm.
            Quaternion inHand = Quaternion.LookRotation(bH, uH) * Quaternion.Inverse(Quaternion.LookRotation(barrel, up));
            gunRoot.rotation = hand.rotation * inHand;
            gunRoot.position += palm - gunRoot.TransformPoint(gripLocal);
            gunRoot.SetParent(hand, true);
            fitted = gun;
            gunFor = null; //Measure the aim axes again in the new frame
            return true;
        }

        //The gun's barrel (muzzle forward, away from the middle of the gun), its up (out of the top: square to the barrel
        //and to the mesh's thinnest side, with the grip below) and its grip point (RH_Pos), all in gunRoot space
        public static bool GunAxes(ActiveWeapon gun, Transform gunRoot, out Vector3 barrel, out Vector3 up, out Vector3 grip)
        {
            barrel = Vector3.forward; up = Vector3.up; grip = Vector3.zero;
            Transform muzzle = gun.MuzPos();
            MeshFilter body = null; float biggest = 0f;
            foreach (var mf in gunRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                float s = Vector3.Scale(mf.sharedMesh.bounds.size, mf.transform.lossyScale).magnitude;
                if (s > biggest) { biggest = s; body = mf; }
            }
            if (body == null) return false;
            Bounds mb = body.sharedMesh.bounds;
            Vector3 centre = body.transform.TransformPoint(mb.center);
            Vector3 b = muzzle != null ? muzzle.forward : body.transform.forward;
            if (muzzle != null && Vector3.Dot(b, muzzle.position - centre) < 0f) b = -b;

            Vector3[] axes = { body.transform.right, body.transform.up, body.transform.forward };
            Vector3 size = Vector3.Scale(mb.size, body.transform.lossyScale);
            float[] len = { Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z) };
            int along = 0; float best = -1f;
            for (int i = 0; i < 3; i++) { float d = Mathf.Abs(Vector3.Dot(axes[i].normalized, b)); if (d > best) { best = d; along = i; } }
            int thin = -1; float thinLen = float.MaxValue;
            for (int i = 0; i < 3; i++) { if (i == along) continue; if (len[i] < thinLen) { thinLen = len[i]; thin = i; } }
            int other = 3 - along - thin;
            Vector3 u = Vector3.ProjectOnPlane(axes[other].normalized, b).normalized;

            Transform rh = FindDeep(gunRoot, "RH_Pos");
            Vector3 gripW = rh != null ? rh.position : gunRoot.position;
            Vector3 front = muzzle != null ? muzzle.position : centre;
            if (Vector3.Dot(gripW - front, u) > 0f) u = -u; //The grip hangs below the barrel
            if (u.sqrMagnitude < 0.5f) return false;

            Quaternion inv = Quaternion.Inverse(gunRoot.rotation);
            barrel = (inv * b).normalized;
            up = (inv * u).normalized;
            grip = gunRoot.InverseTransformPoint(gripW);
            return true;
        }

        // ---------- overlays ----------

        void OnDisable()
        {
            Hook(null);
            GiveRigsBack();
            holdWeight = aimWeight = handWeight = 0f;
        }

        void Hook(ActiveWeapon gun)
        {
            if (hooked == gun) return;
            if (hooked != null) { hooked.Fired -= OnFired; hooked.Reloading -= OnReloading; }
            hooked = gun;
            if (hooked != null) { hooked.Fired += OnFired; hooked.Reloading += OnReloading; }
        }

        void OnFired()
        {
            if (!hasOverlay || !Active || !packClip || Busy) return;
            anims.PackShoot(anims.CornerShot()); //The standing shot over a lean would pull the upper body back square
        }

        void OnReloading()
        {
            if (!hasOverlay || !PackGun || Busy) return;
            //As long as the gun's own reload clip runs, if it has one
            float own = fighter != null && fighter.weaponConfig != null ? fighter.weaponConfig.ReloadSeconds : 0f;
            reloadUntil = Time.time + (own > 0f ? own * 0.9f : packReloadTime);
            anims.PackReload();
        }

        // ---------- 2. Rigs off while a pack gun is held ----------

        void Update()
        {
            if (!ready) return;
            var gun = fighter != null ? fighter.activeWeapon : null;
            Hook(gun);
            bool holding = PackGun && gun != null && gun.gameObject.activeInHierarchy;
            packClip = holding && anims.PlayingPackClip();
            firing = packClip && anims.InState(fireHashes);
            firingFor = firing && !Busy ? firingFor + Time.deltaTime : 0f;

            //NPCs wait out an empty magazine before refilling: show the reload while they wait
            if (hooked != null && hooked.CurClip <= 0 && !Busy && holding && packClip) OnReloading();
            anims.UpdatePackOverlay(Time.deltaTime);

            float step = Time.deltaTime / Mathf.Max(0.01f, blendTime);
            //A draw drops the IK at once (the overlay takes the arms within its fade-in) and brings it back as it ends
            float busyStep = Drawing || Throwing ? Time.deltaTime / 0.1f : step;
            holdWeight = Mathf.MoveTowards(holdWeight, holding ? 1f : 0f, step);
            aimWeight = Mathf.MoveTowards(aimWeight, firing && fighter.EnemyPos != null && !Busy ? 1f : 0f, Busy ? busyStep : step);
            handWeight = Mathf.MoveTowards(handWeight, packClip && !Busy ? 1f : 0f, Busy ? busyStep : step);
            bool carry = lowerPistolCarry && packClip && fighter.PackAnimSet == 1 && !firing && !Busy && anims.InState(carryStates);
            carryWeight = Mathf.MoveTowards(carryWeight, carry ? 1f : 0f, step * 0.7f);
            bool smgCarry = lowerSmgCarry && packClip && fighter.PackAnimSet == 2 && !firing && !Busy && !Reloading && anims.InState(carryStates);
            smgCarryWeight = Mathf.MoveTowards(smgCarryWeight, smgCarry ? 1f : 0f, step * 0.7f);
            bool hip = smgHipFire && fighter.PackAnimSet == 2 && aimWeight > 0.001f && firing && !Busy && !Reloading;
            hipWeight = Mathf.MoveTowards(hipWeight, hip ? 1f : 0f, Busy ? busyStep : step);
            bool shoulder = rifleShoulder && (fighter.PackAnimSet == 4 || (fighter.weaponConfig != null && fighter.weaponConfig.shoulderFire)) && aimWeight > 0.001f && firing && !Busy && !Reloading;
            rifleWeight = Mathf.MoveTowards(rifleWeight, shoulder ? 1f : 0f, Busy ? busyStep : step);
            bool lean = leanWant != Vector3.zero && holding && !Busy;
            if (lean) leanDir = leanWant;
            leanWeight = Mathf.MoveTowards(leanWeight, lean ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, leanBlend));

            if (rigBuilder != null)
            {
                var layers = rigBuilder.layers;
                if (Active && rigWeights == null)
                {
                    rigWeights = new float[layers.Count];
                    rigActive = new bool[layers.Count];
                    for (int i = 0; i < layers.Count; i++)
                    {
                        rigWeights[i] = layers[i].rig != null ? layers[i].rig.weight : 0f;
                        rigActive[i] = layers[i].active;
                    }
                }
                if (rigWeights != null)
                {
                    for (int i = 0; i < layers.Count && i < rigWeights.Length; i++)
                    {
                        var rig = layers[i].rig;
                        if (rig == null) continue;
                        rig.weight = rigWeights[i] * (1f - holdWeight);
                        //Fully held here: switch the layer off as well. At weight 0 a rig that constrains the hand bones
                        //themselves (Hayes's: a MultiPosition on the hand socket, finger-tipped hand IK) still drags the arm.
                        layers[i].active = rigActive[i] && holdWeight < 0.999f;
                    }
                    if (!Active) GiveRigsBack();
                }
            }
            if (Active && weaponIK != null) weaponIK.AimWeight = Mathf.Min(weaponIK.AimWeight, 1f - holdWeight);
        }

        void GiveRigsBack()
        {
            if (rigBuilder == null || rigWeights == null) return;
            var layers = rigBuilder.layers;
            for (int i = 0; i < layers.Count && i < rigWeights.Length; i++)
            {
                if (layers[i].rig != null) layers[i].rig.weight = rigWeights[i];
                layers[i].active = rigActive[i];
            }
            rigWeights = null;
            rigActive = null;
        }

        // ---------- 3. Aim and support hand ----------

        void LateUpdate()
        {
            if (!ready || !Active || fighter.activeWeapon == null) return;
            var gun = fighter.activeWeapon;
            if (gun != gunFor) MeasureGun(gun);
            var g = gun.transform;

            //Leaning out round tall cover: tilt the spine sideways towards the open edge (the standing aim does the rest)
            if (leanWeight > 0.001f && leanDir != Vector3.zero)
            {
                float a = Mathf.SmoothStep(0f, 1f, leanWeight) * leanAngle;
                Vector3 axis = Vector3.Cross(Vector3.up, leanDir); //Turning about this carries the top of the spine towards leanDir
                foreach (var b in spine) b.rotation = Quaternion.AngleAxis(a / spine.Length, axis) * b.rotation;
                if (head != null) head.rotation = Quaternion.AngleAxis(-a * leanHeadLevel, axis) * head.rotation;
            }

            //Spine: barrel onto the target (the clip already points it roughly there)
            Transform target = fighter.EnemyPos;
            if (aimWeight > 0.001f && target != null && spineAimWeight > 0f)
            {
                aim.transform = g;
                aim.axis = barrelLocal;
                aim.IKPosition = target.position + Vector3.up * targetHeight;
                aim.IKPositionWeight = aimWeight * spineAimWeight;
                aim.Update();
            }

            //Pistol carry: the right hand (and the gun fitted in it) lower and tip forward, before the left hand follows it
            if (carryWeight > 0.001f && rightArm.initiated)
            {
                Transform hand = rightArm.bone3.transform;
                rightArm.IKPosition = hand.position - transform.up * carryDrop + transform.forward * carryForward;
                rightArm.IKRotation = Quaternion.AngleAxis(carryPitch, transform.right) * hand.rotation;
                rightArm.IKPositionWeight = carryWeight;
                rightArm.IKRotationWeight = carryWeight;
                rightArm.Update();
            }

            //SMG carry: the right hand (and the gun) at low ready in front of the chest, the barrel forward and down
            if (smgCarryWeight > 0.001f && rightArm.initiated && upperChest != null)
            {
                Vector3 want = Quaternion.AngleAxis(smgCarryPitch, transform.right) * transform.forward;
                rightArm.IKPosition = BentReach(upperChest.position - transform.up * smgCarryDrop + transform.forward * smgCarryForward + transform.right * smgCarrySide);
                rightArm.IKRotation = HandHolding(g, want);
                rightArm.IKPositionWeight = smgCarryWeight;
                rightArm.IKRotationWeight = smgCarryWeight;
                RightArmUpdate(smgElbowBend);
            }

            //SMG hip fire: the right hand (and the gun) come down from the shoulder, and turn so the barrel is back on the
            //target from the lower spot; the left hand follows the gun below
            if (hipWeight > 0.001f && rightArm.initiated)
            {
                Transform hand = rightArm.bone3.transform;
                Vector3 offset = -transform.up * hipDrop + transform.forward * hipForward;
                Vector3 want = g.TransformDirection(barrelLocal);
                if (target != null)
                {
                    Transform muz = gun.MuzPos();
                    Vector3 from = (muz != null ? muz.position : g.position) + offset;
                    want = target.position + Vector3.up * targetHeight - from;
                }
                rightArm.IKPosition = BentReach(hand.position + offset);
                rightArm.IKRotation = HandHolding(g, want);
                rightArm.IKPositionWeight = hipWeight;
                rightArm.IKRotationWeight = hipWeight;
                RightArmUpdate(smgElbowBend);
            }

            //Rifle shouldered: the head looks along the line to the target, tipped onto the stock; the gun lies on that line
            //just under the eye with its butt back in the shoulder, and the right hand is placed to hold it there
            if (rifleWeight > 0.001f && target != null && rightArm.initiated && head != null && gunShape && rightShoulder != null)
            {
                Vector3 aimAt = target.position + Vector3.up * targetHeight;
                Vector3 hf = head.rotation * headFwdLocal;
                Vector3 want = aimAt - head.position;
                Quaternion look = Quaternion.FromToRotation(hf, want);
                Quaternion tilt = Quaternion.AngleAxis(-cheekTilt, want.normalized); //Lean the head right, onto the stock
                head.rotation = Quaternion.Slerp(Quaternion.identity, tilt * look, rifleWeight) * head.rotation;

                hf = head.rotation * headFwdLocal;
                Vector3 hu = head.rotation * headUpLocal;
                Vector3 hr = Vector3.Cross(hu, hf);
                Vector3 eye = head.position + hr * eyeOffset.x + hu * eyeOffset.y + hf * eyeOffset.z;
                Vector3 d = (aimAt - eye).normalized;
                Vector3 up = Vector3.ProjectOnPlane(Vector3.up, d).normalized;
                Quaternion gunRot = Quaternion.LookRotation(d, up) * Quaternion.Inverse(Quaternion.LookRotation(barrelLocal, upLocal));
                float s = g.lossyScale.x;
                Vector3 sight = gunRot * (gunSight * s), butt = gunRot * (gunButt * s);
                Vector3 pocket = Vector3.Lerp(rightShoulder.position, upperChest.position, shoulderIn);
                float k = Vector3.Dot(pocket - eye, d) - Vector3.Dot(butt - sight, d); //Back along the line until the butt meets the shoulder
                Vector3 gunPos = eye - up * sightBelowEye + d * k - sight;

                //The hand holds the gun as it does now: carry that grip over to the gun's new place
                Transform hand = rightArm.bone3.transform;
                Vector3 relPos = Quaternion.Inverse(g.rotation) * (hand.position - g.position);
                Quaternion relRot = Quaternion.Inverse(g.rotation) * hand.rotation;
                rightArm.IKPosition = gunPos + gunRot * relPos;
                rightArm.IKRotation = gunRot * relRot;
                rightArm.IKPositionWeight = rifleWeight;
                rightArm.IKRotationWeight = rifleWeight;
                rightArm.Update();
            }

            //Left hand onto the gun (it lets go to fetch the magazine)
            if (lhMarker != null && supportHandWeight > 0f && handWeight > 0.001f)
            {
                leftArm.IKPosition = lhMarker.position;
                leftArm.IKRotation = lhMarker.rotation;
                leftArm.IKPositionWeight = handWeight * supportHandWeight;
                leftArm.IKRotationWeight = handWeight * supportHandWeight * 0.5f; //Mostly the clip's wrist
                leftArm.Update();
            }
        }

        //Aim axis: the barrel in the gun's own frame
        void MeasureGun(ActiveWeapon gun)
        {
            gunFor = gun;
            lhMarker = FindDeep(gun.transform, "LH_Pos");
            if (!aim.initiated) aim.Initiate(transform);
            if (!leftArm.initiated) leftArm.Initiate(transform);
            if (!rightArm.initiated && rightArm.bone1.transform != null) rightArm.Initiate(transform);
            if (GunAxes(gun, gun.transform, out Vector3 b, out Vector3 u, out Vector3 grip)) { barrelLocal = b; upLocal = u; }
            gunShape = MeasureShape(gun.transform, grip);
        }

        //The right hand's rotation that holds the gun (as it is held now) with its barrel along want and its top up,
        //magazine down: built from the gun's own axes, so the wrist is never rolled over the way turning the clip's pose can
        Quaternion HandHolding(Transform g, Vector3 want)
        {
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, want);
            if (up.sqrMagnitude < 1e-4f) up = transform.forward;
            Quaternion gunRot = Quaternion.LookRotation(want, up) * Quaternion.Inverse(Quaternion.LookRotation(barrelLocal, upLocal));
            Transform hand = rightArm.bone3.transform;
            return gunRot * (Quaternion.Inverse(g.rotation) * hand.rotation);
        }

        //The right arm IK with this elbow bend just for now (the carries and the pistol use their own)
        void RightArmUpdate(IKSolverLimb.BendModifier bend)
        {
            var was = rightArm.bendModifier;
            rightArm.bendModifier = bend;
            rightArm.Update();
            rightArm.bendModifier = was;
        }

        //A right-hand target pulled in towards the shoulder until it is within smgArmReach of the arm's length (a bent elbow)
        Vector3 BentReach(Vector3 target)
        {
            Transform sh = rightArm.bone1.transform, el = rightArm.bone2.transform, wr = rightArm.bone3.transform;
            float arm = Vector3.Distance(sh.position, el.position) + Vector3.Distance(el.position, wr.position);
            Vector3 d = target - sh.position;
            float max = arm * smgArmReach;
            return d.magnitude > max ? sh.position + d.normalized * max : target;
        }

        //The gun's butt (its rearmost point, at the bore's height and middle) and sight (its top, above the grip), in
        //gun-root space without scale, from the mesh of its biggest body
        bool MeasureShape(Transform gunRoot, Vector3 grip)
        {
            MeshFilter body = null; float biggest = 0f;
            foreach (var mf in gunRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                float sz = Vector3.Scale(mf.sharedMesh.bounds.size, mf.transform.lossyScale).magnitude;
                if (sz > biggest) { biggest = sz; body = mf; }
            }
            if (body == null) return false;
            Vector3[] verts;
            if (body.sharedMesh.isReadable) verts = body.sharedMesh.vertices;
            else
            {
                //Not readable at runtime: the mesh's box corners will do
                Bounds mb = body.sharedMesh.bounds; Vector3 c = mb.center, e = mb.extents;
                verts = new Vector3[8];
                for (int i = 0; i < 8; i++) verts[i] = c + Vector3.Scale(e, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            }
            Vector3 side = Vector3.Cross(upLocal, barrelLocal);
            float sc = Mathf.Max(1e-5f, gunRoot.lossyScale.x);
            float minAlong = float.MaxValue, sumSide = 0f;
            float gripAlong = Vector3.Dot(grip, barrelLocal);
            var local = new Vector3[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                //Root space, unscaled: the same units as RH_Pos (grip)
                local[i] = gunRoot.InverseTransformPoint(body.transform.TransformPoint(verts[i]));
                minAlong = Mathf.Min(minAlong, Vector3.Dot(local[i], barrelLocal));
                sumSide += Vector3.Dot(local[i], side);
            }
            float midSide = sumSide / Mathf.Max(1, verts.Length);
            float upAtGrip = float.MinValue, upSum = 0f; int upN = 0;
            for (int i = 0; i < local.Length; i++)
            {
                float a = Vector3.Dot(local[i], barrelLocal), uu = Vector3.Dot(local[i], upLocal);
                if (Mathf.Abs(a - gripAlong) < 0.12f / sc) upAtGrip = Mathf.Max(upAtGrip, uu);
                if (a < minAlong + 0.03f / sc) { upSum += uu; upN++; }
            }
            if (upAtGrip == float.MinValue) foreach (var v in local) upAtGrip = Mathf.Max(upAtGrip, Vector3.Dot(v, upLocal)); //Box corners: the top overall
            gunSight = barrelLocal * gripAlong + upLocal * upAtGrip + side * midSide;
            gunButt = barrelLocal * minAlong + upLocal * (upN > 0 ? upSum / upN : upAtGrip) + side * midSide;
            return true;
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { var r = FindDeep(c, name); if (r != null) return r; }
            return null;
        }
    }
}
