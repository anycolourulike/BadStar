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
        Rambler.Anim.CharacterAnimation anims; //All animation goes through this (Mecanim or Animancer)
        Mover mover;
        CoverUser coverUser;
        CoverKneelAim kneelAim;
        EnemyAI enemyAI;
        CompanionBrain companionBrain;

        /// <summary>The animation set for the weapon in hand: Weapon.CoverAnimSet (0 none / own clips, 1 pistol, 2 SMG, 3 shotgun),
        /// and 4 for rifles when this character's animation has the rifle set (Animancer; Final IK holds the rifle, no weapon rig).</summary>
        public int PackAnimSet
        {
            get
            {
                if (weaponConfig == null) return 0;
                int set = weaponConfig.CoverAnimSet;
                if (set == 0 && weaponConfig.isRifle && !weaponConfig.isMelee)
                {
                    var a = anims != null ? anims : Application.isPlaying ? Rambler.Anim.CharacterAnimation.For(this) : GetComponent<Rambler.Anim.CharacterAnimation>();
                    if (Application.isPlaying) anims = a;
                    if (a != null && a.Has(Rambler.Anim.AnimFeature.RifleSet)) return 4;
                }
                return set;
            }
        }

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
            FinishDraw(); //Its coroutine stops with this: show the gun, drop the old one
        }

        // ---------- Drawing ----------
        //Changing guns during play draws the new one (CoverKneelAim plays the upper-body clip): the old gun stays in the
        //hand until it reaches the holster, then it goes and the new one appears and comes up. No shots meanwhile.
        [Header("Drawing")]
        [Tooltip("Play the draw when the gun in hand changes during play (pack guns, Animancer characters).")]
        [SerializeField] bool animateDraw = true;
        bool equipReady;                    //Start's own equip is done: later equips are weapon changes
        Coroutine drawRoutine;
        GameObject holsterProp;             //The old gun, on its way to the holster
        Renderer[] drawHidden;              //The new gun's renderers, off until the hand has it
        /// <summary>A draw is playing (the gun is not up yet).</summary>
        public bool IsDrawing => drawRoutine != null;

        //Takes the gun in hand out of the way of the swap and keeps it as a prop (no longer the weapon)
        GameObject KeepOutgoing()
        {
            var go = weaponRef != null ? weaponRef : FindChildWithTag();
            if (go == null) return null;
            go.tag = "Untagged"; //FindChildWithTag must not find it
            foreach (var b in go.GetComponentsInChildren<MonoBehaviour>(true)) b.enabled = false;
            if (weaponRef == go) weaponRef = null;
            return go;
        }

        IEnumerator DrawRoutine(float grabDelay, float readyDelay)
        {
            yield return new WaitForSeconds(grabDelay);
            if (holsterProp != null) Destroy(holsterProp);
            holsterProp = null;
            ShowDrawn();
            yield return new WaitForSeconds(Mathf.Max(0f, readyDelay - grabDelay));
            drawRoutine = null;
        }

        void ShowDrawn()
        {
            if (drawHidden != null) foreach (var r in drawHidden) if (r != null) r.enabled = true;
            drawHidden = null;
        }

        //Ends a draw at once (another equip, or this switched off)
        void FinishDraw()
        {
            if (drawRoutine != null) StopCoroutine(drawRoutine);
            drawRoutine = null;
            if (holsterProp != null) Destroy(holsterProp);
            holsterProp = null;
            ShowDrawn();
        }

        bool SelfDead() { var h = GetComponent<Health>(); return h != null && h.IsDead(); }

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
            anims = Rambler.Anim.CharacterAnimation.For(this);
            coverUser = GetComponent<CoverUser>();
            kneelAim = GetComponent<CoverKneelAim>();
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
            equipReady = true;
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
        //Line of fire: walls, cover and scenery (Obstruction and Default layers) between the muzzle and the target block
        //the shot; the shooter's own body and gun and the target itself don't. Bullets would stop at the wall anyway.
        static int lineOfFireMask = -1;
        static readonly RaycastHit[] lineHits = new RaycastHit[8];
        /// <summary>Would a shot from the gun's muzzle at the current target get there (nothing solid in the way)?</summary>
        public bool LineOfFireClear()
        {
            if (activeWeapon == null || activeWeapon.MuzPos() == null || enemyPos == null) return true;
            return ClearShot(activeWeapon.MuzPos().position, GetEnemyLocation() + Vector3.up / 1.1f);
        }

        public bool ClearShot(Vector3 muzzle, Vector3 aimPoint)
        {
            if (lineOfFireMask == -1) lineOfFireMask = LayerMask.GetMask("Default", "Obstruction");
            //A muzzle poking into a wall would pass (a ray starting inside a collider doesn't see it), so the gun
            //itself must be clear too: from the body's middle, at the muzzle's height, out to the muzzle
            return GunClear(muzzle) && SegmentClear(muzzle, aimPoint);
        }

        /// <summary>Nothing solid between the body's middle (at the muzzle's height) and the muzzle: the gun is not in a wall.
        /// Leaning out round cover it is measured from the leaning chest, which is what reaches round the edge.</summary>
        public bool GunClear(Vector3 muzzle)
        {
            if (lineOfFireMask == -1) lineOfFireMask = LayerMask.GetMask("Default", "Obstruction");
            Vector3 from = kneelAim != null && kneelAim.Leaning ? kneelAim.LeanChest : transform.position;
            return SegmentClear(new Vector3(from.x, muzzle.y, from.z), muzzle);
        }

        bool SegmentClear(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 0.02f) return true;
            int n = Physics.RaycastNonAlloc(from, d / len, lineHits, len, lineOfFireMask, QueryTriggerInteraction.Ignore);
            //The target's whole body: from its Health up (its capsule may be a child collider)
            Transform target = null;
            if (enemyPos != null)
            {
                var h = enemyPos.GetComponentInParent<Rambler.Attributes.Health>();
                target = h != null ? h.transform : enemyPos;
            }
            for (int i = 0; i < n; i++)
            {
                var t = lineHits[i].collider.transform;
                if (t.IsChildOf(transform) || (target != null && t.IsChildOf(target))) continue;
                if (lineHits[i].collider.attachedRigidbody != null && !lineHits[i].collider.attachedRigidbody.isKinematic) continue; //Loose props and bullets
                return false;
            }
            return true;
        }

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
            if (anims != null) anims.Hit();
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
            if (this.gameObject.CompareTag("Enemy") && TargetCap != null) { enemyPos = TargetCap.transform; } //Guards aim at the target's capsule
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
            //Mid-reload (the pack reload clip is still playing): wait for it, even if the magazine is already refilled
            if (kneelAim != null && kneelAim.IsReloading) return;
            //Drawing a gun: wait until it is up
            if (IsDrawing) return;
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
                        anims.EmpAttack();
                        timeSinceLastAttack = 0f;
                    }
                    else
                    {
                        if (activeWeapon.CurClip > 0)
                        {
                            if (BetweenBursts) return; //Bringing the muzzle back on target
                            Vector3 targetVector = GetEnemyLocation() + Vector3.up / 1.1f;
                            if (!ClearShot(activeWeapon.MuzPos().position, targetVector)) return; //A wall or cover in the way: hold fire
                            if (kneelAim != null && !kneelAim.ReadyToFire(targetVector)) return; //Gun not up and on target yet (after a reload, crouch, corner)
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
            //A grenade is thrown, not held: picking it in the inventory starts aiming the throw (the gun stays in hand)
            if (weapon.isGrenade)
            {
                Rambler.Control.GrenadeAim.Begin(gameObject);
                return;
            }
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

            //A gun change during play is drawn: the old gun is kept as a prop until the hand reaches the holster
            Weapon previous = weaponConfig;
            FinishDraw();
            bool draw = animateDraw && equipReady && isActiveAndEnabled && previous != null && previous != weapon
                        && !weapon.isMelee && weapon != unarmed && kneelAim != null && !SelfDead();
            GameObject outgoing = draw ? KeepOutgoing() : null;

            RememberAmmo(); //The gun being put away keeps its counts for next time
            DestroyOldWeapon(handTransform: handTransform);
            weaponConfig = weapon;

            Spawn(handTransform: handTransform, animator: anim);
            if (draw && weaponRef != null && kneelAim.Draw(PackAnimSet, out float grab, out float readyIn))
            {
                holsterProp = outgoing;
                var hide = new System.Collections.Generic.List<Renderer>();
                foreach (var r in weaponRef.GetComponentsInChildren<Renderer>()) if (r.enabled) { r.enabled = false; hide.Add(r); }
                drawHidden = hide.ToArray();
                drawRoutine = StartCoroutine(DrawRoutine(grab, readyIn));
            }
            else if (outgoing != null) Destroy(outgoing);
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
                anims.RigEquip(weapon.weaponTitle);
                StartCoroutine(nameof(AimInit));
            }
            else
            {
                RigWeightToOne();
                anims.RigEquip(weapon.weaponTitle);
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
            if (weaponPickedUp == null || weaponPickedUp.isMedKit || weaponPickedUp.isGrenade) return; //Grenades go in the pack, not the hand
            EquipWeapon(weaponPickedUp);
        }

        public void PlayEquipedWeaponAnim()
        {
            anims.RigEquip(weaponConfig.weaponTitle);
        }

        //(an equip can come before Start has found the Mover, e.g. a mission handing out loadouts)
        public void RigWeightToZero()
        {
            if (mover != null) mover.RigWeightToZero();
        }

        public void RigWeightToOne()
        {
            if (mover != null) mover.RigWeaponEquipped();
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
            anims.RigTrigger("Reload");
            activeWeapon.Reload();
        }

        public void ReloadFin()
        {
            Debug.Log("ReloadFinCalled");
            activeWeapon.IsAmmo = true;
        }

        public void SlowRollAnim()
        {
            anims.SetPlaybackSpeed(1f);
        }

        Vector3 GetEnemyLocation()
        {
            if (CombatTarget == null) return hitPointVector = enemyPos != null ? enemyPos.position : transform.position + transform.forward * 10f; //Nothing to lead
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
            //Pack guns (pistol, SMG, shotgun) sit in the hand the way the pack's own guns do, on any skeleton
            else if (weaponRef != null && kneelAim != null && PackAnimSet > 0) kneelAim.FitGun(weaponRef.transform, activeWeapon);
            //The character's own animations, with a blade's swing in place of the punch
            if (anims != null) anims.ApplyWeaponAnimations(animatorOverride, weaponConfig != null ? weaponConfig.MeleeSwing : null);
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
            if (!HandFrame.RightHandAxes(anim, out Vector3 fingersLocal, out Vector3 thumbLocal)) return;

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
            if (weaponIk != null && activeWeapon != null) weaponIk.AimTransform = activeWeapon.AimTransform(); //Characters without the old WeaponIK: CoverKneelAim aims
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
            if (weaponIk != null && weaponIk.targetTransform != null) weaponIk.targetTransform.position = GetEnemyLocation() + (Vector3.up / 1.1f);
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
            anims.Melee();
        }

        void MeleeEvent()
        {
            if (punchImpact != null) Rambler.Core.Pool.Spawn(punchImpact, handTransform.position, handTransform.rotation, null, 0f, 6); //The effect is optional; the hit must still land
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