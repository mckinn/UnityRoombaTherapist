using UnityEditor;
using UnityEngine;

/// <summary>
/// Import settings, as code, for the Blender-made Glade props.
///
/// Applies to every model under Assets/Models/Glade/ - nothing else in the
/// project is touched. Runs every time Unity (re)imports one of those files,
/// so the settings below always win: a change made by hand in the Inspector
/// for a Glade model will be overwritten on the next reimport. Change this
/// file instead.
///
/// What it enforces (the "Part B" steps from the first chest import test):
///   1. Scale 1 with Convert Units on - the FBX files are exported in metres,
///      1 Blender metre = 1 Unity unit.
///   2. Normals imported from the file - keeps the flat-shaded, low-poly look.
///   3. No mesh colliders - colliders are added deliberately on the prefabs
///      (GladePrefabBuilder); meshes kept readable so that builder can measure them.
///   4. No rig, no animation, no cameras or lights - these are static props.
///   5. The FBX's placeholder material "VertexColour" remapped to
///      Glade_VertexColour (the VertexColourLit Shader Graph), which reads the
///      per-face vertex colours baked in Blender.
///
/// Source of the FBX files: C:\Users\Stella\GitHub\Blender\Exports (built by
/// Tools/export_fbx.py in the Blender repo), copied here by hand.
/// </summary>
public class GladeModelPostprocessor : AssetPostprocessor
{
    private const string GladeModelFolder = "Assets/Models/Glade/";
    private const string GladeMaterialPath = "Assets/Materials/Glade/Glade_VertexColour.mat";

    // The single material name every Blender export carries (a placeholder
    // with no textures - the colour lives in the vertex colours).
    private const string SourceMaterialName = "VertexColour";

    private void OnPreprocessModel()
    {
        if (!assetPath.StartsWith(GladeModelFolder))
        {
            return;
        }

        ModelImporter importer = (ModelImporter)assetImporter;

        // 1. Scale
        importer.globalScale = 1f;
        importer.useFileScale = true; // "Convert Units" in the Inspector

        // 2. Normals
        importer.importNormals = ModelImporterNormals.Import;

        // 3. Colliders
        importer.addCollider = false;

        // 3b. Readable meshes: GladePrefabBuilder reads the vertices to size colliders
        // (trunk radius, leg positions). These meshes are tiny, so the cost is negligible.
        importer.isReadable = true;

        // 4. Static prop - nothing animated or rigged
        importer.animationType = ModelImporterAnimationType.None;
        importer.importAnimation = false;
        importer.importBlendShapes = false;
        importer.importCameras = false;
        importer.importLights = false;

        // 5. Material remap. Declaring the dependency makes Unity reimport the
        // Glade models if the material asset is created or replaced later.
        context.DependsOnSourceAsset(GladeMaterialPath);
        Material gladeMaterial = AssetDatabase.LoadAssetAtPath<Material>(GladeMaterialPath);
        if (gladeMaterial == null)
        {
            Debug.LogWarning($"GladeModelPostprocessor: material not found at {GladeMaterialPath} - " +
                             $"'{assetPath}' will import with its placeholder material and look white/grey.");
            return;
        }

        importer.AddRemap(
            new AssetImporter.SourceAssetIdentifier(typeof(Material), SourceMaterialName),
            gladeMaterial);
    }
}
