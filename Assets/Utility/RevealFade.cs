using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using PrimeTween;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Fades any GameObject out or in with the trinket reveal shader, from anywhere, without a component.
///
///   await RevealFade.Out(go);   // hides top down (_progress 1 -> 0), then turns its renderers off
///   await RevealFade.In(go);    // shows bottom up (_progress 0 -> 1), then puts its own materials back
///   RevealFade.PlayerOut();  RevealFade.PlayerIn();   // the crow (its Animator is paused while hidden)
///   RevealFade.Hide(go);  RevealFade.ShowInstant(go);   // jump straight to hidden (ready to reveal) / shown
///   await RevealFade.In(go, 2.5f, curve, material);     // AnimationCurve + optional reveal material (Trinket)
///
/// The reveal material is Resources/Trinket_Reveal.mat, loaded once. Each material on the object gets
/// its own copy of it, carrying that material's texture and colour, like Trinket does. Calling In while
/// Out is running (or the other way round) reverses from the current point. Both are fire-and-forget
/// safe and can be awaited or cancelled.
/// </summary>
public static class RevealFade
{
    public const float DefaultDuration = 0.8f;
    private const string MaterialResource = "Trinket_Reveal";
    private const string TargetTexture = "_BaseColorMap";
    private const string TargetColor = "_BaseColor";
    private static readonly int ProgressID = Shader.PropertyToID("_progress");
    private static readonly string[] SourceTextureNames = { "_BaseColorMap", "_DiffuseColorMap", "_MainTex", "_BaseMap" };

    private class State
    {
        public Renderer[] renderers;
        public Material[][] originals;
        public Material[][] instances;
        public float progress = 1f;
        public Tween tween;
        public int version;
    }

    private static readonly Dictionary<GameObject, State> states = new Dictionary<GameObject, State>();
    private static readonly Dictionary<Animator, float> pausedAnimatorSpeeds = new Dictionary<Animator, float>();
    private static Material revealMaterial;
    private static bool loaded;

    /// <summary>The shared reveal material (Resources/Trinket_Reveal). Null if it's missing.</summary>
    public static Material RevealMaterial
    {
        get
        {
            if (!loaded)
            {
                loaded = true;
                revealMaterial = Resources.Load<Material>(MaterialResource);
                if (!revealMaterial)
                    Debug.LogWarning($"[RevealFade] Resources/{MaterialResource}.mat not found; objects will pop instead of fading.");
            }
            return revealMaterial;
        }
    }

    // Statics survive play mode restarts with domain reload off.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        states.Clear();
        pausedAnimatorSpeeds.Clear();
        revealMaterial = null;
        loaded = false;
    }

    // Load up front so the first fade can't hitch.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Preload() => _ = RevealMaterial;

    public static GameObject Player => PlayerID.playerMovement ? PlayerID.playerMovement.gameObject : null;

    /// <summary>Hide the object top down, then turn its renderers off.</summary>
    public static UniTask Out(GameObject target, float duration = DefaultDuration, Ease ease = Ease.InOutSine,
        CancellationToken cancellationToken = default)
        => Run(target, 0f, duration, ease, null, null, cancellationToken);

    /// <summary>Show the object bottom up, then give it back its own materials.</summary>
    public static UniTask In(GameObject target, float duration = DefaultDuration, Ease ease = Ease.InOutSine,
        CancellationToken cancellationToken = default)
        => Run(target, 1f, duration, ease, null, null, cancellationToken);

    /// <summary>Out with an AnimationCurve (0..1 over the fade) and an optional reveal material
    /// (null = Resources/Trinket_Reveal). The material only matters if the object isn't already fading.</summary>
    public static UniTask Out(GameObject target, float duration, AnimationCurve curve, Material revealMaterial = null,
        CancellationToken cancellationToken = default)
        => Run(target, 0f, duration, Ease.Linear, curve, revealMaterial, cancellationToken);

    /// <summary>In with an AnimationCurve (0..1 over the fade) and an optional reveal material
    /// (null = Resources/Trinket_Reveal). The material only matters if the object isn't already fading.</summary>
    public static UniTask In(GameObject target, float duration, AnimationCurve curve, Material revealMaterial = null,
        CancellationToken cancellationToken = default)
        => Run(target, 1f, duration, Ease.Linear, curve, revealMaterial, cancellationToken);

    /// <summary>
    /// Instantly fully hidden but ready to reveal: reveal instances applied at _progress 0, renderers left on.
    /// With no reveal material the renderers are turned off instead (In turns them back on).
    /// </summary>
    public static void Hide(GameObject target, Material revealMaterial = null)
    {
        if (!target) return;
        RemoveDestroyed();

        Material reveal = revealMaterial ? revealMaterial : RevealMaterial;
        if (!reveal)
        {
            SetRenderersEnabled(target.GetComponentsInChildren<Renderer>(true), false);
            return;
        }

        if (!states.TryGetValue(target, out State state))
        {
            state = Capture(target, reveal);
            states[target] = state;
        }

        state.version++; // any running fade on this object stops here
        state.tween.Stop();
        ApplyInstances(state);
        SetProgress(state, 0f);
        SetRenderersEnabled(state.renderers, true);
    }

    /// <summary>Instantly back to its own materials with renderers on, stopping any fade.</summary>
    public static void ShowInstant(GameObject target)
    {
        if (!target) return;
        if (states.TryGetValue(target, out State state))
        {
            state.version++;
            Restore(state);
            Release(state);
            states.Remove(target);
        }
        else
        {
            SetRenderersEnabled(target.GetComponentsInChildren<Renderer>(true), true);
        }
    }

    /// <summary>Drop the object's fade state and destroy its reveal instances without touching its renderers
    /// (for OnDestroy).</summary>
    public static void Forget(GameObject target)
    {
        if (ReferenceEquals(target, null) || !states.TryGetValue(target, out State state)) return;
        state.version++;
        Release(state);
        states.Remove(target);
    }

    /// <summary>
    /// Fades the crow out, then pauses its Animator(s) while it's hidden, so animation events
    /// (wing-flap sounds from FlightSounds) stop firing while it's invisible.
    /// </summary>
    public static async UniTask PlayerOut(float duration = DefaultDuration, CancellationToken cancellationToken = default)
    {
        GameObject player = Player;
        await Out(player, duration, Ease.InOutSine, cancellationToken);
        // Only pause if it really ended hidden (not cancelled, not reversed by a PlayerIn meanwhile).
        if (IsFullyOut(player)) PausePlayerAnimators(player);
    }

    /// <summary>Resumes the crow's Animator(s), then fades it back in.</summary>
    public static UniTask PlayerIn(float duration = DefaultDuration, CancellationToken cancellationToken = default)
    {
        ResumePlayerAnimators();
        return In(Player, duration, Ease.InOutSine, cancellationToken);
    }

    private static bool IsFullyOut(GameObject target)
        => target && states.TryGetValue(target, out State state) && state.progress <= 0f && !state.tween.isAlive;

    private static void PausePlayerAnimators(GameObject player)
    {
        foreach (Animator animator in player.GetComponentsInChildren<Animator>(true))
        {
            if (pausedAnimatorSpeeds.ContainsKey(animator)) continue;
            pausedAnimatorSpeeds[animator] = animator.speed;
            animator.speed = 0f;
        }
    }

    private static void ResumePlayerAnimators()
    {
        foreach (var pair in pausedAnimatorSpeeds)
            if (pair.Key) pair.Key.speed = pair.Value;
        pausedAnimatorSpeeds.Clear();
    }

    /// <summary>True while the object is faded out or fading.</summary>
    public static bool IsFading(GameObject target) => target && states.ContainsKey(target);

    private static async UniTask Run(GameObject target, float to, float duration, Ease ease, AnimationCurve curve,
        Material revealOverride, CancellationToken ct)
    {
        if (!target) return;
        RemoveDestroyed();

        Material reveal = revealOverride ? revealOverride : RevealMaterial;
        if (!reveal)
        {
            SetRenderersEnabled(target.GetComponentsInChildren<Renderer>(true), to > 0f);
            return;
        }

        if (!states.TryGetValue(target, out State state))
        {
            if (to >= 1f) return; // already fully shown with its own materials
            state = Capture(target, reveal);
            states[target] = state;
        }

        int version = ++state.version;
        state.tween.Stop();
        ApplyInstances(state);
        SetRenderersEnabled(state.renderers, true);

        float time = duration * Mathf.Abs(to - state.progress);
        if (time > 0f)
        {
            State s = state;
            float from = state.progress;
            // Tween t 0 -> 1 and map it, so a curve shapes the fade the same way from any starting point.
            state.tween = Tween.Custom(0f, 1f, time,
                t => SetProgress(s, Mathf.LerpUnclamped(from, to, curve != null ? curve.Evaluate(t) : t)), ease);
            using (ct.Register(() => s.tween.Stop()))
            {
                while (state.tween.isAlive)
                {
                    await UniTask.Yield();
                    if (!target) { Release(state); states.Remove(target); return; }
                }
            }
        }
        else SetProgress(state, to);

        // Cancelled, or another call took over this object: that call finishes it.
        if (ct.IsCancellationRequested || version != state.version) return;

        if (to >= 1f)
        {
            Restore(state);
            Release(state);
            states.Remove(target);
        }
        else if (to <= 0f)
        {
            SetRenderersEnabled(state.renderers, false);
        }
    }

    private static State Capture(GameObject target, Material reveal)
    {
        var state = new State { renderers = target.GetComponentsInChildren<Renderer>(true) };
        state.originals = new Material[state.renderers.Length][];
        state.instances = new Material[state.renderers.Length][];
        for (int i = 0; i < state.renderers.Length; i++)
        {
            Material[] originals = state.renderers[i].sharedMaterials;
            state.originals[i] = originals;
            state.instances[i] = new Material[originals.Length];
            for (int m = 0; m < originals.Length; m++)
                state.instances[i][m] = CreateInstance(reveal, originals[m]);
        }
        return state;
    }

    private static Material CreateInstance(Material reveal, Material source)
    {
        var instance = new Material(reveal) { name = $"{reveal.name} (fade)" };
        // Make sure HDRP's alpha-clip keywords/passes match the material settings, as Trinket does.
        HDMaterial.ValidateMaterial(instance);
        if (!source) return instance;

        if (source.HasColor(TargetColor) && instance.HasColor(TargetColor))
            instance.SetColor(TargetColor, source.GetColor(TargetColor));
        foreach (string textureName in SourceTextureNames)
        {
            if (source.HasTexture(textureName) && source.GetTexture(textureName))
            {
                instance.SetTexture(TargetTexture, source.GetTexture(textureName));
                break;
            }
        }
        return instance;
    }

    private static void ApplyInstances(State state)
    {
        for (int i = 0; i < state.renderers.Length; i++)
            if (state.renderers[i]) state.renderers[i].sharedMaterials = state.instances[i];
    }

    private static void Restore(State state)
    {
        for (int i = 0; i < state.renderers.Length; i++)
            if (state.renderers[i]) state.renderers[i].sharedMaterials = state.originals[i];
        SetRenderersEnabled(state.renderers, true);
    }

    private static void SetProgress(State state, float value)
    {
        state.progress = value;
        foreach (Material[] set in state.instances)
            foreach (Material m in set)
                if (m) m.SetFloat(ProgressID, value);
    }

    private static void SetRenderersEnabled(Renderer[] renderers, bool value)
    {
        foreach (Renderer r in renderers)
            if (r) r.enabled = value;
    }

    private static void Release(State state)
    {
        state.tween.Stop();
        foreach (Material[] set in state.instances)
            foreach (Material m in set)
                if (m) Object.Destroy(m);
    }

    private static readonly List<GameObject> deadKeys = new List<GameObject>();

    private static void RemoveDestroyed()
    {
        deadKeys.Clear();
        foreach (var pair in states) if (!pair.Key) deadKeys.Add(pair.Key);
        foreach (GameObject key in deadKeys)
        {
            Release(states[key]);
            states.Remove(key);
        }
    }
}
