using FMODUnity;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// A blob of paint on the palette: an Image on a Canvas. Click it while the canvas is focused to put
/// its colour on the brush. Leave Paint Color empty to make an eraser.
/// The Image is tinted with the colour, so every swatch can use the same greyscale blob sprite.
/// </summary>
public class PaintSwatch : InteractInFocus
{
    [Header("Paint")]
    [Tooltip("The colour this swatch puts on the brush. Leave empty to make an eraser.")]
    [SerializeField] private PaintColor paintColor;
    [Tooltip("Optional. Turned on while this swatch is the one on the brush (keep it off by default).")]
    [SerializeField] private GameObject selectedIndicator;
    [Tooltip("Optional. Plays when this swatch is picked.")]
    [SerializeField] private EventReference pickSound;

    public PaintColor SwatchColor => paintColor;
    public bool IsEraser => paintColor == null;

    private PlayerPaintBrush brush;

    private void Start()
    {
        ApplyTint();
        brush = PlayerPaintBrush.GetOrCreate();
        brush.Changed += OnBrushChanged;
        OnBrushChanged(brush);
    }

    private void OnDestroy()
    {
        if (brush != null) brush.Changed -= OnBrushChanged;
    }

    private void ApplyTint()
    {
        if (paintColor != null && TryGetComponent<Image>(out Image img) ) img.color = paintColor.color;
    }

#if UNITY_EDITOR
    // Show the colour in the editor as soon as it's assigned (delayed: UI can't be changed inside OnValidate).
    private void OnValidate()
    {
        UnityEditor.EditorApplication.delayCall += () => { if (this != null) ApplyTint(); };
    }
#endif

    public override void InteractWhileFocus()
    {
        PlayerPaintBrush b = PlayerPaintBrush.GetOrCreate();
        if (IsEraser) b.PickEraser();
        else b.Pick(paintColor);

        if (!pickSound.IsNull)
            AudioManager.PlayOneShot(pickSound, focusableManager != null ? focusableManager.transform.position : default);
    }

    private void OnBrushChanged(PlayerPaintBrush b)
    {
        if (selectedIndicator == null) return;
        bool selected = IsEraser ? b.Mode == BrushMode.Eraser
                                 : b.Mode == BrushMode.Paint && b.HeldColor == paintColor;
        selectedIndicator.SetActive(selected);
    }
}
