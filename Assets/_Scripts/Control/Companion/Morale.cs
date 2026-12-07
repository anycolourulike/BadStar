using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using TMPro;
using Rambler.Attributes;
using Rambler.Combat;

namespace Rambler.Control
{
    //How a squad member breaks when it all gets too much (set per character on their CharacterDefinition)
    public enum Temperament { Coward, Berserker }
    public enum MoraleState { Steady, Shaken, Broken }

    //A squad member's nerve, 0-100. It drops when they're hurt (more when badly hurt), when a squadmate falls near
    //them, while they're outnumbered, and while they're being shot at out of cover. It climbs back once nobody's
    //shooting at them and no enemy is in sight, faster with a squadmate close by.
    //At 0 they break and stop taking orders until they calm down (back to recoverAt):
    //  Coward     drops the fight and runs from the enemy, keeps running while they're near
    //  Berserker  charges the nearest enemy and keeps shooting, no cover, no orders
    //A broken character can't be selected; if the one you're controlling breaks, control passes to a steady
    //squadmate (or, if there's none, you get it back when they calm down).
    //Only people have nerves: robots, drones and AIs (CharacterIdentity type) never get one. Use AddTo, which skips them.
    //Added to every human squad member by PlayerSelector.AddPlayer, except Rambler, who never breaks.
    //Enemies (tagged Enemy when it's added) work the same way from their side: their foes are the squad, their friends
    //the other enemies near them, and their temperament is rolled when they spawn. While one is broken its EnemyAI is
    //switched off and this drives it. ShipBattle adds it to boarders and the crew of a ship you board.
    [DisallowMultipleComponent]
    public class Morale : MonoBehaviour
    {
        public static event Action<Morale> StateChanged;

        //People have nerves (humans, and people in Atlas suits); robots, drones and AIs don't
        public static bool HasNerves(GameObject c)
        {
            var id = c != null ? c.GetComponent<Rambler.Ship.CharacterIdentity>() : null;
            return c != null && (id == null || !(Rambler.Ship.CharacterIdentity.IsRoboticType(id.Type) || id.Type == CharacterType.AI));
        }

        //The character's Morale, adding one if needed; null for robots, drones and AIs
        public static Morale AddTo(GameObject c)
        {
            if (!HasNerves(c)) return null;
            var m = c.GetComponent<Morale>();
            return m != null ? m : c.AddComponent<Morale>();
        }

        [Tooltip("Used when the character has no CharacterDefinition.")]
        [SerializeField] Temperament temperament = Temperament.Berserker;
        [Tooltip("Enemies: the chance one rolls Coward when it spawns (Berserker otherwise).")]
        [Range(0f, 1f)] [SerializeField] float enemyCowardChance = 0.6f;

        [Header("Losses")]
        [Tooltip("Morale lost for losing all of their health (a quarter of it costs a quarter of this).")]
        [SerializeField] float hurtLoss = 120f;
        [Tooltip("Lost once on dropping below a third of their health.")]
        [SerializeField] float badlyHurtLoss = 20f;
        [SerializeField] float squadmateDownLoss = 35f;
        [SerializeField] float squadmateDownRange = 18f;
        [Tooltip("Per second, for each enemy in sight beyond the friends around them.")]
        [SerializeField] float outnumberedLoss = 3f;
        [Tooltip("Per second while they've been hit recently and aren't in cover.")]
        [SerializeField] float exposedLoss = 8f;
        [Tooltip("Hit within this many seconds counts as being under fire.")]
        [SerializeField] float underFireSeconds = 2.5f;

        [Header("Recovery")]
        [Tooltip("Seconds with no hits and no enemy in sight before they start to calm.")]
        [SerializeField] float calmDelay = 4f;
        [SerializeField] float recoverRate = 4f;
        [Tooltip("A broken character calms at this share of the normal rate.")]
        [SerializeField] float brokenRecoverShare = 0.5f;
        [Tooltip("Recovery is this much faster with a squadmate within buddyRange.")]
        [SerializeField] float buddyBonus = 1.5f;
        [SerializeField] float buddyRange = 6f;
        [Tooltip("A broken character comes back under control once morale is back up to this.")]
        [SerializeField] float recoverAt = 60f;
        [SerializeField] float shakenBelow = 35f;

        [Header("Senses")]
        [SerializeField] float sightRange = 20f;
        [SerializeField] float friendRange = 12f;
        [SerializeField] LayerMask sightBlockers = (1 << 0) | (1 << 11);

        public float Value { get; private set; } = 100f;
        public MoraleState State { get; private set; } = MoraleState.Steady;
        public bool IsBroken => State == MoraleState.Broken;
        public Temperament Temperament => temperament;

        Health health;
        CompanionBrain brain;
        EnemyAI enemyBrain;
        Fighter fighter;
        Rambler.Movement.Mover mover;
        NavMeshAgent agent;
        bool enemySide;
        readonly HashSet<GameObject> friendsAround = new HashSet<GameObject>();
        readonly List<GameObject> friendsLost = new List<GameObject>();
        CoverUser cover;
        PlayerSelector selector;
        PlayerController controller;
        bool controllerTakenAway;
        float lastHit = -999f, nextLook, nextThink;
        bool badlyHurt;
        int enemiesInSight, friendsNear;
        GameObject nearestEnemy;
        float nearestEnemyDist;
        readonly List<GameObject> enemiesNear = new List<GameObject>();
        TextMeshPro label;

        void Awake()
        {
            //A machine placed with one by hand: it has no nerve to lose
            if (!HasNerves(gameObject)) { enabled = false; Destroy(this); return; }
            health = GetComponent<Health>();
            brain = GetComponent<CompanionBrain>();
            cover = GetComponent<CoverUser>();
            controller = GetComponent<PlayerController>();
            enemyBrain = GetComponent<EnemyAI>();
            fighter = GetComponent<Fighter>();
            mover = GetComponent<Rambler.Movement.Mover>();
            agent = GetComponent<NavMeshAgent>();
            enemySide = CompareTag("Enemy");
            //The character's own temperament, from their record; an enemy's is rolled
            var roster = GetComponent<Rambler.Crew.RosterMember>();
            var def = roster != null && roster.Record != null ? roster.Record.Definition : null;
            if (def != null) temperament = def.Temperament;
            else if (enemySide) temperament = UnityEngine.Random.value < enemyCowardChance ? Temperament.Coward : Temperament.Berserker;
        }

        void OnEnable()
        {
            if (health != null) health.Damaged += OnDamaged;
            Health.playerDeath += OnSquadDeath;
            Health.companionDeath += OnSquadDeath;
        }

        void OnDisable()
        {
            if (health != null) health.Damaged -= OnDamaged;
            Health.playerDeath -= OnSquadDeath;
            Health.companionDeath -= OnSquadDeath;
            if (label != null) label.gameObject.SetActive(false);
        }

        bool Dead => health != null && health.IsDead();

        void OnDamaged(float amount)
        {
            if (Dead || amount <= 0f) return;
            lastHit = Time.time;
            float max = health.GetMaxHealth();
            if (max > 0f) Lose(hurtLoss * amount / max);
            if (!badlyHurt && health.GetFraction() < 0.34f) { badlyHurt = true; Lose(badlyHurtLoss); }
        }

        void OnSquadDeath(GameObject who)
        {
            if (enemySide || who == null || who == gameObject || Dead) return;
            if (Vector3.Distance(who.transform.position, transform.position) <= squadmateDownRange) Lose(squadmateDownLoss);
        }

        void Lose(float amount)
        {
            Value = Mathf.Clamp(Value - amount, 0f, 100f);
            UpdateState();
        }

        void Update()
        {
            if (Dead)
            {
                if (IsBroken) Recover();
                if (label != null) label.gameObject.SetActive(false);
                return;
            }
            if (selector == null && !enemySide) selector = FindObjectOfType<PlayerSelector>();
            if (Time.time >= nextLook) { nextLook = Time.time + 0.5f; Look(); }

            float dt = Time.deltaTime;
            bool underFire = Time.time - lastHit < underFireSeconds;
            //Pressure
            if (enemiesInSight > friendsNear) Value -= outnumberedLoss * (enemiesInSight - friendsNear) * dt;
            if (underFire && (cover == null || !cover.InCover)) Value -= exposedLoss * dt;
            //Calm: nobody shooting at them and no enemy in sight (a berserker only calms once there's no enemy anywhere near)
            bool calm = !underFire && Time.time - lastHit > calmDelay && enemiesInSight == 0 &&
                        !(IsBroken && temperament == Temperament.Berserker && enemiesNear.Count > 0);
            if (calm) Value += recoverRate * (BuddyNear() ? buddyBonus : 1f) * (IsBroken ? brokenRecoverShare : 1f) * dt;
            if (health != null && health.GetFraction() >= 0.34f) badlyHurt = false;
            Value = Mathf.Clamp(Value, 0f, 100f);
            UpdateState();

            if (IsBroken && Time.time >= nextThink) { nextThink = Time.time + 0.5f; ActBroken(); }
            ShowLabel();
        }

        void UpdateState()
        {
            var was = State;
            if (State == MoraleState.Broken) { if (Value >= recoverAt) Recover(); return; }
            if (Value <= 0f) { Break(); return; }
            State = Value < shakenBelow ? MoraleState.Shaken : MoraleState.Steady;
            if (State != was) StateChanged?.Invoke(this);
        }

        // ---------- Breaking ----------

        void Break()
        {
            State = MoraleState.Broken;
            Debug.Log("[Morale] " + name + (temperament == Temperament.Coward ? " panics and runs!" : " goes berserk!"));
            if (selector != null && selector.activePlayer == gameObject)
            {
                //Hand control to someone who can still take it
                GameObject steady = null;
                foreach (var p in selector.players)
                {
                    if (p == null || p == gameObject) continue;
                    var h = p.GetComponent<Health>();
                    var m = p.GetComponent<Morale>();
                    if ((h == null || !h.IsDead()) && (m == null || !m.IsBroken)) { steady = p; break; }
                }
                if (steady != null) selector.SwitchTo(steady);
                else if (controller != null && controller.enabled) { controller.enabled = false; controllerTakenAway = true; }
            }
            if (brain != null) { brain.HoldFire(); if (cover != null) cover.GiveUpHeading(); }
            //An enemy's own brain stands aside while this drives it
            if (enemySide && enemyBrain != null) enemyBrain.enabled = false;
            nextThink = 0f;
            StateChanged?.Invoke(this);
        }

        void Recover()
        {
            hasBoltHole = false;
            State = Value < shakenBelow ? MoraleState.Shaken : MoraleState.Steady;
            Debug.Log("[Morale] " + name + " pulls themselves together.");
            if (brain != null)
            {
                brain.HoldFire();
                brain.Stop();
                brain.OrderHoldAt(transform.position); //Back under orders, holding where they ended up
            }
            if (controllerTakenAway)
            {
                controllerTakenAway = false;
                if (controller != null && selector != null && selector.activePlayer == gameObject) controller.enabled = true;
            }
            if (enemySide)
            {
                CeaseFire();
                Halt();
                if (enemyBrain != null) enemyBrain.enabled = true;
            }
            StateChanged?.Invoke(this);
        }

        void ActBroken()
        {
            if (brain == null && !enemySide) return;
            if (temperament == Temperament.Berserker)
            {
                if (nearestEnemy == null) { CeaseFire(); Halt(); return; }
                //Straight at them; opens up once they're in view and in range (the Fighter stops to shoot)
                bool inView = Sees(nearestEnemy) && nearestEnemyDist <= AttackRange;
                if (inView) Fire(nearestEnemy);
                else { CeaseFire(); Go(nearestEnemy.transform.position); }
                return;
            }
            //Coward: away from the enemies, as far as they can get. Sticks with a bolt-hole until it's reached (or
            //an enemy gets closer to it than they are), so they don't dither between two
            CeaseFire();
            if (enemiesNear.Count == 0) { Halt(); hasBoltHole = false; return; }
            if (hasBoltHole)
            {
                bool reached = (transform.position - boltHole).sqrMagnitude < 1.5f;
                bool spoiled = DistanceToEnemies(boltHole) < DistanceToEnemies(transform.position);
                if (!reached && !spoiled) { Go(boltHole); return; }
                hasBoltHole = false;
                if (reached && !spoiled) { Halt(); return; }
            }
            Vector3 best = transform.position;
            float bestScore = DistanceToEnemies(transform.position);
            for (int i = 0; i < 24; i++)
            {
                float a = i * Mathf.PI * 2f / 12f;
                var p = transform.position + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (i < 12 ? 12f : 6f);
                if (!NavMesh.SamplePosition(p, out var hit, 3f, NavMesh.AllAreas)) continue;
                if (confined && !confine.Contains(hit.position + Vector3.up)) continue;
                var path = new NavMeshPath();
                if (!NavMesh.CalculatePath(transform.position, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                float score = DistanceToEnemies(hit.position);
                if (score > bestScore) { bestScore = score; best = hit.position; }
            }
            if (best != transform.position) { boltHole = best; hasBoltHole = true; }
            Go(best);
        }

        // ---------- Hands (the companion brain's, or straight to the Mover and Fighter for an enemy) ----------

        void Go(Vector3 p)
        {
            if (brain != null) { brain.MoveTo(p, 1f); return; }
            if (agent == null || !agent.enabled || !agent.isOnNavMesh) return;
            agent.isStopped = false;
            if (mover != null) mover.StartMoveAction(p, 1f);
            else agent.SetDestination(p);
        }

        void Halt()
        {
            if (brain != null) { brain.Stop(); return; }
            if (agent != null && agent.enabled && agent.isOnNavMesh) agent.isStopped = true;
        }

        void Fire(GameObject target)
        {
            if (brain != null) { brain.Shoot(target); return; }
            if (fighter == null || target == null || fighter.EnemyPos == target.transform) return;
            fighter.TargetCap = target.GetComponent<CapsuleCollider>();
            fighter.CombatTarget = target.GetComponent<CombatTarget>();
            fighter.Attack(target);
        }

        void CeaseFire()
        {
            if (brain != null) { brain.HoldFire(); return; }
            if (fighter != null && fighter.EnemyPos != null) fighter.CancelTarget();
        }

        bool Sees(GameObject other) =>
            !Physics.Linecast(transform.position + Vector3.up * 1.5f, other.transform.position + Vector3.up * 1.2f, sightBlockers, QueryTriggerInteraction.Ignore);

        float AttackRange => brain != null ? brain.AttackRange : fighter != null && fighter.AttackRange > 0f ? fighter.AttackRange : 12f;

        Vector3 boltHole;
        bool hasBoltHole;
        Bounds confine;
        bool confined;

        //A coward only runs to places inside this (e.g. the crew of a docked ship stay aboard it)
        public void ConfineTo(Bounds area) { confine = area; confined = true; }

        float DistanceToEnemies(Vector3 p)
        {
            float min = float.MaxValue;
            foreach (var e in enemiesNear) if (e != null) min = Mathf.Min(min, Vector3.Distance(p, e.transform.position));
            return min;
        }

        // ---------- Senses ----------

        void Look()
        {
            enemiesInSight = 0;
            enemiesNear.Clear();
            nearestEnemy = null;
            nearestEnemyDist = float.MaxValue;
            var eye = transform.position + Vector3.up * 1.5f;
            foreach (var e in Foes())
            {
                if (e == null || !e.activeInHierarchy) continue;
                var h = e.GetComponent<Health>();
                if (h != null && h.IsDead()) continue;
                float d = Vector3.Distance(transform.position, e.transform.position);
                if (d > 40f) continue;
                enemiesNear.Add(e);
                if (d < nearestEnemyDist) { nearestEnemyDist = d; nearestEnemy = e; }
                if (d <= sightRange && !Physics.Linecast(eye, e.transform.position + Vector3.up * 1.2f, sightBlockers, QueryTriggerInteraction.Ignore))
                    enemiesInSight++;
            }
            friendsNear = 1;
            foreach (var p in Friends())
            {
                if (Vector3.Distance(p.transform.position, transform.position) <= friendRange) friendsNear++;
            }
            //Enemies don't get the squad's death news: they notice a friend near them go down
            if (enemySide)
            {
                friendsLost.Clear();
                foreach (var f in friendsAround)
                {
                    if (f == null) continue;
                    var h = f.GetComponent<Health>();
                    if (h != null && h.IsDead()) friendsLost.Add(f);
                }
                foreach (var f in friendsLost) { friendsAround.Remove(f); Lose(squadmateDownLoss); }
                friendsAround.RemoveWhere(f => f == null || Vector3.Distance(f.transform.position, transform.position) > squadmateDownRange);
                foreach (var p in Friends())
                    if (Vector3.Distance(p.transform.position, transform.position) <= squadmateDownRange) friendsAround.Add(p);
            }
        }

        static readonly string[] SquadTags = { "Player", "Companion" };

        //Who they're fighting
        IEnumerable<GameObject> Foes()
        {
            if (!enemySide) { foreach (var e in GameObject.FindGameObjectsWithTag("Enemy")) yield return e; yield break; }
            foreach (var tag in SquadTags) foreach (var e in GameObject.FindGameObjectsWithTag(tag)) yield return e;
        }

        //Their side, alive, not counting themselves
        IEnumerable<GameObject> Friends()
        {
            if (enemySide)
            {
                foreach (var e in GameObject.FindGameObjectsWithTag("Enemy"))
                {
                    if (e == null || e == gameObject || !e.activeInHierarchy) continue;
                    var h = e.GetComponent<Health>();
                    if (h == null || !h.IsDead()) yield return e;
                }
                yield break;
            }
            if (selector == null) yield break;
            foreach (var p in selector.players)
            {
                if (p == null || p == gameObject) continue;
                var h = p.GetComponent<Health>();
                if (h == null || !h.IsDead()) yield return p;
            }
        }

        bool BuddyNear()
        {
            foreach (var p in Friends())
                if (Vector3.Distance(p.transform.position, transform.position) <= buddyRange) return true;
            return false;
        }

        // ---------- Label over their head ----------

        void ShowLabel()
        {
            //Enemies only show it when they crack
            bool show = enemySide ? IsBroken : State != MoraleState.Steady;
            if (!show) { if (label != null && label.gameObject.activeSelf) label.gameObject.SetActive(false); return; }
            if (label == null)
            {
                var go = new GameObject("Morale Label", typeof(TextMeshPro));
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, 2.35f, 0f);
                label = go.GetComponent<TextMeshPro>();
                label.alignment = TextAlignmentOptions.Center;
                label.fontSize = 5f;
                label.fontStyle = FontStyles.Bold;
                label.rectTransform.sizeDelta = new Vector2(6f, 1.2f);
                label.outlineWidth = 0.25f;
                label.outlineColor = new Color32(0, 0, 0, 255);
            }
            if (!label.gameObject.activeSelf) label.gameObject.SetActive(true);
            if (IsBroken)
            {
                label.text = temperament == Temperament.Coward ? "PANIC!" : "BERSERK!";
                label.color = temperament == Temperament.Coward ? new Color(1f, 0.85f, 0.2f) : new Color(1f, 0.25f, 0.2f);
            }
            else { label.text = "shaken"; label.color = new Color(1f, 1f, 1f, 0.85f); }
            var cam = Camera.main;
            if (cam != null) label.transform.rotation = cam.transform.rotation;
        }
    }
}
