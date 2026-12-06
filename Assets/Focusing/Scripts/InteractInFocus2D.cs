using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// UI version of InteractInFocus, for Images (or any Graphic) on a Canvas.
/// It is still an InteractInFocus, so FocusingInteract and FocusCursor treat it like the 3D ones:
/// the cursor hovers it, Select calls Interact(), and subclasses override InteractWhileFocus.
///
/// Works on Screen Space Overlay, Screen Space Camera and World Space canvases. No colliders needed.
/// If the Image's sprite texture has Read/Write enabled, only the visible (non-transparent) part of
/// the sprite can be clicked, so oddly shaped pieces can overlap without stealing each other's clicks.
/// </summary>
[RequireComponent(typeof(RectTransform))]
public class InteractInFocus2D : InteractInFocus
{
    private const float AlphaHitThreshold = 0.1f;
    private static bool warnedUnreadable;

    private Graphic graphic;
    private Canvas canvas;

    public RectTransform Rect => (RectTransform)transform;
    public Graphic Graphic => graphic != null ? graphic : (graphic = GetComponent<Graphic>());
    public Canvas Canvas => canvas != null ? canvas : (canvas = GetComponentInParent<Canvas>());
    public bool IsOverlay => Canvas != null && Canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay;

    private Camera EventCamera
    {
        get
        {
            if (Canvas == null || IsOverlay) return null;
            Camera cam = Canvas.rootCanvas.worldCamera;
            return cam != null ? cam : Camera.main;
        }
    }

    protected virtual void Awake()
    {
        SetupShapeHitTest();
    }

    /// <summary>Clicks only land on the visible part of the sprite, when the texture allows it.</summary>
    private void SetupShapeHitTest()
    {
        if (!(Graphic is Image image) || image.sprite == null) return;

        if (image.sprite.texture != null && image.sprite.texture.isReadable)
        {
            if (image.alphaHitTestMinimumThreshold <= 0f) image.alphaHitTestMinimumThreshold = AlphaHitThreshold;
            return;
        }

        // An unreadable texture with a threshold set logs an error every frame, so fall back to the rectangle.
        //image.alphaHitTestMinimumThreshold = 0f;
        if (!warnedUnreadable)
        {
            warnedUnreadable = true;
            Debug.Log($"[InteractInFocus2D] '{image.sprite.texture.name}' doesn't have Read/Write enabled, so pieces " +
                      "are clicked by their rectangle. Turn on Read/Write in the texture's import settings for " +
                      "pixel-accurate clicking.", this);
        }
    }

    /// <summary>Is the screen point over this graphic? distance = how far from the camera (overlay = in front of everything).</summary>
    public bool ContainsScreenPoint(Vector2 screenPos, out float distance)
    {
        distance = Mathf.Infinity;
        if (!isActiveAndEnabled || Canvas == null) return false;

        Camera cam = EventCamera;
        if (!IsOverlay && cam == null) return false;
        if (!RectTransformUtility.RectangleContainsScreenPoint(Rect, screenPos, cam)) return false;
        if (Graphic != null && !Graphic.Raycast(screenPos, cam)) return false; // sprite alpha, CanvasGroup

        if (IsOverlay)
        {
            distance = float.NegativeInfinity;
            return true;
        }

        Ray ray = cam.ScreenPointToRay(screenPos);
        distance = new Plane(Rect.forward, Rect.position).Raycast(ray, out float enter) ? enter : 0f;
        return true;
    }

    /// <summary>Positive if this draws on top of other, negative if under, 0 if unknown (e.g. separate world canvases).</summary>
    public int CompareDrawOrder(InteractInFocus2D other)
    {
        if (other == null || Canvas == null || other.Canvas == null) return 0;
        Canvas a = Canvas.rootCanvas, b = other.Canvas.rootCanvas;

        if (IsOverlay != other.IsOverlay) return IsOverlay ? 1 : -1;

        int layer = SortingLayer.GetLayerValueFromID(a.sortingLayerID)
                    .CompareTo(SortingLayer.GetLayerValueFromID(b.sortingLayerID));
        if (layer != 0) return layer;

        int order = a.sortingOrder.CompareTo(b.sortingOrder);
        if (order != 0) return order;

        if (a == b && Graphic != null && other.Graphic != null)
            return Graphic.depth.CompareTo(other.Graphic.depth);
        return 0;
    }

    public override Vector3 AimPoint => aimPoint != null ? aimPoint.position : Rect.TransformPoint(Rect.rect.center);

    /// <summary>Where controller aim assist pulls the cursor, in screen pixels.</summary>
    public bool TryGetAimScreenPoint(out Vector2 screenPoint)
    {
        Vector3 world = AimPoint;
        if (IsOverlay)
        {
            screenPoint = world; // overlay canvases are laid out in screen pixels
            return true;
        }

        screenPoint = default;
        Camera cam = EventCamera;
        if (cam == null) return false;
        Vector3 sp = cam.WorldToScreenPoint(world);
        screenPoint = sp;
        return sp.z > 0f;
    }
}
