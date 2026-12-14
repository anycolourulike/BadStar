using System.Collections;
using UnityEngine;
using Rambler.Attributes;
using Rambler.Movement;

namespace Rambler.Combat
{
    //Lets a character throw grenades: plays the throw, lets go of a Grenade from the right hand
    //part way through, and keeps count. Stands up out of a cover pose for the throw.
    public class GrenadeThrower : MonoBehaviour
    {
        [SerializeField] Grenade grenadePrefab;
        [Tooltip("Squad members: the grenade inventory item. The count is then what's in this character's Inventory (picked up, " +
                 "or given by a mission's loadout) and each throw spends one. Empty = the Grenades count below (guards).")]
        [SerializeField] Weapon grenadeItem;
        [SerializeField] int grenades = 2;
        [SerializeField] float minRange = 4f;
        [SerializeField] float maxRange = 16f;
        [Tooltip("Seconds between throws.")]
        [SerializeField] float cooldown = 6f;
        [Tooltip("Seconds into the throw animation that the grenade leaves the hand (Player Controller's \"Grenade Throw Quick\": the hand is fastest at 1.2 s).")]
        [SerializeField] float releaseDelay = 1.2f;
        [Tooltip("Seconds after letting go before the character is ready again (and the weapon rig takes the arms back): " +
                 "until the throw clip has finished, or the arm pops back onto the gun mid-swing.")]
        [SerializeField] float recovery = 0.85f;
        [Tooltip("Hide the gun during the throw: the throw is right-handed, and the gun would otherwise stay in the throwing hand.")]
        [SerializeField] bool hideGunWhileThrowing = true;
        Renderer[] hiddenGun;
        [SerializeField] string throwTrigger = "ThrowGrenade";

        Animator anim;
        Rambler.Anim.CharacterAnimation anims; //All animation goes through this (Mecanim or Animancer)
        Fighter fighter;
        Mover mover;
        CoverUser cover;
        Health health;
        float readyAt;
        bool hasTrigger;
        Coroutine throwing;

        Rambler.Inventories.Inventory inventory;
        bool FromInventory => grenadeItem != null && inventory != null;

        public int Count
        {
            get
            {
                if (!FromInventory) return grenades;
                int slot = inventory.FindItemSlot(grenadeItem);
                return slot >= 0 ? inventory.GetNumberInSlot(slot) : 0;
            }
        }
        public bool IsThrowing => throwing != null;
        /// <summary>Has grenades, isn't mid-throw and the cooldown is over.</summary>
        public bool Ready => grenadePrefab != null && Count > 0 && !IsThrowing && Time.time >= readyAt;
        /// <summary>Where the grenade will leave the hand when thrown at a point (for drawing the arc).</summary>
        public Vector3 ReleasePoint(Vector3 target)
        {
            Vector3 dir = target - transform.position; dir.y = 0f;
            dir = dir.sqrMagnitude > 0.001f ? dir.normalized : transform.forward;
            return transform.position + Vector3.up * releaseHeight + dir * 0.3f;
        }
        [Tooltip("Height (m) the hand lets go at, for the aiming arc.")]
        [SerializeField] float releaseHeight = 1.7f;
        /// <summary>Fraction of the cooldown still to run (1 just after a throw, 0 ready).</summary>
        public float CooldownFraction => cooldown > 0f ? Mathf.Clamp01((readyAt - Time.time) / cooldown) : 0f;
        public float MinRange => minRange;
        public float MaxRange => maxRange;
        public float Fuse => grenadePrefab != null ? grenadePrefab.Fuse : 1.8f;
        public float BlastRadius => grenadePrefab != null ? grenadePrefab.Radius : 4.5f;

        void Awake()
        {
            anim = GetComponent<Animator>();
            fighter = GetComponent<Fighter>();
            mover = GetComponent<Mover>();
            cover = GetComponent<CoverUser>();
            health = GetComponent<Health>();
            inventory = GetComponent<Rambler.Inventories.Inventory>();
            if (anim != null)
            {
                anims = Rambler.Anim.CharacterAnimation.For(this);
                hasTrigger = anims != null && anims.CanThrow(throwTrigger);
            }
        }

        void Start()
        {
            //Ready in the pool before the first throw
            if (grenadePrefab != null)
            {
                Rambler.Core.Pool.Prewarm(grenadePrefab, 2);
                Rambler.Core.Pool.Prewarm(grenadePrefab.ExplosionFX, 2);
            }
        }

        public bool CanThrowAt(Vector3 point)
        {
            if (grenadePrefab == null || Count <= 0 || IsThrowing || Time.time < readyAt) return false;
            float d = Vector3.Distance(transform.position, point);
            return d >= minRange && d <= maxRange;
        }

        public bool Throw(Vector3 point)
        {
            if (!CanThrowAt(point)) return false;
            throwing = StartCoroutine(ThrowRoutine(point));
            return true;
        }

        //Tops the count back up and clears the cooldown (test scenes, resupply)
        public void Restock(int count)
        {
            if (FromInventory)
            {
                int have = Count;
                if (count > have) inventory.AddToFirstEmptySlot(grenadeItem, count - have); //Stacks onto the grenades already carried
            }
            else grenades = Mathf.Max(grenades, count);
            readyAt = 0f;
        }

        public void Cancel()
        {
            if (throwing != null) StopCoroutine(throwing);
            throwing = null;
            Recover();
        }

        IEnumerator ThrowRoutine(Vector3 point)
        {
            if (FromInventory)
            {
                int slot = inventory.FindItemSlot(grenadeItem);
                if (slot >= 0) inventory.RemoveFromSlot(slot, 1);
            }
            else grenades--;
            readyAt = Time.time + cooldown;
            if (cover != null) cover.PoseSuspended = true; //Cover poses are driven from Any State and would cut the throw short
            if (mover != null)
            {
                mover.CancelNav();
                mover.FaceFlat(point);
                mover.RigWeightToZero(); //Free the arms from the weapon IK
            }
            if (hasTrigger) anims.Throw(throwTrigger);
            SetGunVisible(false);

            float release = Time.time + releaseDelay;
            while (Time.time < release)
            {
                if (mover != null) { mover.FaceFlat(point); mover.CancelNav(); } //Stand still for the throw (the AI may order a move meanwhile)
                yield return null;
            }
            if (health == null || !health.IsDead())
            {
                Transform hand = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
                Vector3 from = hand != null ? hand.position : transform.position + Vector3.up * 1.6f + transform.forward * 0.4f;
                var grenade = Rambler.Core.Pool.Spawn(grenadePrefab, from, Quaternion.identity);
                grenade.Launch(point, gameObject);
            }
            float ready = Time.time + recovery;
            while (Time.time < ready)
            {
                if (mover != null && (health == null || !health.IsDead())) mover.CancelNav(); //Still finishing the throw
                yield return null;
            }
            throwing = null;
            Recover();
        }

        void OnDisable() => SetGunVisible(true);

        //Hides (or shows again) the renderers of the gun in hand
        void SetGunVisible(bool visible)
        {
            if (!visible)
            {
                if (!hideGunWhileThrowing || hiddenGun != null || fighter == null || fighter.activeWeapon == null) return;
                var all = fighter.activeWeapon.GetComponentsInChildren<Renderer>();
                var shown = new System.Collections.Generic.List<Renderer>();
                foreach (var r in all) if (r.enabled) { r.enabled = false; shown.Add(r); }
                hiddenGun = shown.ToArray();
            }
            else if (hiddenGun != null)
            {
                foreach (var r in hiddenGun) if (r != null) r.enabled = true;
                hiddenGun = null;
            }
        }

        void Recover()
        {
            SetGunVisible(true);
            if (cover != null) cover.PoseSuspended = false;
            if (health != null && health.IsDead()) return;
            if (fighter != null && fighter.weaponConfig != null && !fighter.weaponConfig.isMelee) fighter.RigWeightToOne();
        }
    }
}
