using System.Collections.Generic;
using UnityEngine;
using Rambler.Ownables;
using Rambler.UI;

namespace Rambler.Crew.Battle
{
    //The values are what prefabs and scenes have saved: Command took over Navigation's 0, and 1 (the old Weapons) is
    //gone. Loop over Stations.All, never over 0..n.
    public enum Station { Command = 0, Engines = 2, Systems = 3 }

    public static class Stations
    {
        public static readonly Station[] All = { Station.Command, Station.Engines, Station.Systems };
    }

    //One of the three stations aboard the player's ship. Whoever stands at it mans it (the active player first,
    //otherwise any of the squad standing there) and their skill sets how well it works; a matching trait adds to it.
    //  Command   the helm and the guns in one: Piloting steers (and charges the jump), Firearms aims and fires.
    //            Its console shows two buttons, NAVIGATION and WEAPONS, one per screen (tabs switch between them).
    //  Engines   Engineering: the power pips and repairs.
    //  Systems   Engineering: the ship view (doors, air, breakers).
    //  The active player at a station sets it by hand (Engines and Systems open as they walk up).
    //  Anyone else there runs it on their own (ShipBattle's station AI), and gets better with practice.
    //  An enemy standing at an unmanned station takes it over and uses it against the ship.
    //Prefab: Tools > Company > Build Ship Battle.
    public class StationTerminal : LocationTerminal
    {
        public const string HelmSkill = "Piloting", GunSkill = "Firearms", EngineeringSkill = "Engineering";
        public static readonly Color NavigationColor = new Color(0.3f, 0.65f, 0.95f);
        public static readonly Color WeaponsColor = new Color(0.9f, 0.3f, 0.25f);

        [SerializeField] Station station = Station.Command;
        [Tooltip("Skill level used for characters who aren't Company crew (e.g. Rambler).")]
        [SerializeField] int defaultSkill = 3;

        public Station Station => station;

        //An enemy standing at the station (checked a few times a second)
        public GameObject Intruder { get; private set; }
        //Taken over: an enemy is at it and none of the squad is
        public bool Hijacked => Intruder != null && Operator == null;
        //Fought over: an enemy and one of the squad are both at it
        public bool Contested => Intruder != null && Operator != null;
        //Set by hand: the active player is the one at it
        public bool PlayerControlled { get { var op = Operator; return op != null && op == ActivePlayer; } }

        Collider area;
        float scanTimer;
        static readonly Collider[] hits = new Collider[24];

        protected override void Start()
        {
            base.Start();
            area = GetComponent<Collider>();
            if (UsesPrompt && prompt != null && openButton != null) BuildChoice();
        }

        //Command's prompt: NAVIGATION above WEAPONS, each opening its own screen. It's drawn as a screen overlay that
        //follows the console's spot on screen: a world space canvas would be hidden by the active player's see-through
        //silhouette and by the console itself.
        RectTransform choice;
        Vector3 promptHome;

        void BuildChoice()
        {
            var canvasRect = (RectTransform)prompt.transform;
            float w = canvasRect.sizeDelta.x, h = canvasRect.sizeDelta.y, gap = 14f;
            const int n = 2;
            promptHome = prompt.transform.localPosition;

            prompt.renderMode = RenderMode.ScreenSpaceOverlay;
            prompt.sortingOrder = 10; //Over the HUD, under the full-screen station and crew screens
            var scaler = prompt.gameObject.GetComponent<UnityEngine.UI.CanvasScaler>();
            if (scaler == null) scaler = prompt.gameObject.AddComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            choice = new GameObject("Choice", typeof(RectTransform)).GetComponent<RectTransform>();
            choice.SetParent(canvasRect, false);
            choice.anchorMin = choice.anchorMax = Vector2.zero;
            choice.pivot = new Vector2(0.5f, 0f);
            choice.sizeDelta = new Vector2(w, n * h + (n - 1) * gap);

            for (int i = 0; i < n; i++)
            {
                var b = i == 0 ? openButton : Instantiate(openButton, choice);
                b.transform.SetParent(choice, false);
                b.name = i == 0 ? "Open Navigation" : "Open Weapons";
                var rt = (RectTransform)b.transform;
                rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(0.5f, 1);
                rt.anchoredPosition = new Vector2(0, -i * (h + gap)); rt.sizeDelta = new Vector2(0, h);
                if (b.targetGraphic != null) b.targetGraphic.color = i == 0 ? NavigationColor : WeaponsColor;
                var text = b.GetComponentInChildren<TMPro.TextMeshProUGUI>();
                if (text != null) text.text = i == 0 ? "NAVIGATION" : "WEAPONS";
                //The first button already opens the default screen (Navigation) through Open()
                if (i > 0) { b.onClick.RemoveAllListeners(); b.onClick.AddListener(OpenWeapons); }
            }
        }

        //Keep the buttons over the console on screen (an overlay canvas's positions are screen pixels)
        void LateUpdate()
        {
            if (choice == null || !prompt.gameObject.activeSelf) return;
            var cam = Camera.main;
            if (cam == null) return;
            var p = cam.WorldToScreenPoint(transform.TransformPoint(promptHome));
            choice.gameObject.SetActive(p.z > 0f);
            choice.position = new Vector3(p.x, p.y, 0f);
        }

        protected override void Update()
        {
            base.Update();
            if ((scanTimer -= Time.deltaTime) > 0f) return;
            scanTimer = 0.25f;
            Intruder = null;
            if (area == null) return;
            var b = area.bounds;
            int n = Physics.OverlapBoxNonAlloc(b.center, b.extents, hits, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = Rambler.Ship.ShipCharacters.Root(hits[i]);
                if (c == null || Rambler.Ship.ShipCharacters.IsPlayerSide(c) || !Rambler.Ship.ShipCharacters.IsAlive(c)) continue;
                Intruder = c;
                break;
            }
        }

        public CharacterRecord OperatorRecord => RecordOf(Operator);

        //The trait that suits this station, if the operator has it
        public bool OperatorHasStationTrait => HasStationTrait(OperatorRecord);

        public bool HasStationTrait(CharacterRecord r)
        {
            if (r == null) return false;
            foreach (var t in r.Traits) if (CrewTraits.StationIndex(t) == (int)station) return true;
            return false;
        }

        public bool HasStationTrait(GameObject c) => HasStationTrait(RecordOf(c));

        static CharacterRecord RecordOf(GameObject c)
        {
            var roster = c != null ? c.GetComponent<RosterMember>() : null;
            return roster != null ? roster.Record : null;
        }

        //The skills this station uses (Command: Piloting for the helm, Firearms for the guns)
        public string[] SkillNames => SkillsFor(station);

        public static string[] SkillsFor(Station s) => s == Station.Command ? new[] { HelmSkill, GunSkill } : new[] { EngineeringSkill };

        //The first of them, for the old single-skill readouts
        public string SkillName => SkillNames[0];

        public IEnumerable<SkillDefinition> Skills { get { foreach (var n in SkillNames) { var s = FindSkill(n); if (s != null) yield return s; } } }

        public static SkillDefinition FindSkill(string name)
        {
            foreach (var skill in CatalogAsset.All<SkillDefinition>())
                if (skill.DisplayName == name) return skill;
            return null;
        }

        //This character's level in one skill, plus the station's trait bonus
        public int SkillOf(GameObject c, string skillName)
        {
            if (c == null) return 0;
            var record = RecordOf(c);
            if (record == null) return defaultSkill;
            var skill = FindSkill(skillName);
            int level = skill != null ? record.GetSkill(skill) : defaultSkill;
            return level + (HasTraitFor(record, skillName) ? CrewTraits.StationBonus : 0);
        }

        //A trait for this station that adds to this skill (at Command, Pilot only helps the helm and Weapons Master the guns)
        bool HasTraitFor(CharacterRecord r, string skillName)
        {
            foreach (var t in r.Traits)
                if (CrewTraits.StationIndex(t) == (int)station && CrewTraits.Skill(t) == skillName) return true;
            return false;
        }

        //How well this character would run the whole station (Command: the average of helm and guns)
        public int SkillOf(GameObject c)
        {
            if (c == null) return 0;
            var names = SkillNames;
            int sum = 0;
            foreach (var n in names) sum += SkillOf(c, n);
            return Mathf.RoundToInt((float)sum / names.Length);
        }

        //"Piloting 4 · Firearms 6" (or "Engineering 5")
        public string SkillLine(GameObject c)
        {
            var parts = new List<string>();
            foreach (var n in SkillNames) parts.Add(n + " " + SkillOf(c, n));
            return string.Join(" · ", parts);
        }

        //The operator's skill (0 when unmanned): overall, or in one skill
        public int OperatorSkill => SkillOf(Operator);
        public int OperatorSkillIn(string skillName) => SkillOf(Operator, skillName);

        //Where whoever works it stands: the middle of its area, on the floor
        public Vector3 StandPoint
        {
            get
            {
                var c = area != null ? area : GetComponent<Collider>();
                if (c == null) return transform.position;
                var p = c.bounds.center;
                p.y = transform.position.y;
                return p;
            }
        }

        public string DisplayName => station.ToString();

        //Who is working the station right now (null = unmanned)
        public GameObject Operator
        {
            get
            {
                var active = ActivePlayer;
                GameObject first = null;
                foreach (var c in Inside)
                {
                    if (c == active) return c;
                    if (first == null) first = c;
                }
                return first;
            }
        }

        public string OperatorName
        {
            get
            {
                var op = Operator;
                if (op == null) return null;
                var record = RecordOf(op);
                return record != null ? record.displayName : op.name.Replace("(Clone)", "").Trim();
            }
        }

        //Command shows its two buttons; Engines and Systems open their screen as the active player walks up
        protected override bool UsesPrompt => station == Station.Command;
        protected override string DefaultLabel => station.ToString().ToUpperInvariant();
        protected override Color PromptColor => ColorFor(station);
        //Ship Systems opens the live top-down view of the ship (the older room map if that screen isn't built);
        //Command opens the tactical map screens when the scene has one; otherwise the station screen
        static bool Tactical => ShipBattle.Instance != null && ShipBattle.Instance.HasTacticalMap;
        bool UsesTacticalScreens => station == Station.Command && Tactical && NavigationScreen.Find() != null && WeaponsScreen.Find() != null;
        protected override bool HasScreen => station == Station.Systems ? SystemsScreen.Find() != null || Map != null : UsesTacticalScreens || StationScreen.Find() != null;
        protected override bool ScreenOpen => station == Station.Systems
            ? (SystemsScreen.Find() != null ? SystemsScreen.Find().IsOpen : Map != null && Map.IsOpen)
            : UsesTacticalScreens ? NavigationScreen.Find().IsOpen || WeaponsScreen.Find().IsOpen || (SystemsScreen.Find() != null && SystemsScreen.Find().OpenViaCommand)
            : StationScreen.Find() != null && StationScreen.Find().IsOpenFor(this);

        //The active player is at Command with the Weapons side open (they aim by hand; otherwise their character fires on its own)
        public bool WeaponsScreenOpen => station == Station.Command && (UsesTacticalScreens ? WeaponsScreen.Find().IsOpen : StationScreen.Find() != null && StationScreen.Find().WeaponsSideOpen);

        protected override void OpenScreen()
        {
            if (station == Station.Systems) { if (SystemsScreen.Find() != null) SystemsScreen.Find().Open(); else Map.Open(); }
            else if (UsesTacticalScreens) NavigationScreen.Find().Open();
            else StationScreen.Find().Open(this);
        }

        //Command's second button
        public void OpenWeapons()
        {
            if (!ActivePlayerInRange()) return;
            if (UsesTacticalScreens) WeaponsScreen.Find().Open();
            else if (StationScreen.Find() != null) StationScreen.Find().Open(this, CommandTab.Weapons);
        }

        static ShipMapPanel Map => FindObjectOfType<ShipMapPanel>(true);

        public static Color ColorFor(Station s)
        {
            switch (s)
            {
                case Station.Command: return NavigationColor;
                case Station.Engines: return new Color(0.95f, 0.62f, 0.2f);
                default: return new Color(0.35f, 0.8f, 0.45f);
            }
        }
    }
}
