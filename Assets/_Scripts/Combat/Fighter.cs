using System;
using Rambler.Movement;
using Rambler.Core;
using Rambler.Control;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using System.Collections;
using Rambler.Inventories;
using Rambler.Utils;
using Rambler.Saving;
using Rambler.Attributes;
using UnityEngine.Animations;

namespace Rambler.Combat
{
    public class Fighter : MonoBehaviour, IAction, ISaveable
    {
        [SerializeField] AnimatorOverrideController animatorOverride;
        [SerializeField] float timeBetweenAttacks = 1.3f;
        [SerializeField] Weapon unarmed;
        [SerializeField] ParticleSystem punchImpact;
        [SerializeField] CapsuleCollider targetCapsule;

        public CapsuleCollider TargetCap { get { return targetCapsule; } set { targetCapsule = value; } }
        public ActiveWeapon activeWeapon;
        public Transform handTransform;
        public Animator rigController;
        public Weapon weaponPickedUp;
        public Weapon lastWeaponUsed;
        public Transform ramblerRig;
        public Weapon weaponConfig;

        public Weapon SetLastWeapon { set { lastWeaponUsed = value; } get { return lastWeaponUsed; } }
        float timeSinceLastAttack =
        Mathf.Infinity;

        Transform enemyPos;
        public Transform EnemyPos { get { return enemyPos; } set { enemyPos = value; } }
        public CombatTarget otherCombatTarget;
        public CombatTarget CombatTarget { get { return otherCombatTarget; } set { otherCombatTarget = value; } }
        public bool canAttack = false;
        [Tooltip("Keep attacking the current target after the finger lifts, until it is destroyed or the next tap (set when the player taps a target or uses the door panel's Shoot button).")]
        public bool HoldTarget;
        Rambler.Ship.ShipDoorDamage attackDoor;
        PlayerController playerController;
        Vector3 hitPointVector;
        GameObject weaponRef;
        Health targetHealth;
        Rambler.Ship.ShipDoorDamage targetDoor;
        AIController aiCon;
        Inventory inv;

        //Ammo each gun had when last put away, by weapon asset name, so switching guns keeps their counts (saved too)
        readonly System.Collections.Generic.Dictionary<string, AmmoRecord> ammoByWeapon =
            new System.Collections.Generic.Dictionary<string, AmmoRecord>();

        [System.Serializable]
        struct AmmoRecord
        {
            public int clip;
            public int reserve;
        }

        [System.Serializable]
        class SaveRecord
        {
            public string weapon;
            public System.Collections.Generic.List<string> ammoWeapons = new System.Collections.Generic.List<string>();
            public System.Collections.Generic.List<int> ammoClips = new System.Collections.Generic.List<int>();
            public System.Collections.Generic.List<int> ammoReserves = new System.Collections.Generic.List<int>();
        }

        //Seconds between attacks for the current weapon: the Weapon asset's fireInterval, or timeBetweenAttacks
        public float AttackInterval => (weaponConfig != null && weaponConfig.FireInterval > 0f ? weaponConfig.FireInterval : timeBetweenAttacks) / CombatModifiers.FireRateOf(gameObject);

        WeaponIK weaponIk;
        FieldOfView FOV;
        Animator anim;
        Mover mover;
        CoverUser coverUser;
        EnemyAI enemyAI;
        CompanionBrain companionBrain;

        /// <summary>The TacticalMoves animation set for the weapon in hand (0 none / own clips, 1 pistol, 2 SMG, 3 shotgun).</summary>
        public int PackAnimSet => weaponConfig != null ? weaponConfig.CoverAnimSet : 0;

        //Distance the current weapon can hit from (0 if none yet)
        public float AttackRange => activeWeapon != null ? activeWeapon.GetRange() : 0f;

        void OnEnable()
        {
            Health.targetDeath += OnTargetDeath;
            Health.playerDeath += StopMovement;
        }

        void OnDisable()
        {
            Health.targetDeath -= OnTargetDeath;
            Health.playerDeath -= StopMovement;
        }

        void Start()
        {
            //if kneeling play kneel trigger and disable ik
            inv = GetComponent<Inventory>();
            playerController = GetComponent<PlayerController>();
            FOV = GetComponent<FieldOfView>();
            aiCon = GetComponent<AIController>();
            mover = GetComponent<Mover>();
            rigController = GetComponent<Fighter>().rigController;
            weaponIk = GetComponent<WeaponIK>();
            anim = GetComponent<Animator>();
            coverUser = GetComponent<CoverUser>();
            enemyAI = GetComponent<EnemyAI>();
            companionBrain = GetComponent<CompanionBrain>();
            if (weaponConfig == null)
            {
                //Nothing set: the last weapon used, or bare hands
                if (lastWeaponUsed != null) EquipWeapon(lastWeaponUsed);
                else EquipUnarmed();
            }
            else
            {
                if(weaponConfig != unarmed)
                {
                    EquipWeapon(weaponConfig);
                    if (inv != null) inv.AddToFirstEmptySlot(weaponConfig, 1); //Only players carry an Inventory
                }
                else
                {
                    EquipUnarmed();
                }                                
            }
        }

        // ---------- Kick and bursts ----------
        //Each shot kicks the muzzle up and widens the spread; it settles back over time. Shots come in bursts with a
        //pause between them while the shooter brings the gun back on target.
        [Header("Kick and bursts")]
        [Tooltip("Degrees per second the kick settles.")]
        [SerializeField] float kickRecovery = 7f;
        [SerializeField] float maxKick = 9f;
        [Tooltip("Extra spread in degrees when firing on the move.")]
        [SerializeField] float movingSpread = 4f;
        [Tooltip("Degrees per second the body turns onto a target.")]
        [SerializeField] float aimTurnSpeed = 300f;
        [Tooltip("Holds fire until facing within this many degrees of the target.")]
        [SerializeField] float fireWithinAngle = 15f;
        bool melee() => weaponConfig != null && weaponConfig.isMelee;
        float kick;
        int burstShotsFired;
        int burstSize;
        float burstPauseUntil;

        //Run and gun: keep moving (to a flank) and fire while doing it, instead of stopping to shoot
        public bool FireOnTheMove { get; set; }
        public float CurrentKick => kick;
        public bool BetweenBursts => Time.time < burstPauseUntil;

        void StartNewBurst()
        {
            var shots = weaponConfig != null ? weaponConfig.BurstShots : new Vector2Int(3, 5);
            burstSize = UnityEngine.Random.Range(Mathf.Max(1, shots.x), Mathf.Max(1, shots.y) + 1);
            burstShotsFired = 0;
        }

        //Where this shot actually goes: inside a cone that grows with the kick, climbing with it
        Vector3 KickedAim(Vector3 from, Vector3 aim)
        {
            Vector3 dir = aim - from;
            float dist = dir.magnitude;
            if (dist < 0.01f) return aim;
            dir /= dist;
            //Sights, grips and the Firearms skill tighten the cone (CombatModifiers; 1 for enemies)
            float spread = ((weaponConfig != null ? weaponConfig.BaseSpread : 1.5f) + kick) * CombatModifiers.SpreadOf(gameObject);
            var agent = mover != null ? mover.GetComponent<UnityEngine.AI.NavMeshAgent>() : null;
            if (agent != null && agent.velocity.sqrMagnitude > 0.25f) spread += movingSpread;
            Vector3 side = Vector3.Cross(Vector3.up, dir); if (side.sqrMagnitude < 1e-4f) side = Vector3.right; side.Normalize();
            Vector3 up = Vector3.Cross(dir, side);
            Vector2 r = UnityEngine.Random.insideUnitCircle * Mathf.Tan(spread * Mathf.Deg2Rad);
            float climb = Mathf.Tan(kick * 0.5f * Mathf.Deg2Rad); //The muzzle rides up through a burst
            Vector3 shot = dir + side * r.x + up * (r.y + climb);
            return from + shot.normalized * dist;
        }

        void AfterShot()
        {
            kick = Mathf.Min(maxKick, kick + (weaponConfig != null ? weaponConfig.KickPerShot : 1.5f) * CombatModifiers.KickOf(gameObject));
            burstShotsFired++;
            if (burstSize <= 0) StartNewBurst();
            if (burstShotsFired >= burstSize)
            {
                var pause = weaponConfig != null ? weaponConfig.BurstPause : new Vector2(0.35f, 0.8f);
                burstPauseUntil = Time.time + UnityEngine.Random.Range(pause.x, pause.y);
                StartNewBurst();
            }
        }

        //With a target the aim turn steers the body; otherwise the agent faces where it walks (both at once made it swing)
        void SteerByAgent(bool byAgent)
        {
            if (navAgent == null) navAgent = GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (navAgent != null && navAgent.updateRotation != byAgent) navAgent.updateRotation = byAgent;
        }
        UnityEngine.AI.NavMeshAgent navAgent;

        float stunnedUntil;
        public bool Stunned => Time.time < stunnedUntil;

        //Hit by an EMP weapon: no moving or attacking for a while (the hit reaction plays)
        public void Stun(float seconds)
        {
            if (seconds <= 0f) return;
            stunnedUntil = Mathf.Max(stunnedUntil, Time.time + seconds);
            if (mover != null)
            {
                mover.HaltedUntil = stunnedUntil;
                mover.CancelNav();
            }
            if (anim != null) anim.SetTrigger("HitAnim");
        }

        void Update()
        {
            timeSinceLastAttack += Time.deltaTime;
            kick = Mathf.MoveTowards(kick, 0f, kickRecovery * Time.deltaTime);
            if (Stunned) return;
            //Running to cover faces the way it runs; otherwise, with a target, the body stays on the target (aiming)
            bool dashingToCover = coverUser != null && coverUser.IsMovingToCover && !FireOnTheMove;
            SteerByAgent(enemyPos == null || (weaponConfig != null && weaponConfig.isMelee) || dashingToCover);
            if (enemyPos == null) { return; }
            if (this.gameObject.CompareTag("Enemy")) { enemyPos = TargetCap.transform; }
            if (enemyPos.CompareTag("AIConversant")) return;
            if (attackDoor != null && attackDoor.State == Rambler.Ship.ShipDoorDamage.DamageState.Destroyed) { CancelTarget(); return; } //Nothing left to hit
            if (HoldTarget && IsTargetDead()) { CancelTarget(); return; }
            if (FireOnTheMove)
            {
                //Running to a flank: shoot when in range, never stop for it
                if (GetIsInRange()) AttackBehaviour();
                return;
            }
            if (coverUser != null && coverUser.IsMovingToCover) return; //Let it reach cover before chasing or shooting
            if (!GetIsInRange())
            {
                //Guards on EnemyAI move cover to cover under its control; they don't charge an out-of-range target
                if (enemyAI == null || !enemyAI.isActiveAndEnabled) mover.MoveTo(enemyPos.transform.position, 1f);
            }
            else if(!this.gameObject.CompareTag("Player"))
            {
                if (coverUser == null || !coverUser.Repositioning) mover.CancelNav();  //Trait Run & Gun Enemy Stands Still (not while stepping onto its cover spot)
                AttackBehaviour();
            }
            else
            {
                AttackBehaviour();
            }
        }

        void AttackBehaviour()
        {
            //Hidden in cover between bursts (CoverUser's fire rhythm): no aiming round the wall, no firing
            if (coverUser != null && coverUser.HoldingFire) return;
            if (!this.gameObject.CompareTag("Player"))
            {                
                if (activeWeapon.curClip <= 0)
                {   
                    if (activeWeapon.IsAmmo == false)
                        //Play Out Of Ammo Text & Image
                        return;
                }
                //Hold fire without a clear view; whichever brain is running knows
                bool blind;
                if (enemyAI != null && enemyAI.isActiveAndEnabled) blind = !enemyAI.TargetVisible;
                else if (companionBrain != null && companionBrain.isActiveAndEnabled) blind = !companionBrain.TargetVisible;
                else blind = FOV != null && FOV.canSeePlayer == false;
                //Covering fire goes at the target's position whether or not it can be seen
                if (blind && !(coverUser != null && coverUser.Suppressing)) return;
            }

            //Turn onto the target at a natural rate (snapping round looked wrong) and only fire once nearly lined up.
            //Leaning out round tall cover the body keeps facing the wall: the arms and spine (CoverKneelAim IK) do the aiming.
            float offAim = coverUser != null && coverUser.LeanAiming ? 0f : mover.TurnTowards(enemyPos.transform.position, aimTurnSpeed);
            AssignIKTarget();
            if (offAim > fireWithinAngle && !(melee())) return;
            if (this.gameObject.CompareTag("Player") && enemyPos.gameObject.CompareTag("Companion")) return;
            if (this.gameObject.CompareTag("Companion") && enemyPos.gameObject.CompareTag("Player")) return;

            if (timeSinceLastAttack > AttackInterval)
            {
                if (HasProjectile())
                {
                    if (weaponConfig.isEMP == true)
                    {
                        anim.SetTrigger("EMPAttack");
                        timeSinceLastAttack = 0f;
                    }
                    else
                    {
                        if (activeWeapon.CurClip > 0)
                        {
                            if (BetweenBursts) return; //Bringing the muzzle back on target
                            Vector3 targetVector = GetEnemyLocation() + Vector3.up / 1.1f;
                            targetVector = KickedAim(activeWeapon.MuzPos().position, targetVector);
                            activeWeapon.LaunchProjectile(activeWeapon.MuzPos(), targetVector);
                            AfterShot();
                            timeSinceLastAttack = 0f;

                            //Titles vary in case ("pistol", "Pistol Hayes" uses "Pistol"), so compare lower-case
                            switch (weaponConfig.weaponTitle != null ? weaponConfig.weaponTitle.ToLowerInvariant() : "")
                            {
                                case "pistol":
                                    AudioManager.PlayWeaponSound(weaponSFX: AudioManager.WeaponSound.pistolShoot, activeWeapon.transform.position);
                                    break;
                                case "smg":
                                    AudioManager.PlayWeaponSound(weaponSFX: AudioManager.WeaponSound.SMGShoot, activeWeapon.transform.position);
                                    break;
                                case "rifle":
                                    AudioManager.PlayWeaponSound(weaponSFX: AudioManager.WeaponSound.RifleShoot, activeWeapon.transform.position);
                                    break;
                                case "shotgun":
                                    AudioManager.PlayWeaponSound(weaponSFX: AudioManager.WeaponSound.ShotgunShoot, activeWeapon.transform.position);
                                    break;
                            }
                            return;
                        }
                    }
                }
                else
                {
                    mover.MoveTo(enemyPos.transform.position, 10);
                    MeleeAttack(target: enemyPos);
                    timeSinceLastAttack = 0f;
                }
            }
        }

        public void EquipWeapon(Weapon weapon)
        {
            if (weapon == null) return;
            //A medkit is used, not held: heal, spend one, and keep the current weapon in hand
            if (weapon.isMedKit == true)
            {
                var health = GetComponent<Health>();
                health.RestoreHealth();
                var inv = GetComponent<Inventory>();
                if (inv != null)
                {
                    int slot = inv.FindItemSlot(weapon);
                    if (slot >= 0) inv.RemoveFromSlot(slot, 1);
                }
                return;
            }

            RememberAmmo(); //The gun being put away keeps its counts for next time
            DestroyOldWeapon(handTransform: handTransform);
            weaponConfig = weapon;

            Spawn(handTransform: handTransform, animator: anim);
            if (activeWeapon == null) return; //Weapon prefab without an ActiveWeapon
            activeWeapon.SetRigController = rigController;
            //Enemies always get a fresh gun (unlimited reserve); everyone else gets back what this gun had
            AmmoRecord ammo = default;
            bool known = !CompareTag("Enemy") && ammoByWeapon.TryGetValue(weapon.name, out ammo);
            if (known) activeWeapon.Setup(weapon, gameObject, ammo.clip, ammo.reserve);
            else activeWeapon.Setup(weapon, gameObject, -1, 0);
            if (weaponConfig.isMelee)
            {
                mover.RigWeaponUnequipped();
                RigWeightToZero();
                rigController.Play("equip_" + weapon.weaponTitle);
                StartCoroutine(nameof(AimInit));
            }
            else
            {
                RigWeightToOne();
                rigController.Play("equip_" + weapon.weaponTitle);
                mover.RigWeaponEquipped();
                StartCoroutine(nameof(AimInit));
                if (this.gameObject.CompareTag("Player"))
                {
                    playerController.ActivateAmmoCounter();
                    activeWeapon.AmmoUIInit();
                }
            }
        }

        public void EquipUnarmed()
        {
            //Equip first: this spawns the empty-handed weapon and sets activeWeapon
            EquipWeapon(weapon: unarmed);
            RigWeightToZero();
            if (playerController != null) //AI fighters have no ammo HUD
            {
                playerController.DeactivateAmmoCounter();
                if (activeWeapon != null) activeWeapon.AmmoUIInit();
            }
        }

        public void EquipPickedUpWeapon()
        {
            //Don't set weaponConfig first: EquipWeapon files the old gun's ammo under weaponConfig's name
            if (weaponPickedUp == null || weaponPickedUp.isMedKit) return;
            EquipWeapon(weaponPickedUp);
        }

        public void PlayEquipedWeaponAnim()
        {
            rigController.Play("equip_" + weaponConfig.weaponTitle);
        }

        public void RigWeightToZero()
        {
            mover.RigWeightToZero();
        }

        public void RigWeightToOne()
        {
            mover.RigWeaponEquipped();
        }

        public bool CanAttack(GameObject combatTarget)
        {
            if (combatTarget == null) { return false; }
            var targetToTest = combatTarget.GetComponent<CapsuleCollider>();
            return targetToTest != null;
        }

        public void Attack(GameObject combatTarget)
        {
            GetComponent<ActionScheduler>().StartAction(this);
            if (combatTarget != null)
            {
                if (enemyPos != combatTarget.transform) StartNewBurst(); //A new target starts a fresh burst
                enemyPos = combatTarget.GetComponent<Transform>();
                attackDoor = combatTarget.GetComponentInParent<Rambler.Ship.ShipDoorDamage>();
            }
        }

        public void CancelTarget()
        {
            CombatTarget = null;
            TargetCap = null;
            enemyPos = null;
            attackDoor = null;
            HoldTarget = false;
        }

        //Someone died: a held target is kept unless it was the one that died
        void OnTargetDeath()
        {
            if (HoldTarget && !IsTargetDead()) return;
            CancelTarget();
        }

        bool IsTargetDead()
        {
            if (enemyPos == null) return true;
            var health = enemyPos.GetComponentInParent<Health>();
            return health != null && health.IsDead();
        }

        //Refills the current gun's reserve
        public void AssignAmmo()
        {
            if (activeWeapon != null) activeWeapon.FullAmmo();
        }

        void RememberAmmo()
        {
            if (activeWeapon == null || weaponConfig == null || weaponConfig.isMelee) return;
            ammoByWeapon[weaponConfig.name] = new AmmoRecord { clip = activeWeapon.CurClip, reserve = activeWeapon.Reserve };
        }

        public void CancelNav()
        {
            mover.CancelNav();
        }

        //Saves the weapon in hand and every gun's ammo
        public object CaptureState()
        {
            RememberAmmo();
            var record = new SaveRecord { weapon = weaponConfig != null ? weaponConfig.name : null };
            foreach (var pair in ammoByWeapon)
            {
                record.ammoWeapons.Add(pair.Key);
                record.ammoClips.Add(pair.Value.clip);
                record.ammoReserves.Add(pair.Value.reserve);
            }
            return record;
        }

        public void RestoreState(object state)
        {
            //Older saves stored just the weapon name
            string weaponName = state as string;
            if (state is SaveRecord record)
            {
                weaponName = record.weapon;
                ammoByWeapon.Clear();
                for (int i = 0; i < record.ammoWeapons.Count; i++)
                {
                    ammoByWeapon[record.ammoWeapons[i]] = new AmmoRecord { clip = record.ammoClips[i], reserve = record.ammoReserves[i] };
                }
            }
            if (string.IsNullOrEmpty(weaponName)) return;
            Weapon weapon = UnityEngine.Resources.Load<Weapon>(weaponName);
            if (weapon == null)
            {
                Debug.LogWarning(name + ": saved weapon " + weaponName + " not found in Resources; keeping the current one");
                return;
            }
            //Re-equipping would store the current gun's counts over the restored ones, so forget the hand first
            weaponConfig = null;
            EquipWeapon(weapon);
        }

        public void ReloadSeq()
        {
            CancelTarget();
            rigController.SetTrigger("Reload");
            activeWeapon.Reload();
        }

        public void ReloadFin()
        {
            Debug.Log("ReloadFinCalled");
            activeWeapon.IsAmmo = true;
        }

        public void SlowRollAnim()
        {
            anim.speed = 1;
        }

        Vector3 GetEnemyLocation()
        {
            return hitPointVector = CombatTarget.TargetFuturePos(activeWeapon.AimTransform().position);
        }

        void Spawn(Transform handTransform, Animator animator)
        {
            DestroyOldWeapon(handTransform: handTransform);

            if (weaponConfig != null)
            {
                weaponRef = Instantiate(weaponConfig.equippedPrefab, handTransform);
                ActiveWeaponInit();
            }
            if (weaponConfig != null && weaponConfig.isMelee && weaponRef != null) GripBlade(weaponRef.transform);
            ApplyAnimatorFor(animator);
        }

        //Fits a blade into the right fist, whatever the rig: handle across the palm, blade out of the thumb side,
        //edge towards the knuckles. Held props are posed for gun IK, which melee does not use. The hand's axes come
        //from the avatar's T-pose (palm down, fingers out to the side, thumb forward), so rigs without finger bones work too.
        void GripBlade(Transform prop)
        {
            if (anim == null || !anim.isHuman || anim.avatar == null) return;
            Transform hand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            Transform lower = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            if (hand == null || lower == null) return;
            if (!HandAxesFromTPose(hand, out Vector3 fingersLocal, out Vector3 thumbLocal)) return;

            //The prop's longest mesh is the blade
            MeshFilter blade = null; float longest = 0f;
            foreach (var mf in prop.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null) continue;
                Vector3 size = Vector3.Scale(mf.sharedMesh.bounds.size, mf.transform.lossyScale);
                float l = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
                if (l > longest) { longest = l; blade = mf; }
            }
            if (blade == null) return;
            Bounds b = blade.sharedMesh.bounds;
            Vector3 s = b.size;
            Vector3 lengthAxis = s.z >= s.x && s.z >= s.y ? Vector3.forward : s.y >= s.x ? Vector3.up : Vector3.right;
            Vector3 widthAxis = lengthAxis == Vector3.forward ? (s.y >= s.x ? Vector3.up : Vector3.right)
                              : lengthAxis == Vector3.up ? (s.z >= s.x ? Vector3.forward : Vector3.right)
                              : (s.y >= s.z ? Vector3.up : Vector3.forward);

            Vector3 fingers = (hand.rotation * fingersLocal).normalized;
            Vector3 thumbSide = Vector3.ProjectOnPlane(hand.rotation * thumbLocal, fingers).normalized;
            Vector3 palmSide = Vector3.Cross(fingers, thumbSide).normalized; //Right hand: fingers x thumb = palm
            float forearm = Vector3.Distance(lower.position, hand.position);
            Vector3 palm = hand.position + fingers * (0.32f * forearm) + palmSide * (0.07f * forearm);

            Vector3 centre = blade.transform.TransformPoint(b.center);
            Vector3 along = blade.transform.TransformDirection(lengthAxis).normalized;
            if (Vector3.Dot(centre - palm, along) < 0f) along = -along; //Grip end to tip
            Vector3 grip = centre + along * Vector3.Dot(palm - centre, along);
            Vector3 edge = blade.transform.TransformDirection(widthAxis).normalized;

            //Blade out of the thumb side, tipped a little forward, then rolled so the edge leads with the knuckles
            Vector3 bladeWant = Vector3.Slerp(thumbSide, fingers, 0.12f).normalized;
            Quaternion turn = Quaternion.FromToRotation(along, bladeWant);
            Vector3 edgeNow = Vector3.ProjectOnPlane(turn * edge, bladeWant);
            Vector3 edgeWant = Vector3.ProjectOnPlane(fingers, bladeWant);
            if (Vector3.Dot(edgeNow, edgeWant) < 0f) edgeNow = -edgeNow; //A blade cuts both ways
            turn = Quaternion.FromToRotation(edgeNow, edgeWant) * turn;

            prop.rotation = turn * prop.rotation;
            prop.position = palm + turn * (prop.position - grip);
            prop.SetParent(hand, true); //On the hand bone itself, so finger curl does not twist it mid-swing
        }

        //The right hand's finger and thumb directions in its own space, read from the avatar's T-pose
        bool HandAxesFromTPose(Transform hand, out Vector3 fingersLocal, out Vector3 thumbLocal)
        {
            fingersLocal = thumbLocal = Vector3.zero;
            var rest = new System.Collections.Generic.Dictionary<string, Quaternion>();
            foreach (var sb in anim.avatar.humanDescription.skeleton) rest[sb.name] = sb.rotation;
            if (!rest.ContainsKey(hand.name)) return false;
            //Hand rotation relative to the character root in the T-pose
            Quaternion q = Quaternion.identity;
            for (Transform t = hand; t != null && t != anim.transform; t = t.parent)
                q = (rest.TryGetValue(t.name, out var r) ? r : t.localRotation) * q;
            Quaternion inv = Quaternion.Inverse(q);
            fingersLocal = inv * Vector3.right;   //The right arm reaches out to the character's right
            thumbLocal = inv * Vector3.forward;   //Palm down, so the thumb points forward
            return true;
        }

        //The character's own controller, and a copy of it with the punch swapped for the melee weapon's swing
        RuntimeAnimatorController baseController;
        AnimatorOverrideController swingController;
        AnimationClip swingClip;
        RuntimeAnimatorController swingBuiltFrom;

        //Puts the right controller on the animator: the swing copy while a blade with its own swing is held, else the character's own
        void ApplyAnimatorFor(Animator animator)
        {
            if (animator == null) return;
            if (animatorOverride != null) baseController = animatorOverride;
            else if (baseController == null || (animator.runtimeAnimatorController != swingController && animator.runtimeAnimatorController != null))
                baseController = animator.runtimeAnimatorController;
            if (baseController == null) return;

            AnimationClip swing = weaponConfig != null ? weaponConfig.MeleeSwing : null;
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
                    var overrides = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<AnimationClip, AnimationClip>>();
                    var inner = baseController as AnimatorOverrideController;
                    if (inner != null) inner.GetOverrides(overrides);
                    else swingController.GetOverrides(overrides);
                    for (int i = 0; i < overrides.Count; i++)
                        if (IsPunch(overrides[i].Key)) overrides[i] = new System.Collections.Generic.KeyValuePair<AnimationClip, AnimationClip>(overrides[i].Key, swing);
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
            var saved = new System.Collections.Generic.List<(int hash, AnimatorControllerParameterType type, float f, int i, bool b)>();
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

        bool HasProjectile()
        {
            if (weaponConfig.projectile != false)
            {
                return true;
            }
            else
            {
                return false;
            }
        }

        IEnumerator AimInit()
        {
            yield return new WaitForSeconds(0.3f);
            var aimTransform = activeWeapon.AimTransform();
            weaponIk.AimTransform = aimTransform;
        }

        void DestroyOldWeapon(Transform handTransform)
        {
            var oldWeapon = FindChildWithTag();
            //A blade is moved onto the hand bone (GripBlade), off the socket the search looks under
            if (weaponRef != null && weaponRef != oldWeapon && weaponRef.transform.parent != handTransform) Destroy(weaponRef);
            if (oldWeapon == null) return;
            Destroy(oldWeapon);
        }

        GameObject FindChildWithTag()
        {
            Transform hand = handTransform;
            foreach (Transform transform in hand)
            {
                if (transform.tag == "weapon")
                {
                    var childObj = transform.gameObject;
                    return childObj;
                }
            }
            return null;
        }

        void AssignIKTarget()
        {
            weaponIk.targetTransform.position = GetEnemyLocation() + (Vector3.up / 1.1f);
        }

        bool GetIsInRange()
        {
            if (enemyPos != null)
            {
                return Vector3.Distance(transform.position, enemyPos.position) < activeWeapon.GetRange();
            }
            return false;
        }

        void MeleeAttack(Transform target)
        {
            if (target == null) { return; }
            targetHealth = target.GetComponent<Health>();
            targetDoor = target.GetComponentInParent<Rambler.Ship.ShipDoorDamage>(); //Doors can be beaten down too
            anim.SetTrigger("meleeAttack");
        }

        void MeleeEvent()
        {
            if (punchImpact != null) Instantiate(punchImpact, handTransform.position, handTransform.rotation); //The effect is optional; the hit must still land
            AudioManager.PlayHumanSound(AudioManager.HumanSound.Hit2, this.transform.position);
            float hit = weaponConfig != null && weaponConfig.isMelee && weaponConfig.Damage > 0f ? weaponConfig.Damage : 50f; //A blade hits harder than a fist
            if (targetHealth != null) targetHealth.TakeDamage(hit);
            else if (targetDoor != null) targetDoor.TakeDamage(hit);
        }

        void EMPAttack()
        {
            if (HasProjectile())
            {
                activeWeapon.LaunchProjectile(handTransform, GetEnemyLocation());
            }
        }

        void EMPEnd()
        {

        }

        void EndMelee()
        {

        }

        void ActiveWeaponInit()
        {
            activeWeapon = weaponRef != null ? weaponRef.GetComponentInChildren<ActiveWeapon>() : null;
        }

        void StopMovement(GameObject player)
        {
            CancelNav();
        }
    }
}