using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Rambler.Crew.Battle
{
    //The sides of the Command station's screen (Status is the battle bar: hulls, timers, station chips; ShipBattleHUD)
    public enum CommandTab { Navigation, Weapons, Status }

    //The NAVIGATION | WEAPONS | STATUS tabs in the header of the Command station's screens. Tapping the other tab closes
    //this screen and opens that one, so the two read as one Command screen. Built at runtime into the screen's
    //header, left of the close button.
    public static class BridgeTabs
    {
        static readonly CommandTab[] Tabs = { CommandTab.Navigation, CommandTab.Weapons, CommandTab.Status };
        public static readonly Color StatusColor = new Color(0.85f, 0.62f, 0.2f);
        static readonly Color Unlit = new Color(0.16f, 0.24f, 0.32f, 0.92f);
        const float TabWidth = 230f, TabHeight = 68f, Gap = 10f, CloseRoom = 110f;

        //The ship has a Command station (both screens belong to it)
        public static bool Shared => ShipBattle.Instance != null && ShipBattle.Instance.Terminal(Station.Command) != null;

        public static Color ColorFor(CommandTab t) => t == CommandTab.Navigation ? StationTerminal.NavigationColor : t == CommandTab.Weapons ? StationTerminal.WeaponsColor : StatusColor;

        //Call when a screen opens: shows (building once) or hides the tabs, and lights the current one
        public static void Show(Button closeButton, TextMeshProUGUI headerText, CommandTab current)
        {
            if (closeButton == null) return;
            var header = closeButton.transform.parent as RectTransform;
            if (header == null) return;
            bool shared = Shared;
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
                tmp.text = s.ToString().ToUpperInvariant();
                tmp.fontSize = 30; tmp.fontStyle = FontStyles.Bold;
                tmp.alignment = TextAlignmentOptions.Center; tmp.raycastTarget = false;
            }
            return root;
        }

        static void SwitchTo(CommandTab s)
        {
            var nav = NavigationScreen.Find();
            var wpn = WeaponsScreen.Find();
            var hud = ShipBattleHUD.Instance;
            if (s == CommandTab.Navigation ? nav == null || nav.IsOpen : s == CommandTab.Weapons ? wpn == null || wpn.IsOpen : hud == null || ShipBattleHUD.StatusOpen) return;
            if (s != CommandTab.Navigation && nav != null) nav.Close();
            if (s != CommandTab.Weapons && wpn != null) wpn.Close();
            if (s != CommandTab.Status && hud != null) hud.CloseStatus();
            if (s == CommandTab.Navigation) nav.Open();
            else if (s == CommandTab.Weapons) wpn.Open();
            else hud.OpenStatus();
        }
    }
}
