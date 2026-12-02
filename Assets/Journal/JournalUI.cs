using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks.Triggers;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class JournalUI : MonoBehaviour
{
    [Serializable]
    public class TranscriptSlot
    {
        public Button button;
        [Tooltip("Optional. Set to the button's label to show the transcript title on it.")]
        public TMP_Text buttonLabel;
    }
    
    [Header("Page Content")]
    [SerializeField] private TMP_Text missionNameText;
    [Tooltip("Slot 0 shows the mission's first transcript, slot 1 the second, and so on.")]
    [SerializeField] private List<TranscriptSlot> transcriptSlots = new List<TranscriptSlot>();
    [SerializeField] private Image trinketImage;
    [SerializeField] private Image missionImage;
    [Tooltip("Optional. Shows something like '2 / 5'.")] 
    [SerializeField] private TMP_Text pageNumberText;
    [Tooltip("Optional. Shown only when the journal has no pages yet.")]
    [SerializeField] private GameObject emptyJournalObject;

    [Header("Navigation")]
    [SerializeField] private Button leftArrow;
    [SerializeField] private Button rightArrow;
    [SerializeField] private Button exitButton;

    [Header("Display Options")]
    [Tooltip("If on, only missions with at least one unlocked transcript get a page.")]
    [SerializeField] private bool onlyShowUnlockedMissions = true;

    private readonly List<MissionData> pages = new List<MissionData>();
    private int currentPage;
    private ATranscriptEntry currentOpen;
    private bool openedTranscript = false;
    private GameObject selectedBeforeTranscript;
    
    public static JournalUI Instance { get; private set; }

    private void Awake()
    {
        leftArrow.onClick.AddListener(PreviousPage);
        rightArrow.onClick.AddListener(NextPage);
        Journal.Instance.OnTranscriptUnlocked += Refresh;
        
        for (int i = 0; i < transcriptSlots.Count; i++)
        {
            int slotIndex = i; // capture a copy for the lambda
            transcriptSlots[i].button.onClick.AddListener(() => OpenTranscriptInSlot(slotIndex));
        }

        Instance = this;
    }

    private void Start()
    {
        InputManager.Instance.JournalClicked += OnJournalClicked;
        InputManager.Instance.CancelClicked += OnCancel;
        InputManager.Instance.PageLeftClicked += OnPageLeft;
        InputManager.Instance.PageRightClicked += OnPageRight;
    }

    private bool IsOpen => gameObject.GetComponent<Canvas>().enabled;

    // Only react to menu buttons when the journal itself was the top menu (not a transcript or pause).
    private bool IsTop => InputManager.Instance != null && InputManager.Instance.IsInputTarget(this);

    private void OnCancel()
    {
        if (IsOpen && IsTop) CloseJournal();
    }

    private void OnPageLeft()
    {
        if (IsOpen && IsTop) PreviousPage();
    }

    private void OnPageRight()
    {
        if (IsOpen && IsTop) NextPage();
    }

    private void OnDestroy()
    {
        leftArrow.onClick.RemoveListener(PreviousPage);
        rightArrow.onClick.RemoveListener(NextPage);

        foreach (var slot in transcriptSlots)
            slot.button.onClick.RemoveAllListeners();

        if (InputManager.Instance != null)
        {
            InputManager.Instance.JournalClicked -= OnJournalClicked;
            InputManager.Instance.CancelClicked -= OnCancel;
            InputManager.Instance.PageLeftClicked -= OnPageLeft;
            InputManager.Instance.PageRightClicked -= OnPageRight;
        }
        if (Instance == this) Instance = null;
    }

    public void OnJournalClicked()
    {
        if (openedTranscript)
        {
            currentOpen.CloseUI();
            return;
        }
        
        if (gameObject.GetComponent<Canvas>().enabled)
        {
            CloseJournal();
            return;
        }
        OpenJournal();
    }

    public void OpenJournal(bool overrideCursor = false)
    {
        if (!overrideCursor && (Cursor.lockState == CursorLockMode.None || InputManager.Instance.AnyMenuOpen))
        {
            return;
        }
        
        PlayerID.LockMovement();
        Time.timeScale = 0.0f;
        
        gameObject.GetComponent<Canvas>().enabled = true;
        InputManager.Instance.SetMenuOpen(this, true); // switches to the UI map and unlocks the cursor
        AudioManager.PlayOneShot(AudioEvents.Journal.JournalOpen);
        
        if (Journal.Instance.lastMissionChanged != null)
            GoToMission(Journal.Instance.lastMissionChanged);

        // GoToMission doesn't redraw when we're already on that page, so select explicitly.
        // Otherwise selection stays on whatever was selected before (e.g. the pause menu's button).
        SelectDefault();
    }
    
    public void CloseJournal()
    {
        gameObject.GetComponent<Canvas>().enabled = false;
        InputManager.Instance.SetMenuOpen(this, false);

        // Opened from the pause menu: stay paused underneath.
        if (InputManager.Instance.Mode == InputMode.Gameplay)
        {
            PlayerID.UnlockMovement();
            Time.timeScale = 1.0f;
        }
        
        AudioManager.PlayOneShot(AudioEvents.Journal.JournalClose);
    }

    // ---------- Public API ----------

    /// <summary>
    /// Rebuilds the page list from the journal and redraws the current page.
    /// Hook this up to whatever event should update the journal.
    /// </summary>
    public void Refresh()
    {
        // Remember which mission we were on so a refresh doesn't jump pages.
        MissionData previousMission = HasPages ? pages[currentPage] : null;

        pages.Clear();
        foreach (MissionData mission in Journal.Instance.AllMissions)
            if (Journal.Instance.IsMissionUnlocked(mission)) pages.Add(mission);
        foreach (MissionData mission in Journal.Instance.AllMissions) 
            if (!Journal.Instance.IsMissionUnlocked(mission)) pages.Add(mission);

        int previousIndex = previousMission != null ? pages.IndexOf(previousMission) : -1;
        currentPage = previousIndex >= 0 ? previousIndex : Mathf.Clamp(currentPage, 0, Mathf.Max(0, pages.Count - 1));

        DrawPage();
    }

    public void NextPage() => GoToPage(currentPage + 1);
    public void PreviousPage() => GoToPage(currentPage - 1);

    public void GoToPage(int index)
    {
        if (!HasPages) return;

        int clamped = Mathf.Clamp(index, 0, pages.Count - 1);
        if (clamped == currentPage) return;

        currentPage = clamped;
        DrawPage();
    }

    /// <summary>Jump straight to a specific mission's page, if it has one.</summary>
    public void GoToMission(MissionData mission)
    {
        int index = pages.IndexOf(mission);
        if (index >= 0) GoToPage(index);
    }

    // ---------- Drawing ----------

    private bool HasPages => pages.Count > 0;

    private void DrawPage()
    {
        if (emptyJournalObject != null)
            emptyJournalObject.SetActive(!HasPages);

        if (!HasPages)
        {
            missionNameText.text = string.Empty;
            if (pageNumberText != null) pageNumberText.text = string.Empty;
            HideAllSlots();
            leftArrow.interactable = false;
            rightArrow.interactable = false;
            if (IsOpen) SelectDefault();
            return;
        }

        MissionData mission = pages[currentPage];

        trinketImage.sprite = mission.trinket;
        if (Journal.Instance.IsMissionCompleted(mission))
            trinketImage.color = Color.white;
        else
            trinketImage.color = Color.black;
        
        missionImage.sprite = mission.missionPicture;
        
        missionNameText.text = mission.MissionName;
        DrawSlots(mission);

        if (pageNumberText != null)
            pageNumberText.text = $"{currentPage + 1} / {pages.Count}";

        leftArrow.interactable = currentPage > 0;
        rightArrow.interactable = currentPage < pages.Count - 1;

        // Only grab selection while the journal is open; Refresh() also runs in the background
        // when a transcript unlocks and must not steal selection from another menu.
        if (IsOpen) SelectDefault();
    }

    /// <summary>First unlocked transcript, else an arrow, else the exit button.</summary>
    private void SelectDefault()
    {
        GameObject target = null;
        foreach (var slot in transcriptSlots)
        {
            if (slot.button.gameObject.activeInHierarchy && slot.button.interactable)
            {
                target = slot.button.gameObject;
                break;
            }
        }
        if (target == null && rightArrow.interactable) target = rightArrow.gameObject;
        if (target == null && leftArrow.interactable) target = leftArrow.gameObject;
        if (target == null) target = exitButton.gameObject;

        UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(target);
    }

    private bool IsValidSelection(GameObject selected)
    {
        if (selected == null || !selected.activeInHierarchy) return false;
        if (!selected.transform.IsChildOf(transform)) return false; // e.g. still on a hidden pause/transcript button
        var selectable = selected.GetComponent<Selectable>();
        return selectable != null && selectable.IsInteractable();
    }

    private void Update()
    {
        // Safety net for controller players: if selection was lost (background click, a button
        // got disabled or hidden), put it back so navigation keeps working.
        if (!IsOpen || !IsTop || !InputManager.Instance.UsingGamepad) return;
        var es = UnityEngine.EventSystems.EventSystem.current;
        if (es != null && !IsValidSelection(es.currentSelectedGameObject)) SelectDefault();
    }

    private void DrawSlots(MissionData mission)
    {
        if (mission.Transcripts.Count > transcriptSlots.Count)
        {
            Debug.LogWarning($"[JournalUI] '{mission.MissionName}' has {mission.Transcripts.Count} transcripts " +
                             $"but only {transcriptSlots.Count} slots exist. Extra transcripts won't be shown.");
        }

        for (int i = 0; i < transcriptSlots.Count; i++)
        {
            TranscriptSlot slot = transcriptSlots[i];
            ATranscriptEntry transcript = i < mission.Transcripts.Count ? mission.Transcripts[i] : null;
            bool visible = transcript != null && Journal.Instance.IsTranscriptUnlocked(transcript);

            SetSlotVisible(slot, visible);
            if (!visible) continue;

            if (slot.buttonLabel != null)
                slot.buttonLabel.text = transcript.Title;
        }
    }

    private void HideAllSlots()
    {
        foreach (var slot in transcriptSlots)
            SetSlotVisible(slot, false);
    }

    private static void SetSlotVisible(TranscriptSlot slot, bool visible)
    {
        slot.button.gameObject.SetActive(visible);
    }
    
    private void OpenTranscriptInSlot(int slotIndex)
    {
        if (!HasPages) return;

        MissionData mission = pages[currentPage];
        if (slotIndex >= mission.Transcripts.Count) return;

        ATranscriptEntry transcript = mission.Transcripts[slotIndex];
        if (transcript == null || !Journal.Instance.IsTranscriptUnlocked(transcript)) return;

        selectedBeforeTranscript = transcriptSlots[slotIndex].button.gameObject;
        transcript.OpenUI();
        openedTranscript = true;
        currentOpen = transcript;
        transcript.OnTranscriptClosed.AddListener(TranscriptClosed);
    }

    private void TranscriptClosed()
    {
        openedTranscript = false;
        currentOpen.OnTranscriptClosed.RemoveListener(TranscriptClosed);

        // Put controller selection back on the slot that opened the transcript.
        if (selectedBeforeTranscript != null && selectedBeforeTranscript.activeInHierarchy)
            UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(selectedBeforeTranscript);
    }
}