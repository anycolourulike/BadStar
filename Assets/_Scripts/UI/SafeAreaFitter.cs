using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Rambler.UI
{
    //Keeps a screen space canvas's UI clear of notches, punch-hole cameras and rounded corners (Screen.safeArea).
    //Nothing is reparented (other scripts find HUD children by path); instead each edge-anchored element is nudged in
    //by the inset on its side:
    //  - anchored to an edge (e.g. top left): moved in by that edge's inset
    //  - stretched along an axis: its offsets shrink by both insets
    //  - centred: left alone
    //  - stretched over the whole screen: a backdrop with its own graphic keeps covering the full screen and its
    //    children are fitted instead; an empty full-screen container is looked through to its children
    //Only the change in inset is applied, so code that moves elements at runtime keeps working.
    [RequireComponent(typeof(Canvas))]
    public class SafeAreaFitter : MonoBehaviour
    {
        [Tooltip("Editor only: pretend insets in screen pixels (left, right, top, bottom) to preview a notched phone in the Game view.")]
        [SerializeField] Vector4 editorInsets = Vector4.zero;

        Canvas canvas;
        Rect lastSafe;
        Vector2Int lastScreen;
        float lastScale;
        bool warned;
        //What each fitted element has been moved by so far (left, right, top, bottom in canvas units)
        readonly Dictionary<RectTransform, Vector4> applied = new Dictionary<RectTransform, Vector4>();

        void Awake() => canvas = GetComponent<Canvas>();

        void LateUpdate()
        {
            var safe = SafeArea();
            var screen = new Vector2Int(Screen.width, Screen.height);
            float scale = canvas.scaleFactor;
            if (safe == lastSafe && screen == lastScreen && Mathf.Approximately(scale, lastScale)) return;
            lastSafe = safe; lastScreen = screen; lastScale = scale;
            if (scale <= 0f) return;

            var insets = new Vector4(safe.xMin, screen.x - safe.xMax, screen.y - safe.yMax, safe.yMin) / scale;
            foreach (RectTransform child in transform) Fit(child, insets);
        }

        Rect SafeArea()
        {
            var safe = Screen.safeArea;
#if UNITY_EDITOR
            if (editorInsets != Vector4.zero)
                safe = Rect.MinMaxRect(editorInsets.x, editorInsets.w, Screen.width - editorInsets.y, Screen.height - editorInsets.z);
#endif
            //Some editor setups report the safe area in different units from Screen.width/height (seen in the
            //Game view: a 2640x1200 safe area on a 1067x600 screen). Ignore one that doesn't fit; devices agree.
            var full = new Rect(0f, 0f, Screen.width, Screen.height);
            //A device rendering below its native resolution may report the safe area in native pixels: rescale it
            int nw = Display.main.systemWidth, nh = Display.main.systemHeight;
            if (safe.xMax > full.xMax + 1f && nw > Screen.width && nh > Screen.height && safe.xMax <= nw + 1f && safe.yMax <= nh + 1f)
            {
                float sx = full.width / nw, sy = full.height / nh;
                safe = Rect.MinMaxRect(safe.xMin * sx, safe.yMin * sy, safe.xMax * sx, safe.yMax * sy);
            }
            if (safe.xMin < -1f || safe.yMin < -1f || safe.xMax > full.xMax + 1f || safe.yMax > full.yMax + 1f
                || safe.width < full.width * 0.5f || safe.height < full.height * 0.5f)
            {
                if (!warned && !Application.isEditor) { warned = true; Debug.LogWarning("[SafeAreaFitter] Ignoring safe area " + safe + " on a " + full.size + " screen."); }
                return full;
            }
            return safe;
        }

        void Fit(RectTransform rt, Vector4 insets)
        {
            if (rt == null) return;
            bool fullScreen = rt.anchorMin == Vector2.zero && rt.anchorMax == Vector2.one;
            if (fullScreen && rt.GetComponent<LayoutGroup>() == null)
            {
                foreach (RectTransform child in rt) Fit(child, insets);
                return;
            }

            applied.TryGetValue(rt, out var before);
            var d = insets - before; //left, right, top, bottom
            applied[rt] = insets;
            var min = rt.anchorMin; var max = rt.anchorMax;

            //Horizontal: anchored left moves right, anchored right moves left, stretched shrinks both sides
            if (min.x == 0f && max.x == 0f) rt.anchoredPosition += new Vector2(d.x, 0f);
            else if (min.x == 1f && max.x == 1f) rt.anchoredPosition -= new Vector2(d.y, 0f);
            else if (min.x == 0f && max.x == 1f) { rt.offsetMin += new Vector2(d.x, 0f); rt.offsetMax -= new Vector2(d.y, 0f); }

            //Vertical: anchored top moves down, anchored bottom moves up
            if (min.y == 1f && max.y == 1f) rt.anchoredPosition -= new Vector2(0f, d.z);
            else if (min.y == 0f && max.y == 0f) rt.anchoredPosition += new Vector2(0f, d.w);
            else if (min.y == 0f && max.y == 1f) { rt.offsetMin += new Vector2(0f, d.w); rt.offsetMax -= new Vector2(0f, d.z); }
        }
    }
}
