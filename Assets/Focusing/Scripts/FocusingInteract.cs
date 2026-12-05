using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Events;

public class FocusingInteract : Interactable
{
    [SerializeField] CinemachineCamera cinemachineCamera;
    [Tooltip("Layers the focus click raycast can hit.")]
    [SerializeField] private LayerMask focusRaycastMask = ~0;

    [Tooltip("Fade the crow out (trinket reveal shader) while focused, and back in on exit.")]
    [SerializeField] private bool hidePlayerWhileFocused = false;

    public bool isFocused = false;

    public LayerMask RaycastMask => focusRaycastMask;

    [Tooltip("Invoked once the focus camera is live and the cursor is showing.")]
    public UnityEvent onFocused;
    [Tooltip("Invoked once the player has control again.")]
    public UnityEvent onUnfocused;
    [Tooltip("Invoked when interacting is refused because no IFocusGate allows it (e.g. no puzzle pieces yet).")]
    public UnityEvent onFocusRefused;

    private readonly List<IFocusGate> registeredGates = new List<IFocusGate>();
    private bool exiting;

    /// <summary>Lets a gate on another object (e.g. one of several puzzles on this desk) decide about focus.</summary>
    public void RegisterGate(IFocusGate gate)
    {
        if (gate != null && !registeredGates.Contains(gate)) registeredGates.Add(gate);
    }

    public void UnregisterGate(IFocusGate gate) => registeredGates.Remove(gate);

    /// <summary>True when there are no gates, or at least one gate allows focus.</summary>
    private bool GatesAllowFocus()
    {
        var gates = new List<IFocusGate>(GetComponents<IFocusGate>());
        foreach (IFocusGate g in registeredGates) if (!gates.Contains(g)) gates.Add(g);
        if (gates.Count == 0) return true;
        foreach (IFocusGate gate in gates)
            if (gate.CanEnterFocus()) return true;
        return false;
    }

    public override void Interact()
    {
        if (!isFocused)
        {
            // Gates can refuse the focus (e.g. puzzles the player has no pieces for).
            // With several gates, one that allows it is enough.
            if (!GatesAllowFocus())
            {
                onFocusRefused?.Invoke();
                return;
            }

            Debug.Log("FocusingInteract");
            cinemachineCamera.Priority = 30;
            StartCoroutine(FocusedCountdown(0.1f));
        }
    }

    private void Start()
    {
        InputManager.Instance.FocusExitClicked += OnExitFocus;
        InputManager.Instance.FocusSelectClicked += OnFocusSelect;
    }

    private void OnDestroy()
    {
        if (InputManager.Instance == null) return;
        InputManager.Instance.FocusExitClicked -= OnExitFocus;
        InputManager.Instance.FocusSelectClicked -= OnFocusSelect;
    }

    private IEnumerator FocusedCountdown(float seconds)
    {
        yield return new WaitForSeconds(seconds);
        isFocused = true;
        PlayerID.LockMovement();
        InputManager.Instance.SetFocusMode(true); // Focus map, OS cursor hidden
        FocusCursor.GetOrCreate().Begin(this);    // virtual cursor: mouse or left stick
        if (hidePlayerWhileFocused) RevealFade.PlayerOut().Forget();
        onFocused?.Invoke();
    }

    private IEnumerator UnFocusedCountdown(float seconds)
    {
        yield return new WaitForSeconds(seconds);
        isFocused = false;
        exiting = false;
        PlayerID.UnlockMovement();
        InputManager.Instance.SetFocusMode(false); // back to Player map + locked cursor
        onUnfocused?.Invoke();
    }

    /// <summary>Leaves focus and gives control back to the player, same as pressing the Focus map's Exit.</summary>
    public void ExitFocus() => OnExitFocus();

    private void OnExitFocus()
    {
        if (isFocused && !exiting)
        {
            exiting = true;
            // Hide the cursor right away so nothing can be clicked during the camera blend back.
            if (FocusCursor.Instance != null && FocusCursor.Instance.Owner == this) FocusCursor.Instance.End();
            // Bring the crow back while the camera blends back to it.
            if (hidePlayerWhileFocused) RevealFade.PlayerIn().Forget();
            cinemachineCamera.Priority = 0;
            StartCoroutine(UnFocusedCountdown(0.1f));
        }
    }

    // Click / A: select whatever the focus cursor is hovering (it only hovers this bed's targets).
    private void OnFocusSelect()
    {
        if (!isFocused) return;

        FocusCursor cursor = FocusCursor.Instance;
        if (cursor == null || cursor.Owner != this) return;

        InteractInFocus target = cursor.Hovered;
        if (target != null && target.CanSelect)
            target.Interact();
    }

    private void OnDisable()
    {
        if (FocusCursor.Instance != null && FocusCursor.Instance.Owner == this) FocusCursor.Instance.End();
    }
}

/// <summary>
/// Decides whether interacting with a FocusingInteract is allowed to focus. Put it on the same
/// GameObject, or call FocusingInteract.RegisterGate from another object. If any gate allows it,
/// the focus goes ahead.
/// </summary>
public interface IFocusGate
{
    bool CanEnterFocus();
}
