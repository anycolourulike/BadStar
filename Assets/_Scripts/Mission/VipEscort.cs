using UnityEngine;
using Rambler.Attributes;
using Rambler.Control;
using Rambler.Movement;

namespace Rambler.Mission
{
    //A VIP walking a route with bodyguards at his shoulders: the mark in an ambush. While all is calm he walks the route
    //once, end to end, and the bodyguards keep their places beside him (their home spot moves with him; their own AI
    //takes over the moment they're alerted). When it goes loud - the alarm, a bodyguard engaging, or the VIP hit - he
    //runs for the escape point. Reaching it, or walking off the end of the route, fails the scenario: he got away.
    [RequireComponent(typeof(Mover))]
    public class VipEscort : MonoBehaviour
    {
        [SerializeField] PatrolPath route;
        [Tooltip("Where he runs when it goes loud.")]
        [SerializeField] Transform escape;
        [SerializeField] EnemyAI[] bodyguards = new EnemyAI[0];
        [Tooltip("Each bodyguard's place relative to the VIP (x: metres to his right, y: metres ahead).")]
        [SerializeField] Vector2[] guardOffsets = { new Vector2(-1.5f, -1.2f), new Vector2(1.5f, -1.2f) };
        [Tooltip("Seconds before he sets off (lets the squad settle into position).")]
        [SerializeField] float startDelay = 5f;
        [Tooltip("Fraction of top speed while strolling, and while running for it.")]
        [Range(0f, 1f)] [SerializeField] float walkSpeed = 0.22f;
        [Range(0f, 1f)] [SerializeField] float runSpeed = 0.8f;
        [SerializeField] float arriveDistance = 1.3f;

        Mover mover;
        Health health;
        UnityEngine.AI.NavMeshAgent agent;
        ScenarioDirector director;
        Transform[] posts;
        int waypoint;
        float startAt, nextOrder;
        bool fleeing, gone;

        public bool Fleeing => fleeing;

        void Start()
        {
            mover = GetComponent<Mover>();
            health = GetComponent<Health>();
            agent = GetComponent<UnityEngine.AI.NavMeshAgent>();
            director = GetComponentInParent<ScenarioDirector>();
            if (health != null) health.Damaged += _ => Flee("the VIP was hit");
            startAt = Time.time + startDelay;
            //A moving home spot for each bodyguard
            posts = new Transform[bodyguards.Length];
            for (int i = 0; i < posts.Length; i++)
            {
                posts[i] = new GameObject("EscortPost_" + i).transform;
                posts[i].SetParent(transform.parent, false);
            }
        }

        void OnDestroy()
        {
            if (posts == null) return;
            foreach (var p in posts) if (p != null) Destroy(p.gameObject);
        }

        bool Dead => health != null && health.IsDead();

        void Update()
        {
            if (gone || Dead || Time.time < startAt || route == null) return;
            if (!fleeing && (SquadOrders.Alarm || AnyGuardEngaged())) Flee("it went loud");
            KeepGuardsClose();
            if (Time.time < nextOrder) return;
            nextOrder = Time.time + 0.4f;

            if (fleeing)
            {
                if (escape == null) return;
                if (Flat(escape.position) <= arriveDistance * 1.5f) { GetAway("The VIP got away"); return; }
                mover.MoveTo(escape.position, runSpeed);
                return;
            }

            //Strolling the route, once
            Vector3 wp = route.GetWaypoint(waypoint);
            if (Flat(wp) <= arriveDistance)
            {
                waypoint++;
                if (waypoint >= route.transform.childCount) { GetAway("The VIP walked through untouched"); return; }
                wp = route.GetWaypoint(waypoint);
            }
            mover.MoveTo(wp, walkSpeed);
        }

        //Calm bodyguards walk at his shoulders; an alerted one fights on its own
        void KeepGuardsClose()
        {
            Vector3 fwd = transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            for (int i = 0; i < bodyguards.Length; i++)
            {
                var g = bodyguards[i];
                if (g == null || g.IsDead || g.Engaged || fleeing) continue;
                Vector2 off = i < guardOffsets.Length ? guardOffsets[i] : Vector2.zero;
                posts[i].position = transform.position + right * off.x + fwd * off.y;
                posts[i].rotation = Quaternion.LookRotation(fwd);
                g.SetHome(posts[i]);
                if (Time.time >= nextOrder)
                {
                    Vector3 d = g.transform.position - posts[i].position; d.y = 0f;
                    var gm = g.GetComponent<Mover>();
                    //Catch up a little faster than he walks when they've dropped behind
                    if (gm != null && d.magnitude > 0.7f) gm.MoveTo(posts[i].position, d.magnitude > 3f ? walkSpeed * 1.6f : walkSpeed * 1.05f);
                }
            }
        }

        bool AnyGuardEngaged()
        {
            foreach (var g in bodyguards) if (g != null && !g.IsDead && g.Engaged) return true;
            return false;
        }

        void Flee(string why)
        {
            if (fleeing || gone || Dead) return;
            fleeing = true;
            nextOrder = 0f;
            Debug.Log("[VIP] " + name + " runs for it: " + why);
            //His bodyguards know where the trouble is
            var squad = FindObjectOfType<PlayerSelector>();
            Vector3 threat = squad != null && squad.activePlayer != null ? squad.activePlayer.transform.position : transform.position;
            foreach (var g in bodyguards) if (g != null && !g.IsDead) g.HearOf(threat);
        }

        void GetAway(string why)
        {
            gone = true;
            if (agent != null && agent.enabled && agent.isOnNavMesh) agent.isStopped = true;
            Debug.Log("[VIP] " + why);
            if (director != null) director.FailMission(why);
        }

        float Flat(Vector3 p) { Vector3 d = p - transform.position; d.y = 0f; return d.magnitude; }

        void OnDrawGizmosSelected()
        {
            if (escape == null) return;
            Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.7f);
            Gizmos.DrawWireSphere(escape.position, arriveDistance * 1.5f);
        }
    }
}
