using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;
using Rambler.Combat;
using Rambler.Control;
using Rambler.Inventories;
using Rambler.Attributes;

namespace Rambler.UI
{
    //Weapon quick-select for touch. A HUD button shows the gun in hand; press it and a ring of everything the active
    //squad member carries opens around the screen centre.
    //  Hold and drag  - the slice the finger points at (measured from where the press started) lights up; let go to equip it.
    //  Quick tap      - the wheel stays open; tap a slice to equip it, or tap the middle / outside to close.
    //  Editor         - hold Tab, point with the mouse, release Tab (or click) to pick.
    //Grenades start the throw aim (Fighter.EquipWeapon does that); medkits are left to the inventory.
    //Old Input Manager + uGUI events only: no Input System package. Builds its own UI at runtime, so it needs no prefab;
    //ShipCommsUI adds it to the HUD canvas.
    public class WeaponWheel : MonoBehaviour
    {
        [Tooltip("The quick-select button, from the bottom-right corner of the HUD.")]
        [SerializeField] Vector2 buttonPosition = new Vector2(-150f, 160f); //Below the squad portraits
        [SerializeField] float buttonSize = 150f;
        [SerializeField] float outerRadius = 330f;
        [SerializeField] float innerRadius = 120f;
        [Tooltip("How far (canvas units) a drag must go before it points at a slice.")]
        [SerializeField] float deadZone = 45f;
        [Tooltip("Time scale while the wheel is open. 1 = the fight carries on at full speed.")]
        [SerializeField, Range(0.05f, 1f)] float slowMotion = 1f;
        [SerializeField] KeyCode editorKey = KeyCode.Tab;

        static readonly Color Panel = new Color(0.04f, 0.05f, 0.07f, 0.85f);
        static readonly Color SliceIdle = new Color(0.12f, 0.16f, 0.21f, 0.92f);
        static readonly Color SliceInHand = new Color(0.2f, 0.3f, 0.38f, 0.95f);
        static readonly Color SliceLit = new Color(0.85f, 0.62f, 0.2f, 1f);
        const float SliceGapDegrees = 3f;
        const int MaxSlices = 8;

        class Entry
        {
            public Weapon weapon;
            public int count;
            public Image slice;
            public Image icon;
            public TextMeshProUGUI label;
        }

        public static WeaponWheel Instance { get; private set; }
        public bool IsOpen => wheel != null && wheel.gameObject.activeSelf;

        RectTransform button, wheel, ring, items;
        Canvas canvas;
        Image buttonIcon;
        TextMeshProUGUI buttonText, centreText;
        Sprite ringSprite, discSprite;
        readonly List<Entry> entries = new List<Entry>();

        PlayerSelector selector;
        GameObject owner;
        int lit = -1;
        bool dragging, stickyOpen, keyOpen;
        Vector2 pressStart;
        float timeScaleBefore = 1f;
        string shownKey;

        void Awake()
        {
            Instance = this;
            canvas = GetComponentInParent<Canvas>();
            ringSprite = MakeRingSprite(256, innerRadius / outerRadius);
            discSprite = MakeRingSprite(128, 0f);
            BuildButton();
            BuildWheel();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (IsOpen) RestoreTime();
        }

        void OnDisable() { if (IsOpen) Close(); }

        void Update()
        {
            GameObject player = ActivePlayer();
            bool usable = player != null && !Blocked();
            if (button.gameObject.activeSelf != usable) button.gameObject.SetActive(usable);
            if (!usable)
            {
                if (IsOpen) Close();
                return;
            }
            if (IsOpen && player != owner) Close(); //Switched squad member mid-pick
            RefreshButton(player);

            //Editor / keyboard: hold the key, point with the mouse from the screen centre
            if (!Application.isMobilePlatform)
            {
                if (Input.GetKeyDown(editorKey) && !IsOpen)
                {
                    keyOpen = true;
                    Open(player);
                }
                if (keyOpen && IsOpen)
                {
                    Vector2 centre = new Vector2(Screen.width, Screen.height) * 0.5f;
                    Light(IndexFromDelta(ScreenToCanvasDelta(centre, Input.mousePosition)));
                    if (Input.GetKeyUp(editorKey) || Input.GetMouseButtonDown(0)) { keyOpen = false; PickAndClose(); }
                }
            }
        }

        // ---------- Button press (touch or mouse) ----------

        void ButtonDown(PointerEventData e)
        {
            if (IsOpen) { Close(); return; } //Tapping the button again closes it
            GameObject player = ActivePlayer();
            if (player == null) return;
            pressStart = e.position;
            dragging = true;
            stickyOpen = false;
            Open(player);
        }

        void ButtonDrag(PointerEventData e)
        {
            if (!dragging || !IsOpen) return;
            Light(IndexFromDelta(ScreenToCanvasDelta(pressStart, e.position)));
        }

        void ButtonUp(PointerEventData e)
        {
            if (!dragging) return;
            dragging = false;
            if (!IsOpen) return;
            int index = IndexFromDelta(ScreenToCanvasDelta(pressStart, e.position));
            if (index >= 0) { Light(index); PickAndClose(); }
            else { stickyOpen = true; Light(-1); } //A tap: leave it open for a second tap on a slice
        }

        //A tap on the open wheel (it has its own full-screen catcher)
        void WheelTap(PointerEventData e)
        {
            if (dragging || !stickyOpen) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(wheel, e.position, e.pressEventCamera, out Vector2 local);
            float r = local.magnitude;
            int index = r >= innerRadius && r <= outerRadius * 1.15f ? IndexFromDelta(local, 0f) : -1;
            if (index >= 0) { Light(index); PickAndClose(); }
            else Close();
        }

        // ---------- Open / pick / close ----------

        void Open(GameObject player)
        {
            owner = player;
            Fill(player);
            if (entries.Count == 0) { owner = null; return; }
            wheel.gameObject.SetActive(true);
            wheel.SetAsLastSibling();
            Light(-1);
            timeScaleBefore = Time.timeScale;
            if (slowMotion < 1f && Time.timeScale > slowMotion) Time.timeScale = slowMotion;
        }

        void PickAndClose()
        {
            Weapon chosen = lit >= 0 && lit < entries.Count ? entries[lit].weapon : null;
            GameObject who = owner;
            Close();
            if (chosen == null || who == null) return;
            var fighter = who.GetComponent<Fighter>();
            if (fighter == null || fighter.weaponConfig == chosen) return;
            fighter.EquipWeapon(chosen); //Grenades start the throw aim; guns are drawn
        }

        public void Close()
        {
            if (wheel != null) wheel.gameObject.SetActive(false);
            dragging = stickyOpen = keyOpen = false;
            lit = -1;
            owner = null;
            RestoreTime();
        }

        void RestoreTime()
        {
            if (slowMotion < 1f && Mathf.Approximately(Time.timeScale, slowMotion)) Time.timeScale = timeScaleBefore;
        }

        //Guns, blades and grenades the player carries, one slice each (stacks counted), in inventory order
        void Fill(GameObject player)
        {
            for (int c = items.childCount - 1; c >= 0; c--) Destroy(items.GetChild(c).gameObject);
            entries.Clear();

            var inv = player.GetComponent<Inventory>();
            var fighter = player.GetComponent<Fighter>();
            Weapon inHand = fighter != null ? fighter.weaponConfig : null;
            if (inv == null) return;

            var seen = new Dictionary<Weapon, Entry>();
            for (int i = 0; i < inv.GetSize() && entries.Count < MaxSlices; i++)
            {
                Weapon w = inv.GetItemInSlot(i);
                if (w == null || w.isMedKit) continue;
                int n = inv.GetNumberInSlot(i);
                if (n <= 0) continue;
                if (seen.TryGetValue(w, out Entry same)) { same.count += n; continue; }
                var en = new Entry { weapon = w, count = n };
                seen[w] = en;
                entries.Add(en);
            }

            int count = entries.Count;
            if (count == 0) { centreText.text = ""; return; }
            float seg = 360f / count;
            for (int i = 0; i < count; i++)
            {
                var en = entries[i];
                var s = NewRect("Slice " + i, items);
                Stretch(s);
                en.slice = s.gameObject.AddComponent<Image>();
                en.slice.sprite = ringSprite;
                en.slice.type = Image.Type.Filled;
                en.slice.fillMethod = Image.FillMethod.Radial360;
                en.slice.fillOrigin = (int)Image.Origin360.Top;
                en.slice.fillClockwise = true;
                en.slice.fillAmount = (seg - SliceGapDegrees) / 360f;
                en.slice.raycastTarget = false;
                en.slice.color = en.weapon == inHand ? SliceInHand : SliceIdle;
                s.localRotation = Quaternion.Euler(0f, 0f, -(i * seg + SliceGapDegrees * 0.5f));

                //Icon and label sit upright at the middle of the slice (children of the ring, not the rotated slice)
                float mid = (i + 0.5f) * seg * Mathf.Deg2Rad;
                Vector2 dir = new Vector2(Mathf.Sin(mid), Mathf.Cos(mid));
                float r = (innerRadius + outerRadius) * 0.5f;

                var ic = NewRect("Icon " + i, items);
                //Icon over the name, both centred on the slice's middle
                ic.sizeDelta = new Vector2(100f, 72f);
                ic.anchoredPosition = dir * r + new Vector2(0f, 24f);
                en.icon = ic.gameObject.AddComponent<Image>();
                en.icon.sprite = en.weapon.GetIcon();
                en.icon.preserveAspect = true;
                en.icon.raycastTarget = false;
                en.icon.enabled = en.icon.sprite != null;

                string name = Name(en.weapon);
                if (en.count > 1 || en.weapon.isGrenade) name += "  x" + en.count;
                en.label = NewText("Label " + i, items, name, 24f, TextAlignmentOptions.Center);
                en.label.enableAutoSizing = true;
                en.label.fontSizeMin = 14f;
                en.label.fontSizeMax = 24f;
                en.label.enableWordWrapping = true;
                var lr = en.label.rectTransform;
                float width = Mathf.Min(170f, 2f * r * Mathf.Sin(Mathf.Min(seg, 180f) * 0.5f * Mathf.Deg2Rad) - 20f);
                lr.sizeDelta = new Vector2(Mathf.Max(width, 110f), 56f);
                lr.anchoredPosition = dir * r + new Vector2(0f, -38f);
                if (en.icon.sprite == null) { lr.anchoredPosition = dir * r; en.label.fontSizeMax = 28f; }
            }
            centreText.text = inHand != null ? Name(inHand) : "";
        }

        void Light(int index)
        {
            if (index >= entries.Count) index = -1;
            lit = index;
            Weapon inHand = owner != null && owner.TryGetComponent(out Fighter f) ? f.weaponConfig : null;
            for (int i = 0; i < entries.Count; i++)
            {
                var en = entries[i];
                en.slice.color = i == index ? SliceLit : en.weapon == inHand ? SliceInHand : SliceIdle;
                en.label.color = i == index ? Color.black : Color.white;
            }
            centreText.text = index >= 0 ? Name(entries[index].weapon) : inHand != null ? Name(inHand) : "";
        }

        //Slice under a direction, clockwise from straight up; -1 inside the dead zone
        int IndexFromDelta(Vector2 delta) => IndexFromDelta(delta, deadZone);

        int IndexFromDelta(Vector2 delta, float minLength)
        {
            if (entries.Count == 0 || delta.magnitude < Mathf.Max(minLength, 0.001f)) return -1;
            float angle = Mathf.Atan2(delta.x, delta.y) * Mathf.Rad2Deg;
            if (angle < 0f) angle += 360f;
            return Mathf.Clamp(Mathf.FloorToInt(angle / (360f / entries.Count)), 0, entries.Count - 1);
        }

        //A screen-pixel drag in canvas units, so the dead zone means the same on every phone
        Vector2 ScreenToCanvasDelta(Vector2 from, Vector2 to)
        {
            float scale = canvas != null ? canvas.rootCanvas.scaleFactor : 1f;
            return (to - from) / Mathf.Max(scale, 0.0001f);
        }

        // ---------- State ----------

        GameObject ActivePlayer()
        {
            if (selector == null) selector = FindObjectOfType<PlayerSelector>();
            GameObject p = selector != null ? selector.activePlayer : null;
            if (p == null || !p.activeInHierarchy) return null;
            var health = p.GetComponent<Health>();
            if (health != null && health.IsDead()) return null;
            return p.GetComponent<Inventory>() != null && p.GetComponent<Fighter>() != null ? p : null;
        }

        //Full-screen Command screens and the grenade aim own the screen; the wheel steps aside
        static bool Blocked() =>
            GrenadeAim.IsAiming ||
            (Rambler.Crew.Battle.NavigationScreen.Instance != null && Rambler.Crew.Battle.NavigationScreen.Instance.IsOpen) ||
            (Rambler.Crew.Battle.WeaponsScreen.Instance != null && Rambler.Crew.Battle.WeaponsScreen.Instance.IsOpen) ||
            (Rambler.Crew.Battle.SystemsScreen.Instance != null && Rambler.Crew.Battle.SystemsScreen.Instance.IsOpen) ||
            (Rambler.Crew.Battle.InventoryScreen.Instance != null && Rambler.Crew.Battle.InventoryScreen.Instance.IsOpen);

        void RefreshButton(GameObject player)
        {
            var fighter = player.GetComponent<Fighter>();
            Weapon w = fighter != null ? fighter.weaponConfig : null;
            string key = player.GetInstanceID() + "/" + (w != null ? w.GetInstanceID() : 0);
            if (key == shownKey) return;
            shownKey = key;
            Sprite icon = w != null ? w.GetIcon() : null;
            buttonIcon.sprite = icon;
            buttonIcon.enabled = icon != null;
            buttonText.text = icon == null ? (w != null ? Name(w) : "ARMS") : "";
        }

        static string Name(Weapon w)
        {
            string n = w.GetDisplayName();
            if (string.IsNullOrEmpty(n)) n = w.weaponTitle;
            if (string.IsNullOrEmpty(n)) n = w.name;
            return n.ToUpperInvariant();
        }

        // ---------- Building ----------

        void BuildButton()
        {
            button = NewRect("WeaponWheelButton", transform);
            button.anchorMin = button.anchorMax = button.pivot = new Vector2(1f, 0f);
            button.anchoredPosition = buttonPosition;
            button.sizeDelta = new Vector2(buttonSize, buttonSize);
            var press = button.gameObject.AddComponent<ButtonPress>();
            press.down = ButtonDown; press.drag = ButtonDrag; press.up = ButtonUp;
            var bg = button.gameObject.AddComponent<Image>();
            bg.sprite = discSprite;
            bg.color = SliceIdle;

            var rim = NewRect("Rim", button);
            Stretch(rim);
            var rimImage = rim.gameObject.AddComponent<Image>();
            rimImage.sprite = MakeRingSprite(128, 0.9f);
            rimImage.color = SliceLit;
            rimImage.raycastTarget = false;

            var ic = NewRect("Icon", button);
            Stretch(ic);
            ic.offsetMin = new Vector2(22f, 22f); ic.offsetMax = new Vector2(-22f, -22f);
            buttonIcon = ic.gameObject.AddComponent<Image>();
            buttonIcon.preserveAspect = true;
            buttonIcon.raycastTarget = false;

            buttonText = NewText("Label", button, "", 24f, TextAlignmentOptions.Center);
            buttonText.fontStyle = FontStyles.Bold;
            Stretch(buttonText.rectTransform);
            buttonText.rectTransform.offsetMin = new Vector2(10f, 0f);
            buttonText.rectTransform.offsetMax = new Vector2(-10f, 0f);
            button.gameObject.SetActive(false);
        }

        void BuildWheel()
        {
            wheel = NewRect("WeaponWheel", transform);
            Stretch(wheel);
            //Full-screen catcher: dims the game, keeps taps off the world, and takes the second tap of a tap-tap pick
            var dim = wheel.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.35f);
            var catcher = wheel.gameObject.AddComponent<WheelCatcher>();
            catcher.onTap = WheelTap;

            ring = NewRect("Ring", wheel);
            ring.anchorMin = ring.anchorMax = ring.pivot = new Vector2(0.5f, 0.5f);
            ring.anchoredPosition = Vector2.zero;
            ring.sizeDelta = new Vector2(outerRadius * 2f, outerRadius * 2f);

            var back = NewRect("Back", ring);
            Stretch(back);
            back.offsetMin = back.offsetMax = Vector2.zero;
            var backImage = back.gameObject.AddComponent<Image>();
            backImage.sprite = MakeRingSprite(256, (innerRadius - 10f) / (outerRadius + 10f));
            backImage.color = Panel;
            backImage.raycastTarget = false;
            back.offsetMin = new Vector2(-10f, -10f); back.offsetMax = new Vector2(10f, 10f);

            items = NewRect("Items", ring);
            Stretch(items);

            centreText = NewText("Centre", ring, "", 30f, TextAlignmentOptions.Center);
            centreText.fontStyle = FontStyles.Bold;
            centreText.color = SliceLit;
            centreText.rectTransform.sizeDelta = new Vector2(innerRadius * 1.8f, 90f);
            centreText.enableWordWrapping = true;

            wheel.gameObject.SetActive(false);
        }

        //A soft-edged ring (or a disc when hole is 0) to cut slices from with radial fill
        static Sprite MakeRingSprite(int size, float hole)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            float half = size * 0.5f, edge = 1.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = new Vector2(x + 0.5f - half, y + 0.5f - half).magnitude;
                    float outer = Mathf.Clamp01((half - d) / edge);
                    float inner = hole > 0f ? Mathf.Clamp01((d - hole * half) / edge) : 1f;
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(255f * outer * inner));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        static RectTransform NewRect(string name, Transform parent)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            return rt;
        }

        static TextMeshProUGUI NewText(string name, Transform parent, string text, float size, TextAlignmentOptions align)
        {
            var t = NewRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            t.text = text; t.fontSize = size; t.alignment = align; t.color = Color.white; t.raycastTarget = false;
            return t;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        //Press, drag and release on the quick-select button (it keeps the finger while the wheel is open over it)
        class ButtonPress : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
        {
            public System.Action<PointerEventData> down, drag, up;
            public void OnPointerDown(PointerEventData e) => down?.Invoke(e);
            public void OnDrag(PointerEventData e) => drag?.Invoke(e);
            public void OnPointerUp(PointerEventData e) => up?.Invoke(e);
        }

        //Taps on the open wheel's full-screen backdrop
        class WheelCatcher : MonoBehaviour, IPointerClickHandler
        {
            public System.Action<PointerEventData> onTap;
            public void OnPointerClick(PointerEventData e) => onTap?.Invoke(e);
        }
    }
}
