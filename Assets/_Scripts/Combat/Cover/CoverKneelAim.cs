using RootMotion.FinalIK;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using Rambler.Movement;

namespace Rambler.Combat
{
    //Kneeling pistol fire behind low cover (animator state "Cover Low Fire", Kneel_Pistol_Fire).
    //While it plays, the weapon rigs let go of the hands, and (Final IK, run here in a fixed order after the animation):
    //  1. the right hand turns so this character's own gun points straight down the line of sight
    //     (the clip was keyed on the guard's pistol; other guns sit in the hand differently),
    //  2. an aim solver bends the spine so the barrel points at the target,
    //  3. a limb solver puts the left hand on the gun's LH_Pos marker.
    [DefaultExecutionOrder(100)] //After Mover, which sets the rig weights each Update
    public class CoverKneelAim : MonoBehaviour
    {
        [Tooltip("States that fire from cover: hands on the gun and the spine aims at the target.")]
        [SerializeField] string[] fireStates = { "Cover Low Fire", "Corner Shoot L", "Corner Shoot R" };
        [Tooltip("Out of cover: aiming (standing or strafing) on the pack's pistol / SMG clips also holds the gun the pack's way, " +
                 "aims the spine at the target and plays the pack shoot / reload overlays (otherwise the weapon rigs hide the recoil).")]
        [SerializeField] bool packAimOutOfCover = true;
        [Tooltip("Fire states whose own clips (not the pack's) are made for this IK. Others only use it with pack clips (rifles keep their rigs).")]
        [SerializeField] string[] ownClipFireStates = { "Cover Low Fire" };
        [Tooltip("Seconds to blend the IK in and out.")]
        [SerializeField] float blendTime = 0.2f;
        [Tooltip("Aim at this height on the target.")]
        [SerializeField] float targetHeight = 1.2f;
        [Range(0f, 1f)]
        [SerializeField] float spineAimWeight = 1f;
        [Range(0f, 1f)]
        [SerializeField] float supportHandWeight = 1f;
        [Tooltip("The right arm shares the aiming with the spine (the usual Final IK gun aim). Off: the spine does it all, " +
                 "which folds the body over when a clip's gun points well away from the target.")]
        [SerializeField] bool aimWithArm = true;
        [Tooltip("With aimWithArm: each spine bone's share of the aim (the arm bones take the rest).")]
        [Range(0f, 1f)] [SerializeField] float spineShare = 0.35f;
        [Tooltip("How far the aim may turn the body away from the clip's pose (0 free, 1 none). Stops the torso folding.")]
        [Range(0f, 1f)] [SerializeField] float aimClamp = 0.35f;
        [Tooltip("Hiding states: the gun is held this way only while they play a TacticalMoves pack clip.")]
        [SerializeField] string[] hideStates = { "Cover Low", "Stand Corner Hide L", "Stand Corner Hide R" };
        [Header("TacticalMoves pack clips (set by the setup script)")]
        [Tooltip("The pack gun's barrel and up in this character's right-hand bone space: in pack clips our gun is turned to match.")]
        [SerializeField] Vector3 packBarrelInHand = Vector3.forward;
        [SerializeField] Vector3 packUpInHand = Vector3.up;
        [Tooltip("The same for the pack's SMG clips (its SMG sits in the hand differently).")]
        [SerializeField] Vector3 packSmgBarrelInHand = Vector3.forward;
        [SerializeField] Vector3 packSmgUpInHand = Vector3.up;
        [Tooltip("The same for the pack's shotgun clips.")]
        [SerializeField] Vector3 packShotgunBarrelInHand = Vector3.forward;
        [SerializeField] Vector3 packShotgunUpInHand = Vector3.up;

        Animator anim;
        Fighter fighter;
        Mover mover;
        WeaponIK weaponIK;
        Rig mainRig;
        RigBuilder rigBuilder;
        float[] rigWeights; //Each rig layer's weight before kneeling, restored after
        bool[] rigActive;   //And whether it was switched on
        readonly IKSolverAim aim = new IKSolverAim();
        readonly IKSolverLimb leftArm = new IKSolverLimb();
        bool ready;
        float weight;
        int[] fireHashes, hideHashes, ownHashes;
        bool firing, packClip, packSmg, packShotgun;

        //The gun's barrel and "up" (out of the grip) in its own rotation frame, worked out once per gun
        ActiveWeapon gunFor;
        Vector3 barrelLocal = Vector3.forward, upLocal = Vector3.up;
        Transform lhMarker;

        public bool Active => weight > 0.001f;

        //Pack shoot / reload overlay on the "Pack Upper" layer
        static readonly int PackShootHash = Animator.StringToHash("PackShoot");
        static readonly int PackReloadHash = Animator.StringToHash("PackReload");
        static readonly int PackShootState = Animator.StringToHash("Pack Shoot");
        static readonly int PackReloadState = Animator.StringToHash("Pack Reload");
        //Which shot the overlay plays: 0 standing, 1 leaning out round a tall cover's right edge, 2 its left edge
        //(the standing shot over a lean would pull the upper body back square)
        static readonly int PackShootPoseHash = Animator.StringToHash("PackShootPose");
        static readonly int CornerShootR = Animator.StringToHash("Corner Shoot R");
        static readonly int CornerShootL = Animator.StringToHash("Corner Shoot L");
        bool hasShootPose;
        [Tooltip("Seconds the pack reload takes (the left hand leaves the gun meanwhile).")]
        [SerializeField] float packReloadTime = 1.9f;
        int upperLayer = -1;
        float reloadUntil;
        ActiveWeapon hooked;
        bool Reloading => Time.time < reloadUntil;

        void Awake()
        {
            anim = GetComponent<Animator>();
            fighter = GetComponent<Fighter>();
            mover = GetComponent<Mover>();
            weaponIK = GetComponent<WeaponIK>();
            if (mover != null)
            {
                var f = typeof(Mover).GetField("mainRig", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                mainRig = f != null ? f.GetValue(mover) as Rig : null;
            }
            fireHashes = System.Array.ConvertAll(fireStates, Animator.StringToHash);
            hideHashes = System.Array.ConvertAll(hideStates, Animator.StringToHash);
            if (packAimOutOfCover)
            {
                System.Array.Resize(ref fireHashes, fireHashes.Length + 1);
                fireHashes[fireHashes.Length - 1] = Animator.StringToHash("Aim Locomotion");
                //Walking / running on the pack's armed clips (Mover LocoSet): the clip's arms carry the gun, not the rigs
                System.Array.Resize(ref hideHashes, hideHashes.Length + 1);
                hideHashes[hideHashes.Length - 1] = Animator.StringToHash("locomotion");
            }
            ownHashes = System.Array.ConvertAll(ownClipFireStates, Animator.StringToHash);
            rigBuilder = GetComponent<RigBuilder>();
        }

        void Start()
        {
            if (anim == null || !anim.isHuman) { enabled = false; return; }
            var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
            var chest = anim.GetBoneTransform(HumanBodyBones.Chest);
            var upper = anim.GetBoneTransform(HumanBodyBones.UpperChest);
            var chain = new System.Collections.Generic.List<Transform>();
            foreach (var b in new[] { spine, chest, upper }) if (b != null && !chain.Contains(b)) chain.Add(b);
            var la = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var lf = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            var lh = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            if (chain.Count == 0 || la == null || lf == null || lh == null) { enabled = false; return; }
            int spineBones = chain.Count;
            if (aimWithArm)
            {
                var ra = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                var rh = anim.GetBoneTransform(HumanBodyBones.RightHand);
                if (ra != null && rh != null) { chain.Add(ra); chain.Add(rh); }
            }
            aim.SetChain(chain.ToArray(), transform);
            if (chain.Count > spineBones)
                for (int i = 0; i < aim.bones.Length; i++) aim.bones[i].weight = i < spineBones ? spineShare : 1f;
            aim.clampWeight = aimWithArm ? aimClamp : 0.1f;
            aim.maxIterations = 4;
            leftArm.SetChain(la, lf, lh, transform);
            leftArm.goal = AvatarIKGoal.LeftHand;
            leftArm.bendModifier = IKSolverLimb.BendModifier.Animation;
            upperLayer = anim.GetLayerIndex("Pack Upper");
            foreach (var p in anim.parameters) if (p.nameHash == PackShootPoseHash) hasShootPose = true;
            ready = true;
        }

        //The state that is (or is becoming) current
        int TargetState()
        {
            return anim.IsInTransition(0) ? anim.GetNextAnimatorStateInfo(0).shortNameHash : anim.GetCurrentAnimatorStateInfo(0).shortNameHash;
        }

        //Is the heaviest clip playing in that state one of the TacticalMoves pack's (named Anim_...)?
        bool PackClipPlaying()
        {
            var infos = anim.IsInTransition(0) ? anim.GetNextAnimatorClipInfo(0) : anim.GetCurrentAnimatorClipInfo(0);
            float best = 0f; string name = null;
            foreach (var ci in infos) if (ci.weight > best && ci.clip != null) { best = ci.weight; name = ci.clip.name; }
            packSmg = name != null && name.StartsWith("Anim_SMG");
            packShotgun = name != null && name.StartsWith("Anim_ShotGun");
            return name != null && name.StartsWith("Anim_");
        }

        bool InKneelState()
        {
            int s = TargetState();
            firing = System.Array.IndexOf(fireHashes, s) >= 0;
            bool hiding = System.Array.IndexOf(hideHashes, s) >= 0;
            packClip = (firing || hiding) && PackClipPlaying();
            if (firing && !packClip && System.Array.IndexOf(ownHashes, s) < 0) firing = false; //e.g. a rifle leaning out on its own clip and rigs
            return firing || (hiding && packClip);
        }

        void OnDisable()
        {
            Hook(null);
            //Give the weapon rigs back as they were
            if (rigBuilder != null && rigWeights != null)
            {
                var layers = rigBuilder.layers;
                for (int i = 0; i < layers.Count && i < rigWeights.Length; i++)
                {
                    if (layers[i].rig != null) layers[i].rig.weight = rigWeights[i];
                    layers[i].active = rigActive[i];
                }
                rigWeights = null;
                rigActive = null;
            }
            weight = 0f;
        }

        void Hook(ActiveWeapon gun)
        {
            if (hooked == gun) return;
            if (hooked != null) { hooked.Fired -= OnFired; hooked.Reloading -= OnReloading; }
            hooked = gun;
            if (hooked != null) { hooked.Fired += OnFired; hooked.Reloading += OnReloading; }
        }

        bool PackGun => fighter != null && fighter.PackAnimSet > 0;

        void OnFired()
        {
            if (upperLayer < 0 || !Active || !packClip || Reloading) return;
            if (hasShootPose)
            {
                int s = TargetState();
                anim.SetFloat(PackShootPoseHash, s == CornerShootR ? 1f : s == CornerShootL ? 2f : 0f);
            }
            anim.SetTrigger(PackShootHash);
        }

        void OnReloading()
        {
            if (upperLayer < 0 || !PackGun || Reloading) return;
            reloadUntil = Time.time + packReloadTime;
            anim.ResetTrigger(PackShootHash);
            anim.SetTrigger(PackReloadHash);
        }

        void Update()
        {
            if (!ready) return;
            Hook(fighter != null ? fighter.activeWeapon : null);
            //NPCs wait out an empty magazine before refilling: show the reload while they wait
            if (hooked != null && hooked.CurClip <= 0 && !Reloading && PackGun && Active) OnReloading();
            if (upperLayer >= 0)
            {
                //The layer's resting state is empty (a default arms-down pose), so the layer fades out before the clip ends
                var st = anim.GetCurrentAnimatorStateInfo(upperLayer);
                bool overlay = st.shortNameHash == PackShootState || st.shortNameHash == PackReloadState;
                float t = st.normalizedTime;
                float target = !overlay ? 0f : t < 0.78f ? 1f : Mathf.Clamp01(1f - (t - 0.78f) / 0.12f);
                anim.SetLayerWeight(upperLayer, Mathf.MoveTowards(anim.GetLayerWeight(upperLayer), target, Time.deltaTime / 0.06f));
            }
            bool want = InKneelState() && fighter != null && fighter.activeWeapon != null;
            weight = Mathf.MoveTowards(weight, want ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, blendTime));
            //The kneel's own arms hold the gun: let go of the standing weapon rigs (and give them back afterwards)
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
                        rig.weight = rigWeights[i] * (1f - weight); //Back to the stored weight once the blend is out
                        //Fully held by this IK: switch the layer off as well. At weight 0 a rig that constrains the hand bones
                        //themselves (Hayes's: a MultiPosition on the hand socket, finger-tipped hand IK) still drags the arm up.
                        layers[i].active = rigActive[i] && weight < 0.999f;
                    }
                    if (!Active)
                    {
                        for (int i = 0; i < layers.Count && i < rigActive.Length; i++) layers[i].active = rigActive[i];
                        rigWeights = null;
                        rigActive = null;
                    }
                }
            }
            if (!Active) return;
            if (weaponIK != null) weaponIK.AimWeight = Mathf.Min(weaponIK.AimWeight, 1f - weight);
        }

        void LateUpdate()
        {
            if (!ready || !Active || fighter.activeWeapon == null) return;
            var gun = fighter.activeWeapon;
            if (gun != gunFor) MeasureGun(gun);
            var g = gun.transform;
            var rh = anim.GetBoneTransform(HumanBodyBones.RightHand);

            //1. Right hand: in a pack clip, the gun sits the way the pack's own gun sits in that hand;
            //   in our own kneel clip, barrel along the body's facing, grip upright
            Quaternion gunAim = packClip
                ? (packShotgun ? Quaternion.LookRotation(rh.rotation * packShotgunBarrelInHand, rh.rotation * packShotgunUpInHand)
                 : packSmg ? Quaternion.LookRotation(rh.rotation * packSmgBarrelInHand, rh.rotation * packSmgUpInHand)
                           : Quaternion.LookRotation(rh.rotation * packBarrelInHand, rh.rotation * packUpInHand))
                : Quaternion.LookRotation(transform.forward, Vector3.up);
            Quaternion want = gunAim * Quaternion.Inverse(Quaternion.LookRotation(barrelLocal, upLocal));
            Quaternion delta = want * Quaternion.Inverse(g.rotation);
            rh.rotation = Quaternion.Slerp(Quaternion.identity, delta, weight) * rh.rotation;

            //2. Spine: barrel onto the target
            Transform target = fighter.EnemyPos;
            if (firing && target != null && spineAimWeight > 0f && !Reloading)
            {
                aim.transform = g;
                aim.axis = barrelLocal;
                aim.IKPosition = target.position + Vector3.up * targetHeight;
                aim.IKPositionWeight = weight * spineAimWeight;
                aim.Update();
            }

            //3. Left hand onto the gun
            if (lhMarker != null && supportHandWeight > 0f && !Reloading) //The left hand fetches the magazine
            {
                leftArm.IKPosition = lhMarker.position;
                leftArm.IKRotation = lhMarker.rotation;
                leftArm.IKPositionWeight = weight * supportHandWeight;
                leftArm.IKRotationWeight = weight * supportHandWeight;
                leftArm.Update();
            }
        }

        //Barrel = the muzzle's forward (where shots go); up = the gun's up, square to the barrel
        void MeasureGun(ActiveWeapon gun)
        {
            gunFor = gun;
            lhMarker = FindDeep(gun.transform, "LH_Pos");
            if (!aim.initiated) aim.Initiate(transform);
            if (!leftArm.initiated) leftArm.Initiate(transform);
            Quaternion inv = Quaternion.Inverse(gun.transform.rotation);
            Transform muzzle = gun.MuzPos();
            Vector3 barrel = muzzle != null ? muzzle.forward : gun.transform.forward;
            //Some muzzle markers face backwards: the barrel must point away from the middle of the gun
            if (muzzle != null)
            {
                //The gun's own meshes only: the first Renderer is often the muzzle flash / beam particles, at the muzzle itself
                Vector3 centre = gun.transform.position;
                bool found = false; Bounds b = default;
                foreach (var r in gun.GetComponentsInChildren<Renderer>())
                {
                    if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                    if (!found) { b = r.bounds; found = true; } else b.Encapsulate(r.bounds);
                }
                if (found) centre = b.center;
                if (Vector3.Dot(barrel, muzzle.position - centre) < 0f) barrel = -barrel;
            }
            Vector3 up = Vector3.ProjectOnPlane(gun.transform.up, barrel);
            if (up.sqrMagnitude < 0.01f) up = Vector3.ProjectOnPlane(muzzle != null ? muzzle.up : Vector3.up, barrel);
            barrelLocal = (inv * barrel).normalized;
            upLocal = (inv * up).normalized;
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { var r = FindDeep(c, name); if (r != null) return r; }
            return null;
        }
    }
}
