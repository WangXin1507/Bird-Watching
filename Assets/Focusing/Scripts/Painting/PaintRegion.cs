using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// One fillable section of the picture: a greyscale Image on a Canvas. Clicking it while focused
/// tints it with the brush colour (painting over a colour replaces it; the eraser clears it).
/// </summary>
[RequireComponent(typeof(Image))]
public class PaintRegion : InteractInFocus2D
{
    /// <summary>Tint of an unpainted piece. White shows the greyscale sprite as it is.</summary>
    public static readonly Color UnpaintedTint = Color.white;
    private const float HoverPreview = 0.35f; // how much of the brush colour shows while hovering
    private const float FadeSpeed = 14f;      // how fast the tint fades to a new colour

    [Header("Paint")]
    [Tooltip("The colour this piece needs for the picture to be solved. Leave empty if it doesn't matter (e.g. outlines).")]
    [SerializeField] private PaintColor targetColor;

    public PaintColor PaintedColor { get; private set; }
    public PaintColor TargetColor => targetColor;
    public bool IsPainted => PaintedColor != null;
    public bool HasTarget => targetColor != null;
    public bool IsCorrect => targetColor == null || PaintedColor == targetColor;
    public Image Image => image != null ? image : (image = GetComponent<Image>());

    /// <summary>Set by the PaintCanvas once the picture is finished.</summary>
    public bool Locked { get; set; }

    public override bool CanSelect => base.CanSelect && !Locked;

    /// <summary>Fired whenever this piece is painted or erased.</summary>
    public event Action<PaintRegion> Changed;

    private Image image;
    private Color shownColor;

    protected override void Awake()
    {
        base.Awake();
        shownColor = UnpaintedTint;
        Image.color = shownColor;
    }

    protected override void Update()
    {
        base.Update();

        Color target = DesiredColor();
        if (shownColor == target) return;

        shownColor = Color.Lerp(shownColor, target, 1f - Mathf.Exp(-FadeSpeed * Time.unscaledDeltaTime));
        if (Mathf.Abs(shownColor.r - target.r) + Mathf.Abs(shownColor.g - target.g) +
            Mathf.Abs(shownColor.b - target.b) + Mathf.Abs(shownColor.a - target.a) < 0.002f)
            shownColor = target;
        Image.color = shownColor;
    }

    public override void InteractWhileFocus()
    {
        PlayerPaintBrush brush = PlayerPaintBrush.GetOrCreate();
        if (brush.Mode == BrushMode.Eraser) Clear();
        else if (brush.HasPaint) Paint(brush.HeldColor);
    }

    public void Paint(PaintColor paint)
    {
        if (paint == null) { Clear(); return; }
        if (PaintedColor == paint) return;
        PaintedColor = paint;
        Changed?.Invoke(this);
    }

    public void Clear()
    {
        if (PaintedColor == null) return;
        PaintedColor = null;
        Changed?.Invoke(this);
    }

    private Color DesiredColor()
    {
        Color baseColor = IsPainted ? PaintedColor.color : UnpaintedTint;
        if (!IsHovered || !CanSelect) return baseColor;

        PlayerPaintBrush brush = PlayerPaintBrush.Instance;
        if (brush == null) return baseColor;
        if (brush.HasPaint) return Color.Lerp(baseColor, brush.HeldColor.color, HoverPreview);
        if (brush.Mode == BrushMode.Eraser) return Color.Lerp(baseColor, UnpaintedTint, HoverPreview);
        return baseColor;
    }

    /// <summary>Editor tools only: change the colour this piece needs.</summary>
    public void SetTargetColor(PaintColor paint) => targetColor = paint;
}
