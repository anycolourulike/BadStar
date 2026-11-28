using UnityEngine;

namespace Rambler.Crew.Battle
{
    //A drone on the tactical map: a small light that flies out from our ship and circles the ship it's working
    //around (the enemy for an attack drone, us for a defence drone). Dim while it's idle; fades when it's spent.
    //Made at runtime by ShipBattle; nothing to build.
    public class TacticalDrone : MonoBehaviour
    {
        static Material material;
        Transform centre;
        float radius, angle, spin, outward, fade = -1f;
        Vector3 start;
        Renderer body;
        Light glow;
        Color colour;
        bool working = true;

        public static TacticalDrone Launch(Transform parent, Vector3 from, Transform centre, float radius, Color colour)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Drone";
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, true);
            go.transform.position = from;
            float parentScale = Mathf.Max(0.001f, parent.lossyScale.x);
            go.transform.localScale = Vector3.one * 10f / parentScale;
            if (material == null) { var sh = Shader.Find("Sprites/Default"); if (sh != null) material = new Material(sh); }
            var r = go.GetComponent<Renderer>();
            if (material != null) r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var lightGo = new GameObject("Glow");
            lightGo.transform.SetParent(go.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point; light.range = 90f; light.intensity = 4f; light.shadows = LightShadows.None; light.color = colour;

            var d = go.AddComponent<TacticalDrone>();
            d.centre = centre; d.radius = radius; d.colour = colour; d.body = r; d.glow = light; d.start = from;
            Vector3 off = from - centre.position; off.y = 0f;
            d.angle = Mathf.Atan2(off.z, off.x);
            d.spin = (Random.value < 0.5f ? -1f : 1f) * 70f / radius; //About 70 map units a second round the circle
            d.SetWorking(true);
            return d;
        }

        public void SetWorking(bool on)
        {
            if (working == on && fade < 0f) { Apply(); return; }
            working = on;
            Apply();
        }

        //Spent: fades out and is gone
        public void Expire() => fade = 1f;

        void Update()
        {
            if (centre == null) { Destroy(gameObject); return; }
            float dt = Time.deltaTime;
            if (working || fade >= 0f) angle += spin * dt;
            outward = Mathf.Min(1f, outward + dt / 1.5f); //Flies out to its circle
            Vector3 c = centre.position;
            Vector3 ring = c + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
            Vector3 p = Vector3.Lerp(start, ring, Mathf.SmoothStep(0f, 1f, outward));
            p.y = c.y + 2f;
            transform.position = p;
            if (fade >= 0f)
            {
                fade -= dt;
                if (fade <= 0f) { Destroy(gameObject); return; }
                Apply();
            }
        }

        void Apply()
        {
            float k = (working ? 1f : 0.5f) * (fade >= 0f ? Mathf.Clamp01(fade) : 1f);
            if (body != null) body.material.color = new Color(colour.r, colour.g, colour.b, k); //Its own copy, so drones fade alone
            if (glow != null) glow.intensity = 4f * k;
        }
    }
}
