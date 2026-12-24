using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Settings for Tools > Glade > Build Glade (GladeLayoutBuilder). Edit the asset
/// Assets/Editor/GladeLayoutConfig.asset in the Inspector, then re-run Build Glade.
///
/// Glade coordinates (local to the 05_Glade prefab root):
///   origin = the house door threshold, on the floor surface (y = 0 is the floor top);
///   +Z     = away from the house, into the glade; X = across.
/// Along +Z: door neck -> open glade (an oval) -> forest band -> exit strip.
/// All distances in metres. The Roomba is 0.62 m across.
/// </summary>
public class GladeLayoutConfig : ScriptableObject
{
    [Serializable]
    public class PropCount
    {
        public string prefab;
        public int count;
        public PropCount(string prefab, int count) { this.prefab = prefab; this.count = count; }
    }

    [Header("Random seed - same seed + same settings = same layout")]
    public int seed = 12345;

    [Header("Open glade: an oval starting at the door")]
    [Tooltip("Length of the oval along +Z (away from the door).")]
    public float gladeLength = 15f;
    [Tooltip("Width of the oval across X at its widest.")]
    public float gladeWidth = 11f;
    [Tooltip("Width of the opening at the door (the house's door is 2 m).")]
    public float doorGap = 2f;
    [Tooltip("Depth of each floor rectangle; the oval is built from strips this deep.")]
    public float stripDepth = 1f;
    public Color floorColour = new Color(0.36f, 0.55f, 0.22f);

    [Header("Boundary along the oval's sides (inside an invisible wall)")]
    [Tooltip("How far inside the floor edge the wattle/trees stand.")]
    public float boundaryInset = 0.3f;
    [Tooltip("Boundary starts this far from the door.")]
    public float boundaryStartZ = 1f;
    [Range(0f, 1f), Tooltip("Share of boundary slots that get a wattle panel; the rest get a tree (and sometimes a rock).")]
    public float wattleFraction = 0.7f;
    [Range(0f, 1f), Tooltip("Share of wattle panels that are the leaning, 'old' Wattle_C.")]
    public float oldWattleFraction = 0.15f;
    public float wallHeight = 1f;
    public float wallThickness = 0.2f;

    [Header("Forest band across the far end")]
    [Tooltip("How far the forest overlaps back into the end of the oval.")]
    public float forestOverlap = 2f;
    public float forestDepth = 4.5f;
    public float forestWidth = 8f;
    [Tooltip("Minimum clear space between neighbouring trunks/rocks. Below 0.62 the Roomba can't pass that gap.")]
    public float forestMinGap = 0.3f;
    [Tooltip("Placement attempts; more = denser, closer to the minimum gap everywhere.")]
    public int forestAttempts = 4000;
    [Range(0f, 1f)]
    public float forestRockFraction = 0.15f;
    public List<string> forestTrees = new List<string> { "Tree_A", "Tree_B", "Tree_C", "Tree_D" };
    public List<string> forestRocks = new List<string> { "Rock_Small", "Rock_Medium" };

    [Header("The clear path through the forest")]
    [Tooltip("Clear width of the path (2.5 Roomba widths by default).")]
    public float pathWidth = 1.5f;
    [Tooltip("Random bends between the forest entry and the exit strip.")]
    public int pathWaypoints = 2;

    [Header("Exit to nowhere, beyond the forest")]
    public float exitStripLength = 2f;
    public float exitStripWidth = 2f;

    [Header("Rug just inside the door")]
    public string rugPrefabPath = "Assets/Prefabs/Bedroom/RugDoorMat_Green.prefab";
    public float rugDistance = 1.5f;

    [Header("Props scattered in the open glade")]
    [Tooltip("Keep props this far inside the oval's edge.")]
    public float propInset = 1.5f;
    [Tooltip("Minimum clear space between props (and from the rug).")]
    public float propClearance = 1f;
    public List<PropCount> props = new List<PropCount>
    {
        new PropCount("Table_Rect", 1), new PropCount("Table_Round", 1),
        new PropCount("Bench_Long", 2), new PropCount("Bench_Short", 1),
        new PropCount("Chest_Small", 1), new PropCount("Chest_Medium", 1), new PropCount("Chest_Large", 1),
        new PropCount("Jar_Pot", 2), new PropCount("Jar_Amphora", 1), new PropCount("Jar_Jug", 1),
        new PropCount("Signpost_2", 1), new PropCount("Signpost_4", 1),
        new PropCount("Rock_Small", 1), new PropCount("Rock_Medium", 1), new PropCount("Rock_Large", 1),
    };

    // ---- derived positions along Z ----
    public float ForestStart => gladeLength - forestOverlap;
    public float ForestEnd => ForestStart + forestDepth;
    public float TotalLength => ForestEnd + exitStripLength;
}
