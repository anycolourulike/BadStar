using System.Collections.Generic;
using UnityEngine;
using Rambler.Control;

namespace Rambler.Ship
{
    //See-through walls inside a ship. While the active player is inside, the wall pieces are swapped onto the
    //BadStar/WallDissolve shader, which cuts a noisy, glowing-edged hole through any wall between the camera and the
    //player. The hole opens as they step aboard and closes as they leave; the originals go back once it's shut.
    //Put it on the ship's interior root. Only one ship's hole shows at a time (the one the player is in).
    public class ShipWallDissolve : MonoBehaviour
    {
        [Tooltip("Shader the walls are swapped onto (BadStar/WallDissolve).")]
        [SerializeField] Shader dissolveShader;
        [Tooltip("Renderers whose names start with one of these are walls.")]
        [SerializeField] string[] wallPrefixes = { "CRM_Wall" };
        [Tooltip("Radius of the see-through hole, metres.")]
        [SerializeField] float radius = 2.4f;
        [Tooltip("Seconds for the hole to open or close.")]
        [SerializeField] float openSeconds = 0.35f;
        [Tooltip("How far past the walls the player still counts as inside (doorways, airlocks).")]
        [SerializeField] float insideMargin = 0.5f;
        [Tooltip("Height of the player's chest: the hole is aimed here.")]
        [SerializeField] float targetHeight = 1.1f;

        [Header("Look")]
        [ColorUsage(false, true)] [SerializeField] Color edgeColour = new Color(0.35f, 0.85f, 1.6f);
        [SerializeField] float edgeWidth = 0.12f;
        [Tooltip("How much of the wall's bottom stays, metres above the player's feet.")]
        [SerializeField] float keepHeight = 0.3f;

        static readonly int TargetId = Shader.PropertyToID("_WallDissolveTarget");
        static readonly int RadiusId = Shader.PropertyToID("_WallDissolveRadius");
        static readonly string[] CopiedTextures = { "_Albedo", "_Smoothness", "_Emissive" };
        static ShipWallDissolve owner;

        readonly List<Renderer> walls = new List<Renderer>();
        readonly List<Material[]> originals = new List<Material[]>();
        readonly List<Material[]> swapped = new List<Material[]>();
        readonly List<Material> copies = new List<Material>();
        PlayerSelector playerSelector;
        Bounds area;
        float open;
        bool swappedIn;

        void Start()
        {
            var playerCore = GameObject.Find("/PlayerCore");
            if (playerCore != null) playerSelector = playerCore.GetComponent<PlayerSelector>();
            if (dissolveShader == null) dissolveShader = Shader.Find("BadStar/WallDissolve");
            CollectWalls();
        }

        //The wall pieces, and one dissolve copy of each material they use (textures carried over)
        void CollectWalls()
        {
            var made = new Dictionary<Material, Material>();
            bool any = false;
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (!IsWall(r.name)) continue;
                var mats = r.sharedMaterials;
                var swap = new Material[mats.Length];
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null || dissolveShader == null || !m.HasProperty("_Albedo")) { swap[i] = m; continue; }
                    if (!made.TryGetValue(m, out var copy))
                    {
                        copy = new Material(dissolveShader) { name = m.name + " (Dissolve)" };
                        foreach (var t in CopiedTextures)
                            if (m.HasProperty(t)) { copy.SetTexture(t, m.GetTexture(t)); copy.SetTextureScale(t, m.GetTextureScale(t)); copy.SetTextureOffset(t, m.GetTextureOffset(t)); }
                        copy.SetColor("_EdgeColor", edgeColour);
                        copy.SetFloat("_EdgeWidth", edgeWidth);
                        copy.SetFloat("_KeepHeight", keepHeight);
                        made[m] = copy;
                        copies.Add(copy);
                    }
                    swap[i] = copy;
                }
                walls.Add(r);
                originals.Add(mats);
                swapped.Add(swap);
                if (!any) { area = r.bounds; any = true; } else area.Encapsulate(r.bounds);
            }
            area.Expand(new Vector3(insideMargin * 2f, 4f, insideMargin * 2f));
        }

        bool IsWall(string n)
        {
            foreach (var p in wallPrefixes) if (!string.IsNullOrEmpty(p) && n.StartsWith(p)) return true;
            return false;
        }

        void LateUpdate()
        {
            var player = playerSelector != null ? playerSelector.activePlayer : null;
            bool inside = player != null && walls.Count > 0 && area.Contains(player.transform.position);
            if (inside) owner = this;
            else if (owner == this && open <= 0f) owner = null;

            float target = inside ? 1f : 0f;
            open = openSeconds > 0f ? Mathf.MoveTowards(open, target, Time.deltaTime / openSeconds) : target;
            Swap(open > 0f);
            if (owner != this) return;

            if (player != null)
            {
                var feet = player.transform.position;
                Shader.SetGlobalVector(TargetId, new Vector4(feet.x, feet.y + targetHeight, feet.z, feet.y));
            }
            //Ease out, so the hole grows quickly then settles
            float eased = 1f - (1f - open) * (1f - open);
            Shader.SetGlobalFloat(RadiusId, radius * eased);
        }

        void Swap(bool dissolve)
        {
            if (dissolve == swappedIn) return;
            swappedIn = dissolve;
            for (int i = 0; i < walls.Count; i++)
                if (walls[i] != null) walls[i].sharedMaterials = dissolve ? swapped[i] : originals[i];
        }

        void OnDisable()
        {
            Swap(false);
            open = 0f;
            if (owner == this) { owner = null; Shader.SetGlobalFloat(RadiusId, 0f); }
        }

        void OnDestroy()
        {
            foreach (var c in copies) if (c != null) Destroy(c);
        }
    }
}
