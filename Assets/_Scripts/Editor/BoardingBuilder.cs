using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Unity.AI.Navigation;
using Rambler.Crew.Battle;
using Rambler.Ship;

namespace Rambler.EditorTools
{
    //Tools > Company > Build Boarding Dock: in the open ShipBattle scene, puts the enemy ship (the Puffin model) docked
    //stern-first against the Shearwater's starboard airlock, with a short collar between them, bakes its own NavMesh,
    //links it through the airlock, and sets the enemy crew's posts. The whole SB_Dock is left switched off: the battle
    //switches it on when you board. Safe to run again (it replaces SB_Dock).
    public static class BoardingBuilder
    {
        const string PuffinPath = "Assets/Puffin/Puffin.prefab";
        const string FloorPath = "Assets/Cosmic_Retro_Modular_BaseKit/Prefabs/Floors/CRM_Floor_01.prefab";
        const string WallPath = "Assets/Cosmic_Retro_Modular_BaseKit/Prefabs/Walls/CRM_Wall_Plain_01.prefab";
        const string NavMeshPath = "Assets/_Scenes/ShipBattle/ShipBattle/NavMesh-SB_Dock.asset";

        //The Shearwater's starboard airlock: outer door in the hull at x 11, centred on z -5.5, floor at 0
        static readonly Vector3 Airlock = new Vector3(11f, 0f, -5.5f);
        //The Puffin's origin: nose pointing +x, stern on the airlock; its floor is 1.4 above its origin
        static readonly Vector3 DockPosition = new Vector3(20.5f, -1.4f, -5.5f);
        static readonly Quaternion DockRotation = Quaternion.Euler(90f, 90f, 0f);
        //Enemy crew posts in Puffin space (x across, y nose-ward), on its floor, in the order the crew fill them:
        //hold, cockpit, mid, cockpit, nook, rear of the hold
        static readonly Vector2[] PostsLocal = { new Vector2(1.1f, -3.5f), new Vector2(0.8f, 8.3f), new Vector2(0f, 1.5f), new Vector2(-0.8f, 8.3f), new Vector2(0f, 6.6f), new Vector2(-1.1f, -6f) };

        [MenuItem("Tools/Company/Build Boarding Dock")]
        static void Build()
        {
            var scene = SceneManager.GetActiveScene();
            GameObject shipRoot = null;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r.name == "SB_Dock") Object.DestroyImmediate(r);
                else if (r.name == "SB_Ship") shipRoot = r;
            }
            if (shipRoot == null) { Debug.LogError("[Company] Open the ShipBattle scene first (no SB_Ship)."); return; }
            var shipSurface = shipRoot.GetComponent<NavMeshSurface>();

            var dock = new GameObject("SB_Dock");
            Undo.RegisterCreatedObjectUndo(dock, "Build Boarding Dock");

            //The enemy ship, stern against our airlock, ramp away (the collar takes its place)
            var puffin = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PuffinPath), dock.transform);
            puffin.name = "Raider (docked)";
            puffin.transform.SetPositionAndRotation(DockPosition, DockRotation);
            var cutaway = puffin.GetComponent<HabitatCutaway>();
            if (cutaway != null) cutaway.enabled = false;
            var ramp = puffin.transform.Find("SW_Ramp");
            if (ramp != null) ramp.gameObject.SetActive(false);
            //An empty hold: the cargo boxes go
            var cargo = puffin.transform.Find("SW_Cargo");
            if (cargo != null) cargo.gameObject.SetActive(false);

            //The collar: a floor and two walls from our hull to their hold
            var interior = puffin.transform.Find("SW_Interior").GetComponent<Renderer>().bounds;
            float holdEdge = interior.min.x;
            float from = Airlock.x - 0.15f, to = holdEdge + 0.5f, len = to - from;
            var collar = new GameObject("Docking Collar").transform;
            collar.SetParent(dock.transform, false);
            var floor = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(FloorPath), collar);
            floor.transform.position = new Vector3((from + to) / 2f, -0.01f, Airlock.z);
            floor.transform.localScale = new Vector3(len / 2f, 1f, 1f);
            foreach (float side in new[] { -1f, 1f })
            {
                var wall = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(WallPath), collar);
                wall.transform.localScale = new Vector3(len / 2f, 1f, 1f);
                //Fit the wall's bounds along the collar edge, whatever the piece's pivot
                var b = wall.GetComponentInChildren<Renderer>().bounds;
                float edgeZ = Airlock.z + side * 1.05f;
                wall.transform.position += new Vector3(from - b.min.x, 0f, edgeZ - b.center.z);
            }

            //Its own NavMesh, baked now and saved next to the scene
            var surface = dock.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.Children;
            if (shipSurface != null) { surface.agentTypeID = shipSurface.agentTypeID; surface.useGeometry = shipSurface.useGeometry; surface.layerMask = shipSurface.layerMask; }
            //Fine voxels, so the two 0.3 m steps up to the cockpit read as steps (coarse ones see one 0.6 m wall)
            surface.overrideVoxelSize = true;
            surface.voxelSize = 0.06f;
            surface.minRegionArea = 0.5f;
            surface.BuildNavMesh();
            if (AssetDatabase.LoadAssetAtPath<Object>(NavMeshPath) != null) AssetDatabase.DeleteAsset(NavMeshPath);
            AssetDatabase.CreateAsset(surface.navMeshData, NavMeshPath);

            //Through our airlock onto the collar
            var link = new GameObject("Airlock Link").AddComponent<NavMeshLink>();
            link.transform.SetParent(dock.transform, false);
            link.agentTypeID = surface.agentTypeID;
            link.startPoint = new Vector3(Airlock.x - 1.1f, 0f, Airlock.z);
            link.endPoint = new Vector3(to + 0.4f, 0f, Airlock.z);
            link.width = 1.4f;
            link.bidirectional = true;

            //Posts for their crew, on the new NavMesh
            var postsRoot = new GameObject("Crew Posts").transform;
            postsRoot.SetParent(dock.transform, false);
            var posts = new List<Transform>();
            var filter = new NavMeshQueryFilter { agentTypeID = surface.agentTypeID, areaMask = NavMesh.AllAreas };
            for (int i = 0; i < PostsLocal.Length; i++)
            {
                var p = puffin.transform.TransformPoint(new Vector3(PostsLocal[i].x, PostsLocal[i].y, -1.4f));
                if (!NavMesh.SamplePosition(p, out var hit, 1.2f, filter)) { Debug.LogWarning("[Company] Boarding post " + i + " is off the NavMesh at " + p); continue; }
                var post = new GameObject("Post " + (i + 1)).transform;
                post.SetParent(postsRoot, false);
                post.position = hit.position;
                post.rotation = Quaternion.LookRotation(Airlock - hit.position, Vector3.up);
                post.rotation = Quaternion.Euler(0f, post.eulerAngles.y, 0f);
                posts.Add(post);
            }

            var bd = dock.AddComponent<BoardingDock>();
            bd.posts = posts.ToArray();
            var roof = puffin.transform.Find("SW_Roof");
            bd.roofs = roof != null ? new[] { roof.GetComponent<Renderer>() } : new Renderer[0];
            var aboard = interior;
            aboard.Expand(new Vector3(0.6f, 3f, 0.6f));
            bd.aboard = aboard;

            //Our outer airlock door's two leaves slide apart into the hull
            var leaves = new List<Transform>();
            var slides = new List<Vector3>();
            foreach (var r in Object.FindObjectsOfType<Renderer>(true))
            {
                if (!r.name.StartsWith("Wall_Door_S_04_")) continue;
                var c = r.bounds.center;
                if (Mathf.Abs(c.x - Airlock.x) > 0.5f || Mathf.Abs(c.z - Airlock.z) > 1.2f) continue;
                leaves.Add(r.transform);
                slides.Add(new Vector3(0f, 0f, Mathf.Sign(c.z - Airlock.z) * r.bounds.size.z));
            }
            bd.doorLeaves = leaves.ToArray();
            bd.doorSlide = slides.ToArray();

            dock.SetActive(false);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[Company] Boarding dock built: " + posts.Count + " crew posts, " + leaves.Count + " airlock door leaves, NavMesh " + NavMeshPath + ". Save the scene.");
        }
    }
}
