using UnityEditor;
using UnityEngine;

//Builds the game's spent-casing prefabs from the "Bullet Casing" pack (left untouched):
//  Casing 9mm (pistols, SMGs) from 9x19_Casing, Casing 556 (rifles) from 556x45_Casing,
//  saved in Assets/_Prefabs/Weapons/Resources/Casings, where ActiveWeapon loads them by weapon type.
//Changes from the pack: particles simulate in world space (the casing falls away instead of riding the gun),
//no self-destruct (they are pooled), no sound (the pack's is a gunshot), URP materials instead of built-in ones.
public static class CasingPrefabBuilder
{
    const string Pack = "Assets/Bullet Casing/Prefabs/Casing/";
    const string OutFolder = "Assets/_Prefabs/Weapons/Resources/Casings";
    const string MatFolder = "Assets/_Prefabs/Weapons/Casing Materials";

    [MenuItem("Tools/Weapons/Build Casing Prefabs")]
    public static void BuildMenu() => Debug.Log(Build());

    public static string Build()
    {
        Folder("Assets/_Prefabs/Weapons/Resources"); Folder(OutFolder); Folder(MatFolder);
        //Lengths are ~2x real (19mm / 45mm) so they read from the game camera
        string r = BuildOne("9x19_Casing", "Casing 9mm", 0.035f) + "\n" + BuildOne("556x45_Casing", "Casing 556", 0.06f);
        AssetDatabase.SaveAssets();
        return r;
    }

    //The pack fires ~7 casings per play at 10 m/s from a cone set for its own axes. Ours: one casing per shot,
    //thrown to the gun's right (+X) and up from a root that ActiveWeapon aims down the barrel (+Z), at length metres long.
    static void TuneCasing(ParticleSystem ps, float length)
    {
        var m = ps.main;
        m.loop = false;
        m.duration = 0.1f;
        m.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 4f);
        m.startLifetime = 4f;
        m.maxParticles = 1;
        var pr = ps.GetComponent<ParticleSystemRenderer>();
        float meshLen = pr != null && pr.mesh != null ? Mathf.Max(pr.mesh.bounds.size.x, pr.mesh.bounds.size.y, pr.mesh.bounds.size.z) : 0.19f;
        m.startSize = length / meshLen;
        var e = ps.emission;
        e.rateOverTime = 0f;
        e.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
        var s = ps.shape;
        s.enabled = true;
        s.shapeType = ParticleSystemShapeType.Cone;
        s.angle = 15f;
        s.radius = 0.005f;
        s.rotation = Quaternion.LookRotation(new Vector3(1f, 0.7f, -0.25f)).eulerAngles;
        var c = ps.collision;
        c.enabled = true;
        c.type = ParticleSystemCollisionType.World;
        c.bounce = 0.35f;
        c.dampen = 0.3f;
        c.lifetimeLoss = 0f;
        var ro = ps.rotationOverLifetime; //Tumble in the air
        ro.enabled = true; ro.separateAxes = true;
        ro.x = new ParticleSystem.MinMaxCurve(-12f, 12f); ro.y = new ParticleSystem.MinMaxCurve(-12f, 12f); ro.z = new ParticleSystem.MinMaxCurve(-12f, 12f);
    }

    static string BuildOne(string source, string name, float length)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(Pack + source + ".prefab");
        if (src == null) return "Missing " + source;
        var go = (GameObject)Object.Instantiate(src);
        go.name = name;
        try
        {
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(mb); //The pack's Sound script
            foreach (var a in go.GetComponentsInChildren<AudioSource>(true)) Object.DestroyImmediate(a);
            int n = 0;
            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                var m = ps.main;
                m.simulationSpace = ParticleSystemSimulationSpace.World;
                m.stopAction = ParticleSystemStopAction.None;
                m.playOnAwake = true;
                if (ps.gameObject == go) TuneCasing(ps, length);
                var pr = ps.GetComponent<ParticleSystemRenderer>();
                if (pr != null)
                {
                    var mats = pr.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) mats[i] = Urp(mats[i], pr.renderMode == ParticleSystemRenderMode.Mesh);
                    pr.sharedMaterials = mats;
                    if (pr.trailMaterial != null) pr.trailMaterial = Urp(pr.trailMaterial, false);
                }
                n++;
            }
            string path = OutFolder + "/" + name + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(go, path);
            return name + ": " + n + " particle systems, saved to " + path;
        }
        finally { Object.DestroyImmediate(go); }
    }

    //A URP copy of a built-in material: lit for the casing mesh, unlit particle for smoke
    static Material Urp(Material m, bool lit)
    {
        if (m == null) return null;
        if (m.shader != null && m.shader.name.StartsWith("Universal Render Pipeline")) return m;
        string path = MatFolder + "/" + m.name + (lit ? "" : " Particle") + ".mat";
        var u = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool created = u == null;
        if (created) u = new Material(Shader.Find(lit ? "Universal Render Pipeline/Lit" : "Universal Render Pipeline/Particles/Unlit"));
        Texture main = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
        Color col = m.HasProperty("_Color") ? m.GetColor("_Color") : m.HasProperty("_TintColor") ? m.GetColor("_TintColor") : Color.white;
        if (main != null) u.SetTexture("_BaseMap", main);
        u.SetColor("_BaseColor", col);
        if (lit)
        {
            if (m.HasProperty("_MetallicGlossMap") && m.GetTexture("_MetallicGlossMap") != null) { u.SetTexture("_MetallicGlossMap", m.GetTexture("_MetallicGlossMap")); u.EnableKeyword("_METALLICSPECGLOSSMAP"); }
            u.SetFloat("_Metallic", m.HasProperty("_Metallic") ? m.GetFloat("_Metallic") : 0.8f);
            u.SetFloat("_Smoothness", m.HasProperty("_Glossiness") ? m.GetFloat("_Glossiness") : 0.6f);
            if (m.HasProperty("_BumpMap") && m.GetTexture("_BumpMap") != null) { u.SetTexture("_BumpMap", m.GetTexture("_BumpMap")); u.EnableKeyword("_NORMALMAP"); }
        }
        else
        {
            //Soft alpha-blended smoke
            u.SetFloat("_Surface", 1f); u.SetFloat("_Blend", 0f);
            u.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            u.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            u.SetFloat("_ZWrite", 0f);
            u.SetOverrideTag("RenderType", "Transparent");
            u.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            u.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
        if (created) AssetDatabase.CreateAsset(u, path); else EditorUtility.SetDirty(u);
        return u;
    }

    static void Folder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int i = path.LastIndexOf('/');
        AssetDatabase.CreateFolder(path.Substring(0, i), path.Substring(i + 1));
    }
}
