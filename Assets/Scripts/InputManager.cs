using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

/// <summary>Which action map is live. Only one is enabled at a time so a button can mean
/// different things in different contexts (A = Submit in menus, Select in focus, etc.).</summary>
public enum InputMode
{
    Gameplay, // Player map
    Menu,     // UI map (journal, pause, transcripts, diary...)
    Focus     // Focus map (flower bed and other focus puzzles)
}

public class InputManager : MonoBehaviour, InputSystem_Actions.IPlayerActions
{
    public static InputManager Instance { get; private set; }
    public bool moveInputEnabled = true;
    public bool lookInputEnabled = true;
    public bool interactionInputEnabled = true;

    private InputSystem_Actions inputActions;
    private InputSystem_Actions.PlayerActions playerInput;
    private InputSystem_Actions.UIActions uiInput;
    private InputSystem_Actions.FocusActions focusInput;

    public InputSystem_Actions Actions => inputActions;

    public Vector2 movementVector;
    public Vector2 lookVector;
    // Look input that ignores lookInputEnabled, for menus (e.g. inspection) that rotate things
    // while the player camera is locked. lookIsPointerDelta is true for mouse delta, false for sticks.
    public Vector2 rawLookVector;
    public bool lookIsPointerDelta;

    /// <summary>Last known mouse position in screen pixels (updated in Menu and Focus modes).</summary>
    public Vector2 PointerPosition { get; private set; }
    /// <summary>Left stick / d-pad while in Focus mode. Used by the focus cursor.</summary>
    public Vector2 FocusCursorMove => focusInput.CursorMove.ReadValue<Vector2>();
    /// <summary>Mouse movement this frame (pixels) while in Focus mode. Drives the focus cursor.</summary>
    public Vector2 FocusPointerDelta => focusInput.PointerDelta.ReadValue<Vector2>();

    // ---------------------------------------------------------------- mode

    public InputMode Mode { get; private set; } = InputMode.Gameplay;
    public event Action<InputMode> ModeChanged;

    /// <summary>Fires when a menu opens or closes. Use IsTopMenu to check if you are on top again.</summary>
    public event Action MenuStackChanged;

    private InputMode baseMode = InputMode.Gameplay; // what to return to when no menu is open
    private readonly List<object> menuStack = new List<object>();

    public bool AnyMenuOpen => menuStack.Count > 0;
    public object TopMenu => menuStack.Count > 0 ? menuStack[menuStack.Count - 1] : null;
    public bool IsTopMenu(object owner) => owner != null && ReferenceEquals(TopMenu, owner);

    // The menu that was on top when the current Cancel/Page press happened. Closing the top menu
    // inside the callback makes the next one "top", so without this one B press would close
    // the transcript AND the journal behind it.
    private object inputTarget;
    private bool dispatchingMenuInput;

    /// <summary>Use inside CancelClicked / PageLeftClicked / PageRightClicked handlers:
    /// true only for the menu that was on top when the button was pressed.</summary>
    public bool IsInputTarget(object owner) =>
        owner != null && ReferenceEquals(dispatchingMenuInput ? inputTarget : TopMenu, owner);

    private void DispatchMenuInput(UnityAction evt)
    {
        if (evt == null) return;
        inputTarget = TopMenu;
        dispatchingMenuInput = true;
        try { evt.Invoke(); }
        finally
        {
            dispatchingMenuInput = false;
            inputTarget = null;
        }
    }

    /// <summary>
    /// Register a menu as open or closed. While any menu is open the UI map is live and the
    /// Player/Focus maps are off. Safe to call repeatedly with the same value.
    /// </summary>
    public void SetMenuOpen(object owner, bool open)
    {
        if (owner == null) return;
        bool changed;
        if (open)
        {
            changed = !menuStack.Contains(owner);
            if (changed) menuStack.Add(owner);
        }
        else
        {
            changed = menuStack.Remove(owner);
        }

        if (!changed) return;
        ApplyMode();
        MenuStackChanged?.Invoke();
    }

    /// <summary>Enter or leave Focus mode (used when no menu is on top).</summary>
    public void SetFocusMode(bool focused)
    {
        baseMode = focused ? InputMode.Focus : InputMode.Gameplay;
        ApplyMode();
    }

    private bool mapSwitchPending;

    private void ApplyMode(bool force = false)
    {
        InputMode target = AnyMenuOpen ? InputMode.Menu : baseMode;
        if (target == Mode && !force) return;
        Mode = target;

        // Mode changes usually happen inside an input callback (e.g. B closes the journal).
        // Disabling a map mid-callback breaks the other listeners of that same press, such as
        // the EventSystem's Cancel handler, which then throws IndexOutOfRangeException.
        // So the actual map switch waits until the Input System finishes its update.
        mapSwitchPending = true;

        ApplyCursor();
        ModeChanged?.Invoke(target);
    }

    private void OnInputSystemAfterUpdate()
    {
        if (mapSwitchPending) SwitchMaps();
    }

    private void SwitchMaps()
    {
        mapSwitchPending = false;

        // Disable first so a button shared between maps can't fire twice on the switch.
        if (Mode != InputMode.Gameplay) playerInput.Disable();
        if (Mode != InputMode.Menu) uiInput.Disable();
        if (Mode != InputMode.Focus) focusInput.Disable();

        switch (Mode)
        {
            case InputMode.Gameplay: playerInput.Enable(); break;
            case InputMode.Menu: uiInput.Enable(); break;
            case InputMode.Focus: focusInput.Enable(); break;
        }
    }

    /// <summary>Re-apply the cursor for the current mode (e.g. after a menu changed it itself).</summary>
    public void RefreshCursor() => ApplyCursor();

    private void ApplyCursor()
    {
        switch (Mode)
        {
            case InputMode.Gameplay:
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                break;
            case InputMode.Menu:
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = !UsingGamepad; // a hardware cursor is just clutter on a controller
                break;
            case InputMode.Focus:
                // The FocusCursor draws its own pointer, moved by mouse delta or the left stick,
                // so the OS cursor stays locked and hidden (no jumping when switching devices).
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                break;
        }
    }

    // ---------------------------------------------------------------- device tracking

    /// <summary>True when the last input came from a gamepad/joystick, false for keyboard/mouse.</summary>
    public bool UsingGamepad { get; private set; }
    public event Action<bool> InputDeviceChanged;

    private void OnAnyActionTriggered(InputAction.CallbackContext context)
    {
        // Only real presses/moves. Canceled callbacks also fire when a map is disabled on a
        // mode switch, and context.control throws on those (no control is attached).
        if (!context.performed) return;
        InputDevice device = ActiveDevice(context);
        if (device == null) return;

        bool pad;
        if (device is Gamepad || device is Joystick) pad = true;
        else if (device is Keyboard || device is Pointer) pad = false;
        else return;

        if (pad == UsingGamepad) return;
        UsingGamepad = pad;
        if (Mode == InputMode.Menu) ApplyCursor();
        InputDeviceChanged?.Invoke(pad);
    }

    /// <summary>
    /// Device behind a callback, or null. Uses action.activeControl, which returns null when no
    /// control is driving the action, instead of context.control, which throws in that case.
    /// </summary>
    private static InputDevice ActiveDevice(InputAction.CallbackContext context)
    {
        return context.action?.activeControl?.device;
    }

    // ---------------------------------------------------------------- events

    // Declared as events so subscribers can only use += / -=; a stray '=' assignment
    // would otherwise wipe every other listener without a compiler error.
    public event UnityAction RiseClicked;
    public event UnityAction RiseReleased;
    
    public event UnityAction InteractClicked;
    public event UnityAction InteractReleased;
    
    public event UnityAction HoldClicked;
    public event UnityAction HoldReleased;
    
    public event UnityAction DiveClicked;
    public event UnityAction DiveReleased;

    /// <summary>Journal button, in gameplay and in menus (so it can close the journal).</summary>
    public event UnityAction JournalClicked;
    public event UnityAction JournalReleased;
    
    /// <summary>Pause button, in every mode.</summary>
    public event UnityAction PauseClicked;
    public event UnityAction PauseReleased;

    /// <summary>Back button in menus (B / Esc). Menus should only react if IsInputTarget(this).</summary>
    public event UnityAction CancelClicked;
    public event UnityAction PageLeftClicked;
    public event UnityAction PageRightClicked;

    /// <summary>Click / A while in Focus mode.</summary>
    public event UnityAction FocusSelectClicked;
    /// <summary>Leave focus (B / E / X / Esc) while in Focus mode.</summary>
    public event UnityAction FocusExitClicked;

    public void LockInputs(bool moveInput, bool lookInput, bool interactInput)
    {
        bool moveWasEnabled = moveInputEnabled;
        moveInputEnabled = !moveInput;
        lookInputEnabled = !lookInput;
        interactionInputEnabled = !interactInput;

        if (!moveInputEnabled)
        {
            movementVector = Vector2.zero;
            if (moveWasEnabled)
            {
                RiseReleased?.Invoke();
                DiveReleased?.Invoke();
            }
        }

        if (!lookInputEnabled)
            lookVector = Vector2.zero;
    }

    // ---------------------------------------------------------------- lifecycle

    private void Awake()
    {
        // Destroy the duplicate, not the manager that is already live and subscribed to.
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        
        inputActions = new InputSystem_Actions();
        playerInput = inputActions.Player;
        uiInput = inputActions.UI;
        focusInput = inputActions.Focus;

        playerInput.AddCallbacks(this);
        HookUIActions();
        HookFocusActions();

        playerInput.Get().actionTriggered += OnAnyActionTriggered;
        uiInput.Get().actionTriggered += OnAnyActionTriggered;
        focusInput.Get().actionTriggered += OnAnyActionTriggered;

        InputSystem.onAfterUpdate += OnInputSystemAfterUpdate;

        LockInputs(false, false, false);
        ApplyMode(force: true);
        SwitchMaps(); // not inside a callback here, so switch right away
    }

    private void Start()
    {
        // Done in Start so it runs after the EventSystem's input module has enabled itself.
        WireUIInputModule();
        ApplyMode(force: true);
        SwitchMaps();
    }

    /// <summary>
    /// Point the EventSystem at this manager's UI map (instead of Unity's default UI actions),
    /// so menu navigation shares the same asset instance and is switched on/off with the mode.
    /// </summary>
    private void WireUIInputModule()
    {
        var module = FindFirstObjectByType<InputSystemUIInputModule>();
        if (module == null)
        {
            Debug.LogWarning("[InputManager] No InputSystemUIInputModule found; menus won't get controller navigation.");
            return;
        }

        module.actionsAsset = inputActions.asset;
        module.point = InputActionReference.Create(uiInput.Point);
        module.leftClick = InputActionReference.Create(uiInput.Click);
        module.rightClick = InputActionReference.Create(uiInput.RightClick);
        module.middleClick = InputActionReference.Create(uiInput.MiddleClick);
        module.scrollWheel = InputActionReference.Create(uiInput.ScrollWheel);
        module.move = InputActionReference.Create(uiInput.Navigate);
        module.submit = InputActionReference.Create(uiInput.Submit);
        module.cancel = InputActionReference.Create(uiInput.Cancel);
    }

    private void OnDestroy()
    {
        if (inputActions != null && Instance == this)
        {
            InputSystem.onAfterUpdate -= OnInputSystemAfterUpdate;
            playerInput.Get().actionTriggered -= OnAnyActionTriggered;
            uiInput.Get().actionTriggered -= OnAnyActionTriggered;
            focusInput.Get().actionTriggered -= OnAnyActionTriggered;
            playerInput.RemoveCallbacks(this);
            inputActions.Disable();
            inputActions.Dispose();
        }
        if (Instance == this) Instance = null;
    }

    // ---------------------------------------------------------------- UI / Focus map hooks

    private void HookUIActions()
    {
        uiInput.Cancel.performed += _ => DispatchMenuInput(CancelClicked);
        uiInput.PageLeft.performed += _ => DispatchMenuInput(PageLeftClicked);
        uiInput.PageRight.performed += _ => DispatchMenuInput(PageRightClicked);
        uiInput.Point.performed += ctx => PointerPosition = ctx.ReadValue<Vector2>();

        // Look in menus only feeds rawLookVector (inspection rotates with it); lookVector stays
        // gameplay-only so the camera doesn't move behind a menu.
        uiInput.Look.performed += ctx =>
        {
            rawLookVector = ctx.ReadValue<Vector2>();
            lookIsPointerDelta = ActiveDevice(ctx) is Pointer;
        };
        uiInput.Look.canceled += _ => rawLookVector = Vector2.zero;

        uiInput.Pause.performed += _ => PauseClicked?.Invoke();
        uiInput.Pause.canceled += _ => PauseReleased?.Invoke();
        uiInput.Journal.performed += _ => JournalClicked?.Invoke();
        uiInput.Journal.canceled += _ => JournalReleased?.Invoke();
    }

    private void HookFocusActions()
    {
        focusInput.Point.performed += ctx => PointerPosition = ctx.ReadValue<Vector2>();
        focusInput.Select.performed += _ => FocusSelectClicked?.Invoke();
        focusInput.Exit.performed += _ => FocusExitClicked?.Invoke();
        focusInput.Pause.performed += _ => PauseClicked?.Invoke();
        focusInput.Pause.canceled += _ => PauseReleased?.Invoke();
    }

    // ---------------------------------------------------------------- Player map callbacks

    public void OnMovement(InputAction.CallbackContext context)
    {
        if (!moveInputEnabled)
        {
            return;
        }
        movementVector = context.ReadValue<Vector2>();
    }

    public void OnLook(InputAction.CallbackContext context)
    {
        rawLookVector = context.ReadValue<Vector2>();
        if (!context.canceled) lookIsPointerDelta = ActiveDevice(context) is Pointer;

        if (!lookInputEnabled)
        {
            return;
        }
        lookVector = context.ReadValue<Vector2>();
    }

    public void OnRise(InputAction.CallbackContext context)
    {
        if (!moveInputEnabled)
        {
            return;
        }
        if (context.performed)
        {
            RiseClicked?.Invoke();
        }
        else if (context.canceled)
        {
            RiseReleased?.Invoke();
        }
    }

    public void OnInteract(InputAction.CallbackContext context)
    {
        if (!interactionInputEnabled)
        {
            return;
        }
        if (context.performed)
        {
            InteractClicked?.Invoke();
        }
        else if (context.canceled)
        {
            InteractReleased?.Invoke();
        }
    }

    public void OnHold(InputAction.CallbackContext context)
    {
        if (!interactionInputEnabled)
        {
            return;
        }
        if (context.performed)
        {
            HoldClicked?.Invoke();
        }
        else if (context.canceled)
        {
            HoldReleased?.Invoke();
        }
    }
    
    public void OnDive(InputAction.CallbackContext context)
    {
        if (!moveInputEnabled)
        {
            return;
        }
        if (context.performed)
        {
            DiveClicked?.Invoke();
        }
        else if (context.canceled)
        {
            DiveReleased?.Invoke();
        }
    }

    public void OnJournal(InputAction.CallbackContext context)
    {
        if (context.performed)
        {
            JournalClicked?.Invoke();
        }
        else if (context.canceled)
        {
            JournalReleased?.Invoke();
        }
    }

    public void OnPause(InputAction.CallbackContext context)
    {
        if (context.performed)
        {
            PauseClicked?.Invoke();
        }
        else if (context.canceled)
        {
            PauseReleased?.Invoke();
        }
    }
}
