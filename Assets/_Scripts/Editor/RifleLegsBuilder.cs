using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

//Gives the squad's armed locomotion the Mixamo Pro Rifle Pack's legs.
//For every TacticalMoves pistol / SMG / shotgun clip in Player Controller's "locomotion" and "Aim Locomotion" blend trees
//it writes a new clip: legs, feet, body root and root motion from the matching rifle-pack clip (idle, walk / run in the
//same direction), spine, arms, head and hands from the original gun clip, stretched onto the rifle clip's step cycle.
//The new clips go in Assets/_Animations/Rifle Legs/<set>, replace the originals in the blend trees, and the trees'
//thresholds / positions are set to the new clips' own speeds (normalized units/s, as Mover feeds them).
//Re-runnable: the controller is matched by the original clip names, which the new clips keep (+ " RifleLegs").
public static class RifleLegsBuilder
{
    const string Controller = "Assets/_Prefabs/Weapons/Contollers/Player Controller.controller";
    const string RiflePack = "Assets/_Animations/Pro Rifle Pack/";
    const string OutRoot = "Assets/_Animations/Rifle Legs";
    const string Suffix = " RifleLegs";
    const float Fps = 30f;

    [MenuItem("Tools/Animation/Build Rifle Legs Locomotion")]
    public static void BuildMenu() => Debug.Log(Build());

    public static string Build()
    {
        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(Controller);
        if (ac == null) return "No controller at " + Controller;
        var log = new StringBuilder();
        var made = new Dictionary<string, AnimationClip>();
        foreach (var cs in ac.layers[0].stateMachine.states)
        {
            var s = cs.state;
            if (s.name != "locomotion" && s.name != "Aim Locomotion") continue;
            if (!(s.motion is BlendTree byWeapon)) continue;
            var sets = byWeapon.children;
            for (int i = 0; i < sets.Length; i++)
            {
                if (sets[i].threshold < 0.5f || !(sets[i].motion is BlendTree tree)) continue; //0 = unarmed: left alone
                var kids = tree.children;
                for (int k = 0; k < kids.Length; k++)
                {
                    var src = kids[k].motion as AnimationClip;
                    if (src == null) continue;
                    var gun = Original(src);
                    if (gun == null) { log.AppendLine("  ? no original for " + src.name); continue; }
                    if (!made.TryGetValue(gun.name, out var clip))
                    {
                        clip = Merge(gun, log);
                        made[gun.name] = clip;
                    }
                    if (clip == null) continue;
                    kids[k].motion = clip;
                    Vector2 v = Speed(clip);
                    if (tree.blendType == BlendTreeType.Simple1D) kids[k].threshold = kids[k].threshold == 0f ? 0f : v.magnitude;
                    else kids[k].position = IsIdle(gun.name) ? Vector2.zero : v;
                }
                tree.children = kids;
                EditorUtility.SetDirty(tree);
                log.AppendLine($"{s.name} / {tree.name}: {kids.Length} motions");
            }
        }
        EditorUtility.SetDirty(ac);
        AssetDatabase.SaveAssets();
        log.Insert(0, $"Rifle legs: {made.Count} clips\n");
        return log.ToString();
    }

    //The TacticalMoves clip a motion stands for (the motion itself, or the one a RifleLegs clip was made from)
    static AnimationClip Original(AnimationClip c)
    {
        if (!c.name.EndsWith(Suffix)) return c;
        string name = c.name.Substring(0, c.name.Length - Suffix.Length);
        foreach (var g in AssetDatabase.FindAssets(name + " t:Model"))
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(g)))
                if (o is AnimationClip a && a.name == name) return a;
        return null;
    }

    static bool IsIdle(string gunName) => gunName.Contains("Aim0") || gunName.Contains("Idle");

    //Anim_HandGunWalkForwardLeft01 -> "walk forward left", Anim_SMGAim01 -> "idle"
    static string RifleName(string gunName)
    {
        if (IsIdle(gunName)) return "idle";
        var m = Regex.Match(gunName, @"(Walk|Run)(Forward|Backward)?(Left|Right)?\d*$");
        if (!m.Success) return null;
        string n = m.Groups[1].Value.ToLower();
        if (m.Groups[2].Success) n += " " + m.Groups[2].Value.ToLower();
        if (m.Groups[3].Success) n += " " + m.Groups[3].Value.ToLower();
        return n;
    }

    static AnimationClip RifleClip(string rifleName)
    {
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(RiflePack + rifleName + ".fbx"))
            if (o is AnimationClip a && !a.name.StartsWith("__preview")) return a;
        return null;
    }

    //Humanoid curves that belong to the legs: leg / foot / toe muscles, foot IK, the body root and root motion
    static bool IsLegCurve(string prop) =>
        prop.StartsWith("RootT") || prop.StartsWith("RootQ") || prop.StartsWith("MotionT") || prop.StartsWith("MotionQ") ||
        prop.Contains("Leg") || prop.Contains("Foot") || prop.Contains("Toes");

    static AnimationClip Merge(AnimationClip gun, StringBuilder log)
    {
        string rn = RifleName(gun.name);
        var legs = rn != null ? RifleClip(rn) : null;
        if (legs == null) { log.AppendLine($"  ? no rifle clip for {gun.name} ({rn})"); return null; }

        var set = Regex.Match(gun.name, @"Anim_(HandGun|SMG|ShotGun)").Groups[1].Value;
        string folder = OutRoot + "/" + (set.Length > 0 ? set : "Other");
        Folder(folder);
        string path = folder + "/" + gun.name + Suffix + ".anim";
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        bool created = clip == null;
        if (created) clip = new AnimationClip();
        clip.ClearCurves();
        clip.frameRate = Fps;

        float len = legs.length, gunLen = Mathf.Max(gun.length, 1f / Fps);
        int frames = Mathf.Max(2, Mathf.RoundToInt(len * Fps) + 1);

        foreach (var b in AnimationUtility.GetCurveBindings(legs))
            if (b.type == typeof(Animator) && IsLegCurve(b.propertyName))
                AnimationUtility.SetEditorCurve(clip, b, AnimationUtility.GetEditorCurve(legs, b));

        //Upper body: the gun clip's cycle stretched onto the rifle cycle (same phase at the same fraction of the loop)
        foreach (var b in AnimationUtility.GetCurveBindings(gun))
        {
            if (b.type != typeof(Animator) || IsLegCurve(b.propertyName)) continue;
            var src = AnimationUtility.GetEditorCurve(gun, b);
            var keys = new Keyframe[frames];
            for (int f = 0; f < frames; f++)
            {
                float t = len * f / (frames - 1);
                keys[f] = new Keyframe(t, src.Evaluate(gunLen * t / len));
            }
            var c = new AnimationCurve(keys);
            for (int f = 0; f < frames; f++)
            {
                AnimationUtility.SetKeyLeftTangentMode(c, f, AnimationUtility.TangentMode.ClampedAuto);
                AnimationUtility.SetKeyRightTangentMode(c, f, AnimationUtility.TangentMode.ClampedAuto);
            }
            AnimationUtility.SetEditorCurve(clip, b, c);
        }

        var ev = AnimationUtility.GetAnimationEvents(gun);
        for (int i = 0; i < ev.Length; i++) ev[i].time = ev[i].time * len / gunLen;
        AnimationUtility.SetAnimationEvents(clip, ev);

        var st = AnimationUtility.GetAnimationClipSettings(legs);
        st.loopTime = true;
        st.loopBlend = false;
        st.loopBlendOrientation = true; st.keepOriginalOrientation = true;
        st.loopBlendPositionY = true; st.heightFromFeet = true; st.keepOriginalPositionY = false;
        st.loopBlendPositionXZ = false; st.keepOriginalPositionXZ = true;
        st.mirror = false; st.cycleOffset = 0f;
        AnimationUtility.SetAnimationClipSettings(clip, st);

        if (created) AssetDatabase.CreateAsset(clip, path);
        clip.name = gun.name + Suffix;
        EditorUtility.SetDirty(clip);
        log.AppendLine($"  {clip.name}: legs '{legs.name}' ({len:0.00}s), upper '{gun.name}' ({gunLen:0.00}s), speed {Speed(clip).magnitude:0.00}");
        return clip;
    }

    /// <summary>Ground velocity (x, z) of a humanoid clip in normalized units/s, from its body root over one loop.</summary>
    public static Vector2 Speed(AnimationClip clip)
    {
        AnimationCurve x = null, z = null;
        foreach (var b in AnimationUtility.GetCurveBindings(clip))
        {
            if (b.type != typeof(Animator)) continue;
            if (b.propertyName == "RootT.x") x = AnimationUtility.GetEditorCurve(clip, b);
            if (b.propertyName == "RootT.z") z = AnimationUtility.GetEditorCurve(clip, b);
        }
        if (x == null || z == null || clip.length <= 0f) return Vector2.zero;
        float L = clip.length;
        return new Vector2(x.Evaluate(L) - x.Evaluate(0f), z.Evaluate(L) - z.Evaluate(0f)) / L;
    }

    static void Folder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int i = path.LastIndexOf('/');
        Folder(path.Substring(0, i));
        AssetDatabase.CreateFolder(path.Substring(0, i), path.Substring(i + 1));
    }
}
