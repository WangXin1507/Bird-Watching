using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Moves terrain "tree" instances that are really grass into a terrain detail layer.
/// Tools > Terrain > Convert Grass Trees To Details
/// Select the Terrain first (or it uses the active terrain). Undoable.
/// If the grass trees were already removed by an earlier run, the positions are read back from a
/// "*_BeforeGrassConvert" backup TerrainData instead.
/// </summary>
public static class ConvertGrassTreesToDetails
{
    const string GrassNameHint = "UNS_Grass";
    const string BackupSuffix = "_BeforeGrassConvert";

    [MenuItem("Tools/Terrain/Convert Grass Trees To Details")]
    static void Convert()
    {
        Terrain terrain = Selection.activeGameObject ? Selection.activeGameObject.GetComponent<Terrain>() : null;
        if (terrain == null) terrain = Terrain.activeTerrain;
        if (terrain == null || terrain.terrainData == null)
        {
            EditorUtility.DisplayDialog("Convert Grass", "No terrain found. Select the Terrain and try again.", "OK");
            return;
        }

        TerrainData td = terrain.terrainData;
        DetailPrototype[] detailProtos = td.detailPrototypes;

        int detailIndex = -1;
        for (int d = 0; d < detailProtos.Length; d++)
            if (detailProtos[d].prototype != null && detailProtos[d].prototype.name.Contains(GrassNameHint)) { detailIndex = d; break; }
        if (detailIndex < 0)
        {
            EditorUtility.DisplayDialog("Convert Grass", $"No detail layer using a '{GrassNameHint}' mesh was found.", "OK");
            return;
        }
        GameObject grassPrefab = detailProtos[detailIndex].prototype;

        // Source of grass positions: this terrain, or a backup if they're already gone.
        TerrainData source = td;
        List<Vector3> grassPositions = GetGrassPositions(td, grassPrefab, out int treeProtoIndex);
        if (grassPositions.Count == 0)
        {
            source = FindBestBackup(grassPrefab, out grassPositions);
            if (source == null)
            {
                EditorUtility.DisplayDialog("Convert Grass", "No grass trees on this terrain and no backup with grass trees was found.", "OK");
                return;
            }
        }

        string fromText = source == td ? "this terrain" : $"backup '{source.name}'";
        if (!EditorUtility.DisplayDialog("Convert Grass",
                $"Rebuild detail layer {detailIndex} ('{grassPrefab.name}') from {grassPositions.Count} grass tree positions in {fromText}?\n\n" +
                "The terrain's scatter mode will be set to Instance Count and the existing contents of that detail layer replaced.",
                "Convert", "Cancel"))
            return;

        // Backup only when we're about to remove trees from this terrain.
        if (source == td)
        {
            string path = AssetDatabase.GetAssetPath(td);
            if (!string.IsNullOrEmpty(path))
                AssetDatabase.CopyAsset(path, AssetDatabase.GenerateUniqueAssetPath(path.Replace(".asset", BackupSuffix + ".asset")));
        }

        Undo.RegisterCompleteObjectUndo(td, "Convert Grass Trees To Details");

        // One value = one grass instance per cell.
        td.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);

        // Random placement inside each cell instead of a grid.
        detailProtos[detailIndex].positionJitter = 1f;
        td.detailPrototypes = detailProtos;

        int w = td.detailWidth, h = td.detailHeight;
        var layer = new int[h, w]; // [y(z), x], starts empty so re-running doesn't stack
        foreach (Vector3 p in grassPositions)
        {
            int x = Mathf.Clamp(Mathf.FloorToInt(p.x * w), 0, w - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt(p.z * h), 0, h - 1);
            layer[y, x] = Mathf.Min(layer[y, x] + 1, 255);
        }
        td.SetDetailLayer(0, 0, detailIndex, layer);

        // Remove grass trees from this terrain (no-op if they're already gone).
        if (treeProtoIndex >= 0)
        {
            var kept = new List<TreeInstance>();
            foreach (var t in td.treeInstances) if (t.prototypeIndex != treeProtoIndex) kept.Add(t);
            td.SetTreeInstances(kept.ToArray(), false);
        }

        EditorUtility.SetDirty(td);
        AssetDatabase.SaveAssets();
        terrain.Flush();

        Debug.Log($"[ConvertGrassTreesToDetails] Wrote {grassPositions.Count} grass instances into detail layer {detailIndex} " +
                  $"({w}x{h} cells, Instance Count mode, jitter 1). Source: {fromText}.");
    }

    static List<Vector3> GetGrassPositions(TerrainData data, GameObject grassPrefab, out int protoIndex)
    {
        protoIndex = -1;
        TreePrototype[] protos = data.treePrototypes;
        for (int t = 0; t < protos.Length; t++)
        {
            GameObject pf = protos[t].prefab;
            if (pf != null && (pf == grassPrefab || pf.name.Contains(GrassNameHint))) { protoIndex = t; break; }
        }
        var result = new List<Vector3>();
        if (protoIndex < 0) return result;
        foreach (var inst in data.treeInstances)
            if (inst.prototypeIndex == protoIndex) result.Add(inst.position);
        return result;
    }

    static TerrainData FindBestBackup(GameObject grassPrefab, out List<Vector3> positions)
    {
        positions = new List<Vector3>();
        TerrainData best = null;
        foreach (string guid in AssetDatabase.FindAssets("t:TerrainData " + BackupSuffix))
        {
            var data = AssetDatabase.LoadAssetAtPath<TerrainData>(AssetDatabase.GUIDToAssetPath(guid));
            if (data == null) continue;
            var p = GetGrassPositions(data, grassPrefab, out _);
            if (p.Count > positions.Count) { positions = p; best = data; }
        }
        return best;
    }
}
