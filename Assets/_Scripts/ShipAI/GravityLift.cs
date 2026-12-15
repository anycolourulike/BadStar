using System.Collections;
using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using Rambler.Movement;

namespace Rambler.Ship
{
    //A gravity lift between two decks: a NavMeshLink joins them, so any path that crosses decks runs through it.
    //When a character reaches the link this takes over (like MineLift): it steps them into the column, floats them
    //up or down it, steps them out at the far end and hands them back to their agent with their path still on.
    [RequireComponent(typeof(NavMeshLink))]
    public class GravityLift : MonoBehaviour
    {
        [Tooltip("Middle of the column at the upper deck's floor.")]
        [SerializeField] Transform topPad;
        [Tooltip("Middle of the column at the lower deck's floor.")]
        [SerializeField] Transform bottomPad;
        [Tooltip("Seconds to float from one deck to the other.")]
        [SerializeField] float floatSeconds = 1.4f;
        [Tooltip("Seconds to step into (or out of) the column.")]
        [SerializeField] float stepSeconds = 0.35f;
        [Tooltip("How often (s) to look for characters arriving at the lift.")]
        [SerializeField] float scanInterval = 0.25f;
        [Tooltip("Optional: brightened while someone is riding.")]
        [SerializeField] Renderer column;

        NavMeshLink link;
        readonly List<NavMeshAgent> agents = new List<NavMeshAgent>();
        readonly HashSet<NavMeshAgent> riding = new HashSet<NavMeshAgent>();
        float nextScan;
        MaterialPropertyBlock block;
        static readonly int ColorId = Shader.PropertyToID("_BaseColor");
        Color columnColour;

        /// <summary>Someone is in the column right now.</summary>
        public bool Busy => riding.Count > 0;

        void Awake()
        {
            link = GetComponent<NavMeshLink>();
            if (column != null && column.sharedMaterial != null && column.sharedMaterial.HasProperty(ColorId))
                columnColour = column.sharedMaterial.GetColor(ColorId);
        }

        void Update()
        {
            if (Time.time >= nextScan)
            {
                nextScan = Time.time + scanInterval;
                agents.Clear();
                agents.AddRange(FindObjectsOfType<NavMeshAgent>());
            }
            foreach (var agent in agents)
            {
                if (agent == null || !agent.isActiveAndEnabled || riding.Contains(agent) || !agent.isOnOffMeshLink) continue;
                if (!IsThisLink(agent.currentOffMeshLinkData)) continue;
                StartCoroutine(Ride(agent));
            }
            Glow();
        }

        //The link the agent is on is this one if its ends are ours (either way round)
        bool IsThisLink(OffMeshLinkData data)
        {
            Vector3 a = link.transform.TransformPoint(link.startPoint), b = link.transform.TransformPoint(link.endPoint);
            const float near = 0.8f;
            return (Vector3.Distance(data.startPos, a) < near && Vector3.Distance(data.endPos, b) < near) ||
                   (Vector3.Distance(data.startPos, b) < near && Vector3.Distance(data.endPos, a) < near);
        }

        IEnumerator Ride(NavMeshAgent agent)
        {
            riding.Add(agent);
            var body = agent.transform;
            var data = agent.currentOffMeshLinkData;
            bool goingDown = data.endPos.y < data.startPos.y;
            Vector3 exit = data.endPos;

            //Take the body off the agent and root motion while the lift carries it
            bool autoTraverse = agent.autoTraverseOffMeshLink;
            agent.autoTraverseOffMeshLink = false;
            bool updatePosition = agent.updatePosition, updateRotation = agent.updateRotation;
            agent.updatePosition = false;
            agent.updateRotation = false;
            var mover = body.GetComponent<Mover>();
            if (mover != null) mover.HeldByRide = true;
            var rb = body.GetComponent<Rigidbody>();
            bool wasKinematic = rb != null && rb.isKinematic;
            if (rb != null) rb.isKinematic = true;

            Vector3 top = topPad != null ? topPad.position : transform.position;
            Vector3 bottom = bottomPad != null ? bottomPad.position : transform.position;
            Vector3 entry = goingDown ? top : bottom;
            Vector3 leave = goingDown ? bottom : top;

            //Step into the column at the deck we are on, float to the other deck, step out to the link's far end
            yield return Move(body, body.position, new Vector3(entry.x, body.position.y, entry.z), stepSeconds, false, true);
            yield return Move(body, body.position, leave, floatSeconds, true, false);
            yield return Move(body, body.position, exit, stepSeconds, false, true);

            if (agent != null)
            {
                if (agent.isOnOffMeshLink) agent.CompleteOffMeshLink();
                agent.autoTraverseOffMeshLink = autoTraverse;
                agent.updatePosition = updatePosition;
                agent.updateRotation = updateRotation;
                if (!agent.updatePosition) agent.nextPosition = body.position;
            }
            if (rb != null) rb.isKinematic = wasKinematic;
            if (mover != null) mover.HeldByRide = false; //Root motion takes the body back on its next update
            riding.Remove(agent);
        }

        //Moves the body from a to b over the time; float eases in and out, steps turn the body to face where it goes
        static IEnumerator Move(Transform body, Vector3 a, Vector3 b, float seconds, bool ease, bool face)
        {
            if (body == null) yield break;
            Vector3 flat = b - a; flat.y = 0f;
            if (face && flat.sqrMagnitude > 0.01f) body.rotation = Quaternion.LookRotation(flat);
            if (seconds <= 0f || (b - a).sqrMagnitude < 0.0001f) { body.position = b; yield break; }
            for (float t = 0f; t < 1f; t += Time.deltaTime / seconds)
            {
                if (body == null) yield break;
                float k = ease ? Mathf.SmoothStep(0f, 1f, t) : t;
                body.position = Vector3.Lerp(a, b, k);
                yield return null;
            }
            body.position = b;
        }

        //The column brightens while it carries someone
        void Glow()
        {
            if (column == null) return;
            if (block == null) block = new MaterialPropertyBlock();
            float k = Busy ? 1.8f + 0.3f * Mathf.Sin(Time.time * 9f) : 1f;
            block.SetColor(ColorId, new Color(columnColour.r * k, columnColour.g * k, columnColour.b * k, columnColour.a));
            column.SetPropertyBlock(block);
        }

        void OnDisable()
        {
            StopAllCoroutines();
            riding.Clear();
        }
    }
}
