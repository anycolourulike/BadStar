using System.Collections.Generic;
using UnityEngine;

namespace Rambler.Core
{
    /// <summary>Implemented by components on pooled objects that need resetting each time they come out of the pool.</summary>
    public interface IPoolable
    {
        void OnSpawned();
        void OnDespawned();
    }

    //Reuses short-lived objects (bullets, muzzle flashes, hit effects, casings) instead of creating and destroying them.
    //  Pool.Spawn(prefab, position, rotation, parent, lifetime, maxActive)
    //    lifetime > 0: back in the pool after that many seconds; 0: when its particles are done (worked out); < 0: never (caller despawns)
    //    maxActive > 0: at most that many of this prefab out at once, the oldest is recycled
    //  Pool.Despawn(go): back in the pool (objects that did not come from the pool are destroyed).
    //Pooled copies have their self-destruct switched off (particle Stop Action Destroy, ECdestroyMe-style scripts),
    //and their particles and trails restart and rigidbodies stop each time they come out.
    public static class Pool
    {
        static Transform root;
        static readonly Dictionary<GameObject, Stack<PooledObject>> idle = new Dictionary<GameObject, Stack<PooledObject>>();
        static readonly Dictionary<GameObject, LinkedList<PooledObject>> active = new Dictionary<GameObject, LinkedList<PooledObject>>();

        static Transform Root
        {
            get
            {
                if (root == null)
                {
                    root = new GameObject("[Pool]").transform;
                    idle.Clear(); active.Clear(); //The last scene's pool went with it
                }
                return root;
            }
        }

        public static T Spawn<T>(T prefab, Vector3 position, Quaternion rotation, Transform parent = null, float lifetime = -1f, int maxActive = 0) where T : Component
        {
            if (prefab == null) return null;
            var go = Spawn(prefab.gameObject, position, rotation, parent, lifetime, maxActive);
            return go != null ? go.GetComponent<T>() : null;
        }

        public static GameObject Spawn(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null, float lifetime = -1f, int maxActive = 0)
        {
            if (prefab == null) return null;
            var r = Root;
            if (!active.TryGetValue(prefab, out var live)) { live = new LinkedList<PooledObject>(); active[prefab] = live; }
            //Too many out: recycle the oldest
            if (maxActive > 0)
            {
                PruneDead(live);
                while (live.Count >= maxActive) Despawn(live.First.Value.gameObject);
            }

            PooledObject p = null;
            if (idle.TryGetValue(prefab, out var stack))
                while (stack.Count > 0 && p == null) p = stack.Pop(); //Skips any destroyed while parked
            if (p == null)
            {
                var go = Object.Instantiate(prefab, position, rotation, parent != null ? parent : r);
                go.hideFlags = HideFlags.None;            //A hidden template's copies are ordinary scene objects
                p = go.AddComponent<PooledObject>();
                p.Init(prefab);
                if (!go.activeSelf) go.SetActive(true);   //From a template kept switched off
            }
            else
            {
                var t = p.transform;
                t.SetParent(parent != null ? parent : r, false);
                t.SetPositionAndRotation(position, rotation);
                t.localScale = prefab.transform.localScale;
                p.gameObject.SetActive(true);
            }
            p.node = live.AddLast(p);
            p.Spawned(lifetime);
            return p.gameObject;
        }

        /// <summary>Makes sure at least this many copies of the prefab are ready in the pool (idle or out), creating the
        /// rest now: call when a weapon or thrower is set up, so the first shot doesn't pay for Instantiate.</summary>
        public static void Prewarm(GameObject prefab, int count)
        {
            if (prefab == null || count <= 0) return;
            var r = Root;
            if (!idle.TryGetValue(prefab, out var stack)) { stack = new Stack<PooledObject>(); idle[prefab] = stack; }
            int have = stack.Count + (active.TryGetValue(prefab, out var live) ? live.Count : 0);
            for (int i = have; i < count; i++)
            {
                var go = Object.Instantiate(prefab, r);
                go.hideFlags = HideFlags.None;
                var p = go.AddComponent<PooledObject>();
                p.Init(prefab);
                go.SetActive(false);
                stack.Push(p);
            }
        }

        public static void Prewarm(Component prefab, int count)
        {
            if (prefab != null) Prewarm(prefab.gameObject, count);
        }

        public static void Despawn(GameObject go)
        {
            if (go == null) return;
            var p = go.GetComponent<PooledObject>();
            if (p == null) { Object.Destroy(go); return; }
            if (!p.out_) return;
            p.Despawned();
            if (p.node != null && p.node.List != null) p.node.List.Remove(p.node);
            p.node = null;
            go.SetActive(false);
            go.transform.SetParent(Root, false);
            if (!idle.TryGetValue(p.prefab, out var stack)) { stack = new Stack<PooledObject>(); idle[p.prefab] = stack; }
            stack.Push(p);
        }

        static void PruneDead(LinkedList<PooledObject> list)
        {
            var n = list.First;
            while (n != null) { var next = n.Next; if (n.Value == null) list.Remove(n); n = next; }
        }

        /// <summary>Seconds until every particle system on this object has finished (duration plus longest particle life).</summary>
        public static float ParticleLifetime(GameObject go)
        {
            float t = 0f;
            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                var m = ps.main;
                if (m.loop) continue;
                t = Mathf.Max(t, m.startDelay.constantMax + m.duration + m.startLifetime.constantMax);
            }
            return t > 0f ? t : 2f;
        }
    }

    //Added to every pooled copy: resets it on the way out and sends it back when its time is up
    [DisallowMultipleComponent]
    public class PooledObject : MonoBehaviour
    {
        internal GameObject prefab;
        internal LinkedListNode<PooledObject> node;
        internal bool out_;
        float despawnAt;
        ParticleSystem[] particles;
        TrailRenderer[] trails;
        Rigidbody[] bodies;
        IPoolable[] poolables;
        float autoLifetime;

        internal void Init(GameObject source)
        {
            prefab = source;
            particles = GetComponentsInChildren<ParticleSystem>(true);
            trails = GetComponentsInChildren<TrailRenderer>(true);
            bodies = GetComponentsInChildren<Rigidbody>(true);
            poolables = GetComponentsInChildren<IPoolable>(true);
            //A pooled copy must not destroy itself
            foreach (var ps in particles) { var m = ps.main; if (m.stopAction == ParticleSystemStopAction.Destroy) m.stopAction = ParticleSystemStopAction.None; }
            foreach (var mb in GetComponentsInChildren<MonoBehaviour>(true))
                if (mb != null && mb.GetType().Name.ToLowerInvariant().Contains("destroy")) mb.enabled = false;
            autoLifetime = Pool.ParticleLifetime(gameObject);
        }

        internal void Spawned(float lifetime)
        {
            out_ = true;
            despawnAt = lifetime > 0f ? Time.time + lifetime : lifetime == 0f ? Time.time + autoLifetime : -1f;
            foreach (var t in trails) if (t != null) t.Clear();
            foreach (var b in bodies) if (b != null && !b.isKinematic) { b.velocity = Vector3.zero; b.angularVelocity = Vector3.zero; }
            foreach (var ps in particles)
            {
                if (ps == null) continue;
                ps.Clear(false);
                if (ps.main.playOnAwake) ps.Play(false);
            }
            foreach (var p in poolables) p.OnSpawned();
        }

        internal void Despawned()
        {
            out_ = false;
            foreach (var p in poolables) p.OnDespawned();
            foreach (var ps in particles) if (ps != null) ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        void Update()
        {
            if (despawnAt > 0f && Time.time >= despawnAt) Pool.Despawn(gameObject);
        }
    }
}
