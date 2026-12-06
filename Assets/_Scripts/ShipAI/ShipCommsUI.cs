using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Rambler.Ship
{
    //The ship AI's comms on the HUD: a button that flashes with an unread count when the AI has something to say
    //(red for critical, amber for warnings, blue for news), and a log window that opens when it's tapped.
    //Sits on the HUD canvas (PlayerCore); builds its own UI at runtime and adds the ShipCommsMonitor that writes the
    //messages. The button only shows in levels with a ship AI or a ship battle, or once a message has arrived.
    public class ShipCommsUI : MonoBehaviour
    {
        [SerializeField] Vector2 buttonPosition = new Vector2(-400f, -116f); //From the top right corner
        [SerializeField] float buttonSize = 104f;
        [SerializeField] Vector2 windowSize = new Vector2(1100f, 760f);

        static readonly Color Panel = new Color(0.05f, 0.07f, 0.1f, 0.96f);
        static readonly Color HeaderColor = new Color(0.1f, 0.14f, 0.19f, 1f);
        static readonly Color Idle = new Color(0.12f, 0.17f, 0.23f, 0.92f);

        RectTransform button;
        Image buttonImage;
        TextMeshProUGUI buttonLabel;
        GameObject badge;
        TextMeshProUGUI badgeText;
        GameObject window;
        TextMeshProUGUI title;
        TextMeshProUGUI body;
        ScrollRect scroll;
        bool dirty = true;

        public bool IsOpen => window != null && window.activeSelf;

        void Awake()
        {
            if (GetComponent<ShipCommsMonitor>() == null) gameObject.AddComponent<ShipCommsMonitor>();
            BuildButton();
            BuildWindow();
        }

        void OnEnable() { ShipComms.Changed += MarkDirty; }
        void OnDisable() { ShipComms.Changed -= MarkDirty; }
        void MarkDirty() => dirty = true;

        void Update()
        {
            bool wanted = ShipAI.Instance != null || Rambler.Crew.Battle.ShipBattle.Instance != null || ShipComms.Messages.Count > 0;
            if (button.gameObject.activeSelf != wanted) button.gameObject.SetActive(wanted);
            if (!wanted && IsOpen) Close();

            if (IsOpen && ShipComms.Unread > 0) ShipComms.MarkAllRead(); //New messages while it's open count as read
            if (dirty) { dirty = false; Refresh(); }

            //Flash while there's something unread
            var level = ShipComms.UnreadLevel;
            if (level.HasValue)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * (level.Value == CommsLevel.Critical ? 9f : 5f));
                var c = ShipComms.ColorFor(level.Value);
                buttonImage.color = Color.Lerp(Idle, new Color(c.r, c.g, c.b, 0.95f), 0.35f + 0.65f * pulse);
            }
            else buttonImage.color = Idle;
        }

        public void Open()
        {
            window.SetActive(true);
            window.transform.SetAsLastSibling();
            ShipComms.MarkAllRead();
            Refresh();
            scroll.verticalNormalizedPosition = 1f; //Newest at the top
        }

        public void Close() { window.SetActive(false); }

        void Toggle() { if (IsOpen) Close(); else Open(); }

        void Refresh()
        {
            int unread = ShipComms.Unread;
            badge.SetActive(unread > 0);
            badgeText.text = unread > 9 ? "9+" : unread.ToString();
            buttonLabel.color = ShipComms.ColorFor(ShipComms.Voice);

            if (!IsOpen) return;
            title.text = "<b>" + ShipComms.SpeakerName + "</b>";
            title.color = ShipComms.ColorFor(ShipComms.Voice);
            var sb = new StringBuilder();
            var list = ShipComms.Messages;
            if (list.Count == 0) sb.Append("<color=#8899AA>No messages.</color>");
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var m = list[i];
                int secs = Mathf.FloorToInt(m.time);
                sb.Append("<color=#7F8C99>").Append((secs / 60).ToString("00")).Append(':').Append((secs % 60).ToString("00")).Append("</color>  ");
                sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(ShipComms.ColorFor(m.level))).Append('>');
                sb.Append(m.level == CommsLevel.Critical ? "<b>" + m.text + "</b>" : m.text).Append("</color>");
                if (i > 0) sb.Append("\n\n");
            }
            body.text = sb.ToString();
        }

        // ---------- Building ----------

        void BuildButton()
        {
            button = NewRect("ShipCommsButton", transform);
            button.anchorMin = button.anchorMax = button.pivot = new Vector2(1f, 1f);
            button.anchoredPosition = buttonPosition;
            button.sizeDelta = new Vector2(buttonSize, buttonSize);
            buttonImage = button.gameObject.AddComponent<Image>();
            buttonImage.color = Idle;
            button.gameObject.AddComponent<Button>().onClick.AddListener(Toggle);

            buttonLabel = NewText("Label", button, "AI", 40, TextAlignmentOptions.Center);
            buttonLabel.fontStyle = FontStyles.Bold;
            Stretch(buttonLabel.rectTransform);

            var b = NewRect("Badge", button);
            b.anchorMin = b.anchorMax = b.pivot = new Vector2(1f, 1f);
            b.anchoredPosition = new Vector2(14f, 14f);
            b.sizeDelta = new Vector2(48f, 48f);
            b.gameObject.AddComponent<Image>().color = new Color(0.85f, 0.15f, 0.12f, 1f);
            badgeText = NewText("Count", b, "0", 28, TextAlignmentOptions.Center);
            badgeText.fontStyle = FontStyles.Bold;
            Stretch(badgeText.rectTransform);
            badge = b.gameObject;
            badge.SetActive(false);
        }

        void BuildWindow()
        {
            var w = NewRect("ShipCommsWindow", transform);
            w.anchorMin = w.anchorMax = w.pivot = new Vector2(0.5f, 0.5f);
            w.sizeDelta = windowSize;
            w.gameObject.AddComponent<Image>().color = Panel;
            window = w.gameObject;

            var header = NewRect("Header", w);
            header.anchorMin = new Vector2(0f, 1f); header.anchorMax = Vector2.one; header.pivot = new Vector2(0.5f, 1f);
            header.sizeDelta = new Vector2(0f, 90f);
            header.gameObject.AddComponent<Image>().color = HeaderColor;
            title = NewText("Title", header, "SHIP AI", 36, TextAlignmentOptions.MidlineLeft);
            Stretch(title.rectTransform);
            title.rectTransform.offsetMin = new Vector2(28f, 0f); title.rectTransform.offsetMax = new Vector2(-120f, 0f);

            var close = NewRect("Close", header);
            close.anchorMin = close.anchorMax = close.pivot = new Vector2(1f, 0.5f);
            close.anchoredPosition = new Vector2(-14f, 0f); close.sizeDelta = new Vector2(86f, 70f);
            close.gameObject.AddComponent<Image>().color = new Color(0.55f, 0.14f, 0.12f, 1f);
            close.gameObject.AddComponent<Button>().onClick.AddListener(Close);
            var x = NewText("X", close, "X", 38, TextAlignmentOptions.Center);
            x.fontStyle = FontStyles.Bold;
            Stretch(x.rectTransform);

            //Scrolling message list, newest first
            var view = NewRect("Scroll", w);
            view.anchorMin = Vector2.zero; view.anchorMax = Vector2.one;
            view.offsetMin = new Vector2(28f, 24f); view.offsetMax = new Vector2(-28f, -110f);
            view.gameObject.AddComponent<RectMask2D>();
            view.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f); //Catches drags for scrolling
            scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;

            var content = NewRect("Content", view);
            content.anchorMin = new Vector2(0f, 1f); content.anchorMax = Vector2.one; content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childControlHeight = true; layout.childControlWidth = true; layout.childForceExpandHeight = false;
            scroll.content = content;
            scroll.viewport = view;

            body = NewText("Messages", content, "", 32, TextAlignmentOptions.TopLeft);
            body.enableWordWrapping = true;
            window.SetActive(false);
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
    }
}
