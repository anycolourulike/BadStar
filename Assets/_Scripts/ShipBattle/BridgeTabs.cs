using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Rambler.Crew.Battle
{
    //The tabs of the Command station's screen, in the order they're shown. Systems is the Ship Systems screen (ship view,
    //rooms, power) with the battle bar (hulls, timers, station chips) along its top.
    //Inventory is the squad's kit (InventoryScreen).
    public enum CommandTab { Weapons, Navigation, Systems, Inventory }

    //The WEAPONS | NAVIGATION | SHIP SYSTEMS | INVENTORY tabs in the header of the Command station's screens. Tapping another
    //tab closes this screen and opens that one, so they read as one Command screen. Built at runtime into the screen's
    //header, left of the close button.
    public static class BridgeTabs
    {
        public static readonly CommandTab[] Tabs = { CommandTab.Weapons, CommandTab.Navigation, CommandTab.Systems, CommandTab.Inventory };
        static readonly Color Unlit = new Color(0.16f, 0.24f, 0.32f, 0.92f);
        const float TabWidth = 230f, TabHeight = 68f, Gap = 10f, CloseRoom = 110f;

        //The ship has a Command station (both screens belong to it)
        public static bool Shared => ShipBattle.Instance != null && ShipBattle.Instance.Terminal(Station.Command) != null;

        public static Color ColorFor(CommandTab t) => t == CommandTab.Navigation ? StationTerminal.NavigationColor : t == CommandTab.Weapons ? StationTerminal.WeaponsColor :
                                                       t == CommandTab.Inventory ? InventoryScreen.TabColor : StationTerminal.ColorFor(Station.Systems);
        public static string LabelFor(CommandTab t) => t == CommandTab.Systems ? "SHIP SYSTEMS" : t.ToString().ToUpperInvariant();

        //Call when a screen opens: shows (building once) or hides the tabs, and lights the current one
        //visible false hides them (the Ship Systems screen opened from the Systems console, not Command)
        public static void Show(Button closeButton, TextMeshProUGUI headerText, CommandTab current, bool visible = true)
        {
            if (closeButton == null) return;
            var header = closeButton.transform.parent as RectTransform;
            if (header == null) return;
            bool shared = Shared && visible;
            var root = header.Find("BridgeTabs") as RectTransform;
            if (root == null)
            {
                if (!shared) return;
                root = Build(header);
            }
            root.gameObject.SetActive(shared);
            //Keep the header text clear of the tabs
            float width = Tabs.Length * TabWidth + (Tabs.Length - 1) * Gap;
            if (headerText != null) headerText.rectTransform.offsetMax = new Vector2(shared ? -(CloseRoom + width + 20f) : -120f, 0f);
            if (!shared) return;
            for (int i = 0; i < Tabs.Length; i++)
            {
                var tab = root.Find(Tabs[i].ToString());
                if (tab == null) continue;
                bool on = Tabs[i] == current;
                tab.GetComponent<Image>().color = on ? ColorFor(Tabs[i]) : Unlit;
                var label = tab.GetComponentInChildren<TextMeshProUGUI>();
                if (label != null) label.color = on ? Color.white : new Color(1f, 1f, 1f, 0.7f);
            }
        }

        static RectTransform Build(RectTransform header)
        {
            float width = Tabs.Length * TabWidth + (Tabs.Length - 1) * Gap;
            var root = new GameObject("BridgeTabs", typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(header, false);
            root.anchorMin = root.anchorMax = new Vector2(1f, 0.5f); root.pivot = new Vector2(1f, 0.5f);
            root.anchoredPosition = new Vector2(-CloseRoom, 0f); root.sizeDelta = new Vector2(width, TabHeight);
            for (int i = 0; i < Tabs.Length; i++)
            {
                var s = Tabs[i];
                var tab = new GameObject(s.ToString(), typeof(RectTransform), typeof(Image), typeof(Button));
                var rt = tab.GetComponent<RectTransform>();
                rt.SetParent(root, false);
                rt.anchorMin = rt.anchorMax = new Vector2(0f, 0.5f); rt.pivot = new Vector2(0f, 0.5f);
                rt.anchoredPosition = new Vector2(i * (TabWidth + Gap), 0f); rt.sizeDelta = new Vector2(TabWidth, TabHeight);
                tab.GetComponent<Image>().color = Unlit;
                tab.GetComponent<Button>().onClick.AddListener(() => SwitchTo(s));

                var text = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
                var trt = text.GetComponent<RectTransform>();
                trt.SetParent(rt, false);
                trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = trt.offsetMax = Vector2.zero;
                var tmp = text.GetComponent<TextMeshProUGUI>();
                tmp.text = LabelFor(s);
                tmp.fontSize = 30; tmp.fontStyle = FontStyles.Bold;
                tmp.enableAutoSizing = true; tmp.fontSizeMin = 18f; tmp.fontSizeMax = 30f;
                tmp.alignment = TextAlignmentOptions.Center; tmp.raycastTarget = false;
            }
            return root;
        }

        public static void SwitchTo(CommandTab s)
        {
            var nav = NavigationScreen.Find();
            var wpn = WeaponsScreen.Find();
            var sys = SystemsScreen.Find();
            var inv = InventoryScreen.Find();
            bool already = s == CommandTab.Navigation ? nav == null || nav.IsOpen :
                           s == CommandTab.Weapons ? wpn == null || wpn.IsOpen :
                           s == CommandTab.Inventory ? inv == null || inv.IsOpen :
                           sys == null || sys.OpenViaCommand;
            if (already) return;
            if (s != CommandTab.Navigation && nav != null) nav.Close();
            if (s != CommandTab.Weapons && wpn != null) wpn.Close();
            if (s != CommandTab.Systems && sys != null && sys.IsOpen) sys.Close();
            if (s != CommandTab.Inventory && inv != null && inv.IsOpen) inv.Close();
            if (s == CommandTab.Navigation) nav.Open();
            else if (s == CommandTab.Weapons) wpn.Open();
            else if (s == CommandTab.Inventory) inv.Open();
            else sys.OpenFromCommand();
        }
    }
}
