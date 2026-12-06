using System.Collections.Generic;
using System.Linq;
using FMODUnity;
using PrimeTween;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

/// <summary>
/// Torn painting jigsaw on a desk. FocusingInteract handles the camera switch, cursor and
/// player lock. Several puzzles can share one desk and one FocusingInteract: give each its own
/// Puzzle Id, Board area and Painting Texture. Focusing lays out every puzzle the player has
/// all the pieces for, and each one is solved on its own.
///
/// Flow (Shared Board): the pieces of every puzzle lie in one pile on the desk -> interact with the pile,
/// the camera focuses -> each piece flies from the pile to a random spot on the desk -> click and drag to arrange ->
/// (No Shared Board: interact with the desk, the pieces fade in where they lie, trinket-style reveal.)
/// a piece dropped close to its correct spot next to a real neighbour snaps and the two
/// move as one group -> when every piece is in one group, the pieces lock, slide to the
/// centre and the tears heal into the finished painting.
/// With "Connect Only When Complete" on, nothing snaps along the way: pieces stay loose until
/// every piece sits correctly against its neighbours, then they all lock at once.
/// With a Shared Board (PaintingBoard), several puzzles share one pile and one board; each finished
/// painting heals where it was assembled and stays draggable as one piece. Once every painting is done,
/// the focus exits and each painting becomes an object the crow can carry.
/// </summary>
public class PaintingPuzzle : MonoBehaviour, IFocusGate
{
    public enum State { NotStarted, Placing, Playing, Solving, Solved }

    [Tooltip("The desk's FocusingInteract. Leave empty to use the one on this object or a parent.")]
    [SerializeField] private FocusingInteract focus;

    [Tooltip("Names this puzzle (logs, the carryable painting's name).")]
    [SerializeField] private string puzzleId = "TornPainting";

    [Header("Painting")]
    [Tooltip("Uses the TornPaper shader. Its _PaintingTex is the painting.")]
    [SerializeField] private Material pieceMaterial;
    [Tooltip("The painting for this puzzle. Leave empty to use the material's Painting Tex.")]
    [SerializeField] private Texture paintingTexture;
    [SerializeField] private Vector2 paintingSize = new Vector2(0.48f, 0.36f);
    [SerializeField, Min(1)] private int columns = 3;
    [SerializeField, Min(1)] private int rows = 3;
    [SerializeField] private int tearSeed = 11;
    [SerializeField, Range(0f, 1f)] private float tearRoughness = 0.55f;
    [SerializeField, Range(0f, 0.45f)] private float cornerJitter = 0.22f;
    [Tooltip("Width of the edge-distance ramp baked into the mesh, in metres. Keep it above the material's Rim Width x 1.5.")]
    [SerializeField] private float edgeBand = 0.012f;

    [Header("Desk")]
    [Tooltip("Pieces lie on this transform's XZ plane. Its forward is the top of the painting. The solved painting is centred on it.")]
    [SerializeField] private Transform board;
    [Tooltip("Half size of the area pieces can be scattered and dragged in, on the board plane.")]
    [SerializeField] private Vector2 playArea = new Vector2(0.45f, 0.28f);
    [Tooltip("Size (metres, width x height) of the bottom-left corner of the play area where scattered pieces " +
             "never land (-X / -Z corner). 0 = off. Only affects scattering; pieces can still be dragged there. " +
             "With a Shared Board, the board's Spawn Deadzone is used instead.")]
    [SerializeField] private Vector2 spawnDeadzone = new Vector2(0.15f, 0.1f);
    [SerializeField] private float baseHeight = 0.002f;
    [SerializeField] private float layerStep = 0.0004f;
    [SerializeField] private float dragLift = 0.01f;
    [Tooltip("Optional. Several puzzles sharing one board: their pieces scatter into one pile, finished paintings " +
             "heal where they were assembled and stay draggable. When set, Board, Play Area, Base Height, " +
             "Layer Step and Drag Lift above are taken from the PaintingBoard instead.")]
    [SerializeField] private PaintingBoard sharedBoard;

    [Header("Feel")]
    [Tooltip("Off: a piece dropped in its correct spot beside a neighbour snaps and they move as one group.\n" +
             "On: pieces never join early. They stay loose until every piece sits correctly against its " +
             "neighbours (within Snap Distance), then the whole painting locks at once.")]
    [SerializeField] private bool connectOnlyWhenComplete = false;
    [Tooltip("Pieces must be this close (metres) to their correct spot beside a neighbour to snap / count as placed.")]
    [SerializeField] private float snapDistance = 0.015f;
    [Tooltip("Wait for the camera blend before the pieces fade in.")]
    [SerializeField] private float placeDelay = 0.6f;
    [Tooltip("How long each piece takes to fade in (bottom to top, like the trinket reveal).")]
    [SerializeField] private float placeDuration = 1.2f;
    [Tooltip("Delay between one piece starting to fade in and the next.")]
    [SerializeField] private float placeStagger = 0.08f;
    [SerializeField] private float lockDuration = 0.7f;
    [SerializeField] private float healDuration = 1.1f;
    [Tooltip("Layers raycast when clicking pieces.")]
    [SerializeField] private LayerMask pieceRaycastMask = ~0;

    [Header("When solved (no Shared Board)")]
    [Tooltip("Without a Shared Board: once this painting heals, leave the focus and turn the painting into an " +
             "object the crow can pick up. With a Shared Board, the board's settings are used instead.")]
    [SerializeField] private bool exitAndMakePickupableWhenDone = true;
    [SerializeField, Min(0f)] private float doneDelay = 0.6f;
    [Tooltip("Highlight (outline) material for the finished painting, e.g. Shaders/Materials/BaseGrabbableHighlight. " +
             "Empty: no outline, and the painting keeps its torn-paper look.")]
    [SerializeField] private Material pickupHighlightMaterial;
    [SerializeField, Min(0.01f)] private float pickupMass = 0.3f;

    [Header("Audio")]
    [Tooltip("FMOD event played where the pieces join each time a piece snaps (with Connect Only When " +
             "Complete: once, when the whole painting comes together). Empty = silent.")]
    [SerializeField] private EventReference snapSound;

    [Header("Results")]
    [SerializeField] private MissionData missionOnSolved;
    [Tooltip("Turned on when solved, e.g. the painting back in its wall frame.")]
    [SerializeField] private GameObject[] showOnSolved;
    [SerializeField] private GameObject[] hideOnSolved;
    public UnityEvent onPuzzleStarted;
    public UnityEvent onPieceSnapped;
    public UnityEvent onSolved;

    public State CurrentState { get; private set; } = State.NotStarted;
    public int PieceCount => columns * rows;
    public string PuzzleId => puzzleId;

    private readonly List<PaintingPiece> pieces = new List<PaintingPiece>();
    private Camera cam;
    private int topOrder;

    public IReadOnlyList<PaintingPiece> Pieces => pieces;

    // With a shared board, the board's values win over this puzzle's own.
    private Vector2 Area => sharedBoard ? sharedBoard.PlayArea : playArea;
    private float BaseHeight => sharedBoard ? sharedBoard.BaseHeight : baseHeight;
    private float LayerStep => sharedBoard ? sharedBoard.LayerStep : layerStep;
    private float DragLift => sharedBoard ? sharedBoard.DragLift : dragLift;
    private int NextSortOrder() => sharedBoard ? sharedBoard.NextSortOrder() : ++topOrder;

    /// <summary>Finished paintings on a shared board can still be moved around.</summary>
    private bool CanDrag => !IsPickupable && (CurrentState == State.Playing || (CurrentState == State.Solved && sharedBoard));

    /// <summary>True once the finished painting has become a carryable object and left the board.</summary>
    public bool IsPickupable { get; private set; }

    /// <summary>Re-applies every piece's pose (used by PaintingBoard after renumbering the stack).</summary>
    public void RefreshPoses()
    {
        if (IsPickupable) return; // the pieces now belong to the carryable painting
        foreach (PaintingPiece piece in pieces)
        {
            bool lifted = dragging && piece.Group == dragGroup;
            piece.ApplyPose(BaseHeight, LayerStep, lifted ? DragLift : 0f);
        }
    }

    private bool dragging;
    private int dragGroup;
    private Vector2 lastDragPoint;

    private Tween placeDelayTween;
    private readonly List<Tween> runningTweens = new List<Tween>();

    private void Awake()
    {
        ResolveFocus();
        if (sharedBoard) board = sharedBoard.transform;
        if (board == null) board = transform;
        if (sharedBoard) sharedBoard.Register(this);
        BuildPieces();
    }

    private void OnDestroy()
    {
        if (sharedBoard) sharedBoard.Unregister(this);
    }

    private void OnEnable()
    {
        if (!ResolveFocus())
        {
            Debug.LogError("[PaintingPuzzle] No FocusingInteract assigned or found on a parent.", this);
            return;
        }
        focus.RegisterGate(this);
        focus.onFocused.AddListener(OnFocused);
        focus.onUnfocused.AddListener(OnUnfocused);
    }

    private bool ResolveFocus()
    {
        if (focus == null) focus = GetComponentInParent<FocusingInteract>();
        return focus != null;
    }

    public FocusingInteract Focus => focus;

    private void OnDisable()
    {
        if (focus != null)
        {
            focus.UnregisterGate(this);
            focus.onFocused.RemoveListener(OnFocused);
            focus.onUnfocused.RemoveListener(OnUnfocused);
        }
        placeDelayTween.Stop();
        foreach (Tween t in runningTweens) t.Stop();
        runningTweens.Clear();
        dragging = false;
    }

    // ---------- setup

    /// <summary>The tear this puzzle uses. Same settings always give the same pieces (pickup piles use it too).</summary>
    public TornPaintingGenerator.Settings TearSettings => new TornPaintingGenerator.Settings
    {
        size = paintingSize,
        columns = columns,
        rows = rows,
        seed = tearSeed,
        roughness = tearRoughness,
        cornerJitter = cornerJitter,
        subdivisions = 5,
        edgeBand = edgeBand,
    };

    public Material PieceMaterial => pieceMaterial;
    /// <summary>This puzzle's painting, or null to use the material's.</summary>
    public Texture PaintingTexture => paintingTexture;

    private void BuildPieces()
    {
        TornPaintingGenerator.Settings settings = TearSettings;

        int index = 0;
        foreach (TornPaintingGenerator.PieceShape shape in TornPaintingGenerator.Tear(settings))
        {
            var go = new GameObject($"Painting Piece {shape.cell.x},{shape.cell.y}",
                typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider), typeof(PaintingPiece));
            go.layer = gameObject.layer;
            go.transform.SetParent(board, false);

            PaintingPiece piece = go.GetComponent<PaintingPiece>();
            piece.Init(this, shape.cell, shape.centroid, TornPaintingGenerator.BuildMesh(shape, settings), pieceMaterial, paintingTexture, index++);
            pieces.Add(piece);

            if (sharedBoard)
            {
                // Shared board: the piece lies in the board's pile until the puzzle starts. Not draggable yet.
                piece.SetColliderEnabled(false);
                sharedBoard.PlaceInPile(piece);
            }
            else go.SetActive(false);
        }
        topOrder = pieces.Count;
    }

    // ---------- focus

    /// <summary>Allows the desk to focus until this painting has been turned into a carryable object.</summary>
    public bool CanEnterFocus() => !IsPickupable;

    private void OnFocused()
    {
        if (CurrentState != State.NotStarted) return;
        placeDelayTween = Tween.Delay(this, placeDelay, target => target.PlacePieces());
    }

    private void OnUnfocused()
    {
        placeDelayTween.Stop();
        if (dragging) EndDrag(false);
    }

    // ---------- placing

    private void PlacePieces()
    {
        if (CurrentState != State.NotStarted || !focus.isFocused) return;
        CurrentState = State.Placing;
        onPuzzleStarted?.Invoke();

        List<Vector2> targets = ScatterPoints(pieces.Count);

        if (sharedBoard)
        {
            FlyFromPile(targets);
            sharedBoard.RefreshPile();
            return;
        }

        List<PaintingPiece> order = pieces.OrderBy(_ => Random.value).ToList();
        for (int i = 0; i < order.Count; i++)
        {
            PaintingPiece piece = order[i];
            piece.Group = i;
            piece.SortOrder = sharedBoard ? sharedBoard.NextSortOrder() : i;
            piece.Offset = targets[i] - piece.Centroid;

            // No movement: each piece appears in its scattered spot and fades in.
            piece.SetReveal(0f);
            piece.ApplyPose(BaseHeight, LayerStep, 0f);
            piece.SetColliderEnabled(false);
            piece.gameObject.SetActive(true);

            float delay = i * placeStagger;
            runningTweens.Add(Tween.Custom(piece, 0f, 1f, placeDuration, (target, value) => target.SetReveal(value),
                Ease.InOutSine, startDelay: delay));
        }

        float total = (order.Count - 1) * placeStagger + placeDuration;
        runningTweens.Add(Tween.Delay(this, total, target => target.BeginPlay()));
    }

    /// <summary>
    /// Shared board: each piece flies from where it lies in the pile to its scatter spot, top of the pile
    /// first, in an arc. Dragging starts once the last one lands.
    /// </summary>
    private void FlyFromPile(List<Vector2> targets)
    {
        // Top of the pile leaves first. Targets are random already, so the pairing stays random.
        List<PaintingPiece> order = pieces.OrderByDescending(p => p.PileHeight).ToList();
        float arc = sharedBoard.FlyArc;

        for (int i = 0; i < order.Count; i++)
        {
            PaintingPiece piece = order[i];
            piece.Group = i;
            piece.SortOrder = sharedBoard.NextSortOrder();
            piece.Offset = targets[i] - piece.Centroid; // where it lands; the flight only poses it on the way
            piece.SetColliderEnabled(false);
            piece.SetReveal(1f);
            piece.gameObject.SetActive(true);

            float landHeight = BaseHeight + piece.SortOrder * LayerStep;
            runningTweens.Add(Tween.Custom(piece, 0f, 1f, placeDuration,
                (target, t) => target.ApplyFlightPose(t, landHeight, arc), Ease.InOutSine, startDelay: i * placeStagger));
        }

        float total = (order.Count - 1) * placeStagger + placeDuration;
        runningTweens.Add(Tween.Delay(this, total, target => target.BeginPlay()));
    }

    private void BeginPlay()
    {
        runningTweens.Clear();
        foreach (PaintingPiece piece in pieces)
        {
            piece.SetReveal(1f);
            piece.SetColliderEnabled(true);
            piece.ApplyPose(BaseHeight, LayerStep, 0f);
        }
        CurrentState = State.Playing;
    }

    private List<Vector2> ScatterPoints(int count)
    {
        // Keep piece centres away from the edge of the play area.
        float marginX = paintingSize.x / columns * 0.6f, marginY = paintingSize.y / rows * 0.6f;
        // Shared board: one pile, avoiding pieces and paintings from the other puzzles too.
        if (sharedBoard) return sharedBoard.ScatterPoints(count, new Vector2(marginX, marginY));

        return PaintingBoard.Scatter(count, playArea, new Vector2(marginX, marginY), spawnDeadzone);
    }

    // ---------- dragging

    private void Update()
    {
        if (!CanDrag || focus == null || !focus.isFocused)
        {
            if (dragging) EndDrag(false);
            return;
        }

        if (!ReadPointer(out Vector2 screen, out bool pressedThisFrame, out bool held)) return;

        if (pressedThisFrame) TryBeginDrag(screen);
        else if (dragging && held) ContinueDrag(screen);
        else if (dragging) EndDrag(true);
    }

    /// <summary>
    /// Focus mode hides the OS cursor and draws FocusCursor instead (mouse or left stick), so drag
    /// from its position with the Focus map's Select (click / A). Falls back to the raw pointer if
    /// no FocusCursor is running for this desk.
    /// </summary>
    private bool ReadPointer(out Vector2 screen, out bool pressedThisFrame, out bool held)
    {
        FocusCursor cursor = FocusCursor.Instance;
        InputManager input = InputManager.Instance;
        if (cursor != null && cursor.Owner == focus && input != null)
        {
            screen = cursor.ScreenPosition;
            if (input.Mode != InputMode.Focus)
            {
                // Pause menu or similar on top: drop the piece, take no new input.
                pressedThisFrame = false;
                held = false;
                return true;
            }
            InputAction select = input.Actions.Focus.Select;
            pressedThisFrame = select.WasPressedThisFrame();
            held = select.IsPressed();
            return true;
        }

        Pointer pointer = Pointer.current;
        if (pointer == null)
        {
            screen = default;
            pressedThisFrame = held = false;
            return false;
        }
        screen = pointer.position.ReadValue();
        pressedThisFrame = pointer.press.wasPressedThisFrame;
        held = pointer.press.isPressed;
        return true;
    }

    private Camera GetCamera()
    {
        if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
        return cam;
    }

    private bool ScreenToBoard(Vector2 screen, out Vector2 boardPoint)
    {
        boardPoint = default;
        Camera c = GetCamera();
        if (c == null) return false;
        Ray ray = c.ScreenPointToRay(screen);
        var plane = new Plane(board.up, board.TransformPoint(new Vector3(0f, BaseHeight, 0f)));
        if (!plane.Raycast(ray, out float enter)) return false;
        Vector3 local = board.InverseTransformPoint(ray.GetPoint(enter));
        boardPoint = new Vector2(local.x, local.z);
        return true;
    }

    private void TryBeginDrag(Vector2 screen)
    {
        Camera c = GetCamera();
        if (c == null) return;

        // Topmost piece under the cursor, from any puzzle on this desk. Every puzzle runs the same
        // check, so only the owner of that piece starts a drag.
        RaycastHit[] hits = Physics.RaycastAll(c.ScreenPointToRay(screen), 100f, pieceRaycastMask, QueryTriggerInteraction.Collide);
        PaintingPiece picked = null;
        float nearest = float.MaxValue;
        foreach (RaycastHit hit in hits)
        {
            PaintingPiece piece = hit.collider.GetComponent<PaintingPiece>();
            if (piece == null || piece.Puzzle == null || piece.Puzzle.Focus != focus) continue;
            if (hit.distance < nearest) { nearest = hit.distance; picked = piece; }
        }
        if (picked == null || picked.Puzzle != this || !ScreenToBoard(screen, out Vector2 point)) return;

        dragging = true;
        dragGroup = picked.Group;
        lastDragPoint = point;
        // The whole group (or finished painting) shares one slot on top of everything else.
        int order = sharedBoard ? sharedBoard.NextSortOrder() : 0;
        foreach (PaintingPiece piece in GroupOf(dragGroup))
        {
            piece.SortOrder = sharedBoard ? order : ++topOrder;
            piece.ApplyPose(BaseHeight, LayerStep, DragLift);
        }
    }

    private void ContinueDrag(Vector2 screen)
    {
        if (!ScreenToBoard(screen, out Vector2 point)) return;
        Vector2 delta = point - lastDragPoint;
        lastDragPoint = point;

        List<PaintingPiece> group = GroupOf(dragGroup);
        Vector2 area = Area;
        if (CurrentState == State.Solved)
        {
            // Finished painting: only its centre has to stay on the board, so it can hang over the edge.
            Vector2 centre = Vector2.zero;
            foreach (PaintingPiece piece in group) centre += piece.WorldCentre;
            Vector2 c = centre / group.Count + delta;
            delta.x += Mathf.Clamp(c.x, -area.x, area.x) - c.x;
            delta.y += Mathf.Clamp(c.y, -area.y, area.y) - c.y;
        }
        else
        {
            // Keep every piece centre inside the play area.
            foreach (PaintingPiece piece in group)
            {
                Vector2 c = piece.WorldCentre + delta;
                delta.x += Mathf.Clamp(c.x, -area.x, area.x) - c.x;
                delta.y += Mathf.Clamp(c.y, -area.y, area.y) - c.y;
            }
        }
        foreach (PaintingPiece piece in group)
        {
            piece.Offset += delta;
            piece.ApplyPose(BaseHeight, LayerStep, DragLift);
        }
    }

    private void EndDrag(bool allowSnap)
    {
        dragging = false;
        foreach (PaintingPiece piece in GroupOf(dragGroup)) piece.ApplyPose(BaseHeight, LayerStep, 0f);
        // A finished painting never snaps again.
        if (!allowSnap || CurrentState != State.Playing) return;

        if (connectOnlyWhenComplete)
        {
            if (AllPlacedCorrectly())
            {
                foreach (PaintingPiece p in pieces) p.Group = 0;
                PlaySnapSound(dragGroup);
                onPieceSnapped?.Invoke();
                Lock();
            }
            return;
        }

        if (TrySnap(dragGroup))
        {
            PlaySnapSound(dragGroup);
            onPieceSnapped?.Invoke();
        }
        if (pieces.Select(p => p.Group).Distinct().Count() == 1) Lock();
    }

    /// <summary>Plays the snap sound at the centre of the group that was just dropped.</summary>
    private void PlaySnapSound(int group)
    {
        if (snapSound.IsNull) return;
        List<PaintingPiece> dropped = GroupOf(group);
        if (dropped.Count == 0) dropped = pieces;
        if (dropped.Count == 0) return;

        Vector3 centre = Vector3.zero;
        foreach (PaintingPiece p in dropped) centre += p.transform.position;
        AudioManager.PlayOneShot(snapSound, centre / dropped.Count);
    }

    /// <summary>True when every pair of real neighbours sits within snapDistance of its correct spot.</summary>
    private bool AllPlacedCorrectly()
    {
        for (int i = 0; i < pieces.Count; i++)
        for (int j = i + 1; j < pieces.Count; j++)
        {
            if (!pieces[i].IsNeighbourOf(pieces[j])) continue;
            if ((pieces[j].Offset - pieces[i].Offset).magnitude > snapDistance) return false;
        }
        return true;
    }

    private List<PaintingPiece> GroupOf(int group) => pieces.Where(p => p.Group == group).ToList();

    /// <summary>
    /// Snaps the group to any neighbour that sits within snapDistance of its correct place,
    /// merges them, and repeats until nothing else fits. Only correct neighbours can join.
    /// </summary>
    private bool TrySnap(int group)
    {
        bool any = false, merged = true;
        while (merged)
        {
            merged = false;
            foreach (PaintingPiece a in GroupOf(group))
            {
                foreach (PaintingPiece b in pieces)
                {
                    if (b.Group == group || !a.IsNeighbourOf(b)) continue;
                    Vector2 diff = b.Offset - a.Offset;
                    if (diff.magnitude > snapDistance) continue;

                    int other = b.Group;
                    foreach (PaintingPiece p in GroupOf(group)) p.Offset += diff;
                    foreach (PaintingPiece p in pieces) if (p.Group == other) p.Group = group;
                    Debug.Log($"[PaintingPuzzle] Snapped {a.Cell} to {b.Cell}.");
                    any = merged = true;
                    break;
                }
                if (merged) break;
            }
        }

        if (any) foreach (PaintingPiece p in GroupOf(group)) p.ApplyPose(BaseHeight, LayerStep, 0f);
        return any;
    }

    // ---------- locking

    private void Lock()
    {
        CurrentState = State.Solving;
        foreach (PaintingPiece piece in pieces) piece.SetColliderEnabled(false);

        // Each piece slides from where it is, so pieces that were only roughly in place close the gaps.
        lockStartOffsets = pieces.Select(p => p.Offset).ToArray();
        // Own board: the painting finishes centred on it. Shared board: it heals where it was assembled
        // (snapped pieces already share one offset, so nothing moves; loose ones meet at their average).
        lockTarget = Vector2.zero;
        if (sharedBoard)
        {
            foreach (Vector2 offset in lockStartOffsets) lockTarget += offset;
            lockTarget /= Mathf.Max(1, lockStartOffsets.Length);
        }
        // One flat slot for the whole painting: its own fresh one on a shared board, 0 as before otherwise.
        lockOrder = sharedBoard ? sharedBoard.NextSortOrder() : 0;
        runningTweens.Add(Tween.Custom(this, 0f, 1f, lockDuration, (target, t) => target.SlideToCentre(t), Ease.InOutCubic)
            .OnComplete(this, target => target.Heal()));
    }

    private Vector2[] lockStartOffsets;
    private Vector2 lockTarget;
    private int lockOrder;

    private void SlideToCentre(float t)
    {
        for (int i = 0; i < pieces.Count; i++)
        {
            PaintingPiece piece = pieces[i];
            piece.Offset = Vector2.Lerp(lockStartOffsets[i], lockTarget, t);
            // Flatten the stack so the healed painting sits on one plane.
            piece.SortOrder = lockOrder;
            piece.ApplyPose(BaseHeight, LayerStep, 0f);
        }
    }

    private void Heal()
    {
        runningTweens.Add(Tween.Custom(this, 0f, 1f, healDuration, (target, value) => target.SetHeal(value), Ease.OutQuad)
            .OnComplete(this, target => target.FinishSolve()));
    }

    private void SetHeal(float value)
    {
        foreach (PaintingPiece piece in pieces) piece.SetHeal(value);
    }

    private void FinishSolve()
    {
        runningTweens.Clear();
        CurrentState = State.Solved;
        Debug.Log("[PaintingPuzzle] Painting restored.");

        // Shared board: the finished painting stays on the desk and can be moved around as one piece.
        if (sharedBoard)
        {
            foreach (PaintingPiece piece in pieces)
            {
                piece.Group = 0;
                piece.SetColliderEnabled(true);
            }
        }

        if (showOnSolved != null) foreach (GameObject go in showOnSolved) if (go) go.SetActive(true);
        if (hideOnSolved != null) foreach (GameObject go in hideOnSolved) if (go) go.SetActive(false);
        if (missionOnSolved != null && Journal.instance != null) Journal.instance.CompleteMission(missionOnSolved);
        onSolved?.Invoke();

        // Leave the desk and hand the painting to the crow once nothing is left to assemble.
        if (sharedBoard) sharedBoard.PuzzleSolved(this);
        else if (exitAndMakePickupableWhenDone)
            runningTweens.Add(Tween.Delay(this, doneDelay, target => target.FinishOwnBoard()));
    }

    private void FinishOwnBoard()
    {
        if (CurrentState != State.Solved || IsPickupable) return;
        if (focus != null && focus.isFocused) focus.ExitFocus();
        MakePickupable(pickupHighlightMaterial, pickupMass);
    }

    // ---------- carryable painting

    private static readonly int HighlightTexID = Shader.PropertyToID("_BaseTexture");
    private static readonly int PaintingTexPropID = Shader.PropertyToID("_PaintingTex");
    private const int FocusableLayer = 7; // the layer PlayerInteraction looks for focusables on

    /// <summary>
    /// Turns the finished painting into one object the crow can pick up (GrabbableComponent + Rigidbody +
    /// BoxCollider on a new root, its pieces as children). The pieces leave the board and can't be dragged any more.
    /// </summary>
    public void MakePickupable(Material highlightMaterial, float mass)
    {
        if (IsPickupable || CurrentState != State.Solved || pieces.Count == 0) return;
        IsPickupable = true;
        if (dragging) EndDrag(false);

        // Root in the middle of the painting, lying like the board, in this puzzle's scene.
        Bounds world = default;
        bool any = false;
        foreach (PaintingPiece piece in pieces)
        {
            if (!piece.TryGetComponent(out Renderer r)) continue;
            if (!any) { world = r.bounds; any = true; }
            else world.Encapsulate(r.bounds);
        }
        var root = new GameObject($"{puzzleId} Painting (carryable)") { layer = FocusableLayer };
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, gameObject.scene);
        root.transform.SetPositionAndRotation(world.center, board ? board.rotation : transform.rotation);

        // The highlight copy reads _BaseTexture; give it this puzzle's painting through each piece's block.
        Texture painting = paintingTexture;
        if (!painting && pieceMaterial && pieceMaterial.HasTexture(PaintingTexPropID)) painting = pieceMaterial.GetTexture(PaintingTexPropID);
        var block = new MaterialPropertyBlock();

        Bounds local = default;
        bool anyLocal = false;
        foreach (PaintingPiece piece in pieces)
        {
            piece.transform.SetParent(root.transform, true);
            // Only the root's box collider: a child collider would join the Rigidbody and catch the desk clicks.
            if (piece.TryGetComponent(out MeshCollider meshCollider)) Destroy(meshCollider);

            if (piece.TryGetComponent(out MeshRenderer rend))
            {
                if (painting)
                {
                    rend.GetPropertyBlock(block);
                    block.SetTexture(HighlightTexID, painting);
                    rend.SetPropertyBlock(block);
                }
            }

            if (piece.TryGetComponent(out MeshFilter filter) && filter.sharedMesh)
            {
                Bounds b = filter.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = new Vector3(
                        (c & 1) == 0 ? b.min.x : b.max.x,
                        (c & 2) == 0 ? b.min.y : b.max.y,
                        (c & 4) == 0 ? b.min.z : b.max.z);
                    Vector3 p = root.transform.InverseTransformPoint(piece.transform.TransformPoint(corner));
                    if (!anyLocal) { local = new Bounds(p, Vector3.zero); anyLocal = true; }
                    else local.Encapsulate(p);
                }
            }
        }

        var box = root.AddComponent<BoxCollider>();
        if (anyLocal)
        {
            Vector3 size = local.size;
            size.y = Mathf.Max(size.y, 0.01f); // the painting is paper-thin; give it something to aim at and land on
            box.center = local.center;
            box.size = size;
        }

        var body = root.AddComponent<Rigidbody>();
        body.mass = mass;
        body.isKinematic = true; // stays put on the desk until the crow drops it (PlayerInteraction turns physics on)
        body.useGravity = false;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

        // Added after the pieces are children, so its Awake finds their renderers; then the highlight.
        var grabbable = root.AddComponent<GrabbableComponent>();
        if (highlightMaterial)
        {
            grabbable.HighlightMaterial = highlightMaterial;
            grabbable.RefreshMaterials();
        }

        Debug.Log($"[PaintingPuzzle] '{puzzleId}' is now a carryable painting.", root);
    }

    // ---------- editor

    [ContextMenu("Solve Now (Play Mode)")]
    private void SolveNow()
    {
        if (!Application.isPlaying || CurrentState != State.Playing) return;
        foreach (PaintingPiece piece in pieces) piece.Group = 0;
        Lock();
    }

    private void OnDrawGizmosSelected()
    {
        Transform b = sharedBoard ? sharedBoard.transform : board ? board : transform;
        Gizmos.matrix = b.localToWorldMatrix;
        // A shared board draws its own play area.
        if (!sharedBoard)
        {
            Gizmos.color = new Color(0.4f, 0.9f, 0.6f, 0.9f);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(playArea.x * 2f, 0f, playArea.y * 2f));
            PaintingBoard.DrawDeadzoneGizmo(playArea, spawnDeadzone);
        }
        Gizmos.color = new Color(1f, 0.8f, 0.3f, 0.9f);
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(paintingSize.x, 0f, paintingSize.y));
        Gizmos.DrawLine(Vector3.zero, new Vector3(0f, 0f, paintingSize.y * 0.5f)); // painting top
    }
}
