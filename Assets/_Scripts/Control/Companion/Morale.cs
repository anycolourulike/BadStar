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
    //Added to every human squad member by PlayerSelector.AddPlayer.
    [DisallowMultipleComponent]
    public class Morale : MonoBehaviour
    {
        public static event Action<Morale> StateChanged;

        [Tooltip("Used when the character has no CharacterDefinition (e.g. Rambler).")]
        [SerializeField] Temperament temperament = Temperament.Berserker;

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
            health = GetComponent<Health>();
            brain = GetComponent<CompanionBrain>();
            cover = GetComponent<CoverUser>();
            controller = GetComponent<PlayerController>();
            //The character's own temperament, from their record
            var roster = GetComponent<Rambler.Crew.RosterMember>();
            var def = roster != null && roster.Record != null ? roster.Record.Definition : null;
            if (def != null) temperament = def.Temperament;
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
            if (who == null || who == gameObject || Dead) return;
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
            if (selector == null) selector = FindObjectOfType<PlayerSelector>();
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
            StateChanged?.Invoke(this);
        }

        void ActBroken()
        {
            if (brain == null) return;
            if (temperament == Temperament.Berserker)
            {
                if (nearestEnemy == null) { brain.HoldFire(); brain.Stop(); return; }
                //Straight at them; opens up once they're in view and in range (the Fighter stops to shoot)
                bool inView = brain.HasLineOfSight(nearestEnemy) && nearestEnemyDist <= brain.AttackRange;
                if (inView) brain.Shoot(nearestEnemy);
                else { brain.HoldFire(); brain.MoveTo(nearestEnemy.transform.position, 1f); }
                return;
            }
            //Coward: away from the enemies, as far as they can get. Sticks with a bolt-hole until it's reached (or
            //an enemy gets closer to it than they are), so they don't dither between two
            brain.HoldFire();
            if (enemiesNear.Count == 0) { brain.Stop(); hasBoltHole = false; return; }
            if (hasBoltHole)
            {
                bool reached = (transform.position - boltHole).sqrMagnitude < 1.5f;
                bool spoiled = DistanceToEnemies(boltHole) < DistanceToEnemies(transform.position);
                if (!reached && !spoiled) { brain.MoveTo(boltHole, 1f); return; }
                hasBoltHole = false;
                if (reached && !spoiled) { brain.Stop(); return; }
            }
            Vector3 best = transform.position;
            float bestScore = DistanceToEnemies(transform.position);
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.PI * 2f / 12f;
                var p = transform.position + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 12f;
                if (!NavMesh.SamplePosition(p, out var hit, 3f, NavMesh.AllAreas)) continue;
                var path = new NavMeshPath();
                if (!NavMesh.CalculatePath(transform.position, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                float score = DistanceToEnemies(hit.position);
                if (score > bestScore) { bestScore = score; best = hit.position; }
            }
            if (best != transform.position) { boltHole = best; hasBoltHole = true; }
            brain.MoveTo(best, 1f);
        }

        Vector3 boltHole;
        bool hasBoltHole;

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
            foreach (var e in GameObject.FindGameObjectsWithTag("Enemy"))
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
            if (selector != null)
                foreach (var p in selector.players)
                {
                    if (p == null || p == gameObject) continue;
                    var h = p.GetComponent<Health>();
                    if (h != null && h.IsDead()) continue;
                    if (Vector3.Distance(p.transform.position, transform.position) <= friendRange) friendsNear++;
                }
        }

        bool BuddyNear()
        {
            if (selector == null) return false;
            foreach (var p in selector.players)
            {
                if (p == null || p == gameObject) continue;
                var h = p.GetComponent<Health>();
                if ((h == null || !h.IsDead()) && Vector3.Distance(p.transform.position, transform.position) <= buddyRange) return true;
            }
            return false;
        }

        // ---------- Label over their head ----------

        void ShowLabel()
        {
            bool show = State != MoraleState.Steady;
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
