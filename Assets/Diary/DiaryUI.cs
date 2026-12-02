using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks.Triggers;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class DiaryUI : MonoBehaviour
{
    public static DiaryUI Instance;
    
    private DiaryData _diaryData;
    private bool backToGame;

    [SerializeField] private TMP_Text title;
    [SerializeField] private TMP_Text leftText;
    [SerializeField] private TMP_Text rightText;
    [SerializeField] private Image rightImage;
    [SerializeField] private Button closeButton;
    
    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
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
            CloseDiary();
    }

    public void DrawAndOpenDiaryUI(DiaryData context, bool back = true)
    {
        backToGame = back;
        
        PlayerID.LockMovement();
        Time.timeScale = 0.0f;
        
        gameObject.GetComponent<Canvas>().enabled = true;
        InputManager.Instance.SetMenuOpen(this, true);
        
        title.text = context.diaryTitle;
        leftText.text = context.leftTextBox;
        if (context.rightTextBox != "")
        {
            rightText.text = context.rightTextBox;
            rightImage.enabled = false;
            rightText.enabled = true;
        }
        else
        {
            rightImage.sprite = context.imageToShow;
            rightImage.rectTransform.sizeDelta = new Vector2(context.imageSize.x, context.imageSize.y);
            rightImage.enabled = true;
            rightText.enabled = false;
        }

        closeButton.Select();
        
        _diaryData = context;
    }
    
    public void CloseDiary()
    {
        gameObject.GetComponent<Canvas>().enabled = false;
        InputManager.Instance.SetMenuOpen(this, false);

        if (backToGame && InputManager.Instance.Mode == InputMode.Gameplay)
        {
            PlayerID.UnlockMovement();
            Time.timeScale = 1.0f;
        }

        _diaryData.OnTranscriptClosed?.Invoke();
    }
}