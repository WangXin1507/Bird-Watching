using System.Collections.Generic;
using System.Linq;
using PrimeTween;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// One board shared by several PaintingPuzzles on the same desk. Put it on the board transform
/// (Y up, forward = top of the paintings) and point each puzzle's Shared Board at it.
///
/// The board owns what the puzzles have to agree on:
///  - one play area (scatter and drag limits) and one gizmo,
///  - one stacking order for every piece on the board, so pieces from different puzzles never z-fight,
///  - scatter that avoids pieces and finished paintings already lying on the board,
///  - one pile: before the puzzles start, every puzzle's real pieces lie stacked in it. Interacting with the
///    pile enters the focus (it forwards to the puzzles' FocusingInteract); the pieces then fly to their spots.
///
/// Finished paintings heal where the player assembled them and stay draggable as one piece. Once every
/// painting is done, the focus exits and each painting becomes an object the crow can carry.
/// A puzzle with no Shared Board keeps its own board and behaves as before.
/// </summary>
public class PaintingBoard : MonoBehaviour
{
    [Tooltip("Half size of the area pieces are scattered in and dragged within, on this transform's XZ plane.")]
    [SerializeField] private Vector2 playArea = new Vector2(0.45f, 0.28f);
    [Tooltip("Size (metres, width x height) of the bottom-left corner of the play area where scattered pieces " +
             "never land. Measured from the corner at -X / -Z (bottom left with forward = top). 0 = off. " +
             "Only affects scattering; pieces can still be dragged there.")]
    [SerializeField] private Vector2 spawnDeadzone = new Vector2(0.25f, 0.15f);
    [SerializeField] private float baseHeight = 0.002f;
    [Tooltip("Height between stacked pieces. Every piece (and every finished painting) gets its own slot.")]
    [SerializeField] private float layerStep = 0.0004f;
    [SerializeField] private float dragLift = 0.01f;
    [Tooltip("When the stacking counter reaches this, slots are packed down again so pieces don't creep upwards.")]
    [SerializeField, Min(16)] private int compactAt = 256;

    [Header("Pile")]
    [Tooltip("Lay the pile in the middle of the Spawn Deadzone (so scattered pieces never land on it). " +
             "Off: use Pile Centre.")]
    [SerializeField] private bool pileInDeadzone = true;
    [Tooltip("Centre of the pile on the board (metres, this transform's X / Z). Used when Pile In Deadzone is off.")]
    [SerializeField] private Vector2 pileCentre = new Vector2(-0.3f, -0.15f);
    [Tooltip("How far (metres) piece centres spread from the pile centre.")]
    [SerializeField, Min(0f)] private float pileRadius = 0.05f;
    [Tooltip("Height between pieces stacked in the pile.")]
    [SerializeField, Min(0f)] private float pileLayerHeight = 0.0005f;
    [Tooltip("Changes how the pile lies. 0 = random each play.")]
    [SerializeField] private int pileSeed = 0;
    [Tooltip("How high (metres) pieces arc on their way from the pile to their spot.")]
    [SerializeField, Min(0f)] private float flyArc = 0.05f;
    [Tooltip("Radius (metres) of the area around the pile the crow can interact with. Height is fitted to the pile.")]
    [SerializeField, Min(0.01f)] private float pileInteractRadius = 0.12f;

    [Header("When the board is done")]
    [Tooltip("Once every puzzle laid out on this board is solved (puzzles not started yet don't count), leave the " +
             "focus and turn each finished painting into an object the crow can pick up and carry.")]
    [SerializeField] private bool exitAndMakePickupableWhenDone = true;
    [Tooltip("Seconds to wait after the last painting heals before leaving the focus.")]
    [SerializeField, Min(0f)] private float doneDelay = 0.6f;
    [Tooltip("Highlight (outline) material for the finished paintings, e.g. Shaders/Materials/BaseGrabbableHighlight. " +
             "Empty: no outline, and the paintings keep their torn-paper look.")]
    [SerializeField] private Material pickupHighlightMaterial;
    [SerializeField, Min(0.01f)] private float pickupMass = 0.3f;
    [Tooltip("Invoked once every puzzle laid out on the board is solved, before the delay.")]
    public UnityEvent onAllAssembled;

    public Vector2 PlayArea => playArea;
    public float BaseHeight => baseHeight;
    public float LayerStep => layerStep;
    public float DragLift => dragLift;
    public float FlyArc => flyArc;
    /// <summary>Centre of the pile on the board (board local XZ).</summary>
    public Vector2 PileCentre => pileInDeadzone && spawnDeadzone.x > 0f && spawnDeadzone.y > 0f
        ? new Vector2(-playArea.x + spawnDeadzone.x * 0.5f, -playArea.y + spawnDeadzone.y * 0.5f)
        : pileCentre;

    private readonly List<PaintingPuzzle> puzzles = new List<PaintingPuzzle>();
    private int topOrder;

    public IReadOnlyList<PaintingPuzzle> Puzzles => puzzles;

    public void Register(PaintingPuzzle puzzle)
    {
        if (puzzle != null && !puzzles.Contains(puzzle)) puzzles.Add(puzzle);
    }

    public void Unregister(PaintingPuzzle puzzle) => puzzles.Remove(puzzle);

    // ---------- pile

    private System.Random pileRandom;
    private int pileCount;
    private PaintingPile pile;
    private FocusingInteract pileFocus;

    /// <summary>Lays a puzzle's piece on top of the pile (called by the puzzle as it builds its pieces).</summary>
    public void PlaceInPile(PaintingPiece piece)
    {
        pileRandom ??= pileSeed != 0 ? new System.Random(pileSeed) : new System.Random();
        float angle = (float)pileRandom.NextDouble() * Mathf.PI * 2f;
        float radius = Mathf.Sqrt((float)pileRandom.NextDouble()) * pileRadius;
        Vector2 centre = PileCentre + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
        float height = baseHeight + pileCount++ * pileLayerHeight;
        piece.SetPilePose(centre, height, (float)pileRandom.NextDouble() * 360f);
    }

    private void Start()
    {
        // Every puzzle has built its pieces (in Awake) by now; give the pile its interact trigger.
        foreach (PaintingPuzzle puzzle in puzzles)
            if (puzzle != null && puzzle.Focus != null) { pileFocus = puzzle.Focus; break; }
        if (pileFocus == null) return; // the puzzles already log this

        var go = new GameObject("Pile Interact (generated)");
        go.transform.SetParent(transform, false);
        go.AddComponent<BoxCollider>().isTrigger = true;
        pile = go.AddComponent<PaintingPile>();
        pile.Init(pileFocus);

        pileFocus.onFocused.AddListener(RefreshPile);
        pileFocus.onUnfocused.AddListener(RefreshPile);
        RefreshPile();
    }

    private void OnDestroy()
    {
        if (pileFocus == null) return;
        pileFocus.onFocused.RemoveListener(RefreshPile);
        pileFocus.onUnfocused.RemoveListener(RefreshPile);
    }

    /// <summary>
    /// Fits the pile's interact trigger: around the pile while pieces lie in it, over the whole play area once
    /// they're out (so the crow can go back to unfinished paintings), gone once every painting is carryable.
    /// Off while focused, so it never catches the clicks meant for the pieces.
    /// </summary>
    public void RefreshPile()
    {
        if (pile == null) return;

        bool anyInPile = false, anyOnBoard = false;
        float top = baseHeight;
        foreach (PaintingPuzzle puzzle in puzzles)
        {
            if (puzzle == null || puzzle.IsPickupable) continue;
            anyOnBoard = true;
            if (puzzle.CurrentState != PaintingPuzzle.State.NotStarted) continue;
            anyInPile = true;
            foreach (PaintingPiece piece in puzzle.Pieces) top = Mathf.Max(top, piece.PileHeight);
        }

        if (!anyOnBoard)
        {
            Destroy(pile.gameObject);
            pile = null;
            return;
        }

        var box = pile.GetComponent<BoxCollider>();
        box.enabled = pileFocus == null || !pileFocus.isFocused;
        if (anyInPile)
        {
            float height = Mathf.Max(0.05f, top + 0.02f);
            Vector2 c = PileCentre;
            box.center = new Vector3(c.x, height * 0.5f, c.y);
            box.size = new Vector3(pileInteractRadius * 2f, height, pileInteractRadius * 2f);
        }
        else
        {
            box.center = new Vector3(0f, 0.025f, 0f);
            box.size = new Vector3(playArea.x * 2f, 0.05f, playArea.y * 2f);
        }
    }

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
        foreach (PaintingPuzzle puzzle in puzzles) if (puzzle != null && !puzzle.IsPickupable) puzzle.RefreshPoses();
    }

    // ---------- board done

    private Tween doneTween;

    /// <summary>Called by a puzzle when it finishes healing. Wraps up the board once nothing is left loose.</summary>
    public void PuzzleSolved(PaintingPuzzle solved)
    {
        if (!AllLaidOutSolved()) return;
        Debug.Log("[PaintingBoard] Every painting on the board is assembled.");
        onAllAssembled?.Invoke();
        if (!exitAndMakePickupableWhenDone) return;
        FocusingInteract focus = solved ? solved.Focus : null;
        doneTween.Stop();
        doneTween = Tween.Delay(this, doneDelay, board => board.FinishBoard(focus));
    }

    /// <summary>True when at least one puzzle is solved and still lying on the board, and none is under way.</summary>
    private bool AllLaidOutSolved()
    {
        bool any = false;
        foreach (PaintingPuzzle puzzle in puzzles)
        {
            if (puzzle == null || puzzle.CurrentState == PaintingPuzzle.State.NotStarted) continue;
            if (puzzle.CurrentState != PaintingPuzzle.State.Solved) return false;
            if (!puzzle.IsPickupable) any = true;
        }
        return any;
    }

    private void FinishBoard(FocusingInteract focus)
    {
        if (!AllLaidOutSolved()) return; // something new started during the delay
        if (focus != null && focus.isFocused) focus.ExitFocus();
        foreach (PaintingPuzzle puzzle in puzzles.ToList())
            if (puzzle != null && puzzle.CurrentState == PaintingPuzzle.State.Solved && !puzzle.IsPickupable)
                puzzle.MakePickupable(pickupHighlightMaterial, pickupMass);
        RefreshPile();
    }

    private void OnDisable() => doneTween.Stop();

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
            // Carried off, or still in the pile: not lying on the board.
            if (puzzle == null || puzzle.IsPickupable || puzzle.CurrentState == PaintingPuzzle.State.NotStarted) continue;
            foreach (PaintingPiece piece in puzzle.Pieces)
                if (piece && piece.gameObject.activeSelf) taken.Add(piece.WorldCentre);
        }

        return Scatter(count, playArea, margin, spawnDeadzone, taken);
    }

    /// <summary>
    /// count spots for piece centres inside area (half size) minus margin, each as far as possible from
    /// taken and from each other. A piece (its centre +- margin) never overlaps the bottom-left deadzone,
    /// unless no spot outside it can be found, then it lands in the best spot anyway.
    /// Shared by PaintingBoard and PaintingPuzzle's own board.
    /// </summary>
    public static List<Vector2> Scatter(int count, Vector2 area, Vector2 margin, Vector2 deadzone,
        IReadOnlyList<Vector2> taken = null)
    {
        Vector2 min = new Vector2(-area.x + margin.x, -area.y + margin.y);
        Vector2 max = new Vector2(area.x - margin.x, area.y - margin.y);
        if (min.x > max.x) min.x = max.x = 0f;
        if (min.y > max.y) min.y = max.y = 0f;

        var points = new List<Vector2>(count);
        for (int i = 0; i < count; i++)
        {
            Vector2 best = Vector2.zero, bestBlocked = Vector2.zero;
            float bestScore = -1f, bestBlockedScore = -1f;
            for (int attempt = 0; attempt < 60; attempt++)
            {
                Vector2 c = new Vector2(Random.Range(min.x, max.x), Random.Range(min.y, max.y));
                float nearest = float.MaxValue;
                if (taken != null) foreach (Vector2 p in taken) nearest = Mathf.Min(nearest, Vector2.Distance(p, c));
                foreach (Vector2 p in points) nearest = Mathf.Min(nearest, Vector2.Distance(p, c));

                if (InDeadzone(c, margin, area, deadzone))
                {
                    if (nearest > bestBlockedScore) { bestBlockedScore = nearest; bestBlocked = c; }
                }
                else if (nearest > bestScore) { bestScore = nearest; best = c; }
            }
            // Fallback: the deadzone covers everything reachable, so take the best blocked spot.
            points.Add(bestScore >= 0f ? best : bestBlocked);
        }
        return points;
    }

    /// <summary>True if a piece at centre, reaching halfSize out, overlaps the bottom-left deadzone of area.</summary>
    public static bool InDeadzone(Vector2 centre, Vector2 halfSize, Vector2 area, Vector2 deadzone)
    {
        if (deadzone.x <= 0f || deadzone.y <= 0f) return false;
        return centre.x - halfSize.x < -area.x + deadzone.x &&
               centre.y - halfSize.y < -area.y + deadzone.y;
    }

    /// <summary>Red box over the bottom-left deadzone of area, in the current Gizmos.matrix.</summary>
    public static void DrawDeadzoneGizmo(Vector2 area, Vector2 deadzone)
    {
        if (deadzone.x <= 0f || deadzone.y <= 0f) return;
        Gizmos.color = new Color(1f, 0.25f, 0.2f, 0.9f);
        Gizmos.DrawWireCube(new Vector3(-area.x + deadzone.x * 0.5f, 0f, -area.y + deadzone.y * 0.5f),
            new Vector3(deadzone.x, 0f, deadzone.y));
    }

    private void OnDrawGizmos()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(0.4f, 0.9f, 0.6f, 0.9f);
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(playArea.x * 2f, 0f, playArea.y * 2f));
        Gizmos.DrawLine(Vector3.zero, new Vector3(0f, 0f, playArea.y)); // top of the paintings
        DrawDeadzoneGizmo(playArea, spawnDeadzone);
        // The pile and the area the crow can interact with around it.
        Vector2 c = PileCentre;
        Gizmos.color = new Color(0.95f, 0.85f, 0.5f, 0.9f);
        Gizmos.DrawWireCube(new Vector3(c.x, 0f, c.y), new Vector3(pileRadius * 2f, 0f, pileRadius * 2f));
        Gizmos.DrawWireCube(new Vector3(c.x, 0f, c.y), new Vector3(pileInteractRadius * 2f, 0f, pileInteractRadius * 2f));
    }
}
