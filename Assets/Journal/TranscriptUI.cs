using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class TranscriptUI : MonoBehaviour
{
    public static TranscriptUI Instance;

    [SerializeField] private TMP_Text text;
    [SerializeField] private Button closeButton;

    [Header("Controller Scrolling")]
    [Tooltip("Scroll View holding the text. Found in children if left empty.")]
    [SerializeField] private ScrollRect scrollRect;
    [Tooltip("Pixels per second at full right-stick deflection.")]
    [SerializeField] private float stickScrollSpeed = 900f;
    [Tooltip("Stick values below this are ignored (on top of the stick's own deadzone).")]
    [SerializeField, Range(0f, 0.5f)] private float stickDeadzone = 0.15f;
    
    private TranscriptEntry _transcriptEntry;
    private bool backToGame;
    
    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        if (scrollRect == null) scrollRect = GetComponentInChildren<ScrollRect>(true);
    }

    private void Update()
    {
        if (scrollRect == null || !gameObject.GetComponent<Canvas>().enabled) return;
        InputManager input = InputManager.Instance;
        if (input == null || !input.IsTopMenu(this)) return;

        // Right stick comes through the UI map's Look action. Ignore mouse movement (pointer
        // delta); the mouse wheel and scrollbar already work through the EventSystem.
        if (input.lookIsPointerDelta) return;
        float y = input.rawLookVector.y;
        if (Mathf.Abs(y) < stickDeadzone) return;

        RectTransform content = scrollRect.content;
        RectTransform viewport = scrollRect.viewport != null ? scrollRect.viewport : (RectTransform)scrollRect.transform;
        float scrollable = content.rect.height - viewport.rect.height;
        if (scrollable <= 0f) return; // text fits, nothing to scroll

        // Push up = scroll toward the top (normalized 1 = top). Unscaled: the game is paused.
        float delta = y * stickScrollSpeed * Time.unscaledDeltaTime / scrollable;
        scrollRect.verticalNormalizedPosition = Mathf.Clamp01(scrollRect.verticalNormalizedPosition + delta);
    }

    private void Start()
    {
        InputManager.Instance.CancelClicked += OnCancel;
    }

    private void OnDestroy()
    {
        if (InputManager.Instance != null) InputManager.Instance.CancelClicked -= OnCancel;
        if (Instance == this) Instance = null;
    }

    private void OnCancel()
    {
        if (gameObject.GetComponent<Canvas>().enabled && InputManager.Instance.IsInputTarget(this))
            CloseTranscript();
    }

    public void DrawAndOpenTranscriptUI(TranscriptEntry context, bool back = true)
    {
        backToGame = back;
        
        PlayerID.LockMovement();
        Time.timeScale = 0.0f;
        
        gameObject.GetComponent<Canvas>().enabled = true;
        InputManager.Instance.SetMenuOpen(this, true);
        
        text.text = context.Text;
        
        _transcriptEntry = context;

        // Start every transcript at the top, not wherever the last one was left.
        if (scrollRect != null)
        {
            Canvas.ForceUpdateCanvases(); // content height depends on the new text
            scrollRect.StopMovement();
            scrollRect.verticalNormalizedPosition = 1f;
        }
        
        closeButton.Select();
    }
    
    public void CloseTranscript()
    {
        gameObject.GetComponent<Canvas>().enabled = false;
        InputManager.Instance.SetMenuOpen(this, false);

        if (backToGame && InputManager.Instance.Mode == InputMode.Gameplay)
        {
            PlayerID.UnlockMovement();
            Time.timeScale = 1.0f;
        }
        
        _transcriptEntry.OnTranscriptClosed?.Invoke();
    }
}