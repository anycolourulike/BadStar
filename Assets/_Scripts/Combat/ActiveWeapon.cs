using UnityEngine;
using Rambler.Core;
using TMPro;

namespace Rambler.Combat
{
    //The gun in a character's hand (spawned from Weapon.equippedPrefab). Holds the magazine and reserve, fires
    //projectiles, reloads, and drives the player's ammo HUD. Fighter calls Setup straight after spawning it with the
    //weapon's stats and the ammo this gun had last time it was held.
    public class ActiveWeapon : MonoBehaviour
    {
        public enum WeaponType {melee, pistol, smg, shotgun, rifle, plasma, launcher};
        public WeaponType weaponType;
        [SerializeField] Transform muzzleTransform;
        public GameObject ammoCountObj;
        [SerializeField] Transform aimTransform;
        [SerializeField] GameObject MuzzleFlash;
        [SerializeField] Projectile projectile;
        [SerializeField] float weaponRange;
        public TextMeshProUGUI totalAmmoDisplay;
        public TextMeshProUGUI magDisplay;
        Animator rigController;
        public Animator SetRigController { get{return rigController;} set{rigController = value;} }
        bool reloadAmmoSFX;
        bool outOfAmmoSFX;
        float weaponDamage;
        int magAmount;
        int totalAmmo;
        bool isAmmo = true;
        public bool IsAmmo { get {return isAmmo;} set {isAmmo = value;} }
        public int maxClip;
        public int curClip;
        public int CurClip { get {return curClip;} private set{ ;} }
        //Reserve rounds not yet in the magazine
        public int Reserve => totalAmmo;

        Weapon config;          //Stats source; null until Setup (then the per-type defaults apply)
        GameObject owner;       //Who fired, stamped on each projectile so it can't hit them or their side
        bool hasSetup;
        int shownClip = -1, shownReserve = -1;
        bool isNPC;

        void Awake()
        {
            isNPC = CompareTag("NPCWeapon");
        }

        void Start()
        {
            if (isNPC && !hasSetup) FullMag();
        }

        //Called by Fighter right after spawning. clip < 0 = a fresh gun (full magazine and full reserve).
        public void Setup(Weapon weapon, GameObject owner, int clip, int reserve)
        {
            config = weapon;
            this.owner = owner;
            hasSetup = true;
            magAmount = MagazineSize();
            maxClip = magAmount * 3;
            if (clip < 0)
            {
                curClip = magAmount;
                totalAmmo = ReserveSize();
            }
            else
            {
                curClip = Mathf.Clamp(clip, 0, magAmount);
                totalAmmo = Mathf.Max(0, reserve);
            }
            isAmmo = true;
            reloadAmmoSFX = false;
            outOfAmmoSFX = false;
            RefreshDisplays(force: true);
            Prewarm();
        }

        //The pooled things this gun spawns, made now rather than on the first shots
        void Prewarm()
        {
            if (weaponType == WeaponType.melee) return;
            if (projectile != null)
            {
                Rambler.Core.Pool.Prewarm(projectile, 12);
                Rambler.Core.Pool.Prewarm(projectile.HitEffect(), 6);
            }
            Rambler.Core.Pool.Prewarm(MuzzleFlash, 3);
            Rambler.Core.Pool.Prewarm(CasingPrefab(), 10);
        }

        void Update()
        {
            if(weaponType == WeaponType.melee) return;
            if(!isNPC)
            {
               AmmoDisplay();
            }
            else if(curClip == 0)
            {
                isAmmo = false;
            }
        }

        //Binds the player's ammo HUD (found under PlayerCore) and shows this gun's counts
        public void AmmoUIInit()
        {
            GetProjectileDamage();
            var playerCore = GameObject.Find("PlayerCore");
            if (playerCore != null)
            {
                ammoCountObj = playerCore.transform.GetChild(0).GetChild(0).gameObject;
                var magazineCounter = ammoCountObj.transform.GetChild(0).gameObject;
                magazineCounter.SetActive(true);
                magDisplay = magazineCounter.GetComponentInChildren<TextMeshProUGUI>();
                var totalAmmoCounter = ammoCountObj.transform.GetChild(1).gameObject;
                totalAmmoCounter.SetActive(true);
                totalAmmoDisplay = totalAmmoCounter.GetComponentInChildren<TextMeshProUGUI>();
            }
            if (!hasSetup) FullMag(); //Older callers that never ran Setup still start with a full magazine

            if(isNPC) return;
            if(CompareTag("Companion")) return;
            RefreshDisplays(force: true);
        }

        //Full reserve (enemies, and the Timbertoes fighter)
        public void FullAmmo()
        {
            totalAmmo = ReserveSize();
        }

        public Transform AimTransform()
        {
            return aimTransform;
        }

        public Transform MuzPos()
        {
            return muzzleTransform;
        }

        //The Weapon asset's range when it sets one, otherwise this prefab's own
        public float GetRange()
        {
            return config != null && config.Range > 0f ? config.Range : weaponRange;
        }

        /// <summary>Each shot fired, and each reload started (body animations listen, e.g. CoverKneelAim).</summary>
        public event System.Action Fired, Reloading;

        public void Reload()
        {
            if (magAmount <= 0) magAmount = MagazineSize();
            if(curClip >= magAmount)  return;
            if(isNPC)
            {
                //NPCs have unlimited reserve ammo
                ReloadAnimCheck();
                FullMag();
                return;
            }
            if(totalAmmo <= 0) return;

            ReloadAnimCheck();

            //Only move as many rounds as the reserve holds
            int moved = Mathf.Min(magAmount - curClip, totalAmmo);
            totalAmmo -= moved;
            curClip += moved;
            reloadAmmoSFX = false;
            RefreshDisplays();
        }

        //NPCs: a full magazine from their unlimited reserve, whichever weapon prefab they carry
        public void RefillMagazine()
        {
            FullMag();
            isAmmo = true;
        }

        public void LaunchProjectile(Transform muzzleTransform, Vector3 target)
        {
            if(curClip <= 0) return;
            ShootAnim();
            if (owner == null)
            {
                var fighter = GetComponentInParent<Fighter>();
                if (fighter != null) owner = fighter.gameObject;
            }
            //One round of ammo; shotguns throw several pellets, each scattered inside the pellet cone
            int pellets = config != null ? config.Pellets : 1;
            float cone = config != null ? config.PelletSpread : 0f;
            Vector3 from = muzzleTransform.position;
            for (int i = 0; i < pellets; i++)
            {
                Vector3 aim = pellets > 1 && cone > 0f ? Scatter(from, target, cone) : target;
                Projectile firedProjectile = Rambler.Core.Pool.Spawn(projectile, from, muzzleTransform.rotation); //Reused, not created
                if(weaponType == WeaponType.launcher)
                {
                    firedProjectile.isGrenade = true;
                }
                firedProjectile.Owner = owner;
                firedProjectile.DamageMultiplier = CombatModifiers.DamageOf(owner); //Barrels, ammo upgrades (1 for enemies)
                if (config != null)
                {
                    if (config.Damage > 0f) firedProjectile.DamageOverride = config.Damage;
                    if (config.Range > 0f) firedProjectile.MaxRange = config.Range;
                    firedProjectile.StunSeconds = config.StunSeconds;
                }
                firedProjectile.SetTarget(aim);
                if (firedProjectile.MaxRange > 0f) firedProjectile.ApplyRange();
            }
            if (MuzzleFlash != null) //Rides the muzzle, back in the pool once its particles are done
                Rambler.Core.Pool.Spawn(MuzzleFlash, muzzleTransform.position, muzzleTransform.rotation, muzzleTransform, 0f, 8);
            EjectCasing();
            curClip--;
        }

        [Header("Casings")]
        [Tooltip("Casing thrown out with each shot. Empty: the default for the weapon type (pistol and SMG 9mm, rifle 5.56), none for others.")]
        [SerializeField] GameObject casing;
        [Tooltip("Where casings come out, in this gun's own space. Empty: worked out from the gun's shape (on the receiver, behind the muzzle).")]
        [SerializeField] Transform ejectionPort;
        [Tooltip("Most casings of one kind lying around at once (the oldest is reused).")]
        [SerializeField] int maxCasings = 40;
        static GameObject casing9mm, casing556;
        static bool casingsLoaded;
        Vector3 portLocal; Quaternion portRotLocal; bool portKnown;

        GameObject CasingPrefab()
        {
            if (casing != null) return casing;
            if (!casingsLoaded)
            {
                casingsLoaded = true;
                casing9mm = Resources.Load<GameObject>("Casings/Casing 9mm");
                casing556 = Resources.Load<GameObject>("Casings/Casing 556");
            }
            switch (weaponType)
            {
                case WeaponType.pistol: case WeaponType.smg: return casing9mm;
                case WeaponType.rifle: return casing556;
                default: return null;
            }
        }

        //One spent casing out of the right-hand side of the receiver, pooled
        void EjectCasing()
        {
            var prefab = CasingPrefab();
            if (prefab == null) return;
            if (!portKnown) FindPort();
            Vector3 pos; Quaternion rot;
            if (ejectionPort != null) { pos = ejectionPort.position; rot = ejectionPort.rotation; }
            else { pos = transform.TransformPoint(portLocal); rot = transform.rotation * portRotLocal; }
            Rambler.Core.Pool.Spawn(prefab, pos, rot, null, 0f, maxCasings);
        }

        //The receiver: on the barrel line, about 60% of the way back from the muzzle towards the grip; facing down the barrel, gun's up
        void FindPort()
        {
            portKnown = true;
            var muzzle = MuzPos();
            if (CoverKneelAim.GunAxes(this, transform, out Vector3 barrel, out Vector3 up, out Vector3 grip) && muzzle != null)
            {
                //In world space: the gun prefabs' roots are not all evenly scaled
                Vector3 b = (transform.rotation * barrel).normalized, u = (transform.rotation * up).normalized;
                Vector3 g = transform.TransformPoint(grip);
                float back = Mathf.Max(0.05f, Vector3.Dot(muzzle.position - g, b)) * 0.6f;
                portLocal = transform.InverseTransformPoint(muzzle.position - b * back);
                portRotLocal = Quaternion.Inverse(transform.rotation) * Quaternion.LookRotation(b, u);
            }
            else { portLocal = Vector3.zero; portRotLocal = Quaternion.identity; }
        }

        //A point inside a cone "degrees" wide around the line from "from" to "target", at the same distance
        static Vector3 Scatter(Vector3 from, Vector3 target, float degrees)
        {
            Vector3 dir = target - from;
            float dist = dir.magnitude;
            if (dist < 0.01f) return target;
            dir /= dist;
            Vector3 side = Vector3.Cross(Vector3.up, dir); if (side.sqrMagnitude < 1e-4f) side = Vector3.right; side.Normalize();
            Vector3 up = Vector3.Cross(dir, side);
            Vector2 r = UnityEngine.Random.insideUnitCircle * Mathf.Tan(degrees * 0.5f * Mathf.Deg2Rad);
            return from + (dir + side * r.x + up * r.y).normalized * dist;
        }

        void AmmoDisplay()
        {
            RefreshDisplays();
            if(curClip == 0 && !outOfAmmoSFX)
            {
                outOfAmmoSFX = true;
                AudioManager.PlayWeaponSound(weaponSFX: AudioManager.WeaponSound.outOfAmmo, this.transform.position);
            }
        }

        //Only rewrites the HUD text when a number has changed (no string garbage every frame)
        void RefreshDisplays(bool force = false)
        {
            if (magDisplay != null && (force || curClip != shownClip))
            {
                shownClip = curClip;
                magDisplay.text = curClip.ToString();
                magDisplay.color = curClip == 0 ? Color.red : Color.white;
            }
            if (totalAmmoDisplay != null && (force || totalAmmo != shownReserve))
            {
                shownReserve = totalAmmo;
                totalAmmoDisplay.text = totalAmmo.ToString();
                totalAmmoDisplay.color = totalAmmo == 0 ? Color.red : Color.white;
            }
        }

        void GetProjectileDamage()
        {
            if(weaponType == WeaponType.melee || projectile == null)
            {
                weaponDamage = 50;
            }
            else
            {
              weaponDamage = projectile.GetDamage();
            }
        }

        void ReloadAnimCheck()
        {
            Reloading?.Invoke();
            if(reloadAmmoSFX == false)
            {
              AudioManager.PlayWeaponSound(weaponSFX: AudioManager.WeaponSound.weaponReload, this.transform.position);
              reloadAmmoSFX = true;
            }

            if(isNPC) return; //AI reload animation is played by the AI
            if (rigController != null)
            {
                switch(this.weaponType)
                {
                    case WeaponType.pistol:
                        RigTrigger("ReloadPistol");
                        break;
                    case WeaponType.smg:
                        RigTrigger("ReloadSMG");
                        break;
                    case WeaponType.rifle:
                        RigTrigger("ReloadRifle");
                        break;
                    //Shotgun, launcher and plasma have no reload animation yet
                }
            }
            outOfAmmoSFX = false;
        }

        void FullMag()
        {
            magAmount = MagazineSize();
            maxClip = magAmount * 3;
            curClip = magAmount;
            reloadAmmoSFX = false;
            if(isNPC) return;
            RefreshDisplays();
        }

        //Weapon asset value (or the old per-type default when it is 0), times any magazine upgrade on the owner
        int MagazineSize()
        {
            int size = BaseMagazineSize();
            if (size <= 0) return size;
            return Mathf.Max(1, Mathf.RoundToInt(size * CombatModifiers.MagazineOf(owner != null ? owner : GetComponentInParent<Fighter>()?.gameObject)));
        }

        int BaseMagazineSize()
        {
            if (config != null && config.MagazineSize > 0) return config.MagazineSize;
            switch (weaponType)
            {
                case WeaponType.pistol: return 15;
                case WeaponType.smg: return 20;
                case WeaponType.rifle: return 25;
                case WeaponType.shotgun: return 5;
                case WeaponType.launcher: return 5;
                case WeaponType.plasma: return 7;
                default: return 0; //Melee
            }
        }

        int ReserveSize()
        {
            if (config != null && config.MaxReserve > 0) return config.MaxReserve;
            switch (weaponType)
            {
                case WeaponType.pistol: return 90;
                case WeaponType.smg: return 120;
                case WeaponType.rifle: return 150;
                case WeaponType.shotgun: return 50;
                case WeaponType.launcher: return 20;
                case WeaponType.plasma: return 50;
                default: return 0;
            }
        }

        //Shot and reload moves on the weapon rig go through the owner's animation (CharacterAnimation)
        void RigTrigger(string trigger)
        {
            var a = owner != null ? Rambler.Anim.CharacterAnimation.For(owner.transform) : null;
            if (a != null) a.RigTrigger(trigger);
            else if (rigController != null) rigController.SetTrigger(trigger);
        }

        void ShootAnim()
        {
            Fired?.Invoke();
            if (rigController == null) return;
            if(isNPC)
            {
                RigTrigger("Shoot");
            }
            else
            {
               switch(this.weaponType)
               {
                case WeaponType.pistol:
                    RigTrigger("ShootPistol");
                    break;
                case WeaponType.smg:
                    RigTrigger("ShootSMG");
                    break;
                case WeaponType.rifle:
                    RigTrigger("ShootRifle");
                    break;
               }
            }
        }
    }
}
