using System.Collections.Generic;
using UnityEngine;
using Rambler.Attributes;
using Rambler.Combat;
using Rambler.Control;
using Rambler.Inventories;

namespace Rambler.Mission
{
    //Runs one Sandbox mini scenario. Its mission parameters:
    //  squad and loadout - who takes part (placed at their start spots) and what each carries;
    //  objectives        - a list, done in order or any order, some of them optional bonus objectives;
    //  casualty rules    - how many of the squad may fall, and who must survive;
    //  time limit        - running out fails it; a par time is for the third star;
    //  standing orders   - hold position, hold fire, fail if seen, enemies alerted at the start, Pervis's visitor pass.
    //Finishing gives 1-3 stars: complete it; nobody in the squad down; every bonus objective and inside par time.
    //Put it on the scenario's root; ScenarioSwitcher switches the roots on and off.
    public class ScenarioDirector : MonoBehaviour
    {
        public enum Goal { ReachZone, DefeatAll, KillTarget, None }
        public enum Kind { ReachZone, DefeatAll, KillTarget, Use, Survive }

        [System.Serializable]
        public class Objective
        {
            [Tooltip("Shown in the objectives list. Empty = written from the kind.")]
            public string text;
            public Kind kind = Kind.ReachZone;
            [Tooltip("Optional: needed for the third star, not to pass.")]
            public bool bonus;
            [Tooltip("ReachZone: who has to get there (a name start, e.g. \"Rambler\"). Empty = any squad member.")]
            public string who;
            [Tooltip("ReachZone: where.")]
            public Transform zone;
            public float radius = 3f;
            [Tooltip("DefeatAll: everything tagged Enemy with Health under this. Empty = the whole scenario.")]
            public Transform enemies;
            [Tooltip("KillTarget: the target.")]
            public MissionTarget target;
            [Tooltip("Use: the panel / link / breaker that has to be used.")]
            public MissionInteractable interactable;
            [Tooltip("Survive: hold out this many seconds from the start.")]
            public float seconds = 60f;

            [System.NonSerialized] public bool done;
            //DefeatAll: the enemies as they were at the start (the dead get moved out of the hierarchy, or destroyed)
            [System.NonSerialized] public List<Health> foes;
        }

        [System.Serializable]
        public class SquadSlot
        {
            [Tooltip("The character, by name start (\"Hayes\"). Anyone in the scene: someone not yet in the squad joins it.")]
            public string member;
            [Tooltip("Where they start. Empty = where they stand.")]
            public Transform start;
            [Tooltip("Weapon in hand at the start. Empty = what they already hold.")]
            public Weapon weapon;
            [Tooltip("Spare weapons put in their inventory.")]
            public Weapon[] carry = new Weapon[0];
            [Tooltip("Grenades (only characters with a GrenadeThrower can throw them). -1 = leave as is.")]
            public int grenades = -1;
        }

        [SerializeField] string title = "Scenario";
        [TextArea] [SerializeField] string brief = "";

        [Header("Squad and loadout")]
        [Tooltip("Who takes part and what they carry. Squad members not listed sit this one out. Empty = the squad as it is, placed by Squad Starts.")]
        [SerializeField] SquadSlot[] squad = new SquadSlot[0];
        [Tooltip("Start spots, matched to squad members by name (a spot named \"Hayes\" puts Hayes there). Used for anyone without a start in Squad.")]
        [SerializeField] Transform[] squadStarts;
        [SerializeField] string startControlling = "Rambler";

        [Header("Standing orders")]
        [SerializeField] bool holdPosition;
        [SerializeField] bool holdFire;
        [Tooltip("Pervis wears a visitor pass and distracts calm guards he walks up to.")]
        [SerializeField] bool pervisDistracts;
        [Tooltip("Getting seen fails the scenario (stealth ones).")]
        [SerializeField] bool failOnAlarm;
        [Tooltip("The enemies know where the squad is from the start (they come looking): firefight drills.")]
        [SerializeField] bool alertEnemiesAtStart;

        [Header("Objectives")]
        [Tooltip("What has to be done. Empty = the single Goal below (older scenarios).")]
        [SerializeField] Objective[] objectives = new Objective[0];
        [Tooltip("Objectives count one after another: none counts until the required ones above it are done. An unfinished bonus never holds the rest up. Off = any order.")]
        [SerializeField] bool inOrder = true;

        [Header("Single goal (used when Objectives is empty)")]
        [SerializeField] Goal goal = Goal.DefeatAll;
        [Tooltip("ReachZone: who has to get there (empty = any squad member).")]
        [SerializeField] string reacher = "Rambler";
        [SerializeField] Transform zone;
        [SerializeField] float zoneRadius = 3f;
        [Tooltip("DefeatAll: the enemies (everything with Health under this). Empty = this scenario.")]
        [SerializeField] Transform enemies;
        [SerializeField] MissionTarget target;

        [Header("Casualty rules")]
        [Tooltip("How many of the squad may go down. -1 = any (it fails only when all are down); 0 = nobody.")]
        [SerializeField] int maxSquadLosses = -1;
        [Tooltip("Characters who must not die (squad members, a VIP, an informant), by name start.")]
        [SerializeField] string[] mustSurvive = new string[0];

        [Header("Time")]
        [Tooltip("Seconds to finish in; running out fails it. 0 = no limit.")]
        [SerializeField] float timeLimit;
        [Tooltip("Finish inside this many seconds for the third star. 0 = no par time.")]
        [SerializeField] float parTime;

        [Header("Extras")]
        [Tooltip("Switched off while this scenario runs (e.g. the armed line-up in the corner, who would start a fight of their own).")]
        [SerializeField] GameObject[] switchOffAtStart = new GameObject[0];
        [Tooltip("Drones that start already hacked (the drone strike drill).")]
        [SerializeField] PilotDrone[] precompromised;
        [Tooltip("Pairs: interactable -> drone it links to (TakeControl).")]
        [SerializeField] MissionInteractable droneLink;
        [SerializeField] PilotDrone linkedDrone;

        PlayerSelector selector;
        bool passed, failed;
        string failReason = "";
        float started, finishedAt;
        int stars;
        readonly List<GameObject> lineup = new List<GameObject>(); //The squad for this mission (losses are counted among them)

        public bool Passed => passed;
        public bool Failed => failed;
        public int Stars => stars;
        float Elapsed => (passed || failed ? finishedAt : Time.time) - started;
        string StarsKey => "Rambler.Sandbox.Stars." + title;

        void Start()
        {
            started = Time.time;
            selector = FindObjectOfType<PlayerSelector>();
            SquadOrders.HoldPosition = holdPosition;
            SquadOrders.HoldFire = holdFire;
            SquadOrders.Alarm = false;
            if (enemies == null) enemies = transform;
            if (switchOffAtStart != null) foreach (var g in switchOffAtStart) if (g != null) g.SetActive(false);
            //Older scenarios: their one goal becomes the only objective
            if (objectives == null || objectives.Length == 0) objectives = LegacyObjective();
            foreach (var o in objectives)
            {
                o.done = false;
                if (o.kind != Kind.DefeatAll) continue;
                o.foes = new List<Health>();
                foreach (var h in (o.enemies != null ? o.enemies : transform).GetComponentsInChildren<Health>())
                    if (h.CompareTag("Enemy")) o.foes.Add(h);
            }
            SetUpSquad();
            //Again once the level's own set-up has run: spawn points, companions equipping their usual guns, agents
            //switched on a moment after Start (which put a character back where it stood)
            Invoke(nameof(SetUpSquad), 0.6f);
            Invoke(nameof(SetUpSquad), 1.5f);
            Invoke(nameof(SetUpSquad), 3f);
            foreach (var d in precompromised) if (d != null) d.Compromise();
            if (droneLink != null && linkedDrone != null) droneLink.onUsed.AddListener(() => linkedDrone.TakeControl());
        }

        Objective[] LegacyObjective()
        {
            switch (goal)
            {
                case Goal.ReachZone: return new[] { new Objective { kind = Kind.ReachZone, who = reacher, zone = zone, radius = zoneRadius } };
                case Goal.DefeatAll: return new[] { new Objective { kind = Kind.DefeatAll, enemies = enemies } };
                case Goal.KillTarget: return new[] { new Objective { kind = Kind.KillTarget, target = target } };
                default: return new Objective[0];
            }
        }

        // ---------- squad and loadout ----------

        void SetUpSquad()
        {
            if (selector == null) return;
            if (squad != null && squad.Length > 0)
            {
                //Bring in anyone listed who isn't in the squad yet, and stand down anyone who isn't listed
                foreach (var s in squad)
                {
                    if (s == null || string.IsNullOrEmpty(s.member) || FindMember(s.member) != null) continue;
                    var go = FindInScene(s.member);
                    if (go != null) Recruit(go);
                }
                foreach (var m in new List<GameObject>(selector.players))
                    if (m != null && SlotFor(m) == null) StandDown(m);
            }

            lineup.Clear();
            foreach (var m in selector.players)
            {
                if (m == null) continue;
                lineup.Add(m);
                var slot = SlotFor(m);
                Transform spot = slot != null && slot.start != null ? slot.start : StartSpotFor(m);
                if (spot != null && !placed.Contains(m)) Place(m, spot);
                if (pervisDistracts && m.name.StartsWith("Pervis"))
                {
                    if (m.GetComponent<Disguise>() == null) m.AddComponent<Disguise>();
                    if (m.GetComponent<Distractor>() == null) m.AddComponent<Distractor>();
                }
                if (m.name.StartsWith(startControlling) && selector.activePlayer != m) selector.SwitchTo(m);
            }
            //Loadouts from the second pass (at the first, companions haven't run their own Start yet), then again for
            //anyone whose own start-up put their usual gun back in their hands
            foreach (var m in lineup)
            {
                var f = m.GetComponent<Fighter>();
                if (!heldBefore.ContainsKey(m)) { heldBefore[m] = f != null ? f.weaponConfig : null; continue; }
                if (!givenLoadout.Contains(m)) { givenLoadout.Add(m); GiveLoadout(m, SlotFor(m), true); }
                else if (f != null && (heldBefore[m] == null || f.weaponConfig == heldBefore[m]) && !Carried(SlotFor(m), f.weaponConfig))
                    GiveLoadout(m, SlotFor(m), false);
            }

            if (alertEnemiesAtStart && selector.activePlayer != null)
                foreach (var g in GetComponentsInChildren<EnemyAI>()) g.HearOf(selector.activePlayer.transform.position);
        }

        //Puts them on their start spot. The later passes only fix someone who went back to where they stood before
        //(an agent switched on late puts the body back), so nobody who has started moving is yanked.
        readonly HashSet<GameObject> placed = new HashSet<GameObject>();
        readonly Dictionary<GameObject, Vector3> stoodAt = new Dictionary<GameObject, Vector3>();
        readonly Dictionary<GameObject, Weapon> heldBefore = new Dictionary<GameObject, Weapon>();
        readonly HashSet<GameObject> givenLoadout = new HashSet<GameObject>();
        void Place(GameObject m, Transform spot)
        {
            if (!stoodAt.TryGetValue(m, out Vector3 before)) { before = m.transform.position; stoodAt[m] = before; }
            else
            {
                Vector3 back = m.transform.position - before; back.y = 0f;
                Vector3 off = spot.position - before; off.y = 0f;
                if (back.magnitude > 1.5f || off.magnitude < 1.5f) { placed.Add(m); return; } //Still placed, or moving on their own
            }
            var agent = m.GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (agent == null || !agent.enabled || !agent.Warp(spot.position)) m.transform.position = spot.position;
            m.transform.rotation = spot.rotation;
        }

        SquadSlot SlotFor(GameObject m)
        {
            if (squad == null || m == null) return null;
            foreach (var s in squad) if (s != null && !string.IsNullOrEmpty(s.member) && m.name.StartsWith(s.member)) return s;
            return null;
        }

        Transform StartSpotFor(GameObject m)
        {
            if (squadStarts == null) return null;
            foreach (var s in squadStarts) if (s != null && m.name.StartsWith(s.name)) return s;
            return null;
        }

        GameObject FindMember(string name)
        {
            foreach (var m in selector.players) if (m != null && m.name.StartsWith(name)) return m;
            return null;
        }

        static GameObject FindInScene(string name)
        {
            foreach (var f in FindObjectsOfType<Fighter>())
                if (f.name.StartsWith(name) && !f.CompareTag("Enemy")) return f.gameObject;
            return null;
        }

        //Joins the squad as a companion (as SquadDeployer does for hired crew)
        void Recruit(GameObject go)
        {
            go.tag = "Companion";
            var pc = go.GetComponent<PlayerController>(); if (pc != null) pc.enabled = false;
            var brain = go.GetComponent<CompanionBrain>(); if (brain != null) brain.enabled = true;
            if (!selector.AddPlayer(go)) Debug.LogWarning("[Scenario] squad is full: " + go.name + " can't join");
        }

        //Sits this mission out: out of the squad and out of the scene
        void StandDown(GameObject m)
        {
            if (m == selector.activePlayer)
            {
                foreach (var s in squad) { var other = FindMember(s.member); if (other != null) { selector.SwitchTo(other); break; } }
                if (m == selector.activePlayer) return; //No one else to control: keep them
            }
            if (selector.RemovePlayer(m)) m.SetActive(false);
        }

        //Switched to one of their spare weapons themselves: leave it
        static bool Carried(SquadSlot slot, Weapon w) => slot != null && slot.carry != null && w != null && System.Array.IndexOf(slot.carry, w) >= 0;

        static void GiveLoadout(GameObject m, SquadSlot slot, bool everything)
        {
            if (slot == null) return;
            var fighter = m.GetComponent<Fighter>();
            if (slot.weapon != null && fighter != null && fighter.weaponConfig != slot.weapon) fighter.EquipWeapon(slot.weapon);
            if (!everything) return;
            var inv = m.GetComponent<Inventory>();
            if (inv != null && slot.carry != null)
                foreach (var w in slot.carry) if (w != null && !inv.HasItem(w)) inv.AddToFirstEmptySlot(w, 1);
            var thrower = m.GetComponent<GrenadeThrower>();
            if (thrower != null && slot.grenades >= 0) thrower.Restock(slot.grenades);
        }

        // ---------- the mission running ----------

        void Update()
        {
            if (passed || failed) return;
            //The squad shooting first, or being seen, is the alarm: weapons free from then on
            if (!SquadOrders.Alarm)
            {
                foreach (var g in GetComponentsInChildren<EnemyAI>())
                    if (!g.IsDead && g.TargetVisible) { RaiseAlarm(g.name + " spotted " + (g.Target != null ? g.Target.name : "someone")); break; }
                var me = selector != null ? selector.activePlayer : null;
                var f = me != null ? me.GetComponent<Fighter>() : null;
                if (!SquadOrders.Alarm && f != null && f.EnemyPos != null) RaiseAlarm(me.name + " opened fire");
            }

            if (failOnAlarm && SquadOrders.Alarm) { Fail("You were seen"); return; }
            if (timeLimit > 0f && Elapsed > timeLimit) { Fail("Out of time"); return; }
            if (SquadDown()) { Fail("The squad is down"); return; }
            if (maxSquadLosses >= 0 && Losses() > maxSquadLosses) { Fail(maxSquadLosses == 0 ? "You lost someone" : "Too many losses"); return; }
            string dead = DeadMustSurvive();
            if (dead != null) { Fail(dead + " was killed"); return; }

            //Objectives, in list order (or any order). In order, nothing counts until the required ones before it are
            //done (so "get back to the start" can't tick at the start); an unfinished bonus never holds anything up.
            bool blocked = false;
            bool allRequired = true;
            foreach (var o in objectives)
            {
                if (o.done) continue;
                if (!blocked && Met(o)) { o.done = true; continue; }
                if (o.bonus) continue;
                allRequired = false;
                if (inOrder) blocked = true;
            }
            //A moment's grace before passing, for bonus objectives finished by the same act (a blast that also takes
            //the bodyguard, whose death registers a beat later)
            if (allRequired && objectives.Length > 0 && Time.time - started > 1f)
            {
                if (passAt < 0f) { passAt = Time.time + PassGrace; completedAt = Time.time; }
                if (Time.time >= passAt || AllBonusDone()) Pass();
            }
        }

        const float PassGrace = 1.5f;
        float passAt = -1f, completedAt; //The time counts to when the required objectives were done, not the grace

        bool AllBonusDone()
        {
            foreach (var o in objectives) if (o.bonus && !o.done) return false;
            return true;
        }

        bool Met(Objective o)
        {
            switch (o.kind)
            {
                case Kind.ReachZone: return Reached(o.who, o.zone, o.radius);
                case Kind.DefeatAll: return AllDown(o.foes);
                case Kind.KillTarget: return o.target != null && o.target.IsDead;
                case Kind.Use: return o.interactable != null && o.interactable.Used;
                case Kind.Survive: return Time.time - started >= o.seconds;
            }
            return false;
        }

        void Pass()
        {
            passed = true;
            finishedAt = completedAt;
            stars = 1;
            if (Losses() == 0) stars++;
            if (stars == 2 && AllBonusDone() && (parTime <= 0f || Elapsed <= parTime)) stars++;
            if (stars > PlayerPrefs.GetInt(StarsKey, 0)) { PlayerPrefs.SetInt(StarsKey, stars); PlayerPrefs.Save(); }
            Debug.Log("[Scenario] " + title + " passed in " + Elapsed.ToString("0") + " s, " + stars + " star(s)");
        }

        /// <summary>Ends it as failed from outside (e.g. the VIP got away). Ignored once it's over.</summary>
        public void FailMission(string why)
        {
            if (passed || failed) return;
            Fail(why);
        }

        void Fail(string why)
        {
            failed = true;
            finishedAt = Time.time;
            failReason = why;
            Debug.Log("[Scenario] " + title + " failed: " + why);
        }

        void RaiseAlarm(string why)
        {
            SquadOrders.Alarm = true;
            Debug.Log("[Scenario] alarm: " + why);
        }

        bool Reached(string who, Transform where, float radius)
        {
            if (where == null || selector == null) return false;
            foreach (var m in selector.players)
            {
                if (m == null || !m.activeInHierarchy || (!string.IsNullOrEmpty(who) && !m.name.StartsWith(who))) continue;
                if (IsDead(m)) continue;
                Vector3 d = m.transform.position - where.position; d.y = 0f;
                if (d.magnitude <= radius) return true;
            }
            return false;
        }

        bool AllDown(List<Health> foes)
        {
            if (foes == null || foes.Count == 0) return false;
            foreach (var h in foes) if (h != null && h.gameObject.activeInHierarchy && !h.IsDead()) return false;
            return Time.time - started > 2f;
        }

        int Losses()
        {
            int n = 0;
            foreach (var m in lineup) if (m != null && IsDead(m)) n++;
            return n;
        }

        bool SquadDown()
        {
            if (lineup.Count == 0) return false;
            foreach (var m in lineup) if (m != null && !IsDead(m)) return false;
            return true;
        }

        string DeadMustSurvive()
        {
            if (mustSurvive == null) return null;
            foreach (var name in mustSurvive)
            {
                if (string.IsNullOrEmpty(name)) continue;
                foreach (var h in FindObjectsOfType<Health>())
                    if (h.name.StartsWith(name) && h.IsDead()) return h.name;
            }
            return null;
        }

        static bool IsDead(GameObject m)
        {
            var h = m.GetComponent<Health>();
            return h != null && h.IsDead();
        }

        // ---------- on screen ----------

        static string ObjectiveText(Objective o)
        {
            if (!string.IsNullOrEmpty(o.text)) return o.text;
            switch (o.kind)
            {
                case Kind.ReachZone: return (string.IsNullOrEmpty(o.who) ? "Anyone" : o.who) + " reaches " + (o.zone != null ? o.zone.name : "the zone");
                case Kind.DefeatAll: return "Defeat every enemy";
                case Kind.KillTarget: return "Kill " + (o.target != null ? o.target.DisplayName : "the target");
                case Kind.Use: return "Use " + (o.interactable != null ? o.interactable.name : "the panel");
                case Kind.Survive: return "Hold out for " + o.seconds.ToString("0") + " s";
            }
            return "";
        }

        string RulesText()
        {
            var parts = new List<string>();
            if (maxSquadLosses == 0) parts.Add("No losses");
            else if (maxSquadLosses > 0) parts.Add("Max " + maxSquadLosses + " down");
            if (mustSurvive != null) foreach (var n in mustSurvive) if (!string.IsNullOrEmpty(n)) parts.Add(n + " must live");
            if (failOnAlarm) parts.Add("Don't be seen");
            if (parTime > 0f) parts.Add("Par " + Clock(parTime));
            return string.Join(" | ", parts);
        }

        static string Clock(float s) { s = Mathf.Max(0f, s); return ((int)s / 60) + ":" + ((int)s % 60).ToString("00"); }

        static string StarText(int n) => new string('*', n) + new string('-', 3 - n);

        GUIStyle box, big;
        void OnGUI()
        {
            if (box == null)
            {
                box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, wordWrap = true, richText = true, fontSize = Mathf.RoundToInt(Screen.height * 0.022f) };
                big = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, fontSize = Mathf.RoundToInt(Screen.height * 0.06f) };
            }
            var sb = new System.Text.StringBuilder();
            sb.Append("<b>").Append(title.ToUpper()).Append("</b>");
            int best = PlayerPrefs.GetInt(StarsKey, 0);
            if (best > 0) sb.Append("   best ").Append(StarText(best));
            sb.Append('\n').Append(brief).Append('\n');
            foreach (var o in objectives)
                sb.Append('\n').Append(o.done ? "[x] " : "[ ] ").Append(o.bonus ? "(bonus) " : "").Append(ObjectiveText(o));
            string rules = RulesText();
            if (rules.Length > 0) sb.Append("\n\n").Append(rules);
            string status = passed ? "PASSED" : failed ? "FAILED - " + failReason : SquadOrders.Alarm ? "ALARM - weapons free" : (holdFire ? "Stealth - hold fire" : "Weapons free");
            sb.Append("\n\n").Append(status);
            sb.Append("   ").Append(timeLimit > 0f && !passed && !failed ? Clock(timeLimit - Elapsed) + " left" : Clock(Elapsed));
            if (maxSquadLosses >= 0 || Losses() > 0) sb.Append("   losses ").Append(Losses());

            float w = Screen.width * 0.34f;
            float h = box.CalcHeight(new GUIContent(sb.ToString()), w) + 8f;
            GUI.Box(new Rect(Screen.width * 0.01f, Screen.height * 0.2f, w, h), sb.ToString(), box);
            if (passed || failed)
            {
                big.normal.textColor = passed ? new Color(0.5f, 1f, 0.5f) : new Color(1f, 0.4f, 0.3f);
                string banner = passed ? "SCENARIO PASSED  " + StarText(stars) : "SCENARIO FAILED";
                GUI.Label(new Rect(0, Screen.height * 0.35f, Screen.width, Screen.height * 0.12f), banner, big);
            }
        }

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.3f, 1f, 0.5f, 0.6f);
            if (objectives != null)
                foreach (var o in objectives)
                    if (o != null && o.kind == Kind.ReachZone && o.zone != null) Gizmos.DrawWireSphere(o.zone.position, o.radius);
            if ((objectives == null || objectives.Length == 0) && goal == Goal.ReachZone && zone != null) Gizmos.DrawWireSphere(zone.position, zoneRadius);
        }
    }
}
