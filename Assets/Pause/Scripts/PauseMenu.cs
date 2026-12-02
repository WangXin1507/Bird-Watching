using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class PauseMenu : MonoBehaviour
{
    [SerializeField] private Button resume;
    [SerializeField] private Button settings;
    [SerializeField] private Button journal;
    [SerializeField] private Button exit;
    [SerializeField] private Canvas canvas;
    [SerializeField] private string mainMenuScene;

    private bool isPaused;
    private bool wasTopMenu;
    private GameObject lastSelected;
    
    private void Start()
    {
        resume.onClick.AddListener(Resume);
        exit.onClick.AddListener(Quit);
        journal.onClick.AddListener(OpenJournal);
        InputManager.Instance.PauseClicked += PauseGame;
        InputManager.Instance.CancelClicked += OnCancel;
        InputManager.Instance.MenuStackChanged += OnMenuStackChanged;
    }

    private void OnDestroy()
    {
        if (InputManager.Instance == null) return;
        InputManager.Instance.PauseClicked -= PauseGame;
        InputManager.Instance.CancelClicked -= OnCancel;
        InputManager.Instance.MenuStackChanged -= OnMenuStackChanged;
    }

    private void Pause()
    {
        isPaused = true;
        canvas.enabled = true;
        Time.timeScale = 0;
        // Lock here too, so menus opened from pause (journal) and pause itself share one lock
        // and whoever closes last unlocks. No-op if already locked (e.g. pausing in focus mode).
        PlayerID.LockMovement();
        InputManager.Instance.SetMenuOpen(this, true); // UI map + cursor
        resume.Select();
    }
    
    private void Resume()
    {
        isPaused = false;
        canvas.enabled = false;
        InputManager.Instance.SetMenuOpen(this, false);
        if (!InputManager.Instance.AnyMenuOpen) Time.timeScale = 1;
        // Only back in gameplay: in focus mode the flower bed still owns the lock.
        if (InputManager.Instance.Mode == InputMode.Gameplay) PlayerID.UnlockMovement();
    }

    private void PauseGame()
    {
        if (isPaused)
        {
            // Don't unpause out from under the journal opened from this menu.
            if (InputManager.Instance.IsTopMenu(this)) Resume();
        }
        else if (!InputManager.Instance.AnyMenuOpen)
        {
            Pause();
        }
    }

    private void Update()
    {
        // Controller safety net: if selection got lost (background click, hidden button), restore it.
        if (!isPaused || !InputManager.Instance.UsingGamepad || !InputManager.Instance.IsTopMenu(this)) return;
        EventSystem es = EventSystem.current;
        if (es == null) return;
        GameObject sel = es.currentSelectedGameObject;
        if (sel == null || !sel.activeInHierarchy || !sel.transform.IsChildOf(canvas.transform))
            es.SetSelectedGameObject(resume.gameObject);
    }

    private void OnCancel()
    {
        if (isPaused && InputManager.Instance.IsInputTarget(this)) Resume();
    }

    // Remember the selected button when something opens on top (e.g. the journal) and
    // restore it when we're back on top, so controller players don't lose their place.
    private void OnMenuStackChanged()
    {
        bool isTop = isPaused && InputManager.Instance.IsTopMenu(this);
        EventSystem es = EventSystem.current;

        if (wasTopMenu && !isTop && isPaused && es != null)
            lastSelected = es.currentSelectedGameObject;
        else if (!wasTopMenu && isTop && es != null)
            es.SetSelectedGameObject(lastSelected != null && lastSelected.activeInHierarchy ? lastSelected : resume.gameObject);

        wasTopMenu = isTop;
    }

    private void Quit()
    {
        // Leave the cursor unlocked for the main menu; the InputManager goes away with this scene.
        Time.timeScale = 1;
        SceneManager.LoadScene(mainMenuScene);
    }

    private void OpenJournal()
    {
        JournalUI.Instance.OpenJournal(true);
    }
}
