using UnityEngine;

namespace Rambler.Crew.Battle
{
    //A shot that hits at once on the tactical map: a laser beam, a rail gun streak or an EMP arc, drawn as a line that
    //fades out in a moment. Made at runtime by ShipBattle; nothing to build.
    public class TacticalBeam : MonoBehaviour
    {
        static Material material;
        LineRenderer line;
        Color colour;
        float life, age, width;

        //Draws one from a to b. Jagged makes it an electric arc.
        public static TacticalBeam Fire(Transform parent, Vector3 from, Vector3 to, Color colour, float width, float seconds, bool jagged)
        {
            var go = new GameObject("Beam");
            go.transform.SetParent(parent, true);
            var beam = go.AddComponent<TacticalBeam>();
            var line = go.AddComponent<LineRenderer>();
            if (material == null) { var sh = Shader.Find("Sprites/Default"); if (sh != null) material = new Material(sh); }
            if (material != null) line.sharedMaterial = material;
            line.useWorldSpace = true;
            line.alignment = LineAlignment.TransformZ;
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f); //Flat, facing the map cameras above
            line.numCapVertices = 2;
            int n = jagged ? 10 : 2;
            line.positionCount = n;
            Vector3 side = Vector3.Cross(Vector3.up, (to - from).normalized);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)(n - 1);
                Vector3 p = Vector3.Lerp(from, to, t);
                if (jagged && i > 0 && i < n - 1) p += side * Random.Range(-9f, 9f);
                p.y += 3f;
                line.SetPosition(i, p);
            }
            beam.line = line;
            beam.colour = colour;
            beam.width = width;
            beam.life = Mathf.Max(0.05f, seconds);
            beam.Apply(1f);
            return beam;
        }

        void Update()
        {
            age += Time.deltaTime;
            float k = 1f - age / life;
            if (k <= 0f) { Destroy(gameObject); return; }
            Apply(k);
        }

        void Apply(float k)
        {
            var c = new Color(colour.r, colour.g, colour.b, colour.a * k);
            line.startColor = line.endColor = c;
            line.widthMultiplier = width * (0.4f + 0.6f * k);
        }
    }
}
