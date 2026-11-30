using System.Collections;
using Unity.Cinemachine;
using UnityEngine;

public class FocusingInteract : Interactable
{
    [SerializeField] CinemachineCamera cinemachineCamera;
    [Tooltip("Layers the focus click raycast can hit.")]
    [SerializeField] private LayerMask focusRaycastMask = ~0;
    
    public bool isFocused = false;

    public LayerMask RaycastMask => focusRaycastMask;
    
    public override void Interact()
    {
        if (!isFocused)
        {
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
    }
    
    private IEnumerator UnFocusedCountdown(float seconds)
    {
        yield return new WaitForSeconds(seconds);
        isFocused = false;
        PlayerID.UnlockMovement();
        InputManager.Instance.SetFocusMode(false); // back to Player map + locked cursor
    }

    private void OnExitFocus()
    {
        if (isFocused)
        {
            // Hide the cursor right away so nothing can be clicked during the camera blend back.
            if (FocusCursor.Instance != null && FocusCursor.Instance.Owner == this) FocusCursor.Instance.End();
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
