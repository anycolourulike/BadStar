using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Rambler.Control;

namespace Rambler.Ship
{
    //A ship with a deck below the main one, seen from above: while the active player is down on the lower deck,
    //the main deck (and anyone standing on it) stops drawing so the camera can see down into it. Everything comes
    //back as soon as the player is up on the main deck again.
    public class DeckVisibility : MonoBehaviour
    {
        [Tooltip("The active player is on the lower deck below this world height.")]
        [SerializeField] float lowerDeckBelowY = -1.5f;
        [Tooltip("Renderers reaching lower than this world height belong to the lower deck (or span both) and stay drawn.")]
        [SerializeField] float mainDeckBottomY = -0.45f;
        [Tooltip("World box around the ship: only renderers and characters inside it are hidden.")]
        [SerializeField] Bounds shipArea = new Bounds(new Vector3(0f, 1.5f, -1.5f), new Vector3(24f, 6f, 36f));
        [Tooltip("These stay drawn whatever their height (the lower deck itself, the lift column).")]
        [SerializeField] Transform[] keepVisible;
        [Tooltip("How often (s) to sort characters onto the decks while the player is below.")]
        [SerializeField] float characterInterval = 0.25f;

        readonly List<Renderer> mainDeck = new List<Renderer>();
        readonly List<Renderer> hiddenCharacters = new List<Renderer>();
        PlayerSelector playerSelector;
        bool lowerView;
        float nextCharacters;

        void Start()
        {
            var core = GameObject.Find("/PlayerCore");
            if (core != null) playerSelector = core.GetComponent<PlayerSelector>();
            foreach (var r in FindObjectsOfType<Renderer>(true))
            {
                if (!shipArea.Intersects(r.bounds) || r.bounds.min.y < mainDeckBottomY) continue;
                if (Kept(r.transform) || r.GetComponentInParent<NavMeshAgent>() != null || r.GetComponentInParent<Canvas>() != null) continue;
                mainDeck.Add(r);
            }
        }

        bool Kept(Transform t)
        {
            if (keepVisible == null) return false;
            foreach (var k in keepVisible) if (k != null && t.IsChildOf(k)) return true;
            return false;
        }

        void LateUpdate()
        {
            var player = playerSelector != null ? playerSelector.activePlayer : null;
            bool below = player != null && shipArea.Contains(new Vector3(player.transform.position.x, shipArea.center.y, player.transform.position.z))
                         && player.transform.position.y < lowerDeckBelowY;
            if (below != lowerView)
            {
                lowerView = below;
                foreach (var r in mainDeck) if (r != null) r.forceRenderingOff = below;
                if (!below) ShowCharacters();
            }
            if (lowerView && Time.time >= nextCharacters)
            {
                nextCharacters = Time.time + characterInterval;
                SortCharacters();
            }
        }

        //Characters up on the main deck stop drawing; those down below (or riding the lift down) draw
        void SortCharacters()
        {
            ShowCharacters();
            foreach (var agent in FindObjectsOfType<NavMeshAgent>())
            {
                var p = agent.transform.position;
                if (p.y < lowerDeckBelowY + 1f || !shipArea.Contains(new Vector3(p.x, shipArea.center.y, p.z))) continue;
                foreach (var r in agent.GetComponentsInChildren<Renderer>())
                {
                    if (r.forceRenderingOff) continue;
                    r.forceRenderingOff = true;
                    hiddenCharacters.Add(r);
                }
            }
        }

        void ShowCharacters()
        {
            foreach (var r in hiddenCharacters) if (r != null) r.forceRenderingOff = false;
            hiddenCharacters.Clear();
        }

        void OnDisable()
        {
            foreach (var r in mainDeck) if (r != null) r.forceRenderingOff = false;
            ShowCharacters();
            lowerView = false;
        }
    }
}
