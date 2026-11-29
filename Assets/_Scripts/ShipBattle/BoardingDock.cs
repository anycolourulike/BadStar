using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Rambler.Crew.Battle
{
    //The enemy ship docked alongside for the boarding stage: the enemy model (its stern against our airlock), a short
    //docking collar, its own NavMesh (baked in the editor, added when this switches on) and a NavMesh link through our
    //airlock. Starts switched off; ShipBattle.StartBoarding switches it on, slides our outer airlock door open and
    //puts the enemy crew at their posts. Its roof hides while the active player is aboard it.
    //Built by Tools > Company > Build Boarding Dock.
    public class BoardingDock : MonoBehaviour
    {
        [Tooltip("Where the enemy crew stand guard (spread over these).")]
        public Transform[] posts = new Transform[0];
        [Tooltip("Our outer airlock door's leaves, slid open by their offsets when the ship docks.")]
        public Transform[] doorLeaves = new Transform[0];
        public Vector3[] doorSlide = new Vector3[0];
        [Tooltip("Hidden while the active player is aboard (the camera looks in from above).")]
        public Renderer[] roofs = new Renderer[0];
        [Tooltip("The enemy ship's insides, world space: the player counts as aboard while in here.")]
        public Bounds aboard;
        [SerializeField] float doorSeconds = 1f;

        Rambler.Control.PlayerSelector playerSelector;
        Vector3[] closed;
        bool open;

        public static BoardingDock Find() => FindObjectOfType<BoardingDock>(true);

        void Awake()
        {
            closed = new Vector3[doorLeaves.Length];
            for (int i = 0; i < doorLeaves.Length; i++) if (doorLeaves[i] != null) closed[i] = doorLeaves[i].position;
        }

        //Dock: show the ship, open the airlock
        public void Dock()
        {
            gameObject.SetActive(true);
            if (!open) { open = true; StartCoroutine(SlideDoor()); }
        }

        IEnumerator SlideDoor()
        {
            if (closed == null || closed.Length != doorLeaves.Length) Awake();
            for (float t = 0f; t < 1f; t += Time.deltaTime / Mathf.Max(0.05f, doorSeconds))
            {
                Place(Mathf.SmoothStep(0f, 1f, t));
                yield return null;
            }
            Place(1f);
        }

        void Place(float k)
        {
            for (int i = 0; i < doorLeaves.Length; i++)
                if (doorLeaves[i] != null && i < doorSlide.Length) doorLeaves[i].position = closed[i] + doorSlide[i] * k;
        }

        void Update()
        {
            if (playerSelector == null) playerSelector = FindObjectOfType<Rambler.Control.PlayerSelector>();
            var player = playerSelector != null ? playerSelector.activePlayer : null;
            bool inside = player != null && aboard.Contains(player.transform.position + Vector3.up);
            foreach (var r in roofs) if (r != null && r.enabled == inside) r.enabled = !inside;
        }

        public IEnumerable<Transform> Posts
        {
            get { foreach (var p in posts) if (p != null) yield return p; }
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.4f, 0.2f);
            Gizmos.DrawWireCube(aboard.center, aboard.size);
            foreach (var p in posts) if (p != null) Gizmos.DrawWireSphere(p.position, 0.5f);
        }
    }
}
