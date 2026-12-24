using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Creates a throwaway scene for driving the Roomba round the Glade.
/// Menu: Tools > Glade > Create Test Scene
///
/// Copies Assets/Scenes/TherapyIntegrationSource.unity to Assets/Scenes/GladeTest.unity
/// (the source scene is never modified; GladeTest is git-ignored, like every scene but
/// the source) and then, in the copy:
///   1. Places 05_Glade where it will sit in the continuous world - at the living
///      room's exit door: (3.35, 0.08, 0.12), rotated 90 degrees about Y.
///   2. Repoints every script link into the living room before deleting it:
///        floorsAndWalls  (ArenaCoverageController, DirtScatterer) -> the glade
///        furnitureRoot   (FurnitureDisplacementTracker)          -> Generated/Props
///        landmarkIdentity (SessionManager)                       -> the glade rug
///      Any other link into the room is set to None and listed in the report.
///   3. Deletes the living room and the old Gems group, and switches off the grey
///      backdrop box (Environment/Cube), which overlaps the glade.
///   4. Closes the glade's door gap (nothing behind it here): an invisible wall plus
///      one wattle panel.
///   5. Moves the Roomba onto the glade side of the door, facing in.
///   6. Switches dirt off (DirtScatterer, DirtProgressReporter disabled).
///   7. Aims Main Camera at the glade and gives it RoombaChaseCamera (C toggles a
///      low chase view behind the Roomba).
/// Re-running replaces GladeTest.unity (it asks first).
///
/// Re-run it after Build Glade to pick up a new layout? Not needed: the scene holds
/// a prefab instance, so a rebuilt 05_Glade shows up in GladeTest automatically.
/// </summary>
public static class GladeTestSceneBuilder
{
    private const string SourceScene = "Assets/Scenes/TherapyIntegrationSource.unity";
    private const string TestScene = "Assets/Scenes/GladeTest.unity";
    private const string GladePrefab = "Assets/Prefabs/Glade/05_Glade.prefab";
    private const string StandInWattle = "Assets/Prefabs/Glade/Wattle_B.prefab";

    // From Tools > Glade > Survey Open Scene (2026-12-22): exit door in the east wall,
    // opening centred on z = 0.12, wall face at x = 3.35, floor top at y = 0.08, facing +X.
    private static readonly Vector3 DoorThreshold = new Vector3(3.35f, 0.08f, 0.12f);
    private static readonly Quaternion GladeRotation = Quaternion.Euler(0f, 90f, 0f);
    private const float RoombaStartInside = 3f;   // metres into the glade from the door

    [MenuItem("Tools/Glade/Create Test Scene")]
    public static void Create()
    {
        GameObject gladeAsset = AssetDatabase.LoadAssetAtPath<GameObject>(GladePrefab);
        if (gladeAsset == null)
        {
            EditorUtility.DisplayDialog("Create Test Scene", $"{GladePrefab} not found - run Tools > Glade > Build Glade first.", "OK");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (File.Exists(TestScene))
        {
            if (!EditorUtility.DisplayDialog("Create Test Scene", $"{TestScene} exists. Replace it?", "Replace", "Cancel")) return;
            AssetDatabase.DeleteAsset(TestScene);
        }
        if (!AssetDatabase.CopyAsset(SourceScene, TestScene))
        {
            Debug.LogError($"GladeTestSceneBuilder: could not copy {SourceScene} to {TestScene}");
            return;
        }

        Scene scene = EditorSceneManager.OpenScene(TestScene, OpenSceneMode.Single);
        var log = new StringBuilder($"GladeTestSceneBuilder: created {TestScene}\n");

        GameObject room = FindInScene(scene, "03_Living_Room");
        if (room == null)
        {
            Debug.LogError("GladeTestSceneBuilder: 03_Living_Room not found in the copied scene - stopping.");
            return;
        }

        // 1. The glade at the door.
        var glade = (GameObject)PrefabUtility.InstantiatePrefab(gladeAsset, scene);
        glade.transform.SetPositionAndRotation(DoorThreshold, GladeRotation);
        Transform props = glade.transform.Find("Generated/Props");
        Transform rugGroup = glade.transform.Find("Generated/Rug");
        EntityIdentity rug = rugGroup != null ? rugGroup.GetComponentInChildren<EntityIdentity>() : null;
        log.AppendLine($"Glade placed at {DoorThreshold}, rotated 90 deg about Y");
        if (rug == null) log.AppendLine("  WARNING: glade rug has no EntityIdentity - re-run Tools > Glade > Build Glade first, then this.");

        // 2. Repoint links into the room.
        var roomTransforms = new HashSet<Transform>(room.GetComponentsInChildren<Transform>(true));
        foreach (MonoBehaviour mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (mb == null || roomTransforms.Contains(mb.transform)) continue;
            var so = new SerializedObject(mb);
            SerializedProperty p = so.GetIterator();
            bool changed = false;
            while (p.Next(true))
            {
                if (p.propertyType != SerializedPropertyType.ObjectReference || p.objectReferenceValue == null) continue;
                Transform target = p.objectReferenceValue is Component c ? c.transform
                                 : p.objectReferenceValue is GameObject g ? g.transform : null;
                if (target == null || !roomTransforms.Contains(target)) continue;

                Object replacement = null;
                switch (p.name)
                {
                    case "floorsAndWalls": replacement = glade.transform; break;
                    case "furnitureRoot": replacement = props; break;
                    case "landmarkIdentity": replacement = rug; break;
                }
                p.objectReferenceValue = replacement;
                changed = true;
                string to = replacement != null ? replacement.name : "None";
                log.AppendLine($"  {mb.GetType().Name}.{p.name} ({PathOf(mb.transform)}): {target.name} -> {to}" +
                               (replacement == null && p.name != "egressExitDetector" ? "   <- UNHANDLED, check this" : ""));
            }
            if (changed) so.ApplyModifiedPropertiesWithoutUndo();
        }

        // 3. Remove the room and the old gems.
        Object.DestroyImmediate(room);
        GameObject gems = FindInScene(scene, "Gems");
        if (gems != null) { Object.DestroyImmediate(gems); log.AppendLine("Removed 03_Living_Room and Gems"); }
        else log.AppendLine("Removed 03_Living_Room (no Gems group found)");

        // 3b. Switch off the living room's grey-grid backdrop: Environment/Cube, a solid
        // 30 x 10 x 30 m box centred on the house (x, z -15..15). The glade runs out to
        // x ~22.9, so the box hid the glade floor inside it and its wall at x = 15 cut
        // across the glade (confirmed 2026-12-22). The glade's own invisible walls enclose
        // everything here. The continuous world will need a bigger or different backdrop.
        GameObject env = FindInScene(scene, "Environment");
        Transform backdrop = env != null ? env.transform.Find("Cube") : null;
        if (backdrop != null) { backdrop.gameObject.SetActive(false); log.AppendLine("Environment/Cube (grey backdrop box) switched off"); }
        else log.AppendLine("Environment/Cube not found - nothing switched off");

        // 4. Close the door gap.
        var standIn = new GameObject("HouseStandIn (test scene only)");
        SceneManager.MoveGameObjectToScene(standIn, scene);
        standIn.transform.SetParent(glade.transform, false);
        var wall = new GameObject("InvisibleWall", typeof(BoxCollider));
        wall.tag = "Structural";
        wall.transform.SetParent(standIn.transform, false);
        wall.transform.localPosition = new Vector3(0f, 0.5f, -0.1f);
        wall.GetComponent<BoxCollider>().size = new Vector3(2.4f, 1f, 0.2f);
        GameObject wattleAsset = AssetDatabase.LoadAssetAtPath<GameObject>(StandInWattle);
        if (wattleAsset != null)
        {
            var wattle = (GameObject)PrefabUtility.InstantiatePrefab(wattleAsset, standIn.transform);
            wattle.transform.localPosition = new Vector3(0f, 0f, -0.15f);
        }
        log.AppendLine("Door gap closed: invisible wall + Wattle_B");

        // 5. Roomba onto the glade side of the door.
        CollisionController roomba = Object.FindFirstObjectByType<CollisionController>(FindObjectsInactive.Include);
        if (roomba != null)
        {
            Transform r = roomba.transform.root;
            Vector3 p = DoorThreshold + GladeRotation * new Vector3(0f, 0f, RoombaStartInside);
            r.SetPositionAndRotation(new Vector3(p.x, r.position.y, p.z), GladeRotation);
            log.AppendLine($"Roomba '{r.name}' moved to {r.position}, facing into the glade");
        }
        else log.AppendLine("Roomba (CollisionController) NOT found - not moved");

        // 6. Dirt off.
        int dirtOff = 0;
        foreach (DirtScatterer d in Object.FindObjectsByType<DirtScatterer>(FindObjectsInactive.Include, FindObjectsSortMode.None)) { d.enabled = false; dirtOff++; }
        foreach (DirtProgressReporter d in Object.FindObjectsByType<DirtProgressReporter>(FindObjectsInactive.Include, FindObjectsSortMode.None)) { d.enabled = false; dirtOff++; }
        log.AppendLine($"Dirt off: {dirtOff} component(s) disabled");

        // 7. Main Camera over the glade.
        GameObject cam = FindInScene(scene, "Main Camera");
        if (cam != null)
        {
            Vector3 centre = DoorThreshold + GladeRotation * new Vector3(0f, 0f, 9.75f); // half the glade's length
            cam.transform.position = centre + new Vector3(0f, 13f, -11f);
            cam.transform.LookAt(centre);
            if (cam.GetComponent<RoombaChaseCamera>() == null) cam.AddComponent<RoombaChaseCamera>();
            log.AppendLine($"Main Camera aimed at the glade centre {centre}; RoombaChaseCamera added (C toggles chase view)");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log(log.ToString());
    }

    private static GameObject FindInScene(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == name) return root;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == name) return t.gameObject;
            }
        }
        return null;
    }

    private static string PathOf(Transform t)
    {
        string p = t.name;
        while (t.parent != null) { t = t.parent; p = t.name + "/" + p; }
        return p;
    }
}
