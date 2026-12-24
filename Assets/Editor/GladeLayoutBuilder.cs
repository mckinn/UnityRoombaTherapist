using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Random = System.Random;

/// <summary>
/// Builds the Glade level prefab from GladeLayoutConfig.
/// Menu: Tools > Glade > Build Glade      (creates the config asset on first use)
///       Tools > Glade > Select Layout Config
///
/// Output: Assets/Prefabs/Glade/05_Glade.prefab, with two groups under the root:
///   Generated - rebuilt from scratch on every run (floor, invisible walls, boundary,
///               forest, open-glade props, rug, exit trigger). Do not hand-edit.
///   Locked    - never touched by this builder. Move anything you place or adjust by
///               hand in here and it survives rebuilds.
///
/// Coordinates: see GladeLayoutConfig. The root's origin is the house door threshold
/// on the floor surface, +Z into the glade. In the continuous world the root sits at
/// the living room's exit door: (3.35, 0.08, 0.12), rotated 90 degrees about Y
/// (from Tools > Glade > Survey Open Scene, 2026-12-22).
///
/// Physics follows the prop prefabs (GladePrefabBuilder): no EntityIdentity anywhere,
/// so nothing here is reported to the Orchestrator yet.
/// </summary>
public static class GladeLayoutBuilder
{
    private const string ConfigPath = "Assets/Editor/GladeLayoutConfig.asset";
    private const string PrefabPath = "Assets/Prefabs/Glade/05_Glade.prefab";
    private const string PropFolder = "Assets/Prefabs/Glade";
    private const string GrassMaterialPath = "Assets/Materials/Glade/Glade_Grass.mat";

    private const string FloorTag = "Floor";
    private const string WallTag = "Structural";
    // Thick on purpose (top surface still at y = 0): a hard push down - e.g. the
    // Roomba wedged against a collider - needs far more penetration to go through
    // 0.5 m than the original 0.1 m (Roomba fell through, 2026-12-23).
    private const float FloorThickness = 0.5f;

    // ------------------------------------------------------------------ menus

    [MenuItem("Tools/Glade/Select Layout Config")]
    public static void SelectConfig()
    {
        Selection.activeObject = LoadOrCreateConfig();
        EditorGUIUtility.PingObject(Selection.activeObject);
    }

    [MenuItem("Tools/Glade/Build Glade")]
    public static void Build()
    {
        GladeLayoutConfig cfg = LoadOrCreateConfig();
        var rng = new Random(cfg.seed);
        var log = new StringBuilder($"GladeLayoutBuilder: built {PrefabPath} (seed {cfg.seed})\n");

        bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null;
        GameObject root;
        UnityEngine.SceneManagement.Scene previewScene = default;
        if (exists)
        {
            root = PrefabUtility.LoadPrefabContents(PrefabPath);
        }
        else
        {
            previewScene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            root = new GameObject("05_Glade");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, previewScene);
        }

        try
        {
            Transform old = root.transform.Find("Generated");
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            if (root.transform.Find("Locked") == null) NewChild("Locked", root.transform);

            Transform gen = NewChild("Generated", root.transform);
            gen.SetAsFirstSibling();

            var strips = BuildStrips(cfg);
            BuildFloor(cfg, strips, NewChild("Floor", gen), log);
            BuildWalls(cfg, strips, NewChild("InvisibleWalls", gen), log);

            var placed = new List<Footprint>();   // shared spacing record (props, rug)
            BuildRug(cfg, NewChild("Rug", gen), placed, log);
            BuildBoundary(cfg, rng, NewChild("Boundary", gen), log);
            BuildForest(cfg, rng, strips, NewChild("Forest", gen), log);
            BuildProps(cfg, rng, NewChild("Props", gen), placed, log);
            BuildExit(cfg, NewChild("Exit", gen), log);

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool ok);
            log.Insert(0, ok ? "" : "SAVE FAILED - ");
        }
        finally
        {
            if (exists) PrefabUtility.UnloadPrefabContents(root);
            else
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(previewScene);
            }
        }

        AssetDatabase.SaveAssets();
        Debug.Log(log.ToString());
        EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath));
    }

    // ------------------------------------------------------------------ shape

    private struct Strip { public float Z0, Z1, Half; }

    /// <summary>Half-width of the oval at z (0 outside the oval).</summary>
    private static float OvalHalf(GladeLayoutConfig cfg, float z)
    {
        float a = cfg.gladeLength / 2f, b = cfg.gladeWidth / 2f;
        if (z < 0f || z > cfg.gladeLength) return 0f;
        float t = (z - a) / a;
        return b * Mathf.Sqrt(Mathf.Max(0f, 1f - t * t));
    }

    /// <summary>Half-width of the whole floor at z: oval, forest band or exit strip.</summary>
    private static float FloorHalf(GladeLayoutConfig cfg, float z)
    {
        float h = OvalHalf(cfg, z);
        if (z >= cfg.ForestStart && z <= cfg.ForestEnd) h = Mathf.Max(h, cfg.forestWidth / 2f);
        if (z >= cfg.ForestEnd && z <= cfg.TotalLength) h = Mathf.Max(h, cfg.exitStripWidth / 2f);
        return h;
    }

    /// <summary>The floor as strips stacked along +Z. Each strip takes the wider end, so it
    /// always covers the oval inside it.</summary>
    private static List<Strip> BuildStrips(GladeLayoutConfig cfg)
    {
        var strips = new List<Strip>();
        float total = cfg.TotalLength;
        for (float z0 = 0f; z0 < total - 1e-4f; z0 += cfg.stripDepth)
        {
            float z1 = Mathf.Min(z0 + cfg.stripDepth, total);
            float half = Mathf.Max(FloorHalf(cfg, z0 + 1e-3f), FloorHalf(cfg, z1 - 1e-3f), FloorHalf(cfg, (z0 + z1) / 2f));
            half = Mathf.Max(half, cfg.doorGap / 2f);
            strips.Add(new Strip { Z0 = z0, Z1 = z1, Half = half });
        }
        return strips;
    }

    // ------------------------------------------------------------------ floor & walls

    private static void BuildFloor(GladeLayoutConfig cfg, List<Strip> strips, Transform parent, StringBuilder log)
    {
        Material grass = LoadOrCreateGrass(cfg);
        Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        float area = 0f;
        for (int i = 0; i < strips.Count; i++)
        {
            Strip s = strips[i];
            Transform t = NewChild($"Floor_{i:D2}", parent, typeof(MeshFilter), typeof(MeshRenderer), typeof(BoxCollider));
            t.gameObject.tag = FloorTag;
            t.localPosition = new Vector3(0f, -FloorThickness / 2f, (s.Z0 + s.Z1) / 2f);
            t.localScale = new Vector3(2f * s.Half, FloorThickness, s.Z1 - s.Z0);
            t.GetComponent<MeshFilter>().sharedMesh = cube;
            t.GetComponent<MeshRenderer>().sharedMaterial = grass;
            area += 2f * s.Half * (s.Z1 - s.Z0);
        }
        float ovalArea = Mathf.PI * cfg.gladeLength / 2f * cfg.gladeWidth / 2f;
        log.AppendLine($"Floor: {strips.Count} strips, {area:F0} m^2 in total " +
                       $"(open-glade oval {ovalArea:F0} m^2; living room is 44 m^2); length {cfg.TotalLength:F1} m");
    }

    /// <summary>Invisible walls round the outline of the strips, with the door gap at z = 0.</summary>
    private static void BuildWalls(GladeLayoutConfig cfg, List<Strip> strips, Transform parent, StringBuilder log)
    {
        float t = cfg.wallThickness;
        int n = 0;

        void Wall(Vector3 from, Vector3 to)
        {
            Vector3 mid = (from + to) / 2f;
            Vector3 size = new Vector3(Mathf.Abs(to.x - from.x) + t, cfg.wallHeight, Mathf.Abs(to.z - from.z) + t);
            if (size.x < 1e-3f || size.z < 1e-3f) return;
            Transform w = NewChild($"Wall_{n++:D2}", parent, typeof(BoxCollider));
            w.gameObject.tag = WallTag;
            w.localPosition = new Vector3(mid.x, cfg.wallHeight / 2f, mid.z);
            w.GetComponent<BoxCollider>().size = size;
        }

        foreach (int side in new[] { -1, 1 })
        {
            // Door end: from the door gap out to the first strip's edge.
            float h0 = strips[0].Half;
            Wall(new Vector3(side * cfg.doorGap / 2f, 0f, -t / 2f), new Vector3(side * (h0 + t / 2f), 0f, -t / 2f));

            for (int i = 0; i < strips.Count; i++)
            {
                Strip s = strips[i];
                float x = side * (s.Half + t / 2f);
                Wall(new Vector3(x, 0f, s.Z0), new Vector3(x, 0f, s.Z1));

                if (i + 1 < strips.Count && !Mathf.Approximately(s.Half, strips[i + 1].Half))
                {
                    float hMin = Mathf.Min(s.Half, strips[i + 1].Half), hMax = Mathf.Max(s.Half, strips[i + 1].Half);
                    float z = s.Z1 + (s.Half > strips[i + 1].Half ? t / 2f : -t / 2f); // outside the wider strip
                    Wall(new Vector3(side * hMin, 0f, z), new Vector3(side * (hMax + t / 2f), 0f, z));
                }
            }
        }
        // Far end (beyond the exit trigger).
        Strip last = strips[strips.Count - 1];
        Wall(new Vector3(-last.Half - t / 2f, 0f, last.Z1 + t / 2f), new Vector3(last.Half + t / 2f, 0f, last.Z1 + t / 2f));

        log.AppendLine($"Invisible walls: {n} box colliders, tag {WallTag}, {cfg.wallHeight} m high");
    }

    // ------------------------------------------------------------------ boundary

    /// <summary>Wattle panels (and some trees/rocks) along both sides of the oval, from near
    /// the door to where the forest starts.</summary>
    private static void BuildBoundary(GladeLayoutConfig cfg, Random rng, Transform parent, StringBuilder log)
    {
        float a = cfg.gladeLength / 2f, b = cfg.gladeWidth / 2f;
        float ai = a - cfg.boundaryInset, bi = b - cfg.boundaryInset;
        const float panelLength = 1.85f;
        int wattles = 0, trees = 0, rocks = 0;

        foreach (int side in new[] { -1, 1 })
        {
            Vector3? slotStart = null;
            Vector3 prev = Vector3.zero;
            float run = 0f;
            const int samples = 2000;
            for (int k = 0; k <= samples; k++)
            {
                float theta = Mathf.PI * k / samples;
                var p = new Vector3(side * bi * Mathf.Sin(theta), 0f, a - ai * Mathf.Cos(theta));
                bool inRange = p.z >= cfg.boundaryStartZ && p.z <= cfg.ForestStart;
                if (!inRange) { slotStart = null; continue; }
                if (slotStart == null) { slotStart = p; prev = p; run = 0f; continue; }

                run += Vector3.Distance(prev, p);
                prev = p;
                if (run < panelLength) continue;

                Vector3 s0 = slotStart.Value, s1 = p, mid = (s0 + s1) / 2f, dir = (s1 - s0).normalized;
                if (rng.NextDouble() < cfg.wattleFraction)
                {
                    string w = rng.NextDouble() < cfg.oldWattleFraction ? "Wattle_C" : (rng.Next(2) == 0 ? "Wattle_A" : "Wattle_B");
                    float yaw = Mathf.Atan2(-dir.z, dir.x) * Mathf.Rad2Deg; // panel length is local X
                    if (Place(w, parent, mid, yaw)) wattles++;
                }
                else
                {
                    // Push the tree a little outward, toward the wall.
                    Vector3 outward = new Vector3(side, 0f, 0f) * 0.3f;
                    if (Place(Pick(cfg.forestTrees, rng), parent, mid + outward, (float)rng.NextDouble() * 360f)) trees++;
                    if (rng.NextDouble() < 0.5 && cfg.forestRocks.Count > 0)
                    {
                        Vector3 along = dir * (float)(rng.NextDouble() - 0.5) * 1.2f;
                        if (Place(Pick(cfg.forestRocks, rng), parent, mid + along - outward, (float)rng.NextDouble() * 360f)) rocks++;
                    }
                }
                slotStart = p;
                run = 0f;
            }
        }
        log.AppendLine($"Boundary: {wattles} wattle panels, {trees} trees, {rocks} rocks");
    }

    // ------------------------------------------------------------------ forest

    private static void BuildForest(GladeLayoutConfig cfg, Random rng, List<Strip> strips, Transform parent, StringBuilder log)
    {
        // The clear path: forest entry (glade side) -> random bends -> exit strip.
        var path = new List<Vector2>();
        float margin = cfg.forestWidth / 2f - cfg.pathWidth;
        path.Add(new Vector2(Lerp(rng, -margin, margin), cfg.ForestStart - 0.5f));
        for (int i = 1; i <= cfg.pathWaypoints; i++)
        {
            float z = Mathf.Lerp(cfg.ForestStart, cfg.ForestEnd, (float)i / (cfg.pathWaypoints + 1));
            path.Add(new Vector2(Lerp(rng, -margin, margin), z));
        }
        path.Add(new Vector2(0f, cfg.ForestEnd + 0.5f));

        var items = new List<Footprint>();
        int trees = 0, rocks = 0;
        for (int attempt = 0; attempt < cfg.forestAttempts; attempt++)
        {
            float z = Lerp(rng, cfg.ForestStart + 0.2f, cfg.ForestEnd - 0.2f);
            float half = HalfAt(strips, z) - 0.3f;
            float x = Lerp(rng, -half, half);

            bool rock = cfg.forestRocks.Count > 0 && rng.NextDouble() < cfg.forestRockFraction;
            string name = rock ? Pick(cfg.forestRocks, rng) : Pick(cfg.forestTrees, rng);
            GameObject prefab = LoadProp(name);
            if (prefab == null) continue;
            float r = FootprintRadius(prefab);

            var pos = new Vector2(x, z);
            if (DistanceToPath(pos, path) - r < cfg.pathWidth / 2f) continue;
            if (!Clear(items, pos, r, cfg.forestMinGap)) continue;

            items.Add(new Footprint { Pos = pos, Radius = r });
            Place(name, parent, new Vector3(x, 0f, z), (float)rng.NextDouble() * 360f);
            if (rock) rocks++; else trees++;
        }

        var pts = new StringBuilder();
        foreach (Vector2 p in path) pts.Append($"({p.x:F1}, {p.y:F1}) ");
        log.AppendLine($"Forest: z {cfg.ForestStart:F1}-{cfg.ForestEnd:F1}, {trees} trees, {rocks} rocks, " +
                       $"min gap {cfg.forestMinGap} m; clear path {cfg.pathWidth} m wide through (x, z): {pts}");
    }

    // ------------------------------------------------------------------ rug, props, exit

    private static void BuildRug(GladeLayoutConfig cfg, Transform parent, List<Footprint> placed, StringBuilder log)
    {
        GameObject rug = AssetDatabase.LoadAssetAtPath<GameObject>(cfg.rugPrefabPath);
        if (rug == null)
        {
            log.AppendLine($"Rug: NOT FOUND at {cfg.rugPrefabPath} - skipped");
            return;
        }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(rug, parent);
        go.transform.localPosition = new Vector3(0f, 0f, cfg.rugDistance);
        // The rug is the glade's landmark (SessionManager.landmarkIdentity), as in the
        // living room: tag "rug" and an EntityIdentity. It has no collider, so this adds
        // no collision reporting.
        go.tag = "rug";
        if (go.GetComponent<EntityIdentity>() == null) go.AddComponent<EntityIdentity>();
        placed.Add(new Footprint { Pos = new Vector2(0f, cfg.rugDistance), Radius = 1f });
        log.AppendLine($"Rug: {rug.name} at z {cfg.rugDistance} (landmark: tag rug + EntityIdentity)");
    }

    private static void BuildProps(GladeLayoutConfig cfg, Random rng, Transform parent, List<Footprint> placed, StringBuilder log)
    {
        float a = cfg.gladeLength / 2f, b = cfg.gladeWidth / 2f;
        float ai = a - cfg.propInset, bi = b - cfg.propInset;
        float zMin = cfg.rugDistance + 1.5f, zMax = cfg.ForestStart - 1f;
        var missed = new List<string>();
        int count = 0;

        foreach (GladeLayoutConfig.PropCount pc in cfg.props)
        {
            GameObject prefab = LoadProp(pc.prefab);
            if (prefab == null) { missed.Add($"{pc.prefab} (no prefab)"); continue; }
            float r = FootprintRadius(prefab);
            for (int n = 0; n < pc.count; n++)
            {
                bool done = false;
                for (int attempt = 0; attempt < 300 && !done; attempt++)
                {
                    float x = Lerp(rng, -bi, bi), z = Lerp(rng, zMin, zMax);
                    float ex = x / bi, ez = (z - a) / ai;
                    if (ex * ex + ez * ez > 1f) continue;
                    var pos = new Vector2(x, z);
                    if (!Clear(placed, pos, r, cfg.propClearance)) continue;
                    placed.Add(new Footprint { Pos = pos, Radius = r });
                    Place(pc.prefab, parent, new Vector3(x, 0f, z), (float)rng.NextDouble() * 360f);
                    count++;
                    done = true;
                }
                if (!done) missed.Add(pc.prefab);
            }
        }
        log.AppendLine($"Props: {count} placed in the open glade" +
                       (missed.Count > 0 ? $"; NOT placed (no room or no prefab): {string.Join(", ", missed)}" : ""));
    }

    private static void BuildExit(GladeLayoutConfig cfg, Transform parent, StringBuilder log)
    {
        Transform t = NewChild("ExitToNowhere", parent, typeof(BoxCollider));
        var box = t.GetComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(cfg.exitStripWidth, 1f, 1f);
        t.localPosition = new Vector3(0f, 0.5f, cfg.TotalLength - 0.75f);
        t.gameObject.AddComponent<GladeExitTrigger>();
        log.AppendLine($"Exit to nowhere: trigger at z {cfg.TotalLength - 0.75f:F1} (logs only)");
    }

    // ------------------------------------------------------------------ helpers

    private struct Footprint { public Vector2 Pos; public float Radius; }

    private static bool Clear(List<Footprint> items, Vector2 pos, float r, float gap)
    {
        foreach (Footprint f in items)
        {
            if (Vector2.Distance(f.Pos, pos) < f.Radius + r + gap) return false;
        }
        return true;
    }

    private static float DistanceToPath(Vector2 p, List<Vector2> path)
    {
        float best = float.MaxValue;
        for (int i = 0; i + 1 < path.Count; i++)
        {
            Vector2 a = path[i], b = path[i + 1], ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            best = Mathf.Min(best, Vector2.Distance(p, a + t * ab));
        }
        return best;
    }

    private static float HalfAt(List<Strip> strips, float z)
    {
        foreach (Strip s in strips) if (z >= s.Z0 && z <= s.Z1) return s.Half;
        return 0f;
    }

    /// <summary>Plan-view radius of a prop prefab, from its colliders: the trunk radius for
    /// trunk-only props (trees, signposts), otherwise half the diagonal of the colliders' extent.</summary>
    private static float FootprintRadius(GameObject prefab)
    {
        Collider[] cols = prefab.GetComponents<Collider>();
        if (cols.Length == 1 && cols[0] is CapsuleCollider cap) return cap.radius;

        Bounds? all = null;
        foreach (Collider c in cols)
        {
            Bounds b;
            if (c is BoxCollider bc) b = new Bounds(bc.center, bc.size);
            else if (c is CapsuleCollider cc) b = new Bounds(cc.center, new Vector3(2f * cc.radius, cc.height, 2f * cc.radius));
            else if (c is MeshCollider mc && mc.sharedMesh != null) b = mc.sharedMesh.bounds;
            else continue;
            if (all.HasValue) { Bounds u = all.Value; u.Encapsulate(b); all = u; } else all = b;
        }
        if (!all.HasValue) return 0.5f;
        return 0.5f * new Vector2(all.Value.size.x, all.Value.size.z).magnitude;
    }

    private static readonly Dictionary<string, GameObject> PropCache = new Dictionary<string, GameObject>();

    private static GameObject LoadProp(string name)
    {
        if (!PropCache.TryGetValue(name, out GameObject go) || go == null)
        {
            go = AssetDatabase.LoadAssetAtPath<GameObject>($"{PropFolder}/{name}.prefab");
            PropCache[name] = go;
        }
        return go;
    }

    private static bool Place(string name, Transform parent, Vector3 localPos, float yaw)
    {
        GameObject prefab = LoadProp(name);
        if (prefab == null) return false;
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        return true;
    }

    private static Transform NewChild(string name, Transform parent, params Type[] components)
    {
        var go = new GameObject(name, components);
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    private static string Pick(List<string> list, Random rng) => list[rng.Next(list.Count)];

    private static float Lerp(Random rng, float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);

    private static GladeLayoutConfig LoadOrCreateConfig()
    {
        var cfg = AssetDatabase.LoadAssetAtPath<GladeLayoutConfig>(ConfigPath);
        if (cfg != null) return cfg;
        cfg = ScriptableObject.CreateInstance<GladeLayoutConfig>();
        AssetDatabase.CreateAsset(cfg, ConfigPath);
        AssetDatabase.SaveAssets();
        Debug.Log($"GladeLayoutBuilder: created {ConfigPath} with default settings.");
        return cfg;
    }

    private static Material LoadOrCreateGrass(GladeLayoutConfig cfg)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(GrassMaterialPath);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, GrassMaterialPath);
        }
        mat.SetColor("_BaseColor", cfg.floorColour);
        mat.SetFloat("_Smoothness", 0.1f);
        EditorUtility.SetDirty(mat);
        return mat;
    }
}
