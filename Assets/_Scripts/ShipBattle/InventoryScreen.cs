using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Rambler.Combat;
using Rambler.Control;
using Rambler.Inventories;
using Rambler.Attributes;

namespace Rambler.Crew.Battle
{
    //The Command station's INVENTORY tab: the squad's kit. Pick a squad member on the left to see what they carry; for each
    //item EQUIP (switch to it; a medkit is used), GIVE (hand it to another squad member - only to someone within reach,
    //one at a time for stacks such as grenades) or DROP (left on the ground as a pickup where they stand).
    //Built at runtime next to the Weapons screen and styled after it, so no prefab or builder change is needed.
    public class InventoryScreen : MonoBehaviour
    {
        public static InventoryScreen Instance { get; private set; }

        //The one in this HUD, made on first use beside the Weapons screen
        public static InventoryScreen Find()
        {
            if (Instance != null) return Instance;
            var existing = FindObjectOfType<InventoryScreen>(true);
            if (existing != null) return existing;
            var weapons = WeaponsScreen.Find();
            if (weapons == null) return null;
            var go = new GameObject("InventoryScreen", typeof(RectTransform));
            go.transform.SetParent(weapons.transform.parent, false);
            var screen = go.AddComponent<InventoryScreen>();
            screen.Build(weapons.transform as RectTransform);
            return screen;
        }

        [Tooltip("How close (metres) two squad members must be to hand something over.")]
        [SerializeField] float handOverRange = 3f;
        [SerializeField] float refreshEvery = 0.4f;

        static readonly Color Lit = new Color(0.85f, 0.62f, 0.2f, 1f), Unlit = new Color(0.16f, 0.24f, 0.32f, 0.92f);
        static readonly Color Panel = new Color(0.04f, 0.05f, 0.07f, 0.85f), Off = new Color(0.12f, 0.13f, 0.15f, 0.9f);
        public static readonly Color TabColor = new Color(0.85f, 0.62f, 0.2f);

        GameObject window;
        Button closeButton;
        TextMeshProUGUI headerText, hintText, kitTitle;
        RectTransform squadList, kitList, givePanel, giveList;
        TextMeshProUGUI giveTitle;
        Sprite sprite;
        TMP_FontAsset font;

        PlayerSelector selector;
        GameObject selected;
        Weapon giving;
        int givingSlot = -1;
        float nextRefresh;

        public bool IsOpen => window != null && window.activeSelf;

        void Awake() => Instance = this;
        void OnDestroy() { if (Instance == this) Instance = null; }

        public void Open()
        {
            if (window == null) return;
            //On a ship, the same rule as the other Command tabs: at the console (or on the remote link)
            var battle = ShipBattle.Instance;
            if (battle != null && !battle.CanCommand) return;
            if (selector == null) selector = FindObjectOfType<PlayerSelector>();
            window.SetActive(true);
            if (selected == null || !Members().Contains(selected)) selected = selector != null ? selector.activePlayer : null;
            CloseGive();
            Hint("Pick a squad member to see their kit.");
            Refresh();
            BridgeTabs.Show(closeButton, headerText, CommandTab.Inventory);
        }

        public void Close()
        {
            if (window != null) window.SetActive(false);
            CloseGive();
        }

        void Update()
        {
            if (!IsOpen || Time.unscaledTime < nextRefresh) return;
            Refresh(false); //Distances (who's in reach) and counts change as people move and fight
        }

        // ---------- the squad ----------

        List<GameObject> Members()
        {
            var list = new List<GameObject>();
            if (selector == null) selector = FindObjectOfType<PlayerSelector>();
            if (selector == null) return list;
            foreach (var m in selector.players) if (m != null && m.activeInHierarchy && m.GetComponent<Inventory>() != null) list.Add(m);
            return list;
        }

        static bool Dead(GameObject m) { var h = m.GetComponent<Health>(); return h != null && h.IsDead(); }
        static float Distance(GameObject a, GameObject b) { Vector3 d = a.transform.position - b.transform.position; d.y = 0f; return d.magnitude; }

        // ---------- actions ----------

        void Equip(GameObject m, Weapon w)
        {
            var f = m.GetComponent<Fighter>();
            if (f == null || Dead(m)) return;
            f.EquipWeapon(w);
            Hint(w.isMedKit ? m.name + " used a " + w.GetDisplayName() + "." : m.name + " switched to the " + w.GetDisplayName() + ".");
            Refresh();
        }

        void Drop(GameObject m, Weapon w, int slot)
        {
            var inv = m.GetComponent<Inventory>();
            int n = inv.GetNumberInSlot(slot);
            if (n <= 0 || inv.GetItemInSlot(slot) != w) return;
            inv.RemoveFromSlot(slot, n);
            var dropper = m.GetComponent<ItemDropper>();
            if (dropper != null) dropper.DropItem(w, n);
            //Dropped what was in hand, and none left: go empty-handed
            var f = m.GetComponent<Fighter>();
            if (f != null && f.weaponConfig == w && !inv.HasItem(w)) f.EquipUnarmed();
            Hint(m.name + " dropped " + Count(w, n) + ".");
            Refresh();
        }

        void StartGive(Weapon w, int slot)
        {
            giving = w; givingSlot = slot;
            givePanel.gameObject.SetActive(true);
            Refresh();
        }

        void CloseGive()
        {
            giving = null; givingSlot = -1;
            if (givePanel != null) givePanel.gameObject.SetActive(false);
        }

        void Give(GameObject from, GameObject to, Weapon w, int slot)
        {
            var src = from.GetComponent<Inventory>();
            var dst = to.GetComponent<Inventory>();
            if (src == null || dst == null || src.GetItemInSlot(slot) != w || src.GetNumberInSlot(slot) <= 0) { CloseGive(); Refresh(); return; }
            //Out of reach: they'd have to walk over first
            float d = Distance(from, to);
            if (d > handOverRange) { Hint(to.name + " is " + d.ToString("0") + " m away: get them within " + handOverRange.ToString("0") + " m to hand it over."); return; }
            if (Dead(from) || Dead(to)) { Hint("Nothing can be handed to or from someone who's down."); return; }
            //Stacks go one at a time (a grenade each); anything else goes whole
            int n = w.IsStackable() ? 1 : src.GetNumberInSlot(slot);
            if (!dst.AddToFirstEmptySlot(w, n)) { Hint(to.name + " has no room for it."); return; }
            src.RemoveFromSlot(slot, n);
            //Handed over the gun in hand: the giver goes empty-handed
            var f = from.GetComponent<Fighter>();
            if (f != null && f.weaponConfig == w && !src.HasItem(w)) f.EquipUnarmed();
            Hint(from.name + " gave " + Count(w, n) + " to " + to.name + ".");
            if (!src.HasItem(w)) CloseGive();
            Refresh();
        }

        static string Count(Weapon w, int n) => n > 1 ? n + " x " + w.GetDisplayName() : "the " + w.GetDisplayName();

        void Hint(string text) { if (hintText != null) hintText.text = text; }

        // ---------- drawing the lists ----------

        //What the lists show, in short: they're only rebuilt when this changes (rebuilding under a finger loses the tap)
        string shownState;
        string State(List<GameObject> members)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(selected != null ? selected.GetInstanceID() : 0).Append('|').Append(giving != null ? giving.name : "").Append('|');
            foreach (var m in members)
            {
                var f = m.GetComponent<Fighter>(); var inv = m.GetComponent<Inventory>();
                sb.Append(m.GetInstanceID()).Append(Dead(m) ? "d" : "").Append(f != null && f.weaponConfig != null ? f.weaponConfig.name : "-").Append(':');
                for (int i = 0; i < inv.GetSize(); i++) { var w = inv.GetItemInSlot(i); if (w != null) sb.Append(w.name).Append(inv.GetNumberInSlot(i)).Append(','); }
                if (giving != null && selected != null && m != selected) sb.Append('@').Append(Mathf.RoundToInt(Distance(selected, m)));
                sb.Append(';');
            }
            return sb.ToString();
        }

        void Refresh() => Refresh(true);

        void Refresh(bool force)
        {
            nextRefresh = Time.unscaledTime + refreshEvery;
            var members = Members();
            if (selected != null && !members.Contains(selected)) { selected = null; CloseGive(); }
            if (selected == null && members.Count > 0) selected = members[0];
            string state = State(members);
            if (!force && state == shownState) return;
            shownState = state;
            if (headerText != null) headerText.text = "COMMAND · INVENTORY" + NavigationScreen.RemoteTag(ShipBattle.Instance);

            //Squad column
            Clear(squadList);
            foreach (var m in members)
            {
                var f = m.GetComponent<Fighter>();
                var inv = m.GetComponent<Inventory>();
                string held = f != null && f.weaponConfig != null ? f.weaponConfig.GetDisplayName() : "empty-handed";
                int items = 0; for (int i = 0; i < inv.GetSize(); i++) if (inv.GetItemInSlot(i) != null) items++;
                string line = "<b>" + m.name + "</b>" + (selector != null && m == selector.activePlayer ? "  <color=#FFD27F>(you)</color>" : "") +
                              "\n<size=80%>" + (Dead(m) ? "<color=#FF6B5A>DOWN</color>" : held) + "  ·  " + items + " item" + (items == 1 ? "" : "s") + "</size>";
                var who = m;
                Row(squadList, line, 104f, m == selected ? Lit : Unlit, () => { selected = who; CloseGive(); Hint(""); Refresh(); });
            }

            //Kit of the one picked
            Clear(kitList);
            if (selected == null) { kitTitle.text = "No squad members"; return; }
            var sinv = selected.GetComponent<Inventory>();
            var sf = selected.GetComponent<Fighter>();
            bool down = Dead(selected);
            kitTitle.text = selected.name.ToUpperInvariant() + (down ? "  <color=#FF6B5A>DOWN</color>" : "") + "  -  KIT";
            int shown = 0;
            for (int i = 0; i < sinv.GetSize(); i++)
            {
                var w = sinv.GetItemInSlot(i);
                if (w == null) continue;
                shown++;
                int n = sinv.GetNumberInSlot(i);
                bool inHand = sf != null && sf.weaponConfig == w;
                var row = Row(kitList, "<b>" + w.GetDisplayName() + "</b>" + (n > 1 ? "  x" + n : "") + (inHand ? "  <color=#FFD27F>IN HAND</color>" : ""), 96f, Panel, null);
                var icon = MakeImage(row, "Icon", w.GetIcon(), Color.white);
                Place(icon, new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(76f, 76f));
                icon.preserveAspect = true;
                var label = row.GetComponentInChildren<TextMeshProUGUI>();
                label.rectTransform.offsetMin = new Vector2(104f, 0f);
                label.rectTransform.offsetMax = new Vector2(-560f, 0f);

                var item = w; int slot = i; var who = selected;
                bool canEquip = !down && !inHand && !w.isGrenade;
                string equipLabel = w.isMedKit ? "USE" : w.isGrenade ? "THROW: HUD" : inHand ? "IN HAND" : "EQUIP";
                SmallButton(row, equipLabel, -380f, canEquip, () => Equip(who, item));
                SmallButton(row, w.IsStackable() && n > 1 ? "GIVE 1" : "GIVE", -200f, !down && members.Count > 1, () => StartGive(item, slot));
                SmallButton(row, "DROP", -20f, !down, () => Drop(who, item, slot));
            }
            if (shown == 0) Row(kitList, "<color=#9AA4B0>Carrying nothing.</color>", 80f, Panel, null);

            //Who it could go to
            if (giving != null)
            {
                giveTitle.text = "Give " + (giving.IsStackable() ? "a " : "the ") + giving.GetDisplayName() + " to:";
                Clear(giveList);
                foreach (var m in members)
                {
                    if (m == selected) continue;
                    float d = Distance(selected, m);
                    bool near = d <= handOverRange && !Dead(m);
                    string line = "<b>" + m.name + "</b>  <size=80%>" + (Dead(m) ? "down" : near ? d.ToString("0.0") + " m - in reach" : d.ToString("0") + " m - too far") + "</size>";
                    var to = m; var from = selected; var item = giving; int slot = givingSlot;
                    var row = Row(giveList, line, 84f, near ? Lit : Off, () => Give(from, to, item, slot));
                    row.GetComponent<Button>().interactable = near;
                }
            }
        }

        // ---------- building ----------

        void Build(RectTransform weaponsScreen)
        {
            var rt = (RectTransform)transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
            //Own canvas, sorted like the Weapons screen's
            var wc = weaponsScreen.GetComponent<Canvas>();
            var canvas = gameObject.AddComponent<Canvas>();
            if (wc != null) { canvas.overrideSorting = wc.overrideSorting; canvas.sortingOrder = wc.sortingOrder; }
            gameObject.AddComponent<GraphicRaycaster>();

            var wWindow = weaponsScreen.Find("Window");
            var wImage = wWindow != null ? wWindow.GetComponent<Image>() : null;
            sprite = wImage != null ? wImage.sprite : null;
            var wHeader = wWindow != null ? wWindow.Find("Header") : null;
            var wText = wHeader != null ? wHeader.GetComponentInChildren<TextMeshProUGUI>(true) : null;
            font = wText != null ? wText.font : null;

            window = new GameObject("Window", typeof(RectTransform), typeof(Image));
            var win = (RectTransform)window.transform;
            win.SetParent(rt, false);
            win.anchorMin = Vector2.zero; win.anchorMax = Vector2.one; win.offsetMin = win.offsetMax = Vector2.zero;
            var bg = window.GetComponent<Image>(); bg.sprite = sprite; bg.type = Image.Type.Sliced; bg.color = wImage != null ? wImage.color : new Color(0.03f, 0.03f, 0.04f);

            //The Weapons header, copied (status text and close button); the tabs are built into it by BridgeTabs
            if (wHeader != null)
            {
                var header = Instantiate(wHeader.gameObject, win);
                header.name = "Header";
                var oldTabs = header.transform.Find("BridgeTabs");
                if (oldTabs != null) Destroy(oldTabs.gameObject);
                header.GetComponent<Image>().color = new Color(0.32f, 0.22f, 0.06f, 0.85f);
                headerText = header.GetComponentInChildren<TextMeshProUGUI>(true);
                var close = header.transform.Find("Close");
                closeButton = close != null ? close.GetComponent<Button>() : null;
                if (closeButton != null) { closeButton.onClick = new Button.ButtonClickedEvent(); closeButton.onClick.AddListener(Close); }
            }

            //Squad column (left), kit (right), hint (bottom)
            squadList = Column(win, "Squad", new Vector2(24f, 110f), new Vector2(0f, 0f), 480f, "SQUAD", out _);
            kitList = Column(win, "Kit", new Vector2(528f, 110f), new Vector2(-24f, 0f), -1f, "", out kitTitle);

            var hint = new GameObject("Hint", typeof(RectTransform), typeof(TextMeshProUGUI));
            var hrt = (RectTransform)hint.transform; hrt.SetParent(win, false);
            hrt.anchorMin = new Vector2(0f, 0f); hrt.anchorMax = new Vector2(1f, 0f); hrt.pivot = new Vector2(0.5f, 0f);
            hrt.offsetMin = new Vector2(30f, 20f); hrt.offsetMax = new Vector2(-30f, 90f);
            hintText = Text(hint, 28f, TextAlignmentOptions.Left);
            hintText.color = new Color(1f, 0.85f, 0.55f);

            //Give: a panel over the kit listing who it can go to
            givePanel = new GameObject("GivePanel", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            givePanel.SetParent(win, false);
            givePanel.anchorMin = givePanel.anchorMax = new Vector2(1f, 0.5f); givePanel.pivot = new Vector2(1f, 0.5f);
            givePanel.anchoredPosition = new Vector2(-40f, 0f); givePanel.sizeDelta = new Vector2(620f, 640f);
            var gbg = givePanel.GetComponent<Image>(); gbg.sprite = sprite; gbg.type = Image.Type.Sliced; gbg.color = new Color(0.06f, 0.07f, 0.1f, 0.98f);
            var gt = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI));
            var gtr = (RectTransform)gt.transform; gtr.SetParent(givePanel, false);
            gtr.anchorMin = new Vector2(0f, 1f); gtr.anchorMax = new Vector2(1f, 1f); gtr.pivot = new Vector2(0.5f, 1f);
            gtr.offsetMin = new Vector2(24f, -80f); gtr.offsetMax = new Vector2(-24f, -14f);
            giveTitle = Text(gt, 30f, TextAlignmentOptions.Left);
            giveList = new GameObject("List", typeof(RectTransform), typeof(VerticalLayoutGroup)).GetComponent<RectTransform>();
            giveList.SetParent(givePanel, false);
            giveList.anchorMin = Vector2.zero; giveList.anchorMax = Vector2.one; giveList.offsetMin = new Vector2(24f, 110f); giveList.offsetMax = new Vector2(-24f, -96f);
            Layout(giveList);
            var cancel = Row(givePanel, "CANCEL", 76f, Unlit, CloseGive);
            cancel.anchorMin = new Vector2(0f, 0f); cancel.anchorMax = new Vector2(1f, 0f); cancel.pivot = new Vector2(0.5f, 0f);
            cancel.offsetMin = new Vector2(24f, 20f); cancel.offsetMax = new Vector2(-24f, 96f);
            cancel.GetComponentInChildren<TextMeshProUGUI>().alignment = TextAlignmentOptions.Center;
            Destroy(cancel.GetComponent<LayoutElement>());
            givePanel.gameObject.SetActive(false);

            window.SetActive(false);
        }

        RectTransform Column(RectTransform parent, string name, Vector2 min, Vector2 maxOffset, float width, string title, out TextMeshProUGUI titleText)
        {
            var col = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            col.SetParent(parent, false);
            col.anchorMin = new Vector2(0f, 0f);
            col.anchorMax = width > 0f ? new Vector2(0f, 1f) : new Vector2(1f, 1f);
            col.offsetMin = min;
            col.offsetMax = width > 0f ? new Vector2(min.x + width, -110f) : new Vector2(maxOffset.x, -110f);
            var t = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI));
            var trt = (RectTransform)t.transform; trt.SetParent(col, false);
            trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(1f, 1f); trt.pivot = new Vector2(0.5f, 1f);
            trt.offsetMin = new Vector2(4f, -52f); trt.offsetMax = Vector2.zero;
            titleText = Text(t, 30f, TextAlignmentOptions.Left);
            titleText.text = title;
            var list = new GameObject("List", typeof(RectTransform), typeof(VerticalLayoutGroup)).GetComponent<RectTransform>();
            list.SetParent(col, false);
            list.anchorMin = Vector2.zero; list.anchorMax = Vector2.one; list.offsetMin = Vector2.zero; list.offsetMax = new Vector2(0f, -60f);
            Layout(list);
            return list;
        }

        static void Layout(RectTransform list)
        {
            var v = list.GetComponent<VerticalLayoutGroup>();
            v.spacing = 10f; v.childControlWidth = true; v.childControlHeight = true; v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            v.childAlignment = TextAnchor.UpperLeft;
        }

        //A row: background, a text label, optional tap
        RectTransform Row(RectTransform parent, string text, float height, Color color, UnityEngine.Events.UnityAction onTap)
        {
            var go = new GameObject("Row", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            var rt = (RectTransform)go.transform; rt.SetParent(parent, false);
            go.GetComponent<LayoutElement>().preferredHeight = height;
            var img = go.GetComponent<Image>(); img.sprite = sprite; img.type = Image.Type.Sliced; img.color = color;
            if (onTap != null) { var b = go.AddComponent<Button>(); b.onClick.AddListener(onTap); }
            var t = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            var trt = (RectTransform)t.transform; trt.SetParent(rt, false);
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = new Vector2(20f, 0f); trt.offsetMax = new Vector2(-20f, 0f);
            var tmp = Text(t, 28f, TextAlignmentOptions.MidlineLeft);
            tmp.text = text;
            return rt;
        }

        void SmallButton(RectTransform row, string label, float right, bool enabled, UnityEngine.Events.UnityAction onTap)
        {
            var go = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button));
            var rt = (RectTransform)go.transform; rt.SetParent(row, false);
            Place(rt, new Vector2(1f, 0.5f), new Vector2(right, 0f), new Vector2(160f, 66f), new Vector2(1f, 0.5f));
            var img = go.GetComponent<Image>(); img.sprite = sprite; img.type = Image.Type.Sliced; img.color = enabled ? Lit : Off;
            var b = go.GetComponent<Button>(); b.interactable = enabled; b.onClick.AddListener(onTap);
            var t = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var trt = (RectTransform)t.transform; trt.SetParent(rt, false);
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = trt.offsetMax = Vector2.zero;
            var tmp = Text(t, 24f, TextAlignmentOptions.Center);
            tmp.text = label; tmp.fontStyle = FontStyles.Bold;
            tmp.enableAutoSizing = true; tmp.fontSizeMin = 14f; tmp.fontSizeMax = 24f;
            if (!enabled) tmp.color = new Color(1f, 1f, 1f, 0.45f);
        }

        Image MakeImage(RectTransform parent, string name, Sprite s, Color c)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>(); img.sprite = s; img.color = c; img.raycastTarget = false;
            return img;
        }

        static void Place(Component c, Vector2 anchor, Vector2 pos, Vector2 size, Vector2? pivot = null)
        {
            var rt = (RectTransform)c.transform;
            rt.anchorMin = rt.anchorMax = anchor; rt.pivot = pivot ?? anchor;
            rt.anchoredPosition = pos; rt.sizeDelta = size;
        }

        TextMeshProUGUI Text(GameObject go, float size, TextAlignmentOptions align)
        {
            var t = go.GetComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.fontSize = size; t.alignment = align; t.color = Color.white; t.richText = true; t.raycastTarget = false;
            t.enableWordWrapping = true;
            return t;
        }

        static void Clear(RectTransform list)
        {
            if (list == null) return;
            for (int i = list.childCount - 1; i >= 0; i--) Destroy(list.GetChild(i).gameObject);
        }
    }
}
