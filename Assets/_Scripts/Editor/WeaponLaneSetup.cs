using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Rambler.Combat;
using Rambler.Testing;

//Sets ObstacleCourse up as a single-lane weapon test: Rambler alone on the course, cycling every squad weapon,
//one per lap (each lap: low wall, tall cover, grenade). Other characters and their lanes are removed.
public static class WeaponLaneSetup
{
    const string ScenePath = "Assets/AnimTest/ObstacleCourse.unity";
    const string Keeper = "Rambler";

    //Order of the cycle: pistols, SMGs, EMP, rifle, shotguns, then the blade
    static readonly string[] WeaponPaths =
    {
        "Assets/_Scripts/Resources/Weapons/Pistol.asset",
        "Assets/_Scripts/Resources/Weapons/Heavy Pistol.asset",
        "Assets/_Scripts/Resources/Weapons/MP15.asset",
        "Assets/_Scripts/Resources/Weapons/MUZI.asset",
        "Assets/_Scripts/Resources/Weapons/EMP Gun.asset",
        "Assets/_Scripts/Resources/Weapons/Rifle.asset",
        "Assets/_Scripts/Resources/Shotgun.asset",
        "Assets/_Scripts/Resources/Auto Shotgun.asset",
        "Assets/_Scripts/Resources/Weapons/Sword.asset",
    };

    [MenuItem("Tools/AnimTest/Rambler Weapon Lane")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("[WeaponLane] Stop play first."); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var lanes = Object.FindObjectsOfType<AnimTestLane>(true);
        AnimTestLane keep = null;
        foreach (var l in lanes) if (l.character != null && l.character.name == Keeper) keep = l;
        if (keep == null) { Debug.LogError($"[WeaponLane] No lane with character {Keeper} in {ScenePath}."); return; }

        //Everything Rambler's lane needs stays, whatever else is removed
        var needed = new List<Transform> { keep.transform, keep.character.transform };
        foreach (var t in new Transform[] { keep.start, keep.target1, keep.target2, keep.grenadeSpot, keep.grenadeTarget })
            if (t != null) needed.Add(t);
        if (keep.lowCover != null) needed.Add(keep.lowCover.transform);
        if (keep.highCover != null) needed.Add(keep.highCover.transform);
        bool Needed(GameObject go)
        {
            foreach (var t in needed) if (t == go.transform || t.IsChildOf(go.transform)) return true;
            return false;
        }

        var removed = new List<string>();
        foreach (var l in lanes)
        {
            if (l == keep) continue;
            if (l.character != null && !Needed(l.character)) { removed.Add(l.character.name); Undo.DestroyObjectImmediate(l.character); }
            if (l != null && !Needed(l.gameObject)) Undo.DestroyObjectImmediate(l.gameObject);
            else if (l != null) Undo.DestroyObjectImmediate(l); //Shares an object the keeper needs: drop just the component
        }

        keep.character.SetActive(true);
        keep.enabled = true;
        keep.testWeapon = null;
        var weapons = new List<Weapon>();
        foreach (var p in WeaponPaths)
        {
            var w = AssetDatabase.LoadAssetAtPath<Weapon>(p);
            if (w == null) Debug.LogWarning($"[WeaponLane] Missing weapon {p}");
            else weapons.Add(w);
        }
        keep.testWeapons = weapons.ToArray();
        keep.holdWeapon = false;
        keep.showPanel = true;
        EditorUtility.SetDirty(keep);

        foreach (var cam in Object.FindObjectsOfType<AnimTestCamera>(true))
        {
            cam.lanes = new[] { keep };
            EditorUtility.SetDirty(cam);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Selection.activeGameObject = keep.character;
        Debug.Log($"[WeaponLane] {ScenePath}: single lane, {Keeper} with {weapons.Count} weapons. Removed: {string.Join(", ", removed)}");
    }
}
