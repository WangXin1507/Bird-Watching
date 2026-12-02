using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// One board shared by several PaintingPuzzles on the same desk. Put it on the board transform
/// (Y up, forward = top of the paintings) and point each puzzle's Shared Board at it.
///
/// The board owns what the puzzles have to agree on:
///  - one play area (scatter and drag limits) and one gizmo,
///  - one stacking order for every piece on the board, so pieces from different puzzles never z-fight,
///  - scatter that avoids pieces and finished paintings already lying on the board.
///
/// Finished paintings heal where the player assembled them and stay draggable as one piece.
/// A puzzle with no Shared Board keeps its own board and behaves as before.
/// </summary>
public class PaintingBoard : MonoBehaviour
{
    [Tooltip("Half size of the area pieces are scattered in and dragged within, on this transform's XZ plane.")]
    [SerializeField] private Vector2 playArea = new Vector2(0.45f, 0.28f);
    [SerializeField] private float baseHeight = 0.002f;
    [Tooltip("Height between stacked pieces. Every piece (and every finished painting) gets its own slot.")]
    [SerializeField] private float layerStep = 0.0004f;
    [SerializeField] private float dragLift = 0.01f;
    [Tooltip("When the stacking counter reaches this, slots are packed down again so pieces don't creep upwards.")]
    [SerializeField, Min(16)] private int compactAt = 256;

    public Vector2 PlayArea => playArea;
    public float BaseHeight => baseHeight;
    public float LayerStep => layerStep;
    public float DragLift => dragLift;

    private readonly List<PaintingPuzzle> puzzles = new List<PaintingPuzzle>();
    private int topOrder;

    public IReadOnlyList<PaintingPuzzle> Puzzles => puzzles;

    public void Register(PaintingPuzzle puzzle)
    {
        if (puzzle != null && !puzzles.Contains(puzzle)) puzzles.Add(puzzle);
    }

    public void Unregister(PaintingPuzzle puzzle) => puzzles.Remove(puzzle);

    /// <summary>A stacking slot above everything else on the board.</summary>
    public int NextSortOrder()
    {
        if (topOrder >= compactAt) Compact();
        return ++topOrder;
    }

    /// <summary>Renumbers every piece's slot to 1..n, keeping their order, then re-poses them.</summary>
    private void Compact()
    {
        List<PaintingPiece> all = puzzles.Where(p => p != null).SelectMany(p => p.Pieces).ToList();
        int[] used = all.Select(p => p.SortOrder).Distinct().OrderBy(o => o).ToArray();
        var remap = new Dictionary<int, int>(used.Length);
        for (int i = 0; i < used.Length; i++) remap[used[i]] = i + 1;
        foreach (PaintingPiece piece in all) piece.SortOrder = remap[piece.SortOrder];
        topOrder = used.Length;
        foreach (PaintingPuzzle puzzle in puzzles) if (puzzle != null) puzzle.RefreshPoses();
    }

    /// <summary>
    /// Spots for count new piece centres inside the play area (minus margin), each as far as possible
    /// from the pieces already showing on the board and from the other new spots. When the board is
    /// crowded they still land somewhere; overlap is fine since everything can be dragged.
    /// </summary>
    public List<Vector2> ScatterPoints(int count, Vector2 margin)
    {
        var taken = new List<Vector2>();
        foreach (PaintingPuzzle puzzle in puzzles)
        {
            if (puzzle == null) continue;
            foreach (PaintingPiece piece in puzzle.Pieces)
                if (piece && piece.gameObject.activeSelf) taken.Add(piece.WorldCentre);
        }

        Vector2 min = new Vector2(-playArea.x + margin.x, -playArea.y + margin.y);
        Vector2 max = new Vector2(playArea.x - margin.x, playArea.y - margin.y);
        if (min.x > max.x) min.x = max.x = 0f;
        if (min.y > max.y) min.y = max.y = 0f;

        var points = new List<Vector2>(count);
        for (int i = 0; i < count; i++)
        {
            Vector2 best = Vector2.zero;
            float bestScore = -1f;
            for (int attempt = 0; attempt < 40; attempt++)
            {
                Vector2 c = new Vector2(Random.Range(min.x, max.x), Random.Range(min.y, max.y));
                float nearest = float.MaxValue;
                foreach (Vector2 p in taken) nearest = Mathf.Min(nearest, Vector2.Distance(p, c));
                foreach (Vector2 p in points) nearest = Mathf.Min(nearest, Vector2.Distance(p, c));
                if (nearest > bestScore) { bestScore = nearest; best = c; }
            }
            points.Add(best);
        }
        return points;
    }

    private void OnDrawGizmos()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(0.4f, 0.9f, 0.6f, 0.9f);
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(playArea.x * 2f, 0f, playArea.y * 2f));
        Gizmos.DrawLine(Vector3.zero, new Vector3(0f, 0f, playArea.y)); // top of the paintings
    }
}
