using Cysharp.Threading.Tasks;
using Sirenix.Utilities;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;



public class Focusable : MonoBehaviour, IFocusable
{
    public List<ATranscriptEntry> requiredTranscripts = new List<ATranscriptEntry>();
    
    // Highlight behavior
    [SerializeField] private Material highlightMaterial;
    private Renderer[] renderers;
    private List<Material> highlightMaterials = new List<Material>(); // per renderer
    private static readonly int OutlineIntensityID = Shader.PropertyToID("_OutlineIntensity");
    private static readonly int BaseTextureID = Shader.PropertyToID("_BaseTexture");
    private float highlightStrength = 1.0f;

    [Tooltip("Swap renderers to highlight materials at Awake. Turn off when another script " +
             "(e.g. Trinket) owns the materials first and calls RefreshMaterials() later.")]
    [SerializeField] private bool setupMaterialsOnAwake = true;

    public bool SetupMaterialsOnAwake
    {
        get => setupMaterialsOnAwake;
        set => setupMaterialsOnAwake = value;
    }

    private void Awake()
    {
        if (!highlightMaterial || !setupMaterialsOnAwake) return;
        renderers = GetComponentsInChildren<Renderer>();
        SetupDynamicMaterials();
        SetOutlineIntensity(0f);
    }

    private void Start()
    {
        if (!highlightMaterial || !setupMaterialsOnAwake) return;
        if (highlightMaterials.Count == 0)
        {
            SetupDynamicMaterials();
            SetOutlineIntensity(0f);
        }
    }

    public void RefreshMaterials()
    {
        if (!highlightMaterial) return;
        highlightMaterials.Clear();
        renderers = GetComponentsInChildren<Renderer>();
        SetupDynamicMaterials();
        SetOutlineIntensity(0f);
    }

    private void SetupDynamicMaterials()
    {
        foreach (var rend in renderers)
        {
            Material originalMat = rend.sharedMaterial;
            if (!originalMat) continue;

            Material newMat = new Material(highlightMaterial);

            // Find what kind of texture the original uses
            Texture tex = null;
            if (originalMat.HasTexture("_DiffuseColorMap")) tex = originalMat.GetTexture("_DiffuseColorMap");
            else if (originalMat.HasTexture("_BaseColorMap")) tex = originalMat.GetTexture("_BaseColorMap");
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
            HDMaterial.SetAlphaClipping(newMat, true);
            if (originalMat.HasFloat("_Smoothness")) newMat.SetFloat("_Smoothness", originalMat.GetFloat("_Smoothness"));
            if (originalMat.HasFloat("_Metallic")) newMat.SetFloat("_Metallic", originalMat.GetFloat("_Metallic"));

            newMat.SetTexture(BaseTextureID, tex);

            rend.material = newMat;
            highlightMaterials.Add(newMat);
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
        if (!highlightMaterial) return;

        SetOutlineIntensity(0f);
    }

    public void GainFocus()
    {
        if (!highlightMaterial) return;

        SetOutlineIntensity(highlightStrength);
    }

    private void SetOutlineIntensity(float intensity)
    {
        foreach (var mat in highlightMaterials)
        {
            mat.SetFloat(OutlineIntensityID, intensity);
        }
    }
}
