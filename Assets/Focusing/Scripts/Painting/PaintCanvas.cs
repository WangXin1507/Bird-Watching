using System;
using System.Collections.Generic;
using System.Linq;
using FMODUnity;
using UnityEngine;
using UnityEngine.Events;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Ties a painting puzzle together. Put it on the same object as FocusingInteract (camera + cursor).
/// The pieces (PaintRegion) and palette (PaintSwatch) are Images on a Canvas placed as children of
/// this object; they're found and hooked up automatically when the game starts.
/// The picture is solved when every piece has its target colour, which completes the mission and
/// locks the canvas.
///
/// Right-click the component header for editor tools:
///  - "Capture Targets From Current Colors": tint the pieces' Image colours in the editor to paint the
///    finished picture, run this, and each piece's Target Color becomes the closest swatch colour.
///  - "Preview Solution" / "Reset To Unpainted": check the answer in the Scene view.
/// </summary>
[RequireComponent(typeof(FocusingInteract))]
public class PaintCanvas : MonoBehaviour
{
    [Tooltip("Optional. Completed in the Journal when the picture is solved.")]
    [SerializeField] private MissionData missionData;
    [Tooltip("Optional. Plays every time a piece is painted or erased.")]
    [SerializeField] private EventReference paintSound;
    [Tooltip("Optional. Plays when the picture is solved.")]
    [SerializeField] private EventReference completeSound;
    [Tooltip("Optional. Anything else that should happen when the picture is solved.")]
    public UnityEvent onCompleted;

    public IReadOnlyList<PaintRegion> Regions => regions;
    public FocusingInteract Focus { get; private set; }
    public bool IsComplete { get; private set; }
    public int CorrectCount => regions.Count(r => r.IsCorrect);
    public float Progress => regions.Count == 0 ? 0f : (float)CorrectCount / regions.Count;

    public event Action<PaintCanvas> CanvasChanged;
    public event Action<PaintCanvas> Completed;

    private readonly List<PaintRegion> regions = new List<PaintRegion>();
    private bool wasFocused;

    private void Awake()
    {
        Focus = GetComponent<FocusingInteract>();

        // Children with no focus assigned belong to this canvas.
        foreach (InteractInFocus t in GetComponentsInChildren<InteractInFocus>(true))
            if (t.focusableManager == null) t.focusableManager = Focus;

        regions.AddRange(FindOwned<PaintRegion>(Focus));
        foreach (PaintRegion r in regions) r.Changed += OnRegionChanged;

        if (regions.Count == 0)
            Debug.LogWarning($"PaintCanvas {name}: no PaintRegions found. Put the picture's Canvas under this object.", this);
        else if (regions.All(r => !r.HasTarget))
            Debug.LogWarning($"PaintCanvas {name}: no piece has a Target Color, so the picture can't be solved.", this);
    }

    private void OnDestroy()
    {
        foreach (PaintRegion r in regions)
            if (r != null) r.Changed -= OnRegionChanged;
    }

    private void Update()
    {
        // Empty the brush when the player leaves the canvas.
        bool focused = Focus.isFocused;
        if (wasFocused && !focused && PlayerPaintBrush.Instance != null)
            PlayerPaintBrush.Instance.Clear();
        wasFocused = focused;
    }

    private void OnRegionChanged(PaintRegion region)
    {
        if (!paintSound.IsNull) AudioManager.PlayOneShot(paintSound, transform.position);
        CanvasChanged?.Invoke(this);

        if (!IsComplete && regions.All(r => r.IsCorrect))
            Complete();
    }

    private void Complete()
    {
        IsComplete = true;
        foreach (PaintRegion r in regions) r.Locked = true;

        if (!completeSound.IsNull) AudioManager.PlayOneShot(completeSound, transform.position);
        if (missionData != null && Journal.instance != null)
            Journal.instance.CompleteMission(missionData);

        Completed?.Invoke(this);
        onCompleted?.Invoke();
    }

    /// <summary>Erase every piece and unlock the canvas (e.g. for a reset button).</summary>
    public void ResetCanvas()
    {
        IsComplete = false;
        foreach (PaintRegion r in regions)
        {
            r.Locked = false;
            r.Clear();
        }
    }

    /// <summary>Components under this object, plus any elsewhere whose Focusable Manager is this canvas.</summary>
    private List<T> FindOwned<T>(FocusingInteract focus) where T : InteractInFocus
    {
        var found = new List<T>(GetComponentsInChildren<T>(true));
        foreach (T t in FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (t.focusableManager == focus && !found.Contains(t)) found.Add(t);
        return found;
    }

    // ---------------------------------------------------------------- editor tools

#if UNITY_EDITOR
    [ContextMenu("Capture Targets From Current Colors")]
    private void CaptureTargetsFromColors()
    {
        var focus = GetComponent<FocusingInteract>();
        List<PaintColor> palette = FindOwned<PaintSwatch>(focus)
            .Where(s => !s.IsEraser).Select(s => s.SwatchColor).Distinct().ToList();
        if (palette.Count == 0)
        {
            Debug.LogWarning("PaintCanvas: add some PaintSwatches with colours under this object first.", this);
            return;
        }

        foreach (PaintRegion r in FindOwned<PaintRegion>(focus))
        {
            Color c = r.Image.color;
            Undo.RecordObjects(new UnityEngine.Object[] { r, r.Image }, "Capture Paint Targets");

            // A piece left white doesn't need a colour.
            r.SetTargetColor(SqrDistance(c, PaintRegion.UnpaintedTint) < 0.0001f
                ? null
                : palette.OrderBy(p => SqrDistance(p.color, c)).First());
            r.Image.color = PaintRegion.UnpaintedTint;

            EditorUtility.SetDirty(r);
            EditorUtility.SetDirty(r.Image);
        }
    }

    [ContextMenu("Preview Solution")]
    private void PreviewSolution()
    {
        foreach (PaintRegion r in FindOwned<PaintRegion>(GetComponent<FocusingInteract>()))
        {
            Undo.RecordObject(r.Image, "Preview Paint Solution");
            r.Image.color = r.TargetColor != null ? r.TargetColor.color : PaintRegion.UnpaintedTint;
        }
    }

    [ContextMenu("Reset To Unpainted")]
    private void ResetToUnpainted()
    {
        foreach (PaintRegion r in FindOwned<PaintRegion>(GetComponent<FocusingInteract>()))
        {
            Undo.RecordObject(r.Image, "Reset Paint Preview");
            r.Image.color = PaintRegion.UnpaintedTint;
        }
    }

    private static float SqrDistance(Color a, Color b)
    {
        float dr = a.r - b.r, dg = a.g - b.g, db = a.b - b.b;
        return dr * dr + dg * dg + db * db;
    }
#endif
}
