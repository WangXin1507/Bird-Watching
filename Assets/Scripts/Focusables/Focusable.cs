using Cysharp.Threading.Tasks;
using Sirenix.Utilities;
using System.Collections.Generic;
using UnityEngine;



public class Focusable : MonoBehaviour, IFocusable
{
    public List<ATranscriptEntry> requiredTranscripts = new List<ATranscriptEntry>();
    
    // Highlight behavior
    [SerializeField] private Material highlightMaterial;
    private MeshRenderer[] renderers;
    // The highlight copy made for each renderer (same index), set directly so a fade or other script
    // that swaps the renderer's materials doesn't get its material cloned by renderer.material.
    private Material[] highlightMaterials;
    //private List<Material> highlightMaterials = new List<Material>(); // per renderer
    private static readonly int OutlineIntensityID = Shader.PropertyToID("_OutlineIntensity");
    private static readonly int BaseTextureID = Shader.PropertyToID("_BaseTexture");
    private float highlightStrength = 1.0f;

    [Tooltip("Swap renderers to highlight materials at Awake. Turn off when another script " +
             "(e.g. Trinket) owns the materials first and calls RefreshMaterials() later.")]
    [SerializeField] private bool setupMaterialsOnAwake = true;

    /// <summary>For Focusables added at runtime: set this, then call RefreshMaterials().</summary>
    public Material HighlightMaterial
    {
        get => highlightMaterial;
        set => highlightMaterial = value;
    }

    public bool SetupMaterialsOnAwake
    {
        get => setupMaterialsOnAwake;
        set => setupMaterialsOnAwake = value;
    }

    private void Awake()
    {
        if (!setupMaterialsOnAwake) return;

        renderers = GetComponentsInChildren<MeshRenderer>();
        SetupDynamicMaterials();
        SetOutlineIntensity(0f);
    }

    private void Start()
    {
        if (!setupMaterialsOnAwake) return;

        SetupDynamicMaterials();
        SetOutlineIntensity(0f);
    }

    public void RefreshMaterials()
    {
        //highlightMaterials.Clear();
        renderers = GetComponentsInChildren<MeshRenderer>();
        SetupDynamicMaterials();
        SetOutlineIntensity(0f);
    }

    private void SetupDynamicMaterials()
    {
        highlightMaterials = null;
        if (!highlightMaterial || renderers == null) return;
        highlightMaterials = new Material[renderers.Length];
        //{
        //    foreach (MeshRenderer rend in renderers)
        //    {
        //        Material newMat = new Material(rend.sharedMaterial);
        //        //highlightMaterials.Add(newMat);
        //    }
        //    return;
        //}

        for (int i = 0; i < renderers.Length; i++)
        {
            MeshRenderer rend = renderers[i];
            if (!rend) continue;
            Material originalMat = rend.sharedMaterial;
            if (!originalMat) continue;

            Material newMat = new Material(highlightMaterial);

            // Find what kind of texture the original uses
            Texture tex = null;
            if (originalMat.HasTexture("_BaseColor")) tex = originalMat.GetTexture("_BaseColor");
            else if (originalMat.HasTexture("_DiffuseColorMap")) tex = originalMat.GetTexture("_DiffuseColorMap");
            else if (originalMat.HasTexture("_BaseColorMap")) tex = originalMat.GetTexture("_BaseColorMap");
            else if (originalMat.HasTexture("_BaseMap")) tex = originalMat.GetTexture("_BaseMap");
            else if (originalMat.HasTexture("_MainTex")) tex = originalMat.GetTexture("_MainTex");

            if (!tex && originalMat.HasColor("_BaseColor"))
            {
                Color solidColor = originalMat.GetColor("_BaseColor");
                Texture2D colorTex = new Texture2D(1, 1);
                colorTex.SetPixel(0, 0, solidColor);
                colorTex.Apply();
                tex = colorTex;
            }

            // Copy any original properties to the new material
            if (originalMat.HasFloat("_Smoothness")) newMat.SetFloat("_Smoothness", originalMat.GetFloat("_Smoothness"));
            if (originalMat.HasFloat("_Metallic")) newMat.SetFloat("_Metallic", originalMat.GetFloat("_Metallic"));

            newMat.SetTexture(BaseTextureID, tex);

            rend.material = newMat;
            highlightMaterials[i] = newMat;
        }
    }

    public bool CanFocus()
    {
        bool canFocus = true;
        foreach (ATranscriptEntry requiredTranscript in requiredTranscripts)
        {
            canFocus = canFocus && Journal.instance.IsTranscriptUnlocked(requiredTranscript);
        }
        return canFocus;
    }
    
    public void LoseFocus()
    {
        SetOutlineIntensity(0f);
    }

    public void GainFocus()
    {
        SetOutlineIntensity(highlightStrength);
    }

    private void SetOutlineIntensity(float intensity)
    {
        if (renderers == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            MeshRenderer r = renderers[i];
            if (!r) continue; // destroyed since it was cached

            Material highlight = highlightMaterials != null && i < highlightMaterials.Length ? highlightMaterials[i] : null;
            if (highlight) highlight.SetFloat(OutlineIntensityID, intensity);
            else r.material.SetFloat(OutlineIntensityID, intensity); // no highlight copy: old behaviour
        }
    }
}
