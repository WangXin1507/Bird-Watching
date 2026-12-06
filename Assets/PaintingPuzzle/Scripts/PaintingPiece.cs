using UnityEngine;

/// <summary>
/// One torn piece on the desk. Created at runtime by PaintingPuzzle.
/// Offset is where the painting's centre would be if this piece were placed correctly,
/// in the puzzle board's local XZ plane. Two neighbours fit when their offsets match.
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider))]
public class PaintingPiece : MonoBehaviour
{
    private static readonly int HealID = Shader.PropertyToID("_Heal");
    private static readonly int PaintingTexID = Shader.PropertyToID("_PaintingTex");
    private static readonly int RevealID = Shader.PropertyToID("_progress");
    private static readonly int RevealMinID = Shader.PropertyToID("_RevealMin");
    private static readonly int RevealMaxID = Shader.PropertyToID("_RevealMax");

    public PaintingPuzzle Puzzle { get; private set; }
    public Vector2Int Cell { get; private set; }
    /// <summary>Piece centre relative to the painting centre (board local XZ).</summary>
    public Vector2 Centroid { get; private set; }

    public Vector2 Offset;
    public int Group;
    public int SortOrder;

    private MeshRenderer meshRenderer;
    private MeshCollider meshCollider;
    private MaterialPropertyBlock block;

    public Vector2 WorldCentre => Offset + Centroid;

    public void Init(PaintingPuzzle puzzle, Vector2Int cell, Vector2 centroid, Mesh mesh, Material material, Texture painting, int group)
    {
        Puzzle = puzzle;
        Cell = cell;
        Centroid = centroid;
        Group = group;
        SortOrder = group;

        GetComponent<MeshFilter>().sharedMesh = mesh;
        meshRenderer = GetComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = material;
        meshCollider = GetComponent<MeshCollider>();
        meshCollider.sharedMesh = mesh;
        block = new MaterialPropertyBlock();
        // Each puzzle can show its own painting while sharing one material.
        if (painting != null) block.SetTexture(PaintingTexID, painting);
        // The fade-in runs bottom to top across this piece's own slice of the painting.
        float vMin = 1f, vMax = 0f;
        foreach (Vector2 uv in mesh.uv) { vMin = Mathf.Min(vMin, uv.y); vMax = Mathf.Max(vMax, uv.y); }
        block.SetFloat(RevealMinID, vMin);
        block.SetFloat(RevealMaxID, vMax);
        block.SetFloat(RevealID, 1f);
        meshRenderer.SetPropertyBlock(block);
        SetHeal(0f);
    }

    public bool IsNeighbourOf(PaintingPiece other)
    {
        Vector2Int d = other.Cell - Cell;
        return Mathf.Abs(d.x) + Mathf.Abs(d.y) == 1;
    }

    /// <summary>Moves the transform to Offset, stacked by SortOrder so overlapping pieces don't z-fight.</summary>
    public void ApplyPose(float baseHeight, float layerStep, float lift)
    {
        transform.localPosition = new Vector3(Offset.x, baseHeight + SortOrder * layerStep + lift, Offset.y);
        transform.localRotation = Quaternion.identity;
    }

    // Where the piece lies in the board's pile before its puzzle starts (board local XZ, height, yaw).
    public Vector2 PileCentre { get; private set; }
    public float PileHeight { get; private set; }
    public float PileYaw { get; private set; }

    /// <summary>Lays the piece in the pile: its own centre at centre, turned yaw degrees about that centre.</summary>
    public void SetPilePose(Vector2 centre, float height, float yaw)
    {
        PileCentre = centre;
        PileHeight = height;
        PileYaw = yaw;
        SetCentrePose(centre, height, yaw);
    }

    /// <summary>
    /// Flight from the pile to Offset: t 0 = in the pile, 1 = landed (flat, unrotated, at landHeight).
    /// Lifted by arc metres at the middle of the flight.
    /// </summary>
    public void ApplyFlightPose(float t, float landHeight, float arc)
    {
        Vector2 centre = Vector2.LerpUnclamped(PileCentre, WorldCentre, t);
        float height = Mathf.LerpUnclamped(PileHeight, landHeight, t) + Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI) * arc;
        SetCentrePose(centre, height, Mathf.LerpAngle(PileYaw, 0f, t));
    }

    private void SetCentrePose(Vector2 centre, float height, float yaw)
    {
        // The mesh sits around the painting centre, so turn it about the piece's own centre instead.
        Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
        Vector3 pivot = rotation * new Vector3(Centroid.x, 0f, Centroid.y);
        transform.localPosition = new Vector3(centre.x, height, centre.y) - pivot;
        transform.localRotation = rotation;
    }

    public void SetColliderEnabled(bool value)
    {
        if (meshCollider) meshCollider.enabled = value;
    }

    /// <summary>0 = hidden, 1 = fully shown. Drives the TornPaper shader's trinket-style _progress reveal.</summary>
    public void SetReveal(float value)
    {
        if (!meshRenderer) return;
        meshRenderer.GetPropertyBlock(block);
        block.SetFloat(RevealID, value);
        meshRenderer.SetPropertyBlock(block);
    }

    public void SetHeal(float value)
    {
        if (!meshRenderer) return;
        meshRenderer.GetPropertyBlock(block);
        block.SetFloat(HealID, value);
        meshRenderer.SetPropertyBlock(block);
    }
}
