using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Rambler.Crew.Battle
{
    //The NAVIGATION | WEAPONS tabs in the header of those two screens, shown when one console runs both stations
    //(the bridge console: see StationTerminal). Tapping the other tab closes this screen and opens that one, so the
    //two read as one screen. Built at runtime into the screen's header, left of the close button.
    public static class BridgeTabs
    {
        static readonly Station[] Tabs = { Station.Navigation, Station.Weapons };
        static readonly Color Unlit = new Color(0.16f, 0.24f, 0.32f, 0.92f);
        const float TabWidth = 230f, TabHeight = 68f, Gap = 10f, CloseRoom = 110f;

        //Navigation and Weapons are run from the same console
        public static bool Shared
        {
            get
            {
                var b = ShipBattle.Instance;
                if (b == null) return false;
                var nav = b.Terminal(Station.Navigation);
                var wpn = b.Terminal(Station.Weapons);
                return nav != null && wpn != null && nav.gameObject == wpn.gameObject;
            }
        }

        //Call when a screen opens: shows (building once) or hides the tabs, and lights the current one
        public static void Show(Button closeButton, TextMeshProUGUI headerText, Station current)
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
                tab.GetComponent<Image>().color = on ? StationTerminal.ColorFor(Tabs[i]) : Unlit;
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

        static void SwitchTo(Station s)
        {
            var nav = NavigationScreen.Find();
            var wpn = WeaponsScreen.Find();
            if (s == Station.Navigation)
            {
                if (nav == null || nav.IsOpen) return;
                if (wpn != null) wpn.Close();
                nav.Open();
            }
            else
            {
                if (wpn == null || wpn.IsOpen) return;
                if (nav != null) nav.Close();
                wpn.Open();
            }
        }
    }
}
