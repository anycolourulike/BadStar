using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Rambler.Crew.Battle
{
    //The ship battle's status, only while a ShipBattle runs.
    //  - The battle bar (your hull, the enemy's hull, the next volley and boarding, a chip per station: who mans it, its
    //    effect, damage) lives on the Command screen's STATUS tab, not the main HUD. At startup it is moved into a
    //    full-screen window built here (header copied from the Navigation screen, so the tabs and close button match).
    //  - The main HUD keeps the latest event line, the Board button and the end panel.
    //Built by Tools > Company > Build Ship Battle (which still lays the bar out at the top; the move happens at runtime).
    public class ShipBattleHUD : MonoBehaviour
    {
        public static ShipBattleHUD Instance { get; private set; }
        public static bool StatusOpen => Instance != null && Instance.statusWindow != null && Instance.statusWindow.activeSelf;

        [SerializeField] GameObject root;
        [SerializeField] TextMeshProUGUI shipText;
        [SerializeField] Image hullBar;
        [SerializeField] TextMeshProUGUI enemyText;
        [SerializeField] Image enemyHullBar;
        [SerializeField] TextMeshProUGUI timersText;
        [Tooltip("Navigation, Weapons, Engines, Systems.")]
        [SerializeField] Image[] stationChips = new Image[4];
        [SerializeField] TextMeshProUGUI[] stationTexts = new TextMeshProUGUI[4];
        [SerializeField] TextMeshProUGUI logText;
        [Tooltip("Shown once the enemy's engines are down: docks and boards them.")]
        [SerializeField] Button boardButton;

        [Header("End")]
        [SerializeField] GameObject endPanel;
        [SerializeField] TextMeshProUGUI endTitle;
        [SerializeField] TextMeshProUGUI endBody;
        [SerializeField] Button continueButton;

        float timer;
        Rambler.UI.ShipMapPanel map;
        GameObject statusWindow;
        Button statusClose;
        TextMeshProUGUI statusHeader;
        const float StatusScale = 1.3f; //The bar is drawn bigger on its own tab, for reading on a phone

        void Awake()
        {
            Instance = this;
            BuildStatusWindow();
            if (root != null) root.SetActive(false);
            if (endPanel != null) endPanel.SetActive(false);
            if (continueButton != null) continueButton.onClick.AddListener(() => { if (ShipBattle.Instance != null) ShipBattle.Instance.Leave(); });
            if (boardButton != null) boardButton.onClick.AddListener(() => { if (ShipBattle.Instance != null) ShipBattle.Instance.StartBoarding(); });
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        //The STATUS tab of the Command screen
        public void OpenStatus()
        {
            var b = ShipBattle.Instance;
            if (statusWindow == null || b == null || b.State != BattleState.Fighting || !b.IsPlayerAt(Station.Command)) return;
            statusWindow.SetActive(true);
            timer = 1f; //Refresh straight away
            BridgeTabs.Show(statusClose, statusHeader, CommandTab.Status);
        }

        public void CloseStatus() { if (statusWindow != null) statusWindow.SetActive(false); }

        //Moves the battle bar (TopBar + station chips) off the HUD into a Command screen window, and the event line and
        //Board button up into the space it leaves
        void BuildStatusWindow()
        {
            if (root == null || shipText == null) return;
            var topBar = shipText.transform.parent as RectTransform;
            if (topBar == null) return;

            var navWindow = NavigationScreen.Find() != null ? NavigationScreen.Find().transform.Find("Window") : null;
            statusWindow = new GameObject("StatusWindow", typeof(RectTransform), typeof(Image));
            var wrt = (RectTransform)statusWindow.transform;
            wrt.SetParent(transform, false);
            wrt.anchorMin = Vector2.zero; wrt.anchorMax = Vector2.one; wrt.offsetMin = wrt.offsetMax = Vector2.zero;
            var bg = statusWindow.GetComponent<Image>();
            var navBg = navWindow != null ? navWindow.GetComponent<Image>() : null;
            if (navBg != null) { bg.sprite = navBg.sprite; bg.type = navBg.type; bg.color = navBg.color; }
            else bg.color = new Color(0.05f, 0.07f, 0.1f, 0.97f);

            //Header: a copy of the Navigation screen's (title + close), so the tabs sit in the same place
            var navHeader = navWindow != null ? navWindow.Find("Header") : null;
            RectTransform header;
            if (navHeader != null)
            {
                header = (RectTransform)Instantiate(navHeader.gameObject, wrt, false).transform;
                header.name = "Header";
                var oldTabs = header.Find("BridgeTabs");
                if (oldTabs != null) Destroy(oldTabs.gameObject);
                statusClose = header.GetComponentInChildren<Button>(true);
                statusHeader = header.GetComponentInChildren<TextMeshProUGUI>(true);
                if (statusClose != null)
                {
                    statusClose.onClick = new Button.ButtonClickedEvent();
                    //The close button's label is a TMP child too: take the title as the first text that isn't on the button
                    foreach (var t in header.GetComponentsInChildren<TextMeshProUGUI>(true))
                        if (!t.transform.IsChildOf(statusClose.transform)) { statusHeader = t; break; }
                }
            }
            else
            {
                header = new GameObject("Header", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
                header.SetParent(wrt, false);
                header.anchorMin = new Vector2(0f, 1f); header.anchorMax = Vector2.one; header.pivot = new Vector2(0.5f, 1f);
                header.sizeDelta = new Vector2(0f, 90f);
                header.GetComponent<Image>().color = new Color(0.1f, 0.14f, 0.19f, 1f);
                var close = new GameObject("Close", typeof(RectTransform), typeof(Image), typeof(Button)).GetComponent<RectTransform>();
                close.SetParent(header, false);
                close.anchorMin = close.anchorMax = close.pivot = new Vector2(1f, 0.5f);
                close.anchoredPosition = new Vector2(-16f, 0f); close.sizeDelta = new Vector2(80f, 70f);
                close.GetComponent<Image>().color = new Color(0.6f, 0.15f, 0.12f, 1f);
                statusClose = close.GetComponent<Button>();
                var title = new GameObject("Status", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<RectTransform>();
                title.SetParent(header, false);
                title.anchorMin = Vector2.zero; title.anchorMax = Vector2.one; title.offsetMin = new Vector2(24f, 0f); title.offsetMax = new Vector2(-120f, 0f);
                statusHeader = title.GetComponent<TextMeshProUGUI>();
                statusHeader.fontSize = 36; statusHeader.alignment = TextAlignmentOptions.MidlineLeft;
            }
            if (statusHeader != null) statusHeader.text = "<b>COMMAND · STATUS</b>";
            if (statusClose != null) statusClose.onClick.AddListener(CloseStatus);

            //The bar and chips keep their layout, centred under the header and scaled up
            var content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(wrt, false);
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = new Vector2(0f, -(header.rect.height > 0f ? header.rect.height : 90f) - 30f);
            content.sizeDelta = new Vector2(topBar.sizeDelta.x, 240f);
            content.localScale = Vector3.one * StatusScale;
            topBar.SetParent(content, false);
            foreach (var chip in stationChips) if (chip != null) chip.transform.SetParent(content, false);

            //Event line and Board button move up to the top of the HUD
            var logBack = logText != null ? logText.transform.parent as RectTransform : null;
            if (logBack != null && logBack != root.transform)
            {
                float rise = -8f - logBack.anchoredPosition.y;
                logBack.anchoredPosition += new Vector2(0f, rise);
                if (boardButton != null) ((RectTransform)boardButton.transform).anchoredPosition += new Vector2(0f, rise);
            }
            statusWindow.SetActive(false);
        }

        void Update()
        {
            var b = ShipBattle.Instance;
            //The STATUS tab closes with the battle, or when the player leaves Command
            if (StatusOpen && (b == null || b.State != BattleState.Fighting || !b.IsPlayerAt(Station.Command))) CloseStatus();
            //Out of the way while the ship map (the Systems station) is up, unless the battle is over
            if (map == null) map = FindObjectOfType<Rambler.UI.ShipMapPanel>(true);
            bool screenUp = (map != null && map.IsOpen) || (SystemsScreen.Instance != null && SystemsScreen.Instance.IsOpen) ||
                            (WeaponsScreen.Instance != null && WeaponsScreen.Instance.IsOpen) ||
                            (NavigationScreen.Instance != null && NavigationScreen.Instance.IsOpen) || StatusOpen;
            bool show = b != null && (!screenUp || b.State != BattleState.Fighting);
            if (root != null && root.activeSelf != show) root.SetActive(show);
            if (b == null) return;
            timer += Time.unscaledDeltaTime;
            if (timer < 0.1f) return;
            timer = 0f;

            Set(shipText, b.ShipName.ToUpperInvariant() + "   " + b.Hull + " / " + b.MaxHull +
                          (b.HasTacticalMap ? "   <size=80%>fuel " + Mathf.RoundToInt(b.Fuel / Mathf.Max(1f, b.MaxFuel) * 100f) + "%</size>" : ""));
            if (hullBar != null) hullBar.fillAmount = (float)b.Hull / Mathf.Max(1, b.MaxHull);
            Set(enemyText, b.EnemyName.ToUpperInvariant() + "   " + b.EnemyHull + " / " + b.EnemyMaxHull);
            if (enemyHullBar != null) enemyHullBar.fillAmount = (float)b.EnemyHull / Mathf.Max(1, b.EnemyMaxHull);
            int boarders = b.BoardersAlive;
            if (boardButton != null && boardButton.gameObject.activeSelf != b.CanBoard) boardButton.gameObject.SetActive(b.CanBoard);
            if (b.Boarding) Set(timersText, "<color=#F29E33><b>BOARDING</b></color>   " + b.DefendersAlive + " of the " + b.EnemyName + "'s crew left" +
                                            (b.BoardersAlive > 0 ? "     <color=#E64033>" + b.BoardersAlive + " boarders still aboard us!</color>" : ""));
            else Set(timersText, (b.EnemyWeaponsDown ? "Their guns are down" : "Volley in " + Mathf.CeilToInt(b.NextVolley) + "s") + "     " +
                            (b.EnemyEnginesDown ? "No boarders coming" : "Boarders in " + Mathf.CeilToInt(b.NextBoarding) + "s") +
                            (boarders > 0 ? "     <color=#E64033>" + boarders + " aboard!</color>" : "") +
                            (b.Escaping ? "     Jump " + Mathf.RoundToInt(b.EscapeCharge * 100f) + "%" : "") +
                            (b.BreachSummary != null ? "     <color=#4CA6F2>BREACH: " + b.BreachSummary + " (no air)</color>" : "") +
                            (b.FireSummary != null ? "     <color=#FF7319>FIRE: " + b.FireSummary + "</color>" : "") +
                            (!b.LifeSupportOnline ? "     <color=#73D9F2>LIFE SUPPORT DOWN</color>" : "") +
                            (b.CratesLost > 0 ? "     <color=#E64033>Cargo lost: " + b.CratesLost + "</color>" : ""));

            //One chip per station (Command, Engines, Systems); chips built for the old four-station layout are hidden
            for (int i = Stations.All.Length; i < stationChips.Length; i++)
                if (stationChips[i] != null && stationChips[i].gameObject.activeSelf) stationChips[i].gameObject.SetActive(false);
            for (int i = 0; i < Stations.All.Length; i++)
            {
                var s = Stations.All[i];
                var t = b.Terminal(s);
                string who = t != null ? t.OperatorName : null;
                bool dmg = b.IsDamaged(s);
                bool taken = t != null && t.Hijacked;
                if (i < stationChips.Length && stationChips[i] != null)
                {
                    var c = StationTerminal.ColorFor(s);
                    stationChips[i].color = taken ? new Color(0.75f, 0.05f, 0.1f, 0.95f) : dmg ? new Color(0.5f, 0.12f, 0.1f, 0.95f) : who != null ? new Color(c.r * 0.55f, c.g * 0.55f, c.b * 0.55f, 0.95f) : new Color(0.1f, 0.13f, 0.17f, 0.9f);
                }
                //Who's on it, and whether it's you at the controls or them running it themselves
                var sys = ShipBattle.SystemOf(s);
                string off = sys.HasValue ? b.BreakerNote(sys.Value) : null;
                string line = taken ? "TAKEN BY BOARDERS" : dmg ? "DAMAGED" : off != null ? off.ToUpperInvariant() : who == null ? "empty" : who + (t.PlayerControlled ? " (you)" : " (AI)") + (t.Contested ? " FIGHTING" : "");
                if (i < stationTexts.Length)
                    Set(stationTexts[i], "<b>" + s.ToString().ToUpperInvariant() + "</b>  " + Mathf.RoundToInt(b.Effect(s) * 100f) + "%\n" + line);
            }
            Set(logText, b.LastLog);

            if (b.State != BattleState.Fighting && endPanel != null && !endPanel.activeSelf)
            {
                endPanel.SetActive(true);
                switch (b.State)
                {
                    case BattleState.Won:
                        Set(endTitle, "<color=#59CC73>VICTORY</color>");
                        Set(endBody, "The " + b.EnemyName + " is destroyed.\nReward: " + b.Reward.ToString("N0") + " credits." + CargoLine(b) + "\nHull " + b.Hull + " / " + b.MaxHull + ". Repairs at the Shipyard.");
                        break;
                    case BattleState.Boarded:
                        Set(endTitle, "<color=#F29E33>BOARDED</color>");
                        Set(endBody, "The " + b.EnemyName + "'s crew is down and the ship is ours.\nReward: " + b.BoardedReward.ToString("N0") + " credits (" + b.Plunder.ToString("N0") + " of it prize money and cargo)." + CargoLine(b) + "\nHull " + b.Hull + " / " + b.MaxHull + ".");
                        break;
                    case BattleState.Escaped:
                        Set(endTitle, "<color=#4CA6F2>ESCAPED</color>");
                        Set(endBody, "The jump drive fires and the " + b.EnemyName + " is left behind." + CargoLine(b) + "\nHull " + b.Hull + " / " + b.MaxHull + ".");
                        break;
                    default:
                        Set(endTitle, "<color=#E64033>DEFEAT</color>");
                        Set(endBody, b.Hull <= 0 ? "The ship is crippled and limps home.\nIt needs major repairs at the Shipyard." : "The squad is down.");
                        break;
                }
            }
        }

        static string CargoLine(ShipBattle b) => b.CratesLost > 0 ? "\n<color=#E64033>Boarders took " + b.CratesLost + " crate" + (b.CratesLost == 1 ? "" : "s") + " of cargo: -" + b.CargoLost.ToString("N0") + " credits.</color>" : "";

        static void Set(TextMeshProUGUI t, string s) { if (t != null) t.text = s; }
    }
}
