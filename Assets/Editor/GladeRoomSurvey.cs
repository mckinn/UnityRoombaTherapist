using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Read-only survey of the open scene, used to size and position the Glade.
/// Menu: Tools > Glade > Survey Open Scene. Changes nothing; prints one Console report.
///
/// Reports (all world space):
///   1. Every Floor-tagged collider: bounds, and the total floor area (sum of XZ footprints).
///   2. The overall floor extent (union of those bounds).
///   3. Exit-related objects: EgressExitDetector, DoorOpener, and anything tagged with a
///      door/exit tag - position, rotation (Y) and forward direction.
///   4. Roomba (CollisionController) start position.
/// </summary>
public static class GladeRoomSurvey
{
    [MenuItem("Tools/Glade/Survey Open Scene")]
    public static void Survey()
    {
        var sb = new StringBuilder("GladeRoomSurvey\n");

        // 1-2. Floor
        float area = 0f;
        Bounds? union = null;
        sb.AppendLine("Floor colliders:");
        foreach (Collider c in Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!c.CompareTag("Floor")) continue;
            Bounds b = c.bounds;
            area += b.size.x * b.size.z;
            union = union.HasValue ? Encapsulate(union.Value, b) : b;
            sb.AppendLine($"  {Path(c.transform)}  min {V(b.min)}  max {V(b.max)}  footprint {b.size.x:F2} x {b.size.z:F2}");
        }
        sb.AppendLine($"Floor area (sum of footprints, overlaps counted twice): {area:F2} m^2");
        if (union.HasValue)
        {
            sb.AppendLine($"Floor extent: min {V(union.Value.min)}  max {V(union.Value.max)}  " +
                          $"size {union.Value.size.x:F2} x {union.Value.size.z:F2}  top y {union.Value.max.y:F3}");
        }

        // 3. Exits
        sb.AppendLine("Exit-related objects:");
        var seen = new HashSet<GameObject>();
        foreach (MonoBehaviour mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            string type = mb.GetType().Name;
            if (type == "EgressExitDetector" || type == "DoorOpener")
            {
                Describe(sb, mb.gameObject, type);
                seen.Add(mb.gameObject);
            }
        }
        foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            string tag = t.tag.ToLowerInvariant();
            if (!seen.Contains(t.gameObject) && (tag.Contains("door") || tag.Contains("exit") || tag.Contains("egress")))
            {
                Describe(sb, t.gameObject, "tag " + t.tag);
            }
        }

        // 4. Roomba
        foreach (MonoBehaviour mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (mb.GetType().Name == "CollisionController")
            {
                sb.AppendLine($"Roomba: {Path(mb.transform)} at {V(mb.transform.position)}");
            }
        }

        Debug.Log(sb.ToString());
    }

    private static void Describe(StringBuilder sb, GameObject go, string why)
    {
        Transform t = go.transform;
        string bounds = "";
        Collider col = go.GetComponent<Collider>();
        if (col != null) bounds = $"  collider min {V(col.bounds.min)} max {V(col.bounds.max)}";
        sb.AppendLine($"  [{why}] {Path(t)}  pos {V(t.position)}  rotY {t.eulerAngles.y:F1}  forward {V(t.forward)}{bounds}");
    }

    private static Bounds Encapsulate(Bounds a, Bounds b) { a.Encapsulate(b); return a; }

    private static string V(Vector3 v) => $"({v.x:F2}, {v.y:F2}, {v.z:F2})";

    private static string Path(Transform t)
    {
        string p = t.name;
        while (t.parent != null) { t = t.parent; p = t.name + "/" + p; }
        return p;
    }
}
