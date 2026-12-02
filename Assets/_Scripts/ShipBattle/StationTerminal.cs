using UnityEngine;
using Rambler.Ownables;
using Rambler.UI;

namespace Rambler.Crew.Battle
{
    public enum Station { Navigation, Weapons, Engines, Systems }

    //One of the four stations aboard the player's ship. Whoever stands at it mans it (the active player first,
    //otherwise any of the squad standing there) and their skill sets how well it works: Piloting for Navigation,
    //Firearms for Weapons, Engineering for Engines and Ship Systems; a matching trait adds to it.
    //  The active player at a station sets it by hand (its screen opens as they walk up to it; Ship Systems opens the ship view).
    //  Anyone else there runs it on their own (ShipBattle's station AI), and gets better with practice.
    //  An enemy standing at an unmanned station takes it over and uses it against the ship.
    //Prefab: Tools > Company > Build Ship Battle.
    //Shared console: several StationTerminals on one object (the bridge console runs Navigation and Weapons) share its
    //trigger and operator. The first one shows a floating button per station; the screens switch with tabs (BridgeTabs).
    public class StationTerminal : LocationTerminal
    {
        [SerializeField] Station station = Station.Navigation;
        [Tooltip("Skill level used for characters who aren't Company crew (e.g. Rambler).")]
        [SerializeField] int defaultSkill = 3;

        public Station Station => station;

        //An enemy standing at the station (checked a few times a second)
        public GameObject Intruder { get; private set; }
        //Taken over: an enemy is at it and none of the squad is
        public bool Hijacked => Intruder != null && Operator == null;
        //Fought over: an enemy and one of the squad are both at it
        public bool Contested => Intruder != null && Operator != null;
        //The active player is the one at it
        public bool PlayerAtStation { get { var op = Operator; return op != null && op == ActivePlayer; } }
        //Set by hand: the active player is at it. On a shared console the second station (Weapons) only counts while
        //its screen is open, so the player's character keeps the guns firing on their own while they steer.
        public bool PlayerControlled => PlayerAtStation && (!IsSecondary || OwnScreenOpen);

        //Every station on this console, the primary first
        StationTerminal[] console;
        StationTerminal[] Console => console ??= GetComponents<StationTerminal>();
        public bool IsShared => Console.Length > 1;
        public bool IsSecondary => Console[0] != this;

        Collider area;
        float scanTimer;
        static readonly Collider[] hits = new Collider[24];

        protected override void Start()
        {
            base.Start();
            area = GetComponent<Collider>();
            if (UsesPrompt && prompt != null && openButton != null) BuildChoice();
        }

        //The shared console's floating prompt: one button per station, stacked, each opening its own screen
        void BuildChoice()
        {
            var canvas = (RectTransform)prompt.transform;
            float w = canvas.sizeDelta.x, h = canvas.sizeDelta.y, gap = 14f;
            int n = Console.Length;
            float total = n * h + (n - 1) * gap;
            canvas.sizeDelta = new Vector2(w, total);
            //Grow upwards so the buttons stay clear of the console
            prompt.transform.localPosition += Vector3.up * (total - h) * 0.5f * prompt.transform.localScale.y;
            for (int i = 0; i < n; i++)
            {
                var t = Console[i];
                var b = i == 0 ? openButton : Instantiate(openButton, canvas);
                b.name = "Open " + t.station;
                var rt = (RectTransform)b.transform;
                rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(0.5f, 1);
                rt.anchoredPosition = new Vector2(0, -i * (h + gap)); rt.sizeDelta = new Vector2(0, h);
                if (b.targetGraphic != null) b.targetGraphic.color = ColorFor(t.station);
                var text = b.GetComponentInChildren<TMPro.TextMeshProUGUI>();
                if (text != null) text.text = t.DefaultLabel;
                if (i > 0) { b.onClick.RemoveAllListeners(); b.onClick.AddListener(t.Open); }
            }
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

        public CharacterRecord OperatorRecord
        {
            get
            {
                var op = Operator;
                var roster = op != null ? op.GetComponent<RosterMember>() : null;
                return roster != null ? roster.Record : null;
            }
        }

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

        //How well this character would run the station: their level in its skill plus the trait bonus
        public int SkillOf(GameObject c)
        {
            if (c == null) return 0;
            var record = RecordOf(c);
            if (record == null) return defaultSkill;
            var skill = Skill;
            int level = skill != null ? record.GetSkill(skill) : defaultSkill;
            return level + (HasStationTrait(record) ? CrewTraits.StationBonus : 0);
        }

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

        public string DisplayName => station == Station.Systems ? "Systems" : IsShared && !IsSecondary ? station + " & " + Console[1].station : station.ToString();

        public SkillDefinition Skill
        {
            get
            {
                foreach (var skill in CatalogAsset.All<SkillDefinition>())
                    if (skill.DisplayName == SkillName) return skill;
                return null;
            }
        }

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
                var roster = op.GetComponent<RosterMember>();
                var record = roster != null ? roster.Record : null;
                return record != null ? record.displayName : op.name.Replace("(Clone)", "").Trim();
            }
        }

        public string SkillName => SkillFor(station);

        public static string SkillFor(Station s)
        {
            switch (s)
            {
                case Station.Navigation: return "Piloting";
                case Station.Weapons: return "Firearms";
                default: return "Engineering";
            }
        }

        //The operator's level in this station's skill, plus their trait's bonus (0 when unmanned)
        public int OperatorSkill => SkillOf(Operator);

        //Stations have no floating button: walking up to one opens its screen. A shared console shows a button per
        //station instead (on its first terminal) and opens nothing by itself.
        protected override bool UsesPrompt => IsShared && !IsSecondary;
        protected override bool AutoOpens => !IsShared;
        protected override string DefaultLabel => station == Station.Systems ? "SYSTEMS" : station.ToString().ToUpperInvariant();
        protected override Color PromptColor => ColorFor(station);
        //Ship Systems opens the live top-down view of the ship (the older room map if that screen isn't built);
        //Weapons and Navigation open the tactical map when the scene has one; the rest use the station screen
        static bool Tactical => ShipBattle.Instance != null && ShipBattle.Instance.HasTacticalMap;
        bool UsesWeaponsScreen => station == Station.Weapons && WeaponsScreen.Find() != null && Tactical;
        bool UsesNavigationScreen => station == Station.Navigation && NavigationScreen.Find() != null && Tactical;
        protected override bool HasScreen => station == Station.Systems ? SystemsScreen.Find() != null || Map != null : UsesWeaponsScreen || UsesNavigationScreen || StationScreen.Find() != null;
        //The shared console's prompt hides while any of its screens is open
        protected override bool ScreenOpen
        {
            get
            {
                if (!IsShared) return OwnScreenOpen;
                foreach (var t in Console) if (t.OwnScreenOpen) return true;
                return false;
            }
        }
        bool OwnScreenOpen => station == Station.Systems
            ? (SystemsScreen.Find() != null ? SystemsScreen.Find().IsOpen : Map != null && Map.IsOpen)
            : UsesWeaponsScreen ? WeaponsScreen.Find().IsOpen
            : UsesNavigationScreen ? NavigationScreen.Find().IsOpen
            : StationScreen.Find() != null && StationScreen.Find().IsOpenFor(this);

        protected override void OpenScreen()
        {
            if (station == Station.Systems) { if (SystemsScreen.Find() != null) SystemsScreen.Find().Open(); else Map.Open(); }
            else if (UsesWeaponsScreen) WeaponsScreen.Find().Open();
            else if (UsesNavigationScreen) NavigationScreen.Find().Open();
            else StationScreen.Find().Open(this);
        }

        static ShipMapPanel Map => FindObjectOfType<ShipMapPanel>(true);

        public static Color ColorFor(Station s)
        {
            switch (s)
            {
                case Station.Navigation: return new Color(0.3f, 0.65f, 0.95f);
                case Station.Weapons: return new Color(0.9f, 0.3f, 0.25f);
                case Station.Engines: return new Color(0.95f, 0.62f, 0.2f);
                default: return new Color(0.35f, 0.8f, 0.45f);
            }
        }
    }
}
