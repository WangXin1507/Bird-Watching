using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Something you can point at and select while its FocusingInteract is focused (e.g. a flower slot).
/// The FocusCursor hovers these and calls Interact() on select, so subclasses only need to
/// override InteractWhileFocus (and optionally the hover hooks).
/// </summary>
public class InteractInFocus : MonoBehaviour
{
    [SerializeField] public FocusingInteract focusableManager;
    [SerializeField] private GameObject appearOnFocus;

    [Header("Focus Cursor Hover")]
    [Tooltip("Optional. Shown while the focus cursor is over this (keep it inactive by default).")]
    [SerializeField] private GameObject hoverHighlight;
    [Tooltip("Optional. Where controller aim assist pulls the cursor. Defaults to the collider's centre.")]
    [SerializeField] protected Transform aimPoint;
    public UnityEvent onHoverEnter;
    public UnityEvent onHoverExit;

    public bool IsHovered { get; private set; }

    private Collider cachedCollider;

    /// <summary>Can the cursor hover/select this right now? Override to block e.g. locked slots.</summary>
    public virtual bool CanSelect => focusableManager != null && focusableManager.isFocused && isActiveAndEnabled;

    /// <summary>World point the controller aim assist snaps to.</summary>
    public virtual Vector3 AimPoint
    {
        get
        {
            if (aimPoint != null) return aimPoint.position;
            if (cachedCollider == null) cachedCollider = GetComponentInChildren<Collider>();
            return cachedCollider != null ? cachedCollider.bounds.center : transform.position;
        }
    }

    protected virtual void Update()
    {
        if (appearOnFocus != null && focusableManager != null)
            appearOnFocus.SetActive(focusableManager.isFocused);
    }

    protected virtual void OnDisable()
    {
        if (IsHovered) OnFocusHoverExit();
    }
    
    public void Interact()
    {
        if (focusableManager != null && focusableManager.isFocused)
        {
            InteractWhileFocus();
        }
    }
    
    public virtual void InteractWhileFocus()
    {
        Debug.Log("Interact test: Clicked " + gameObject.name);
    }

    /// <summary>Called by FocusCursor when it starts pointing at this.</summary>
    public virtual void OnFocusHoverEnter()
    {
        if (IsHovered) return;
        IsHovered = true;
        if (hoverHighlight != null) hoverHighlight.SetActive(true);
        onHoverEnter?.Invoke();
    }

    /// <summary>Called by FocusCursor when it stops pointing at this.</summary>
    public virtual void OnFocusHoverExit()
    {
        if (!IsHovered) return; // e.g. already cleared in OnDisable
        IsHovered = false;
        if (hoverHighlight != null) hoverHighlight.SetActive(false);
        onHoverExit?.Invoke();
    }
}
