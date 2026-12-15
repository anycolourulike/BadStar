using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Rambler.Ship;

namespace Rambler.Crew.Battle.EditorTools
{
    //Tools > Company > Build Shearwater Hold Deck (ShipBattle scene open): the hold, a deck below the Shearwater's
    //main deck (14 x 14 m, floor at y -3, under the old hold and the back of the hub), and a gravity lift down to it
    //from the back corner of the hub (port side of the hub/hold door). Built under the Shearwater interior, so the
    //walls fade with ShipWallDissolve and the ship's NavMeshSurface (children of SB_Ship) bakes it. Re-running rebuilds it.
    public static class ShearwaterHoldBuilder
    {
        const string Kit = "Assets/Cosmic_Retro_Modular_BaseKit/Prefabs/";
        const string Floor = Kit + "Floors/CRM_Floor_01.prefab";
        const string Wall = Kit + "Walls/CRM_Wall_Plain_01.prefab";
        const string Barrier = Kit + "Barrier/CRM_Floor_Barrier.prefab";
        const string Shelf = "Assets/Synty/PolygonGeneric/Prefabs/Props/SM_Gen_Prop_Shelf_02.prefab";
        const string CrateWide = "Assets/Synty/PolygonSciFiSpace/Prefabs/Props/SM_Prop_Crate_Wide_01.prefab";
        const string Crate = "Assets/Synty/PolygonSciFiSpace/Prefabs/Props/SM_Prop_Crate_01.prefab";
        const string CrateRetro = "Assets/Cosmic_Retro_Station_Props_FREE/Prefabs/CR_StorageCrate_Large_1.prefab";
        const string LiftMaterialPath = "Assets/_Prefabs/Ships/Materials/GravityLift.mat";
        const string DeckName = "Hold Deck";
        const string RailName = "Hold Lift Rail";

        //World layout (SB_Ship sits at the origin, unrotated)
        const float DeckY = -3f;                       //Top of the hold floor
        const float X0 = -7f, X1 = 7f, Z0 = -12f, Z1 = 2f; //Hold walls
        static readonly Vector3 LiftCentre = new Vector3(-2f, 0f, -1.5f); //Over the main-deck floor tile that opens
        static readonly Vector3 LiftApproach = new Vector3(-2f, 0f, 0.45f); //Where the main-deck end of the link stands

        [MenuItem("Tools/Company/Build Shearwater Hold Deck")]
        public static void BuildMenu()
        {
            string report = Build();
            Debug.Log("[Hold Deck] " + report);
        }

        public static string Build()
        {
            var ship = GameObject.Find("/SB_Ship");
            if (ship == null) return "Open the ShipBattle scene first (no SB_Ship).";
            var interior = ship.transform.Find("Shearwater");
            if (interior == null) return "No Shearwater interior under SB_Ship.";
            var log = new System.Text.StringBuilder();

            var old = interior.Find(DeckName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var oldRail = interior.Find(RailName);
            if (oldRail != null) Object.DestroyImmediate(oldRail.gameObject);
            var deck = new GameObject(DeckName).transform;
            deck.SetParent(interior, false);
            deck.position = Vector3.zero; deck.rotation = Quaternion.identity;

            //The main-deck floor tile over the lift opens
            int opened = 0;
            foreach (var t in ship.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("CRM_Floor_01") && t.gameObject.activeSelf && Flat(t.position - LiftCentre).magnitude < 0.3f && Mathf.Abs(t.position.y) < 0.2f)
                { t.gameObject.SetActive(false); opened++; }
            log.Append("opened " + opened + " floor tile; ");

            //Floor
            var floors = Group(deck, "Floor");
            int tiles = 0;
            for (float x = X0 + 1f; x < X1; x += 2f)
                for (float z = Z0 + 1f; z < Z1; z += 2f)
                { PlaceTop(Floor, new Vector3(x, DeckY, z), Quaternion.identity, floors); tiles++; }

            //Walls round the outside, panelled side in
            var walls = Group(deck, "Walls");
            Vector3 mid = new Vector3((X0 + X1) * 0.5f, DeckY, (Z0 + Z1) * 0.5f);
            int pieces = 0;
            pieces += WallLine(new Vector3(X0, DeckY, Z0), new Vector3(X1, DeckY, Z0), mid, walls);
            pieces += WallLine(new Vector3(X1, DeckY, Z1), new Vector3(X0, DeckY, Z1), mid, walls);
            pieces += WallLine(new Vector3(X0, DeckY, Z1), new Vector3(X0, DeckY, Z0), mid, walls);
            pieces += WallLine(new Vector3(X1, DeckY, Z0), new Vector3(X1, DeckY, Z1), mid, walls);
            log.Append(tiles + " floor tiles, " + pieces + " wall pieces; ");

            //Racks down both sides, cargo in the middle
            var cargo = Group(deck, "Cargo");
            foreach (float z in new[] { -10f, -6.8f, -3.6f })
            {
                PlaceOnDeck(Shelf, new Vector3(X0 + 0.55f, DeckY, z), Quaternion.Euler(0, 90, 0), cargo);
                PlaceOnDeck(Shelf, new Vector3(X1 - 0.55f, DeckY, z), Quaternion.Euler(0, -90, 0), cargo);
            }
            PlaceOnDeck(CrateWide, new Vector3(-1.2f, DeckY, -8.6f), Quaternion.Euler(0, 8, 0), cargo);
            PlaceOnDeck(CrateWide, new Vector3(0.3f, DeckY, -8.7f), Quaternion.Euler(0, -4, 0), cargo);
            PlaceOnDeck(CrateWide, new Vector3(-0.5f, DeckY + 0.61f, -8.65f), Quaternion.Euler(0, 3, 0), cargo);
            PlaceOnDeck(Crate, new Vector3(1.6f, DeckY, -9.4f), Quaternion.Euler(0, 20, 0), cargo);
            PlaceOnDeck(CrateRetro, new Vector3(1.0f, DeckY, -6.2f), Quaternion.Euler(0, 90, 0), cargo);
            PlaceOnDeck(CrateRetro, new Vector3(1.0f, DeckY + 0.5f, -6.2f), Quaternion.Euler(0, 85, 0), cargo);
            PlaceOnDeck(Crate, new Vector3(-2.2f, DeckY, -5.6f), Quaternion.Euler(0, -15, 0), cargo);

            //Lights (copied from the old hold's)
            var lights = Group(deck, "Lights");
            var holdLight = ship.transform.Find("Light Hold");
            foreach (var p in new[] { new Vector3(-3.5f, DeckY + 2.2f, -8f), new Vector3(3.5f, DeckY + 2.2f, -8f), new Vector3(0f, DeckY + 2.2f, -2.5f) })
            {
                var l = new GameObject("Light Hold Deck").AddComponent<Light>();
                l.transform.SetParent(lights, false); l.transform.position = p;
                if (holdLight != null && holdLight.GetComponent<Light>() != null) { var src = holdLight.GetComponent<Light>(); l.type = src.type; l.color = src.color; l.intensity = src.intensity; l.range = src.range; l.shadows = src.shadows; }
                else { l.type = LightType.Point; l.range = 8f; l.intensity = 1.5f; }
            }

            //The gravity lift: a glowing column through both decks, pads, a rail on the door side, and the link
            var lift = new GameObject("Gravity Lift").transform;
            lift.SetParent(deck, false); lift.position = LiftCentre;
            var mat = LiftMaterial();
            var column = Primitive(PrimitiveType.Cylinder, "Column", lift, new Vector3(0, (DeckY + 2.7f) * 0.5f, 0), new Vector3(1.7f, (2.7f - DeckY) * 0.5f, 1.7f), mat);
            Primitive(PrimitiveType.Cylinder, "Pad Bottom", lift, new Vector3(0, DeckY + 0.02f, 0), new Vector3(2.0f, 0.02f, 2.0f), mat);
            //The rail belongs to the main deck (it hides with it when the player is down in the hold)
            var rail = PlaceOnDeck(Barrier, Vector3.zero, Quaternion.identity, interior);
            if (rail != null) rail.name = RailName;
            if (rail != null) FitAlong(rail, new Vector3(-1f, 0f, -2.5f), new Vector3(-1f, 0f, -0.45f));
            var bottomPad = new GameObject("Bottom").transform; bottomPad.SetParent(lift, false); bottomPad.localPosition = new Vector3(0, DeckY, 0);
            var topPad = new GameObject("Top").transform; topPad.SetParent(lift, false); topPad.localPosition = Vector3.zero;
            var link = lift.gameObject.AddComponent<NavMeshLink>();
            link.startPoint = lift.InverseTransformPoint(LiftApproach);
            link.endPoint = new Vector3(0, DeckY, 0);
            link.width = 1f;
            link.bidirectional = true;
            link.autoUpdate = true;
            var gl = lift.gameObject.AddComponent<GravityLift>();
            var so = new SerializedObject(gl);
            so.FindProperty("topPad").objectReferenceValue = topPad;
            so.FindProperty("bottomPad").objectReferenceValue = bottomPad;
            so.FindProperty("column").objectReferenceValue = column.GetComponent<Renderer>();
            so.ApplyModifiedPropertiesWithoutUndo();

            //Seeing down into the hold: the main deck stops drawing while the active player is below
            var vis = deck.gameObject.AddComponent<DeckVisibility>();
            var vso = new SerializedObject(vis);
            var keep = vso.FindProperty("keepVisible"); keep.arraySize = 1; keep.GetArrayElementAtIndex(0).objectReferenceValue = deck;
            vso.ApplyModifiedPropertiesWithoutUndo();

            //Rebake the ship's NavMesh into its existing asset
            var surface = ship.GetComponent<NavMeshSurface>();
            if (surface != null)
            {
                string path = surface.navMeshData != null ? AssetDatabase.GetAssetPath(surface.navMeshData) : null;
                surface.BuildNavMesh();
                if (surface.navMeshData != null && !string.IsNullOrEmpty(path))
                {
                    AssetDatabase.DeleteAsset(path);
                    AssetDatabase.CreateAsset(surface.navMeshData, path);
                    log.Append("NavMesh rebaked (" + path + "); ");
                }
            }
            EditorSceneManager.MarkSceneDirty(ship.scene);
            return log.ToString();
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        static Transform Group(Transform parent, string name)
        {
            var t = new GameObject(name).transform; t.SetParent(parent, false); return t;
        }

        static GameObject Instance(string path, Transform parent)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) { Debug.LogWarning("[Hold Deck] Missing prefab " + path); return null; }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            return go;
        }

        static Bounds WorldBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b;
        }

        //A floor tile centred on (x,z) with its top at y
        static GameObject PlaceTop(string path, Vector3 centreTop, Quaternion rot, Transform parent)
        {
            var go = Instance(path, parent); if (go == null) return null;
            go.transform.rotation = rot * go.transform.rotation; go.transform.position = Vector3.zero;
            var b = WorldBounds(go);
            go.transform.position = centreTop - new Vector3(b.center.x, b.max.y, b.center.z);
            return go;
        }

        //A prop standing on y, centred on (x,z)
        static GameObject PlaceOnDeck(string path, Vector3 centreBase, Quaternion rot, Transform parent)
        {
            var go = Instance(path, parent); if (go == null) return null;
            go.transform.rotation = rot * go.transform.rotation; go.transform.position = Vector3.zero;
            var b = WorldBounds(go);
            go.transform.position = centreBase - new Vector3(b.center.x, b.min.y, b.center.z);
            return go;
        }

        //Wall pieces (2 m) from a to b, turned so the panelled side faces 'inside'
        static int WallLine(Vector3 a, Vector3 b, Vector3 inside, Transform parent)
        {
            float len = Vector3.Distance(a, b); Vector3 dir = (b - a) / len; int n = 0;
            for (float t = 0f; t < len - 0.01f; t += 2f)
            {
                var go = Instance(Wall, parent); if (go == null) break;
                FitAlong(go, a + dir * t, a + dir * Mathf.Min(t + 2f, len), inside);
                n++;
            }
            return n;
        }

        //Turns and places a straight piece (its long side along x or z) so it runs from a to b on the floor at a.y,
        //panelled side toward 'inside' when given (the side the mesh sticks out further on)
        static void FitAlong(GameObject go, Vector3 a, Vector3 b, Vector3? inside = null)
        {
            Vector3 want = Flat(b - a).normalized;
            Vector3 mid = (a + b) * 0.5f;
            Quaternion baseRot = go.transform.rotation;
            float best = float.MinValue; Quaternion bestRot = baseRot;
            for (int k = 0; k < 4; k++)
            {
                var rot = Quaternion.Euler(0, 90f * k, 0) * baseRot;
                go.transform.rotation = rot; go.transform.position = Vector3.zero;
                var bb = WorldBounds(go);
                Vector3 longAxis = bb.size.x >= bb.size.z ? Vector3.right : Vector3.forward;
                float along = Mathf.Abs(Vector3.Dot(longAxis, want));
                if (along < 0.9f) continue;
                float score = 0f;
                if (inside.HasValue)
                {
                    //The panelled face: the side of the piece's middle line that the bounds reach further out on
                    Vector3 across = Vector3.Cross(Vector3.up, longAxis);
                    Vector3 toIn = Flat(inside.Value - mid);
                    float sideSign = Mathf.Sign(Vector3.Dot(across, toIn));
                    float reach = Vector3.Dot(bb.center, across) * sideSign; //bounds centre offset toward the inside
                    score = reach;
                }
                if (score > best) { best = score; bestRot = rot; }
            }
            go.transform.rotation = bestRot; go.transform.position = Vector3.zero;
            var fb = WorldBounds(go);
            Vector3 c = fb.center;
            //Centre the piece's length on the segment's middle, its base on the floor, keep its thickness offset
            Vector3 lineMid = new Vector3(mid.x, a.y, mid.z);
            Vector3 shift = new Vector3(lineMid.x - c.x, a.y - fb.min.y, lineMid.z - c.z);
            if (inside.HasValue)
            {
                //Put the wall's thickness just outside the line, so the room keeps its full size
                Vector3 across = Vector3.Cross(Vector3.up, want).normalized;
                Vector3 toIn = Flat(inside.Value - mid).normalized;
                if (Vector3.Dot(across, toIn) < 0) across = -across;
                float half = Mathf.Abs(Vector3.Dot(fb.extents, new Vector3(Mathf.Abs(across.x), 0, Mathf.Abs(across.z))));
                shift -= across * half;
            }
            go.transform.position = shift;
        }

        static GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos; go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>(); r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            GameObjectUtility.SetStaticEditorFlags(go, 0);
            //The ship bakes its NavMesh from render meshes: the column must not cut the floor where the lift lands
            var mod = go.AddComponent<NavMeshModifier>(); mod.ignoreFromBuild = true;
            return go;
        }

        //A see-through, glowing cyan material for the column (URP Unlit, transparent, additive)
        static Material LiftMaterial()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(LiftMaterialPath);
            if (m != null) return m;
            var dir = System.IO.Path.GetDirectoryName(LiftMaterialPath).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder(System.IO.Path.GetDirectoryName(dir).Replace('\\', '/'), System.IO.Path.GetFileName(dir));
            m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "GravityLift" };
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 2f); //Transparent, additive
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            m.SetFloat("_ZWrite", 0f); m.SetFloat("_Cull", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            m.SetColor("_BaseColor", new Color(0.25f, 0.85f, 1f, 0.28f));
            AssetDatabase.CreateAsset(m, LiftMaterialPath);
            return m;
        }
    }
}
