using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Rambler.Attributes;
using Rambler.Combat;
using Rambler.Movement;
using BDTree = Opsive.BehaviorDesigner.Runtime.BehaviorTree;

namespace Rambler.Control
{
    //The senses and hands of a squad member the player isn't controlling. The decisions are made by the
    //Behavior Designer tree on the same object (tasks in Control/Companion/Tasks):
    //    Start -> Repeater -> Selector
    //                          |- Sequence (Abort Type: Both) -> Companion Sees Enemy -> Companion Engage
    //                          '- Follow Leader
    //This component sees enemies, keeps the gun loaded, and starts the tree when the character becomes
    //a companion / stops it when the player takes control of it or it dies.
    //Replaces AIController + FieldOfView on companions (both are switched off while this runs).
    //On enemy robots that can be hacked it stays off until RobotHack switches it on.
    //An order from the Command screen. Follow is normal play; Hold and Move give the companion a post to fight
    //from (it returns there after a fight, however far the player goes); Attack makes it go after one enemy.
    public enum SquadOrder { Follow, Hold, Move, Attack }

    [RequireComponent(typeof(NavMeshAgent))]
    public class CompanionBrain : MonoBehaviour
    {
        [Header("Senses")]
        [Tooltip("How far it sees enemies, all round.")]
        [SerializeField] float sightRange = 22f;
        [SerializeField] float eyeHeight = 1.55f;
        [Tooltip("What blocks its view (walls, doors).")]
        [SerializeField] LayerMask sightBlockers = (1 << 0) | (1 << 11);
        [Tooltip("Keeps fighting this long after losing sight of the target.")]
        [SerializeField] float memory = 2.5f;

        [Header("Squad")]
        [Tooltip("Breaks off a fight to regroup when the player is further away than this.")]
        [SerializeField] float leash = 18f;
        [Tooltip("Only takes on enemies within this distance of the player.")]
        [SerializeField] float engageAroundLeader = 20f;

        [Header("Cover")]
        [SerializeField] float coverSearchRadius = 10f;

        [Header("Weapon")]
        [SerializeField] float reloadTime = 1.6f;

        [Header("Grenades")]
        [Tooltip("Throws grenades on its own (needs a GrenadeThrower): at a target in cover or bunched up with another, never near the squad.")]
        [SerializeField] bool throwsGrenades = true;
        [Tooltip("Seconds between grenades from the whole squad, so they don't all throw at once.")]
        [SerializeField] float squadGrenadeGap = 8f;
        [Tooltip("In a quiet moment, walks over to a grenade pickup this close (metres, reachable on foot) and takes it.")]
        [SerializeField] bool fetchGrenades = true;
        [SerializeField] float fetchRadius = 8f;
        static float squadNextGrenade;
        //Editor play mode can skip the domain reload (Time.time starts again from 0)
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetSquadGrenade() => squadNextGrenade = 0f;
        GrenadeThrower thrower;
        float nextGrenadeCheck;

        NavMeshAgent agent;
        Fighter fighter;
        Mover mover;
        Health health;
        CoverUser cover;
        BDTree tree;
        AIController oldBrain;
        FieldOfView oldSight;
        PlayerSelector selector;

        readonly List<GameObject> candidates = new();
        float nextScan, nextCandidateRefresh;
        float reloadAt; //0 = not reloading
        bool treeRunning;

        public GameObject Leader { get; private set; }
        public GameObject Target { get; private set; }
        public bool TargetVisible { get; private set; }
        public float LastSeenTime { get; private set; } = -999f;
        //Under the player's control: the tree is stopped and PlayerController drives it
        public bool IsControlled => Leader == gameObject;
        public bool IsDead => health != null && health.IsDead();
        public CoverUser Cover => cover;
        public Fighter Fighter => fighter;
        public float CoverSearchRadius => coverSearchRadius;
        public float AttackRange => fighter != null && fighter.AttackRange > 0f ? fighter.AttackRange : 12f;
        public float MaxSpeed => mover != null && mover.maxSpeed > 0f ? mover.maxSpeed : agent.speed;
        //Paces the feet can match (Mover), so following never runs faster or slower than the animation covers
        public float WalkPace => mover != null ? mover.WalkPace : 1.6f;
        public float RunPace => mover != null ? Mathf.Min(MaxSpeed, mover.MaxCleanSpeed) : MaxSpeed;
        public Vector3 Eye => transform.position + Vector3.up * eyeHeight;

        // ---------- Orders (Command screen) ----------

        public SquadOrder Order { get; private set; } = SquadOrder.Follow;
        //Where a Hold or Move order puts it
        public Vector3 OrderPosition { get; private set; }
        public GameObject OrderTarget { get; private set; }
        public bool HasPost => Order == SquadOrder.Hold || Order == SquadOrder.Move;
        //The post is a ship's station ("Weapons"): set by OrderPost, cleared by any other order
        public string PostName { get; private set; }
        //At (or on the way to) a station it was posted to: stays there in a fight
        public bool AtStation => PostName != null && HasPost;

        //An order from the Command screen: follow whoever the player is controlling (kept through switches)
        public void OrderFollow()
        {
            ClearOrder();
            followOrdered = true;
        }

        //No order: with individual control (SquadOrders.IndividualControl) a companion holds where it was left
        void ClearOrder()
        {
            Order = SquadOrder.Follow;
            OrderTarget = null;
            PostName = null;
            followOrdered = false;
        }

        bool followOrdered;
        Morale morale;

        public void OrderHold() => OrderHoldAt(transform.position);

        public void OrderHoldAt(Vector3 position)
        {
            followOrdered = false;
            Order = SquadOrder.Hold;
            OrderPosition = position;
            OrderTarget = null;
            PostName = null;
        }

        //Go there, then hold there
        public void OrderMove(Vector3 destination)
        {
            if (NavMesh.SamplePosition(destination, out var hit, 3f, NavMesh.AllAreas)) destination = hit.position;
            Order = SquadOrder.Move;
            OrderPosition = destination;
            OrderTarget = null;
            PostName = null;
            followOrdered = false;
        }

        //Go to a named post (a ship's station) and stay there, fighting from it
        public void OrderPost(Vector3 spot, string postName)
        {
            OrderMove(spot);
            PostName = postName;
        }

        public void OrderAttack(GameObject target)
        {
            if (target == null || !IsAlive(target)) return;
            Order = SquadOrder.Attack;
            followOrdered = false;
            OrderTarget = target;
            PostName = null;
            Target = target;
            LastSeenTime = Time.time;
        }

        //Called by FollowLeader on reaching a Move order's spot
        public void ReachedPost()
        {
            if (Order == SquadOrder.Move) Order = SquadOrder.Hold;
        }

        //Something to fight (or, without a gun, to hide from): an ordered target, or one seen recently while
        //the player isn't running off without us
        public bool HasEnemy =>
            Target != null && IsAlive(Target) &&
            (Order == SquadOrder.Attack ||
             (SquadOrders.WeaponsFree && Time.time - LastSeenTime <= memory &&
              (LeaderInReach || SquadOrders.HoldPosition || HasPost))); //Holding a post: fight from it however far away the player is

        //Has a gun. Unarmed or melee companions hide instead of fighting: charging gunmen just gets them killed
        public bool CanShoot =>
            fighter != null && fighter.weaponConfig != null && !fighter.weaponConfig.isMelee && fighter.weaponConfig.projectile != null;

        public bool LeaderInReach =>
            Leader == null || Vector3.Distance(transform.position, Leader.transform.position) <= leash;

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            fighter = GetComponent<Fighter>();
            mover = GetComponent<Mover>();
            health = GetComponent<Health>();
            cover = GetComponent<CoverUser>();
            thrower = GetComponent<GrenadeThrower>();
            morale = GetComponent<Morale>();
            tree = GetComponent<BDTree>();
            oldBrain = GetComponent<AIController>();
            oldSight = GetComponent<FieldOfView>();
            //This component decides when the tree runs
            if (tree != null)
            {
                tree.StartWhenEnabled = false;
                if (tree.IsRunning()) tree.StopBehavior();
            }
            else Debug.LogWarning("[CompanionBrain] " + name + " has no Behavior Tree component; it will only stand still.", this);
        }

        void OnEnable()
        {
            //Still an enemy (a hackable robot): the enemy brain is in charge until it is hacked
            if (CompareTag("Enemy"))
            {
                enabled = false;
                return;
            }
            if (oldBrain != null) oldBrain.enabled = false;
            if (oldSight != null) oldSight.enabled = false;
            if (cover != null) cover.AutoSeek = false; //Engage picks the cover
            if (mover != null) mover.timerRunning = false;
            PlayerSelector.OnPlayerObjectChanged += OnLeaderChanged;
            if (selector == null) selector = FindObjectOfType<PlayerSelector>();
            OnLeaderChanged(selector != null ? selector.activePlayer : null);
        }

        void OnDisable()
        {
            PlayerSelector.OnPlayerObjectChanged -= OnLeaderChanged;
            if (fetching != null) EndFetch();
            StopTree();
        }

        void OnLeaderChanged(GameObject newLeader)
        {
            Leader = newLeader;
            if (IsControlled)
            {
                ClearOrder(); //The player drives it now; an old order shouldn't resume when control moves on
                if (fetching != null) EndFetch();
                StopTree();
                Target = null;
                TargetVisible = false;
            }
            else if (!IsDead)
            {
                //Controlled one at a time: left without an order, it holds where it stands and fights from there
                if (SquadOrders.IndividualControl && Order == SquadOrder.Follow && !followOrdered) OrderHoldAt(transform.position);
                StartTree();
            }
        }

        void StartTree()
        {
            if (tree == null || treeRunning) return;
            //StartBehavior can report false while the tree did start, which made this retry every frame
            treeRunning = tree.StartBehavior() || tree.IsRunning();
        }

        void StopTree()
        {
            if (tree != null && treeRunning) tree.StopBehavior();
            treeRunning = false;
            //Drop the AI's fight and cover run; the player (or nobody, if dead) decides from here
            HoldFire();
            if (cover != null) cover.GiveUpHeading();
        }

        void Update()
        {
            if (IsDead)
            {
                StopTree();
                enabled = false;
                return;
            }
            if (IsControlled) return;
            //Morale broken: Morale drives it (runs or charges); the tree waits until it calms down
            if (morale == null) morale = GetComponent<Morale>();
            if (morale != null && morale.IsBroken)
            {
                if (treeRunning && tree != null) { tree.StopBehavior(); treeRunning = false; }
                UpdateWeapon();
                return;
            }
            //At the spot it was sent to (even if a fight broke out on the way): it holds there now
            if (Order == SquadOrder.Move && (transform.position - OrderPosition).sqrMagnitude < 1.44f) Order = SquadOrder.Hold;

            if (Time.time >= nextScan)
            {
                nextScan = Time.time + 0.2f;
                Look();
            }

            //Fetching a grenade pickup: the tree waits until it's in hand (or the chance has gone)
            if (fetching != null || Time.time >= nextFetchCheck)
            {
                if (fetching == null) nextFetchCheck = Time.time + 1f;
                if (UpdateFetch()) { UpdateWeapon(); return; }
            }

            //The tree can end on its own (e.g. a task fails out); a living companion always restarts it
            if (treeRunning && tree != null && !tree.IsRunning()) treeRunning = false;
            if (!treeRunning) StartTree(); //e.g. the tree wasn't ready the first time
            if (Time.time >= nextGrenadeCheck)
            {
                nextGrenadeCheck = Time.time + 0.5f;
                TryGrenade();
            }
            UpdateWeapon();
        }

        // ---------- Picking up grenades ----------

        //A grenade pickup it's walking to; claimed so two companions don't go for the same one
        WeaponPickUp fetching;
        float fetchGiveUpAt, nextFetchCheck;
        static readonly HashSet<WeaponPickUp> claimed = new HashSet<WeaponPickUp>();
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetClaims() => claimed.Clear();

        //Quiet moments only: no fight, not posted at a station, not holding still for a plan, has a thrower to use them
        bool FreeToFetch =>
            fetchGrenades && thrower != null && !HasEnemy && !AtStation && !SquadOrders.HoldPosition && !Throwing &&
            agent.enabled && agent.isOnNavMesh;

        //True while fetching (the caller skips the tree)
        bool UpdateFetch()
        {
            if (fetching == null)
            {
                if (!FreeToFetch) return false;
                fetching = NearestGrenadePickup();
                if (fetching == null) return false;
                claimed.Add(fetching);
                fetchGiveUpAt = Time.time + 10f;
                if (treeRunning && tree != null) { tree.StopBehavior(); treeRunning = false; }
                MoveTo(fetching.transform.position, 0.45f);
                return true;
            }
            //Called away (a fight, an order), it went, or it's taking too long
            if (!FreeToFetch || !fetching.gameObject.activeInHierarchy || Time.time > fetchGiveUpAt) { EndFetch(); return false; }
            Vector3 d = fetching.transform.position - transform.position; d.y = 0f;
            if (d.magnitude <= 1.2f)
            {
                if (fetching.TakeBy(gameObject)) Debug.Log("[Companion] " + name + " picked up grenades (" + thrower.Count + ")");
                EndFetch();
                return false;
            }
            if (!agent.pathPending && (!agent.hasPath || agent.isStopped)) MoveTo(fetching.transform.position, 0.45f);
            return true;
        }

        void EndFetch()
        {
            if (fetching != null) claimed.Remove(fetching);
            fetching = null;
            Stop();
        }

        WeaponPickUp NearestGrenadePickup()
        {
            WeaponPickUp best = null;
            float bestD = fetchRadius;
            foreach (var p in FindObjectsOfType<WeaponPickUp>())
            {
                var item = p.GetItem();
                if (item == null || !item.isGrenade || claimed.Contains(p)) continue;
                float d = Vector3.Distance(transform.position, p.transform.position);
                if (d > bestD) continue;
                //Reachable on foot, not just close as the crow flies
                var path = new NavMeshPath();
                if (!agent.CalculatePath(p.transform.position, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                best = p; bestD = d;
            }
            return best;
        }

        // ---------- Grenades ----------

        //Mid-throw: the tree's shoot and move calls wait (GrenadeThrower holds the body still)
        bool Throwing => thrower != null && thrower.IsThrowing;

        //Worth a grenade: the target is in cover (bullets aren't getting through) or has another enemy close by
        void TryGrenade()
        {
            if (!throwsGrenades || thrower == null || !thrower.Ready || Time.time < squadNextGrenade) return;
            if (!HasEnemy || !TargetVisible || Target == null || !SquadOrders.WeaponsFree) return;
            Vector3 at = Target.transform.position;
            if (!thrower.CanThrowAt(at)) return;
            var targetCover = Target.GetComponent<CoverUser>();
            bool worth = (targetCover != null && targetCover.InCover) || EnemiesNear(at, thrower.BlastRadius) >= 2;
            if (!worth || SquadNear(at, thrower.BlastRadius * 1.2f)) return;
            HoldFire();
            Stop();
            if (thrower.Throw(at)) squadNextGrenade = Time.time + squadGrenadeGap;
        }

        int EnemiesNear(Vector3 point, float radius)
        {
            int n = 0;
            foreach (var c in candidates)
                if (c != null && c.activeInHierarchy && IsAlive(c) && (c.transform.position - point).sqrMagnitude <= radius * radius) n++;
            return n;
        }

        //Anyone on our side (squad, controlled character, this one) inside the blast
        bool SquadNear(Vector3 point, float radius)
        {
            if ((transform.position - point).sqrMagnitude <= radius * radius) return true;
            if (selector == null) return false;
            foreach (var m in selector.players)
                if (m != null && m.activeInHierarchy && IsAlive(m) && (m.transform.position - point).sqrMagnitude <= radius * radius) return true;
            return false;
        }

        // ---------- Senses ----------

        void Look()
        {
            if (Time.time >= nextCandidateRefresh)
            {
                //Refreshed each second, so waves and ship-deployed drones are picked up
                nextCandidateRefresh = Time.time + 1f;
                candidates.Clear();
                candidates.AddRange(GameObject.FindGameObjectsWithTag("Enemy"));
            }

            //Ordered to attack: that enemy is the target until it is down, seen or not (the Fighter closes in)
            if (Order == SquadOrder.Attack)
            {
                if (OrderTarget != null && IsAlive(OrderTarget) && OrderTarget.CompareTag("Enemy"))
                {
                    Target = OrderTarget;
                    TargetVisible = HasLineOfSight(OrderTarget);
                    LastSeenTime = Time.time;
                    return;
                }
                //Its target is down: hold where it is (or follow, without individual control)
                if (SquadOrders.IndividualControl) OrderHoldAt(transform.position);
                else ClearOrder();
            }

            //On a post it fights what threatens the post; otherwise what threatens the player
            Vector3 around = HasPost ? OrderPosition : Leader != null ? Leader.transform.position : transform.position;
            GameObject best = null;
            float bestDist = float.MaxValue;
            foreach (var c in candidates)
            {
                if (c == null || !c.activeInHierarchy || !c.CompareTag("Enemy") || !IsAlive(c)) continue;
                float dist = Vector3.Distance(transform.position, c.transform.position);
                if (dist > sightRange || dist >= bestDist) continue;
                if (Vector3.Distance(around, c.transform.position) > engageAroundLeader) continue;
                if (!HasLineOfSight(c)) continue;
                best = c;
                bestDist = dist;
            }

            TargetVisible = best != null;
            if (best != null)
            {
                //Stick with the current target while it is still in view, unless something is much closer
                bool keep = Target != null && Target != best && IsAlive(Target) && Target.CompareTag("Enemy") &&
                            HasLineOfSight(Target) &&
                            Vector3.Distance(transform.position, Target.transform.position) < bestDist + 4f;
                if (!keep) Target = best;
                LastSeenTime = Time.time;
            }
            else if (Target != null && (!IsAlive(Target) || !Target.CompareTag("Enemy")))
            {
                Target = null;
            }
        }

        public bool HasLineOfSight(GameObject other) =>
            !Physics.Linecast(Eye, other.transform.position + Vector3.up * 1.2f, sightBlockers, QueryTriggerInteraction.Ignore);

        static bool IsAlive(GameObject character)
        {
            var h = character.GetComponent<Health>();
            return h == null || !h.IsDead();
        }

        // ---------- Weapon ----------

        //Reloads when dry (NPC guns refill for free; player guns draw on their reserve)
        void UpdateWeapon()
        {
            if (fighter == null) return;
            var weapon = fighter.activeWeapon;
            var config = fighter.weaponConfig;
            if (weapon == null || config == null || config.isMelee || config.projectile == null) return;
            if (reloadAt == 0f && weapon.CurClip <= 0) reloadAt = Time.time + reloadTime;
            if (reloadAt > 0f && Time.time >= reloadAt)
            {
                weapon.Reload();
                reloadAt = 0f;
            }
        }

        // ---------- Actions for the tree ----------

        //Fight this target (the Fighter closes to range, aims and fires)
        public void Shoot(GameObject target)
        {
            if (target == null || fighter == null || Throwing) { HoldFire(); return; }
            if (fighter.EnemyPos == target.transform) return;
            fighter.TargetCap = target.GetComponent<CapsuleCollider>();
            fighter.CombatTarget = target.GetComponent<CombatTarget>();
            fighter.Attack(target);
        }

        public void HoldFire()
        {
            if (fighter != null && fighter.EnemyPos != null) fighter.CancelTarget();
        }

        //Changes speed without re-planning the path
        public void SetSpeed(float speedFraction)
        {
            if (agent.enabled) agent.speed = MaxSpeed * Mathf.Clamp01(speedFraction);
        }

        public void MoveTo(Vector3 destination, float speedFraction)
        {
            if (!agent.enabled || !agent.isOnNavMesh || Throwing) return;
            if (NavMesh.SamplePosition(destination, out var hit, 2f, NavMesh.AllAreas)) destination = hit.position;
            agent.isStopped = false;
            agent.destination = destination;
            agent.speed = MaxSpeed * Mathf.Clamp01(speedFraction);
        }

        public void Stop()
        {
            if (agent.enabled && agent.isOnNavMesh) agent.isStopped = true;
        }

        public bool Arrived(float tolerance = 0.4f)
        {
            if (!agent.enabled || !agent.isOnNavMesh || agent.pathPending) return false;
            return !agent.hasPath || agent.isStopped || agent.remainingDistance <= agent.stoppingDistance + tolerance;
        }

        //This companion's place in the squad (0 = first), counting the living squad members other than the leader
        public int SquadSlot
        {
            get
            {
                if (selector == null) return 0;
                int slot = 0;
                foreach (var member in selector.players)
                {
                    if (member == null || member == Leader || !IsAlive(member)) continue;
                    if (member == gameObject) return slot;
                    slot++;
                }
                return slot;
            }
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.4f);
            Gizmos.DrawWireSphere(transform.position, sightRange);
            if (Application.isPlaying && Target != null)
            {
                Gizmos.color = TargetVisible ? Color.red : new Color(1f, 0.5f, 0f);
                Gizmos.DrawLine(Eye, Target.transform.position + Vector3.up);
            }
        }
    }
}
