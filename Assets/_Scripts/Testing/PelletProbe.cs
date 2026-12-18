using System.Collections.Generic;
using UnityEngine;

namespace Rambler.Testing
{
    //Test tool: every frame, looks at every live bullet particle (world-space bullet emitters on Projectiles) and logs
    //any that hang about: slow (under minSpeed), older than maxAge, or past the weapon's range. Add it to any object in Play.
    public class PelletProbe : MonoBehaviour
    {
        public string nameContains = "Shotgun";
        public float minSpeed = 3f;
        public float maxAge = 1.0f;
        public int maxLogs = 40;

        public int framesSeen, particlesSeen, slowSeen, oldSeen, pastRangeSeen;
        public float maxDistSeen;
        int logs;
        static readonly ParticleSystem.Particle[] buf = new ParticleSystem.Particle[256];
        static readonly System.Reflection.FieldInfo startField =
            typeof(Rambler.Combat.Projectile).GetField("startPos", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        void LateUpdate()
        {
            framesSeen++;
            foreach (var p in FindObjectsOfType<Rambler.Combat.Projectile>())
            {
                if (!string.IsNullOrEmpty(nameContains) && !p.name.Contains(nameContains)) continue;
                Vector3 start = (Vector3)startField.GetValue(p);
                foreach (var ps in p.GetComponentsInChildren<ParticleSystem>())
                {
                    int n = ps.GetParticles(buf);
                    for (int i = 0; i < n; i++)
                    {
                        var q = buf[i];
                        if (q.remainingLifetime <= 0f) continue;
                        particlesSeen++;
                        float v = q.totalVelocity.magnitude, age = q.startLifetime - q.remainingLifetime;
                        float d = (q.position - start).magnitude;
                        maxDistSeen = Mathf.Max(maxDistSeen, d);
                        string why = null;
                        if (v < minSpeed) { slowSeen++; why = "slow"; }
                        else if (age > maxAge) { oldSeen++; why = "old"; }
                        else if (p.MaxRange > 0f && d > p.MaxRange + 0.5f) { pastRangeSeen++; why = "past range"; }
                        if (why != null && logs++ < maxLogs)
                            Debug.Log($"[PelletProbe] {why}: v={v:F2} age={age:F2} life={q.remainingLifetime:F2} dist={d:F1} range={p.MaxRange} pos={q.position} emitter={ps.transform.position}");
                    }
                }
            }
        }
    }
}
