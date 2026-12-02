using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// On-screen pointer for focus mode (flower bed and any future focus system).
/// Moved by mouse movement or the left stick / d-pad, hovers InteractInFocus targets that belong
/// to the active FocusingInteract, and helps controller players aim with slowdown + magnetism.
///
/// Drop this on any object (e.g. Game Logic) to tweak it in the Inspector. Assign "Custom Cursor"
/// to use your own Image on your own canvas; otherwise a ring cursor is generated.
/// If no FocusCursor exists, one is created with default settings the first time focus mode starts.
/// </summary>
public class FocusCursor : MonoBehaviour
{
    public static FocusCursor Instance { get; private set; }

    [Header("Custom Cursor (optional)")]
    [Tooltip("Your own cursor: a RectTransform (usually with an Image) on any canvas. It is moved, " +
             "scaled on hover and shown/hidden; its size, sprite and canvas settings stay yours. " +
             "Leave empty to use the generated cursor below.")]
    [SerializeField] private RectTransform customCursor;
    [Tooltip("Tint the custom cursor's Image with Idle/Hover Color. Off keeps your Image's own color.")]
    [SerializeField] private bool tintCustomCursor = false;

    [Header("Generated Cursor / Shared Look")]
    [Tooltip("Sprite for the generated cursor. A simple ring is generated if left empty.")]
    [SerializeField] private Sprite sprite;
    [Tooltip("Generated cursor size at 1080p; scales with screen height.")]
    [SerializeField] private float size = 40f;
    [SerializeField] private Color idleColor = new Color(1f, 1f, 1f, 0.85f);
    [SerializeField] private Color hoverColor = new Color(1f, 0.85f, 0.3f, 1f);
    [SerializeField] private float hoverScale = 1.3f;
    [SerializeField] private float animSpeed = 14f;
    [SerializeField] private int sortingOrder = 50;

    [Header("Mouse")]
    [SerializeField] private float mouseSensitivity = 1f;

    [Header("Stick")]
    [Tooltip("Pixels per second at full deflection, at 1080p.")]
    [SerializeField] private float stickSpeed = 900f;
    [SerializeField, Range(0f, 0.5f)] private float stickDeadzone = 0.15f;
    [Tooltip("1 = linear. Higher gives finer control near the centre of the stick.")]
    [SerializeField, Range(1f, 3f)] private float stickExponent = 2f;

    [Header("Controller Aim Assist")]
    [Tooltip("Speed multiplier while over a target, so it's easy to stop on it.")]
    [SerializeField, Range(0.1f, 1f)] private float hoverFriction = 0.45f;
    [Tooltip("Screen radius (pixels at 1080p) in which a resting cursor drifts onto the nearest target.")]
    [SerializeField] private float magnetRadius = 90f;
    [Tooltip("How quickly the cursor drifts onto the target. 0 disables magnetism.")]
    [SerializeField] private float magnetStrength = 10f;
    [Tooltip("Start on the target nearest the screen centre when focus begins with a controller.")]
    [SerializeField] private bool snapToNearestOnBegin = true;

    public FocusingInteract Owner { get; private set; }
    public InteractInFocus Hovered { get; private set; }
    public Vector2 ScreenPosition { get; private set; }
    public bool IsActive => Owner != null;

    private readonly List<InteractInFocus> targets = new List<InteractInFocus>();
    private RectTransform cursorRect;
    private Image cursorImage;
    private Canvas canvas;
    private bool stickDriven;
    private float currentScale = 1f;
    private bool usingCustom;
    private Vector3 customBaseScale = Vector3.one;

    private float ScreenScale => Screen.height / 1080f;

    // ---------------------------------------------------------------- creation

    public static FocusCursor GetOrCreate()
    {
        if (Instance != null) return Instance;
        var found = FindFirstObjectByType<FocusCursor>();
        if (found != null) return found;
        return new GameObject("FocusCursor").AddComponent<FocusCursor>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
        BuildVisual();
        SetVisible(false);
    }

    private void Start()
    {
        if (InputManager.Instance != null) InputManager.Instance.ModeChanged += OnModeChanged;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        if (InputManager.Instance != null) InputManager.Instance.ModeChanged -= OnModeChanged;
        Instance = null;
    }

    private void BuildVisual()
    {
        if (customCursor != null)
        {
            if (transform.IsChildOf(customCursor))
                Debug.LogError("[FocusCursor] Put this component on another object (e.g. Game Logic), not on " +
                               "the custom cursor or its parents: hiding the cursor would disable this script.", this);

            usingCustom = true;
            cursorRect = customCursor;
            cursorImage = customCursor.GetComponent<Image>();
            canvas = customCursor.GetComponentInParent<Canvas>();
            customBaseScale = customCursor.localScale;
            if (canvas == null)
                Debug.LogWarning("[FocusCursor] Custom cursor isn't under a Canvas; it won't be visible.", customCursor);

            // The cursor must never eat clicks meant for UI underneath it.
            foreach (var g in customCursor.GetComponentsInChildren<Graphic>(true))
                g.raycastTarget = false;
            return;
        }

        var canvasGO = new GameObject("FocusCursorCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);
        canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;
        // No GraphicRaycaster: the cursor must never block clicks.

        var imageGO = new GameObject("Cursor", typeof(RectTransform));
        imageGO.transform.SetParent(canvasGO.transform, false);
        cursorRect = (RectTransform)imageGO.transform;
        cursorRect.anchorMin = cursorRect.anchorMax = Vector2.zero;
        cursorRect.pivot = new Vector2(0.5f, 0.5f);
        cursorImage = imageGO.AddComponent<Image>();
        cursorImage.raycastTarget = false;
        cursorImage.sprite = sprite != null ? sprite : CreateRingSprite();
        cursorImage.color = idleColor;
    }

    private static Sprite CreateRingSprite()
    {
        const int res = 64;
        var tex = new Texture2D(res, res, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
        float c = (res - 1) * 0.5f;
        for (int y = 0; y < res; y++)
        for (int x = 0; x < res; x++)
        {
            float d = Vector2.Distance(new Vector2(x, y), new Vector2(c, c));
            // White ring with a dark outline so it reads on any background, plus a centre dot.
            float ring = Mathf.Clamp01(1f - Mathf.Abs(d - 24f) / 3.5f);
            float outline = Mathf.Clamp01(1f - Mathf.Abs(d - 24f) / 6f) - ring;
            float dot = Mathf.Clamp01(1f - (d - 3f) / 1.5f);
            float white = Mathf.Max(ring, dot);
            float alpha = Mathf.Clamp01(white + outline * 0.6f);
            float shade = alpha > 0f ? white / alpha : 0f;
            tex.SetPixel(x, y, new Color(shade, shade, shade, alpha));
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, res, res), new Vector2(0.5f, 0.5f), 100f);
    }

    // ---------------------------------------------------------------- public API

    /// <summary>Show the cursor and start hovering the targets that belong to this focus object.</summary>
    public void Begin(FocusingInteract owner)
    {
        Owner = owner;
        CollectTargets();
        SetHovered(null);

        ScreenPosition = new Vector2(Screen.width, Screen.height) * 0.5f;
        stickDriven = InputManager.Instance != null && InputManager.Instance.UsingGamepad;
        if (stickDriven && snapToNearestOnBegin && TryGetNearestTarget(ScreenPosition, float.MaxValue, out Vector2 p))
            ScreenPosition = p;

        currentScale = 1f;
        ApplyVisual(0f);
        SetVisible(InputManager.Instance == null || InputManager.Instance.Mode == InputMode.Focus);
    }

    /// <summary>Hide the cursor and clear hover.</summary>
    public void End()
    {
        SetHovered(null);
        Owner = null;
        targets.Clear();
        SetVisible(false);
    }

    /// <summary>Re-scan targets, e.g. if a focus puzzle spawns new InteractInFocus objects.</summary>
    public void CollectTargets()
    {
        targets.Clear();
        if (Owner == null) return;
        foreach (var t in FindObjectsByType<InteractInFocus>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            if (t.focusableManager == Owner) targets.Add(t);
    }

    // ---------------------------------------------------------------- update

    private void OnModeChanged(InputMode mode)
    {
        // Hide under the pause menu etc., show again when focus resumes.
        SetVisible(IsActive && mode == InputMode.Focus);
        if (mode != InputMode.Focus) SetHovered(null);
    }

    private void Update()
    {
        InputManager input = InputManager.Instance;
        if (!IsActive || input == null || input.Mode != InputMode.Focus) return;
        if (Owner == null || !Owner.isActiveAndEnabled) { End(); return; }

        float dt = Time.unscaledDeltaTime;
        Vector2 pos = ScreenPosition;

        Vector2 mouseDelta = input.FocusPointerDelta;
        Vector2 stick = input.FocusCursorMove;
        float stickMag = stick.magnitude;

        if (mouseDelta.sqrMagnitude > 0.01f)
        {
            stickDriven = false;
            pos += mouseDelta * mouseSensitivity;
        }
        else if (stickMag > stickDeadzone)
        {
            stickDriven = true;
            // Remap past the deadzone to 0..1, then curve it for fine control.
            float t = Mathf.InverseLerp(stickDeadzone, 1f, Mathf.Min(stickMag, 1f));
            float speed = stickSpeed * ScreenScale * Mathf.Pow(t, stickExponent);
            if (Hovered != null) speed *= hoverFriction;
            pos += stick / stickMag * speed * dt;
        }
        else if (stickDriven && magnetStrength > 0f &&
                 TryGetNearestTarget(pos, magnetRadius * ScreenScale, out Vector2 target))
        {
            // Resting stick: ease onto the closest target.
            pos = Vector2.Lerp(pos, target, 1f - Mathf.Exp(-magnetStrength * dt));
        }

        pos.x = Mathf.Clamp(pos.x, 0f, Screen.width);
        pos.y = Mathf.Clamp(pos.y, 0f, Screen.height);
        ScreenPosition = pos;

        SetHovered(RaycastTarget(pos));
        ApplyVisual(dt);
    }

    // ---------------------------------------------------------------- targeting

    private InteractInFocus RaycastTarget(Vector2 screenPos)
    {
        Camera cam = Camera.main;

        // 3D: the first collider hit. A non-target in front blocks other 3D targets, as before.
        InteractInFocus first3D = null;
        float dist3D = Mathf.Infinity;
        if (cam != null)
        {
            Ray ray = cam.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, Mathf.Infinity, Owner.RaycastMask, QueryTriggerInteraction.Collide))
            {
                first3D = hit.collider.GetComponentInParent<InteractInFocus>();
                dist3D = hit.distance;
            }
        }
        bool valid3D = IsValidTarget(first3D);

        // UI: the top-most InteractInFocus2D under the cursor.
        InteractInFocus2D bestUI = null;
        float distUI = Mathf.Infinity;
        foreach (InteractInFocus t in targets)
        {
            if (!(t is InteractInFocus2D ui) || !IsValidTarget(ui)) continue;
            if (!ui.ContainsScreenPoint(screenPos, out float d)) continue;

            int order = bestUI == null ? 1 : ui.CompareDrawOrder(bestUI);
            if (order > 0 || (order == 0 && d < distUI))
            {
                bestUI = ui;
                distUI = d;
            }
        }

        // UI isn't blocked by plain 3D colliders (e.g. the easel's interact trigger), only by a closer 3D target.
        if (bestUI != null && !(valid3D && dist3D < distUI)) return bestUI;
        return valid3D ? first3D : null;
    }

    private bool IsValidTarget(InteractInFocus t) => t != null && t.focusableManager == Owner && t.CanSelect;

    private bool TryGetNearestTarget(Vector2 from, float maxDistance, out Vector2 screenPoint)
    {
        screenPoint = from;
        Camera cam = Camera.main;

        float best = maxDistance * maxDistance;
        bool found = false;
        foreach (var t in targets)
        {
            if (t == null || !t.isActiveAndEnabled || !t.CanSelect) continue;

            Vector2 sp;
            if (t is InteractInFocus2D ui)
            {
                if (!ui.TryGetAimScreenPoint(out sp)) continue;
            }
            else
            {
                if (cam == null) continue;
                Vector3 p = cam.WorldToScreenPoint(t.AimPoint);
                if (p.z <= 0f) continue; // behind the camera
                sp = p;
            }

            float d = (sp - from).sqrMagnitude;
            if (d < best)
            {
                best = d;
                screenPoint = sp;
                found = true;
            }
        }
        return found;
    }

    private void SetHovered(InteractInFocus target)
    {
        if (target == Hovered) return;
        if (Hovered != null) Hovered.OnFocusHoverExit();
        Hovered = target;
        if (Hovered != null) Hovered.OnFocusHoverEnter();
    }

    // ---------------------------------------------------------------- visuals

    private void ApplyVisual(float dt)
    {
        if (cursorRect == null) return;
        float targetScale = Hovered != null ? hoverScale : 1f;
        currentScale = dt > 0f ? Mathf.Lerp(currentScale, targetScale, 1f - Mathf.Exp(-animSpeed * dt)) : targetScale;

        Color color = Hovered != null ? hoverColor : idleColor;

        if (usingCustom)
        {
            cursorRect.localScale = customBaseScale * currentScale;
            PlaceOnCanvas(cursorRect, ScreenPosition);
            if (tintCustomCursor && cursorImage != null) cursorImage.color = color;
            return;
        }

        float px = size * ScreenScale * currentScale;
        cursorRect.sizeDelta = new Vector2(px, px);
        cursorRect.position = ScreenPosition; // generated overlay canvas, no scaler: screen pixels
        cursorImage.color = color;
    }

    /// <summary>Moves a RectTransform to a screen point on any canvas type (overlay, camera, world).</summary>
    private void PlaceOnCanvas(RectTransform rect, Vector2 screenPos)
    {
        var parent = rect.parent as RectTransform;
        if (parent == null || canvas == null)
        {
            rect.position = screenPos;
            return;
        }

        Camera cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null
            : (canvas.worldCamera != null ? canvas.worldCamera : Camera.main);
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screenPos, cam, out Vector2 local))
            rect.localPosition = new Vector3(local.x, local.y, rect.localPosition.z);
    }

    private void SetVisible(bool visible)
    {
        // Custom: only toggle the cursor object, the canvas may hold other UI.
        if (usingCustom)
        {
            if (cursorRect != null) cursorRect.gameObject.SetActive(visible);
            return;
        }
        if (canvas != null) canvas.enabled = visible;
    }
}
