using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Shapes;
using Rambler.Combat;

namespace Rambler.Control
{
    //Aiming a hand grenade. Picking a grenade in the inventory (Fighter.EquipWeapon) starts it for the character you
    //control: the inventory closes and a throw arc appears, drawn with Shapes along the same curve the grenade will fly
    //(Grenade.Flight), with the blast radius ringed where it lands. Drag anywhere on the ground to move the landing
    //spot; let go to throw. Let go on (or right beside) yourself to put the grenade away again.
    //One of these sits in the HUD (PlayerCore) and serves whichever character is being controlled.
    public class GrenadeAim : ImmediateModeShapeDrawer
    {
        //While aiming, PlayerController leaves taps and drags to this
        public static bool IsAiming => instance != null && instance.thrower != null;
        static GrenadeAim instance;

        [Tooltip("The HUD's inventory toggle: switched off when the aim starts, so the ground is free to drag on.")]
        [SerializeField] Toggle inventoryToggle;
        [SerializeField] PlayerSelector playerSelector;
        [Header("Look")]
        [SerializeField] Color arcColor = new Color(1f, 0.62f, 0.2f, 0.95f);
        [SerializeField] Color cancelColor = new Color(0.75f, 0.75f, 0.75f, 0.6f);
        [SerializeField] Color blastColor = new Color(1f, 0.3f, 0.15f, 0.8f);
        [Tooltip("Arc thickness in metres.")]
        [SerializeField] float arcThickness = 0.06f;
        [SerializeField] int arcSegments = 32;
        [Tooltip("Where the landing spot starts, as a fraction of the way from the shortest to the longest throw.")]
        [Range(0f, 1f)] [SerializeField] float startDistance = 0.35f;
        [SerializeField] bool showHint = true;

        GrenadeThrower thrower;
        Vector3 landing;
        bool dragging;
        int fingerId = -1;
        PolylinePath arc;

        // ---------- starting and ending ----------

        /// <summary>Starts aiming a throw for this character (only the one you control). False if they can't throw now.</summary>
        public static bool Begin(GameObject who)
        {
            if (instance == null) instance = FindObjectOfType<GrenadeAim>();
            if (instance == null) { Debug.LogWarning("[Grenade] no GrenadeAim in the HUD"); return false; }
            return instance.StartAim(who);
        }

        public static void Cancel() { if (instance != null) instance.EndAim(); }

        bool StartAim(GameObject who)
        {
            if (playerSelector == null) playerSelector = FindObjectOfType<PlayerSelector>();
            if (who == null || (playerSelector != null && playerSelector.activePlayer != who)) return false;
            var t = who.GetComponent<GrenadeThrower>();
            if (t == null) { Debug.Log("[Grenade] " + who.name + " can't throw grenades"); return false; }
            if (!t.Ready) { Debug.Log("[Grenade] " + who.name + (t.Count <= 0 ? " has no grenades" : " isn't ready to throw yet")); return false; }
            thrower = t;
            dragging = false;
            fingerId = -1;
            Vector3 fwd = who.transform.forward; fwd.y = 0f;
            landing = GroundAt(who.transform.position + fwd.normalized * Mathf.Lerp(t.MinRange, t.MaxRange, startDistance));
            CloseInventory();
            return true;
        }

        void EndAim()
        {
            thrower = null;
            dragging = false;
            fingerId = -1;
        }

        void CloseInventory()
        {
            if (inventoryToggle == null)
                foreach (var tg in FindObjectsOfType<Toggle>()) if (tg.name == "ToggleInv") { inventoryToggle = tg; break; }
            if (inventoryToggle != null && inventoryToggle.isOn) inventoryToggle.isOn = false;
        }

        // ---------- each frame ----------

        public override void OnEnable()
        {
            base.OnEnable();
            instance = this;
        }

        public override void OnDisable()
        {
            base.OnDisable();
            EndAim();
            if (instance == this) instance = null;
        }

        void OnDestroy() { if (arc != null) { arc.Dispose(); arc = null; } }

        void Update()
        {
            if (thrower == null) return;
            //Switched character, died, or out of grenades meanwhile
            var health = thrower.GetComponent<Rambler.Attributes.Health>();
            if ((playerSelector != null && playerSelector.activePlayer != thrower.gameObject) || (health != null && health.IsDead()) || thrower.Count <= 0)
            {
                EndAim();
                return;
            }

            if (!dragging)
            {
                if (PointerDown(out Vector2 pos)) { dragging = true; MoveLanding(pos); }
                return;
            }
            if (PointerHeld(out Vector2 held)) { MoveLanding(held); return; }
            //Let go
            if (InCancelZone()) { EndAim(); return; }
            Throw();
        }

        void MoveLanding(Vector2 screenPos)
        {
            var cam = Camera.main;
            if (cam == null) return;
            if (!Physics.Raycast(cam.ScreenPointToRay(screenPos), out RaycastHit hit, 500f, ~0, QueryTriggerInteraction.Ignore)) return;
            //Never further than the longest throw
            Vector3 me = thrower.transform.position;
            Vector3 d = hit.point - me; d.y = 0f;
            if (d.magnitude > thrower.MaxRange) landing = GroundAt(me + d.normalized * thrower.MaxRange);
            else landing = hit.point;
        }

        bool InCancelZone()
        {
            Vector3 d = landing - thrower.transform.position; d.y = 0f;
            return d.magnitude < thrower.MinRange;
        }

        void Throw()
        {
            var t = thrower;
            EndAim();
            var fighter = t.GetComponent<Fighter>();
            if (fighter != null) fighter.CancelTarget(); //Stop shooting for the throw
            if (!t.Throw(landing)) return;
            //Throwing a grenade is opening fire: a stealth plan is over
            if (SquadOrders.HoldFire && !SquadOrders.Alarm)
            {
                SquadOrders.Alarm = true;
                Debug.Log("[Grenade] " + t.name + " threw a grenade: the alarm is up");
            }
        }

        //Onto the ground under a point (the landing spot sits on whatever is there)
        static Vector3 GroundAt(Vector3 p)
        {
            if (Physics.Raycast(p + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 10f, ~0, QueryTriggerInteraction.Ignore)) return hit.point;
            return p;
        }

        // ---------- input (touch, and the mouse for testing in the editor) ----------

        bool PointerDown(out Vector2 pos)
        {
            pos = default;
            for (int i = 0; i < Input.touchCount; i++)
            {
                var t = Input.GetTouch(i);
                if (t.phase != TouchPhase.Began) continue;
                if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(t.fingerId)) continue;
                fingerId = t.fingerId; pos = t.position; return true;
            }
            if (Input.touchCount == 0 && Input.GetMouseButtonDown(0))
            {
                if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return false;
                fingerId = -1; pos = Input.mousePosition; return true;
            }
            return false;
        }

        bool PointerHeld(out Vector2 pos)
        {
            pos = default;
            if (fingerId >= 0)
            {
                for (int i = 0; i < Input.touchCount; i++)
                {
                    var t = Input.GetTouch(i);
                    if (t.fingerId != fingerId) continue;
                    if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled) return false;
                    pos = t.position; return true;
                }
                return false;
            }
            if (Input.GetMouseButton(0)) { pos = Input.mousePosition; return true; }
            return false;
        }

        // ---------- drawing ----------

        public override void DrawShapes(Camera cam)
        {
            if (thrower == null || cam != Camera.main) return;
            bool cancel = InCancelZone();
            Color c = cancel ? cancelColor : arcColor;

            Vector3 from = thrower.ReleasePoint(landing);
            Grenade.Flight(from, landing, out Vector3 v, out float time);
            if (arc == null) arc = new PolylinePath();
            arc.ClearAllPoints();
            int n = Mathf.Max(4, arcSegments);
            for (int i = 0; i <= n; i++)
            {
                float t = time * i / n;
                arc.AddPoint(from + v * t + 0.5f * Physics.gravity * t * t, c);
            }

            using (Draw.Command(cam))
            {
                Draw.ThicknessSpace = ThicknessSpace.Meters;
                Draw.PolylineGeometry = PolylineGeometry.Billboard;
                Draw.Polyline(arc, false, arcThickness, c);
                if (cancel) return;
                Quaternion flat = Quaternion.LookRotation(Vector3.up);
                Vector3 at = landing + Vector3.up * 0.04f;
                Draw.Color = blastColor;
                Draw.Ring(at, flat, thrower.BlastRadius, 0.06f);
                Draw.Color = c;
                Draw.Disc(at, flat, 0.25f);
            }
        }

        GUIStyle hintStyle;
        void OnGUI()
        {
            if (!showHint || thrower == null) return;
            if (hintStyle == null) hintStyle = new GUIStyle(GUI.skin.box) { fontSize = Mathf.RoundToInt(Screen.height * 0.028f), alignment = TextAnchor.MiddleCenter };
            string text = dragging ? (InCancelZone() ? "Let go here to put it away" : "Let go to throw")
                                   : "Drag to aim the grenade (" + thrower.Count + " left)";
            float w = Screen.width * 0.42f, h = Screen.height * 0.06f;
            GUI.Box(new Rect((Screen.width - w) / 2f, Screen.height * 0.08f, w, h), text, hintStyle);
        }
    }
}
