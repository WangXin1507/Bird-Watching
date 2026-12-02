using System;
using UnityEngine;
using UnityEngine.UI;

public enum BrushMode
{
    None,
    Paint,
    Eraser,
}

/// <summary>
/// The colour currently on the player's brush. The colour stays on after painting, so you can fill
/// many pieces with it. You don't have to add this anywhere: it creates itself when first needed.
/// Add it to an object yourself only if you want Brush Previews.
/// </summary>
public class PlayerPaintBrush : MonoBehaviour
{
    public static PlayerPaintBrush Instance { get; private set; }

    [Tooltip("Optional. Images tinted with the brush colour (e.g. a brush tip or HUD dot). Hidden while the brush is empty.")]
    [SerializeField] private Image[] brushPreviews = Array.Empty<Image>();

    public BrushMode Mode { get; private set; } = BrushMode.None;
    public PaintColor HeldColor { get; private set; }
    public bool HasPaint => Mode == BrushMode.Paint && HeldColor != null;

    /// <summary>Fired whenever the brush colour or mode changes.</summary>
    public event Action<PlayerPaintBrush> Changed;

    public static PlayerPaintBrush GetOrCreate()
    {
        if (Instance != null) return Instance;
        var found = FindFirstObjectByType<PlayerPaintBrush>();
        if (found != null) return found;
        return new GameObject("PlayerPaintBrush").AddComponent<PlayerPaintBrush>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("Duplicate PlayerPaintBrush found, destroying " + gameObject.name);
            Destroy(this);
            return;
        }
        Instance = this;
        RefreshPreviews();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public void Pick(PaintColor paint)
    {
        if (paint == null) { PickEraser(); return; }
        if (Mode == BrushMode.Paint && HeldColor == paint) return;
        Mode = BrushMode.Paint;
        HeldColor = paint;
        NotifyChanged();
    }

    public void PickEraser()
    {
        if (Mode == BrushMode.Eraser) return;
        Mode = BrushMode.Eraser;
        HeldColor = null;
        NotifyChanged();
    }

    public void Clear()
    {
        if (Mode == BrushMode.None) return;
        Mode = BrushMode.None;
        HeldColor = null;
        NotifyChanged();
    }

    private void NotifyChanged()
    {
        RefreshPreviews();
        Changed?.Invoke(this);
    }

    private void RefreshPreviews()
    {
        Color tint = Mode switch
        {
            BrushMode.Paint => HeldColor.color,
            BrushMode.Eraser => Color.white,
            _ => Color.clear,
        };
        foreach (Image i in brushPreviews)
            if (i != null) i.color = tint;
    }
}
