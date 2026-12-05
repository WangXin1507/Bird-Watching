using System.Threading;
using Cysharp.Threading.Tasks;
using Sirenix.OdinInspector;
using UnityEngine;

/// <summary>
/// Mission reward that sits in the scene from the start, hidden by the reveal shader (_progress = 0).
/// Reveal() renders it bottom to top through RevealFade; once done it has its normal materials back, hands
/// them to Focusable for the highlight, and turns collision, physics and interaction on.
/// Runs before Focusable so Focusable never swaps the materials at Awake.
/// </summary>
[DefaultExecutionOrder(-100)]
public class Trinket : SerializedMonoBehaviour
{
    [Title("Reveal")]
    [Tooltip("Optional. Material made from the 'Trinket Mat' shader graph; leave empty to use " +
             "Resources/Trinket_Reveal. Each renderer gets its own copy carrying its own texture.")]
    [SerializeField] private Material revealMaterial;
    [SerializeField, Min(0.05f)] private float revealDuration = 2.5f;
    [SerializeField] private AnimationCurve revealCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Title("Cutscene")]
    [SerializeField, Min(0f)] private float fadeDuration = 0.6f;
    [Tooltip("Seconds the camera stays on the trinket after it has fully appeared.")]
    [SerializeField, Min(0f)] private float holdAfterReveal = 1.2f;

    public float FadeDuration => fadeDuration;
    public float HoldAfterReveal => holdAfterReveal;
    public bool IsRevealed { get; private set; }

    private Collider[] colliders;
    private Rigidbody body;
    private bool bodyWasKinematic;
    private Focusable focusable;
    private bool initialized;

    private void Awake()
    {
        Initialize();
    }

    private void Initialize()
    {
        if (initialized) return;
        initialized = true;

        colliders = GetComponentsInChildren<Collider>(true);
        body = GetComponent<Rigidbody>();
        focusable = GetComponent<Focusable>();
        if (!focusable) focusable = GetComponentInChildren<Focusable>(true);

        // Focusable must not replace the materials before the reveal; we call RefreshMaterials() at the end.
        if (focusable) focusable.SetupMaterialsOnAwake = false;

        Hide();
    }

    /// <summary>Hidden state: reveal material at _progress 0, no collision, no physics, no interaction.</summary>
    private void Hide()
    {
        IsRevealed = false;
        SetInteractable(false);
        // RevealFade captures the current (original) materials here, before Focusable has touched them.
        RevealFade.Hide(gameObject, revealMaterial);
    }

    /// <summary>Plays the bottom-to-top reveal, then switches to the final, interactable state.</summary>
    public async UniTask Reveal(CancellationToken cancellationToken = default)
    {
        Initialize();
        if (IsRevealed) return;

        await RevealFade.In(gameObject, revealDuration, revealCurve, revealMaterial, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        ShowRevealedInstant();
    }

    /// <summary>Final state with no animation: normal materials + highlight, collision and interaction on.</summary>
    public void ShowRevealedInstant()
    {
        Initialize();
        if (IsRevealed) return;
        IsRevealed = true;

        // Originals back on and renderers on first...
        RevealFade.ShowInstant(gameObject);

        // ...then Focusable reads each renderer's original texture and swaps in its highlight material instances.
        if (focusable) focusable.RefreshMaterials();

        SetInteractable(true);
    }

    private void SetInteractable(bool interactable)
    {
        foreach (Collider col in colliders)
            col.enabled = interactable;

        if (body)
        {
            if (!interactable)
            {
                bodyWasKinematic = body.isKinematic;
                body.isKinematic = true; // colliders are off, so keep it from falling through the floor
            }
            else
            {
                body.isKinematic = bodyWasKinematic;
            }
        }

        if (focusable) focusable.enabled = interactable;
    }

    private void OnDestroy()
    {
        RevealFade.Forget(gameObject);
    }
}
