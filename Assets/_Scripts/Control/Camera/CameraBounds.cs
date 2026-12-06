using System.Collections.Generic;
using UnityEngine;

//A box the camera's focus point stays inside while the player slides the view with the joystick (CameraManager).
//Put one in a level (e.g. over the ship in ShipBattle) so panning can't carry the view out past what matters.
//Only the ground plane is used (x/z in the box's own space, so it can be rotated); height is ignored.
//Several boxes in a level count together: the focus may be anywhere inside any of them.
public class CameraBounds : MonoBehaviour
{
    [SerializeField] Vector3 size = new Vector3(24f, 10f, 36f);

    static readonly List<CameraBounds> active = new List<CameraBounds>();

    void OnEnable() => active.Add(this);
    void OnDisable() => active.Remove(this);

    public static bool Any => active.Count > 0;

    //Whether a world point is inside any box (ground plane only)
    public static bool Contains(Vector3 point)
    {
        foreach (var b in active)
        {
            var local = b.transform.InverseTransformPoint(point);
            if (Mathf.Abs(local.x) <= b.size.x * 0.5f && Mathf.Abs(local.z) <= b.size.z * 0.5f) return true;
        }
        return false;
    }

    //The closest point to 'point' inside any box, on the ground plane (y is kept). Returns point unchanged with no boxes.
    public static Vector3 Clamp(Vector3 point)
    {
        if (active.Count == 0 || Contains(point)) return point;
        Vector3 best = point; float bestDist = float.MaxValue;
        foreach (var b in active)
        {
            var c = b.ClosestInside(point);
            float d = (c - point).sqrMagnitude;
            if (d < bestDist) { bestDist = d; best = c; }
        }
        best.y = point.y;
        return best;
    }

    Vector3 ClosestInside(Vector3 world)
    {
        var local = transform.InverseTransformPoint(world);
        var half = size * 0.5f;
        local.x = Mathf.Clamp(local.x, -half.x, half.x);
        local.z = Mathf.Clamp(local.z, -half.z, half.z);
        var w = transform.TransformPoint(local);
        w.y = world.y;
        return w;
    }

    void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.6f);
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(Vector3.zero, size);
    }
}
