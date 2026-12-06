using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// A small pile of torn painting scraps lying in the world. Interacting with it adds its pieces to the
/// PaintingPieceInventory under the puzzle id, and the pile fades away.
///
/// The pile is built from the real pieces of its puzzle (same tear, same painting), found by Puzzle Id
/// or assigned directly, so the player sees the scraps they'll later assemble. It is generated, never
/// saved: in the editor it's a preview, in play mode it's rebuilt on enable. The pile is only a look;
/// it is not part of the puzzle and can't be dragged.
/// </summary>
public class PaintingPiecePickup : Interactable
{
    private const string PileName = "Pile (generated)";
    private static readonly int PaintingTexID = Shader.PropertyToID("_PaintingTex");
    private static readonly int RevealID = Shader.PropertyToID("_progress");
    private static readonly int RevealMinID = Shader.PropertyToID("_RevealMin");
    private static readonly int RevealMaxID = Shader.PropertyToID("_RevealMax");
    private static readonly int HealID = Shader.PropertyToID("_Heal");
    // The highlight and reveal materials read these, and sample them with the pieces' painting UVs.
    private static readonly int HighlightTexID = Shader.PropertyToID("_BaseTexture");
    private static readonly int BaseColorMapID = Shader.PropertyToID("_BaseColorMap");
    private static readonly int BaseMapID = Shader.PropertyToID("_BaseMap"); // URP Lit name

    [Tooltip("Must match the Puzzle Id on the PaintingPuzzle desk.")]
    [SerializeField] private string puzzleId = "TornPainting";
    [Tooltip("How many pieces this pickup counts as. The pile shows this many of the puzzle's pieces.")]
    [SerializeField, Min(1)] private int pieceCount = 1;

    [Header("Pile")]
    [Tooltip("Optional. The puzzle whose pieces the pile shows. Empty: found by Puzzle Id in the loaded scenes.")]
    [SerializeField] private PaintingPuzzle puzzle;
    [Tooltip("Size of the scraps compared with the puzzle's real pieces.")]
    [SerializeField, Min(0.01f)] private float pileScale = 1f;
    [Tooltip("How far (metres, before Pile Scale) the scraps spread from the centre.")]
    [SerializeField, Min(0f)] private float pileRadius = 0.05f;
    [Tooltip("Height between stacked scraps (metres, before Pile Scale).")]
    [SerializeField, Min(0f)] private float layerHeight = 0.0015f;
    [Tooltip("Random tilt per scrap, in degrees.")]
    [SerializeField, Range(0f, 15f)] private float maxTilt = 4f;
    [Tooltip("Changes which scraps are shown and how they lie. 0 = derived from the Puzzle Id and object name.")]
    [SerializeField] private int pileSeed = 0;
    [Tooltip("Turn this object's own mesh (e.g. the placeholder cube) off in play mode once the pile is built.")]
    [SerializeField] private bool hideOwnRenderer = true;
    [Tooltip("Resize the BoxCollider on this object to cover the pile, so it's easy to target.")]
    [SerializeField] private bool fitColliderToPile = true;

    [Header("If the puzzle isn't in this scene")]
    [Tooltip("Used when no PaintingPuzzle with this id is loaded (e.g. the pickup is in another scene).")]
    [SerializeField] private Material fallbackMaterial;
    [SerializeField] private Texture fallbackPainting;
    [SerializeField] private Vector2 fallbackPaintingSize = new Vector2(0.48f, 0.36f);
    [SerializeField, Min(1)] private int fallbackColumns = 3;
    [SerializeField, Min(1)] private int fallbackRows = 3;
    [SerializeField] private int fallbackTearSeed = 11;

    [Header("On pickup")]
    [Tooltip("Seconds the pile takes to fade away (trinket reveal shader). 0 = vanish at once.")]
    [SerializeField, Min(0f)] private float fadeDuration = 0.6f;

    private readonly List<Mesh> pileMeshes = new List<Mesh>();
    private bool pickedUp;
    private Transform pileRoot;
    private Texture pileTexture;

    private void OnEnable()
    {
        if (!Application.isPlaying || pickedUp) return;
        // Focusable's Awake has already set up the highlight for this object's own renderer;
        // build the pile, then let it set up the scraps too.
        if (BuildPile())
        {
            if (hideOwnRenderer && TryGetComponent(out MeshRenderer own))
            {
                own.enabled = false;
                Destroy(own); // gone for good, so the fade can't turn it back on
            }
            RefreshMaterials();
            // The highlight copies can't find the painting on the TornPaper material (it lives in _PaintingTex
            // via the property block), so give their _BaseTexture this pile's painting directly as well.
            if (pileTexture && pileRoot)
                foreach (Renderer rend in pileRoot.GetComponentsInChildren<Renderer>())
                    if (rend.sharedMaterial && rend.sharedMaterial.HasTexture(HighlightTexID))
                        rend.sharedMaterial.SetTexture(HighlightTexID, pileTexture);
        }
    }

    public override void Interact()
    {
        if (pickedUp) return;
        pickedUp = true;

        PaintingPieceInventory.Add(puzzleId, pieceCount);
        Debug.Log($"Picked up {pieceCount} piece(s) of '{puzzleId}'. Now holding {PaintingPieceInventory.Count(puzzleId)}.");

        LoseFocus();
        enabled = false;
        foreach (Collider col in GetComponents<Collider>()) col.enabled = false;
        FadeAway().Forget();
    }

    private async UniTaskVoid FadeAway()
    {
        if (fadeDuration > 0f)
        {
            // The scraps' property blocks pin _progress at 1 for the TornPaper shader, which would also pin
            // RevealFade's reveal material (same property). Keep only the painting textures for the fade.
            var block = new MaterialPropertyBlock();
            foreach (Renderer rend in GetComponentsInChildren<Renderer>())
            {
                rend.GetPropertyBlock(block);
                Texture painting = block.GetTexture(PaintingTexID);
                block.Clear();
                if (painting)
                {
                    block.SetTexture(PaintingTexID, painting);
                    block.SetTexture(HighlightTexID, painting);
                    block.SetTexture(BaseColorMapID, painting);
                    block.SetTexture(BaseMapID, painting);
                }
                rend.SetPropertyBlock(block);
            }
            await RevealFade.Out(gameObject, fadeDuration);
        }
        if (!this) return;
        gameObject.SetActive(false);
        RevealFade.ShowInstant(gameObject); // hand back its materials; it stays inactive
    }

    // ------------------------------------------------------------------ pile

    /// <summary>Destroys any old pile and builds a new one. Returns false if there's nothing to build from.</summary>
    private bool BuildPile()
    {
        ClearPile();

        if (!TryGetSource(out TornPaintingGenerator.Settings settings, out Material material, out Texture painting))
        {
            Debug.LogWarning($"[PaintingPiecePickup] '{name}': no PaintingPuzzle with id '{puzzleId}' loaded and no " +
                             "Fallback Material set; keeping its own mesh.", this);
            return false;
        }

        List<TornPaintingGenerator.PieceShape> shapes = TornPaintingGenerator.Tear(settings);
        int seed = pileSeed != 0 ? pileSeed : (puzzleId + "/" + name).GetHashCode();
        var rng = new System.Random(seed);

        // Which pieces lie here: a stable random pick of pieceCount of them.
        for (int i = shapes.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (shapes[i], shapes[j]) = (shapes[j], shapes[i]);
        }
        int count = Mathf.Min(pieceCount, shapes.Count);

        var root = new GameObject(PileName);
        pileRoot = root.transform;
        pileTexture = painting;
        root.layer = gameObject.layer;
        root.transform.SetParent(transform, false);
        // Undo this object's (possibly non-uniform) scale so the scraps keep their real shape.
        Vector3 parentScale = transform.lossyScale;
        root.transform.localScale = new Vector3(
            pileScale / Mathf.Max(1e-5f, Mathf.Abs(parentScale.x)),
            pileScale / Mathf.Max(1e-5f, Mathf.Abs(parentScale.y)),
            pileScale / Mathf.Max(1e-5f, Mathf.Abs(parentScale.z)));
        // Sit on the bottom of this object's bounds if it has a mesh, else on its pivot.
        if (TryGetComponent(out MeshFilter ownFilter) && ownFilter.sharedMesh)
            root.transform.localPosition = new Vector3(0f, ownFilter.sharedMesh.bounds.min.y, 0f);
        if (!Application.isPlaying) root.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;

        var block = new MaterialPropertyBlock();
        for (int i = 0; i < count; i++)
        {
            TornPaintingGenerator.PieceShape shape = shapes[i];
            Mesh mesh = TornPaintingGenerator.BuildMesh(shape, settings);
            if (!Application.isPlaying) mesh.hideFlags = HideFlags.DontSave;
            pileMeshes.Add(mesh);

            // Slot: where the scrap lies. Its mesh is centred on the painting, so offset it by its centroid.
            float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
            float radius = Mathf.Sqrt((float)rng.NextDouble()) * pileRadius;
            var slot = new GameObject($"Scrap {shape.cell.x},{shape.cell.y}");
            slot.layer = gameObject.layer;
            slot.transform.SetParent(root.transform, false);
            slot.transform.localPosition = new Vector3(Mathf.Cos(angle) * radius, (i + 1) * layerHeight, Mathf.Sin(angle) * radius);
            slot.transform.localRotation = Quaternion.Euler(
                ((float)rng.NextDouble() * 2f - 1f) * maxTilt,
                (float)rng.NextDouble() * 360f,
                ((float)rng.NextDouble() * 2f - 1f) * maxTilt);

            var scrap = new GameObject("Mesh", typeof(MeshFilter), typeof(MeshRenderer));
            scrap.layer = gameObject.layer;
            scrap.transform.SetParent(slot.transform, false);
            scrap.transform.localPosition = new Vector3(-shape.centroid.x, 0f, -shape.centroid.y);
            if (!Application.isPlaying) slot.hideFlags = scrap.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;

            scrap.GetComponent<MeshFilter>().sharedMesh = mesh;
            var rend = scrap.GetComponent<MeshRenderer>();
            rend.sharedMaterial = material;

            // Same per-piece setup as PaintingPiece: fully shown, torn (not healed), this puzzle's painting.
            float vMin = 1f, vMax = 0f;
            foreach (Vector2 uv in mesh.uv) { vMin = Mathf.Min(vMin, uv.y); vMax = Mathf.Max(vMax, uv.y); }
            block.Clear();
            block.SetFloat(RevealMinID, vMin);
            block.SetFloat(RevealMaxID, vMax);
            block.SetFloat(RevealID, 1f);
            block.SetFloat(HealID, 0f);
            if (painting)
            {
                block.SetTexture(PaintingTexID, painting);
                block.SetTexture(HighlightTexID, painting);
                block.SetTexture(BaseColorMapID, painting);
                block.SetTexture(BaseMapID, painting);
            }
            rend.SetPropertyBlock(block);
        }

        if (fitColliderToPile) FitCollider(root.transform);
        return true;
    }

    private bool TryGetSource(out TornPaintingGenerator.Settings settings, out Material material, out Texture painting)
    {
        PaintingPuzzle source = puzzle ? puzzle : FindPuzzle();
        if (source && source.PieceMaterial)
        {
            settings = source.TearSettings;
            material = source.PieceMaterial;
            painting = source.PaintingTexture;
        }
        else
        {
            settings = new TornPaintingGenerator.Settings
            {
                size = fallbackPaintingSize,
                columns = fallbackColumns,
                rows = fallbackRows,
                seed = fallbackTearSeed,
                roughness = 0.55f,
                cornerJitter = 0.22f,
                subdivisions = 5,
                edgeBand = 0.012f,
            };
            material = fallbackMaterial;
            painting = fallbackPainting;
        }

        if (!painting && material && material.HasTexture(PaintingTexID)) painting = material.GetTexture(PaintingTexID);
        return material;
    }

    private PaintingPuzzle FindPuzzle()
    {
        foreach (PaintingPuzzle candidate in FindObjectsByType<PaintingPuzzle>(FindObjectsInactive.Include))
            if (candidate.PuzzleId == puzzleId) return candidate;
        return null;
    }

    private void FitCollider(Transform pile)
    {
        if (!TryGetComponent(out BoxCollider box)) return;

        bool any = false;
        Bounds local = default;
        foreach (MeshFilter filter in pile.GetComponentsInChildren<MeshFilter>())
        {
            Bounds b = filter.sharedMesh.bounds;
            for (int c = 0; c < 8; c++)
            {
                Vector3 corner = new Vector3(
                    (c & 1) == 0 ? b.min.x : b.max.x,
                    (c & 2) == 0 ? b.min.y : b.max.y,
                    (c & 4) == 0 ? b.min.z : b.max.z);
                Vector3 p = transform.InverseTransformPoint(filter.transform.TransformPoint(corner));
                if (!any) { local = new Bounds(p, Vector3.zero); any = true; }
                else local.Encapsulate(p);
            }
        }
        if (!any) return;

        // Give the flat pile some height so it's easy to aim at.
        float minHeight = 0.03f / Mathf.Max(1e-5f, Mathf.Abs(transform.lossyScale.y));
        Vector3 size = local.size;
        if (size.y < minHeight)
        {
            local.center += new Vector3(0f, (minHeight - size.y) * 0.5f, 0f);
            size.y = minHeight;
        }

        if (!Application.isPlaying) return; // never change the saved collider from the editor preview
        box.center = local.center;
        box.size = size;
    }

    private void ClearPile()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child.name != PileName) continue;
            if (Application.isPlaying) Destroy(child.gameObject);
            else DestroyImmediate(child.gameObject);
        }
        foreach (Mesh mesh in pileMeshes)
        {
            if (!mesh) continue;
            if (Application.isPlaying) Destroy(mesh);
            else DestroyImmediate(mesh);
        }
        pileMeshes.Clear();
    }

    private void OnDestroy()
    {
        foreach (Mesh mesh in pileMeshes)
            if (mesh) { if (Application.isPlaying) Destroy(mesh); else DestroyImmediate(mesh); }
        pileMeshes.Clear();
    }

    // ------------------------------------------------------------------ editor preview

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (Application.isPlaying) return;
        // Rebuilding inside OnValidate isn't allowed; do it right after.
        EditorApplication.delayCall += RebuildPreview;
    }

    /// <summary>Rebuilds the editor preview. Also called by PaintingPuzzle when its settings change.</summary>
    [ContextMenu("Rebuild Pile Preview")]
    public void RebuildPreview()
    {
        if (this && !Application.isPlaying && isActiveAndEnabled && gameObject.scene.IsValid()) BuildPile();
    }
#endif
}
