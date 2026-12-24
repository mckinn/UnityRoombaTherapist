using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Builds a ready-to-place prefab for every Glade prop model.
/// Menu: Tools > Glade > Build Prop Prefabs.
///
/// Input:  Assets/Models/Glade/*.fbx   (imported by GladeModelPostprocessor)
/// Output: Assets/Prefabs/Glade/<Name>.prefab - a Prefab Variant of the model, so a
///         re-exported FBX flows through automatically.
///
/// The prefabs are GENERATED: re-running the menu rebuilds every prefab listed in
/// Props below (their GUIDs are kept, so scene references survive), and any hand edits
/// made to those prefabs are lost. Change this file instead.
///
/// What each prefab gets, all on the ROOT object (the tag, Rigidbody and colliders must
/// share one GameObject: CollisionController reads the tag of what it hit, and
/// FurnitureDisplacementTracker only tracks children with a Rigidbody AND a Collider):
///   1. Tag - the prop's category for entity_sensitivities (chest, jar, rock, fence,
///      tree, signpost, table, bench). Missing tags are added to the project.
///   2. Colliders, by shape:
///        Trunk   - trees and signposts: one upright capsule round the base of the
///                  trunk/post, radius measured from the mesh. Canopy and boards stay
///                  collider-free (they are far above the 0.11 m Roomba).
///        Legs    - tables and benches: one box per leg/foot cluster from the floor up
///                  to the clearance height, plus one box over the whole top above it,
///                  so the Roomba can drive underneath.
///        Box     - chests and wattle panels: the mesh bounds.
///        Convex  - rocks and jars: a convex mesh collider (jar mouths are closed over).
///   3. Rigidbody - only on pushable furniture (Steve, 2026-12-18): benches, tables,
///      jars, Chest_Small, Chest_Medium. Masses sit in the living room's range
///      (chairs 1, sofa 2) - the Roomba's own mass runs 0.2-10 with Dominance.
///      Rocks, trees, wattle, signposts and Chest_Large are fixed scenery.
///   4. No EntityIdentity yet (decided 2026-12-21): collisions with glade props are
///      not reported to the Orchestrator during layout testing. Adding EntityIdentity
///      later switches reporting on.
/// </summary>
public static class GladePrefabBuilder
{
    private const string ModelFolder = "Assets/Models/Glade";
    private const string PrefabFolder = "Assets/Prefabs/Glade";

    private enum ColliderKind { Trunk, Legs, Box, Convex }

    private struct PropSpec
    {
        public string Tag;
        public ColliderKind Collider;
        public float Mass;          // 0 = static scenery (no Rigidbody)
        public float Clearance;     // Legs only: height of the clear space underneath, m

        public PropSpec(string tag, ColliderKind collider, float mass = 0f, float clearance = 0f)
        {
            Tag = tag; Collider = collider; Mass = mass; Clearance = clearance;
        }
    }

    // Clearances from the furniture spec in the Blender repo (Roomba is 0.108 m tall).
    private const float BenchClearance = 0.17f;
    private const float TableClearance = 0.27f;

    private static readonly Dictionary<string, PropSpec> Props = new Dictionary<string, PropSpec>
    {
        { "Bench_Short",  new PropSpec("bench",    ColliderKind.Legs,   1.0f,  BenchClearance) },
        { "Bench_Long",   new PropSpec("bench",    ColliderKind.Legs,   1.5f,  BenchClearance) },
        { "Table_Round",  new PropSpec("table",    ColliderKind.Legs,   1.5f,  TableClearance) },
        { "Table_Rect",   new PropSpec("table",    ColliderKind.Legs,   2.0f,  TableClearance) },
        { "Jar_Jug",      new PropSpec("jar",      ColliderKind.Convex, 0.5f) },
        { "Jar_Pot",      new PropSpec("jar",      ColliderKind.Convex, 0.75f) },
        { "Jar_Amphora",  new PropSpec("jar",      ColliderKind.Convex, 1.0f) },
        { "Chest_Small",  new PropSpec("chest",    ColliderKind.Box,    1.0f) },
        { "Chest_Medium", new PropSpec("chest",    ColliderKind.Box,    2.0f) },
        { "Chest_Large",  new PropSpec("chest",    ColliderKind.Box) },
        { "Rock_Small",   new PropSpec("rock",     ColliderKind.Convex) },
        { "Rock_Medium",  new PropSpec("rock",     ColliderKind.Convex) },
        { "Rock_Large",   new PropSpec("rock",     ColliderKind.Convex) },
        { "Wattle_A",     new PropSpec("fence",    ColliderKind.Box) },
        { "Wattle_B",     new PropSpec("fence",    ColliderKind.Box) },
        { "Wattle_C",     new PropSpec("fence",    ColliderKind.Box) },
        { "Signpost_2",   new PropSpec("signpost", ColliderKind.Trunk) },
        { "Signpost_4",   new PropSpec("signpost", ColliderKind.Trunk) },
        { "Signpost_7",   new PropSpec("signpost", ColliderKind.Trunk) },
        { "Tree_A",       new PropSpec("tree",     ColliderKind.Trunk) },
        { "Tree_B",       new PropSpec("tree",     ColliderKind.Trunk) },
        { "Tree_C",       new PropSpec("tree",     ColliderKind.Trunk) },
        { "Tree_D",       new PropSpec("tree",     ColliderKind.Trunk) },
    };

    // Trunk capsules: radius measured from vertices below this height; capsule this tall.
    private const float TrunkSampleHeight = 0.3f;
    private const float TrunkColliderHeight = 1.5f;

    // Legs: vertices closer than this (in plan view) belong to the same leg/foot.
    private const float LegClusterDistance = 0.08f;
    // Legs are sampled a little below the clearance so stretchers/rungs are excluded.
    private const float LegSampleMargin = 0.02f;

    [MenuItem("Tools/Glade/Build Prop Prefabs")]
    public static void BuildAll()
    {
        Directory.CreateDirectory(PrefabFolder);

        var report = new List<string>();
        var previewScene = EditorSceneManager.NewPreviewScene(); // keeps the open scene untouched
        try
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { ModelFolder }))
            {
                string modelPath = AssetDatabase.GUIDToAssetPath(guid);
                string name = Path.GetFileNameWithoutExtension(modelPath);
                if (!Props.TryGetValue(name, out PropSpec spec))
                {
                    report.Add($"SKIPPED {name}: not in GladePrefabBuilder.Props");
                    continue;
                }
                report.Add(BuildOne(modelPath, name, spec, previewScene));
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(previewScene);
        }

        AssetDatabase.SaveAssets();
        Debug.Log("GladePrefabBuilder: built prefabs in " + PrefabFolder + "\n" + string.Join("\n", report));
    }

    private static string BuildOne(string modelPath, string name, PropSpec spec, UnityEngine.SceneManagement.Scene scene)
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        GameObject root = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
        try
        {
            EnsureTag(spec.Tag);
            root.tag = spec.Tag;

            List<Vector3> verts = RootSpaceVertices(root);
            if (verts.Count == 0)
            {
                return $"FAILED {name}: no mesh vertices (is the mesh readable? see GladeModelPostprocessor)";
            }
            Bounds bounds = BoundsOf(verts);

            string colliderNote;
            switch (spec.Collider)
            {
                case ColliderKind.Trunk: colliderNote = AddTrunk(root, verts); break;
                case ColliderKind.Legs: colliderNote = AddLegs(root, verts, bounds, spec.Clearance); break;
                case ColliderKind.Box: colliderNote = AddBox(root, bounds); break;
                default: colliderNote = AddConvex(root); break;
            }

            if (spec.Mass > 0f)
            {
                Rigidbody rb = root.AddComponent<Rigidbody>();
                rb.mass = spec.Mass;
                rb.linearDamping = 0f;          // same as the living-room furniture
                rb.angularDamping = 0.05f;
                rb.isKinematic = false;
            }

            string outPath = $"{PrefabFolder}/{name}.prefab";
            PrefabUtility.SaveAsPrefabAsset(root, outPath, out bool ok);
            string physics = spec.Mass > 0f ? $"pushable, mass {spec.Mass}" : "static";
            return ok ? $"OK {name}: tag {spec.Tag}, {colliderNote}, {physics}"
                      : $"FAILED {name}: SaveAsPrefabAsset returned false";
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // ---------------------------------------------------------------- colliders

    private static string AddTrunk(GameObject root, List<Vector3> verts)
    {
        float radius = 0f;
        foreach (Vector3 v in verts)
        {
            if (v.y < TrunkSampleHeight)
            {
                radius = Mathf.Max(radius, new Vector2(v.x, v.z).magnitude);
            }
        }
        // The capsule's rounded bottom cap is sunk BELOW the floor (bottom at -radius),
        // so everything above the floor is a straight, full-radius vertical wall.
        // With the cap at floor level (the first version), the 0.11 m Roomba met the
        // narrower curved cap: the trunk's effective radius was much smaller, and the
        // curve acted as an inverted ramp pushing the Roomba down into the floor -
        // it could wedge between trunks and fall through (found by Steve, 2026-12-23).
        CapsuleCollider c = root.AddComponent<CapsuleCollider>();
        c.direction = 1; // Y axis
        c.radius = radius;
        float top = Mathf.Max(TrunkColliderHeight, 2f * radius);
        c.height = top + radius;                       // spans y = -radius .. top
        c.center = new Vector3(0f, (top - radius) / 2f, 0f);
        return $"trunk capsule r {radius:F3} m (cap sunk below floor)";
    }

    private static string AddLegs(GameObject root, List<Vector3> verts, Bounds bounds, float clearance)
    {
        float sampleTop = clearance - LegSampleMargin;
        var low = new List<Vector3>();
        foreach (Vector3 v in verts)
        {
            if (v.y < sampleTop) low.Add(v);
        }

        List<List<Vector3>> clusters = ClusterInPlan(low, LegClusterDistance);
        foreach (List<Vector3> cluster in clusters)
        {
            Bounds b = BoundsOf(cluster);
            BoxCollider leg = root.AddComponent<BoxCollider>();
            leg.center = new Vector3(b.center.x, clearance / 2f, b.center.z);
            leg.size = new Vector3(b.size.x, clearance, b.size.z);
        }

        BoxCollider top = root.AddComponent<BoxCollider>();
        float topHeight = bounds.max.y - clearance;
        top.center = new Vector3(bounds.center.x, clearance + topHeight / 2f, bounds.center.z);
        top.size = new Vector3(bounds.size.x, topHeight, bounds.size.z);

        return $"{clusters.Count} leg box(es) + top box, clearance {clearance:F2} m";
    }

    private static string AddBox(GameObject root, Bounds bounds)
    {
        BoxCollider c = root.AddComponent<BoxCollider>();
        c.center = bounds.center;
        c.size = bounds.size;
        return $"box {bounds.size.x:F2} x {bounds.size.y:F2} x {bounds.size.z:F2} m";
    }

    private static string AddConvex(GameObject root)
    {
        MeshFilter mf = root.GetComponentInChildren<MeshFilter>();
        // The collider must sit on the root; it reads the child's mesh, so the mesh must
        // be in root space - true for these exports (rotation 0, scale 1, origin at base).
        MeshCollider c = root.AddComponent<MeshCollider>();
        c.sharedMesh = mf.sharedMesh;
        c.convex = true;
        return "convex mesh";
    }

    // ---------------------------------------------------------------- helpers

    private static List<Vector3> RootSpaceVertices(GameObject root)
    {
        var result = new List<Vector3>();
        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue;
            foreach (Vector3 v in mf.sharedMesh.vertices)
            {
                result.Add(root.transform.InverseTransformPoint(mf.transform.TransformPoint(v)));
            }
        }
        return result;
    }

    private static Bounds BoundsOf(List<Vector3> points)
    {
        var b = new Bounds(points[0], Vector3.zero);
        foreach (Vector3 p in points) b.Encapsulate(p);
        return b;
    }

    /// <summary>Single-linkage clustering in the XZ plane (fine for a few hundred points).</summary>
    private static List<List<Vector3>> ClusterInPlan(List<Vector3> points, float distance)
    {
        int n = points.Count;
        int[] parent = new int[n];
        for (int i = 0; i < n; i++) parent[i] = i;

        int Find(int i) { while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; } return i; }

        float d2 = distance * distance;
        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                float dx = points[i].x - points[j].x, dz = points[i].z - points[j].z;
                if (dx * dx + dz * dz <= d2) parent[Find(i)] = Find(j);
            }
        }

        var groups = new Dictionary<int, List<Vector3>>();
        for (int i = 0; i < n; i++)
        {
            int r = Find(i);
            if (!groups.TryGetValue(r, out List<Vector3> g)) groups[r] = g = new List<Vector3>();
            g.Add(points[i]);
        }
        return new List<List<Vector3>>(groups.Values);
    }

    private static void EnsureTag(string tag)
    {
        var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        SerializedProperty tags = tagManager.FindProperty("tags");
        for (int i = 0; i < tags.arraySize; i++)
        {
            if (tags.GetArrayElementAtIndex(i).stringValue == tag) return;
        }
        tags.InsertArrayElementAtIndex(tags.arraySize);
        tags.GetArrayElementAtIndex(tags.arraySize - 1).stringValue = tag;
        tagManager.ApplyModifiedProperties();
        Debug.Log($"GladePrefabBuilder: added tag '{tag}' to the project.");
    }
}
