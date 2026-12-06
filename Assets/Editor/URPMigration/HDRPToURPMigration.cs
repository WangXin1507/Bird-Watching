// One-shot HDRP -> URP migration for Bird-Watching.
//   Tools > Bird Watching > Migrate HDRP to URP
//
// Run it with BOTH render pipeline packages installed: it reads the HDRP material
// properties and HDRP camera/light components before replacing them. It never
// references an HDRP type at compile time (everything HDRP is found by namespace /
// reflection), so this file keeps compiling after HDRP is removed. Safe to re-run:
// already-converted materials, lights and cameras are skipped.
// A full log is written to Assets/Settings/URP/MigrationLog.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BirdWatching.EditorTools
{
    public static class HDRPToURPMigration
    {
        const string OutDir = "Assets/Settings/URP";
        const string HDNamespace = "UnityEngine.Rendering.HighDefinition";

        // ---- Light / emission conversion -----------------------------------------
        // HDRP uses physical units with auto-exposure; URP has neither. These map
        // HDRP values to "what it looked like on screen" at a typical exposure.
        // Tweak and re-run on a fresh checkout if everything is too bright/dark.
        const float SunLuxForIntensityOne = 100000f / 1.3f; // 100 000 lux sun -> 1.3
        const float PunctualEV100 = 11f;   // interior exposure HDRP's auto-exposure tends to settle on
        const float EmissiveEV100 = 11f;

        static StringBuilder log;
        static HashSet<string> hdScriptGuids;
        static int matCount, lightCount, camCount, removedCount, volumeCount, prefabCount, sceneCount;

        [MenuItem("Tools/Bird Watching/Migrate HDRP to URP")]
        public static void Run()
        {
            if (!EditorUtility.DisplayDialog("Migrate HDRP to URP",
                    "Converts render settings, materials, prefabs and every scene in Assets to URP, " +
                    "and saves them.\n\nMake sure your work is committed (you are on the Test-URP branch).",
                    "Migrate", "Cancel"))
                return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            log = new StringBuilder();
            matCount = lightCount = camCount = removedCount = volumeCount = prefabCount = sceneCount = 0;
            modelsToReimport.Clear();
            var setup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Directory.CreateDirectory(OutDir);
                CollectHDScriptGuids();
                var asset = CreatePipelineAsset();
                AssignPipeline(asset);
                var profile = CreateVolumeProfile();
                var sky = CreateSkybox();
                ConvertMaterials();
                var terrain = GetTerrainMaterial();
                ConvertPrefabs(profile, terrain);
                ConvertScenes(profile, terrain, sky);
                AssetDatabase.SaveAssets();
            }
            catch (Exception e)
            {
                Log("!! FAILED: " + e);
                Debug.LogException(e);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                if (setup != null && setup.Length > 0)
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                string summary = $"Materials {matCount}, lights {lightCount}, cameras {camCount}, " +
                                 $"HDRP components removed {removedCount}, volumes re-pointed {volumeCount}, " +
                                 $"prefabs saved {prefabCount}, scenes saved {sceneCount}.";
                log.Insert(0, "HDRP -> URP migration  " + DateTime.Now + "\n" + summary + "\n\n");
                File.WriteAllText(OutDir + "/MigrationLog.txt", log.ToString());
                AssetDatabase.ImportAsset(OutDir + "/MigrationLog.txt");
                Debug.Log("[URP Migration] Done. " + summary + " See " + OutDir + "/MigrationLog.txt");
            }
        }

        static void Log(string s) => log.AppendLine(s);

        static bool IsHD(Component c) => c != null && c.GetType().Namespace != null && c.GetType().Namespace.StartsWith(HDNamespace);

        static void CollectHDScriptGuids()
        {
            hdScriptGuids = new HashSet<string>();
            foreach (var g in AssetDatabase.FindAssets("t:MonoScript", new[] { "Packages/com.unity.render-pipelines.high-definition" }))
            {
                var ms = AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(g));
                var t = ms ? ms.GetClass() : null;
                if (t != null && t.Namespace != null && t.Namespace.StartsWith(HDNamespace)) hdScriptGuids.Add(g);
            }
            Log($"Found {hdScriptGuids.Count} HDRP component scripts to look for.");
        }

        static bool FileMentionsHD(string path)
        {
            string text = File.ReadAllText(path);
            foreach (var g in hdScriptGuids) if (text.Contains(g)) return true;
            return false;
        }

        // ---------------------------------------------------------------- settings

        static UniversalRenderPipelineAsset CreatePipelineAsset()
        {
            string assetPath = OutDir + "/URP_Asset.asset", rendererPath = OutDir + "/URP_Renderer.asset";
            var existing = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
            if (existing) { Log("Reusing " + assetPath); return existing; }

            var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(renderer, rendererPath);
            var ppGuid = AssetDatabase.FindAssets("t:PostProcessData", new[] { "Packages/com.unity.render-pipelines.universal" }).FirstOrDefault();
            if (ppGuid != null)
            {
                var rso = new SerializedObject(renderer);
                var prop = rso.FindProperty("postProcessData") ?? rso.FindProperty("m_PostProcessData");
                if (prop != null && prop.objectReferenceValue == null)
                {
                    prop.objectReferenceValue = AssetDatabase.LoadAssetAtPath<ScriptableObject>(AssetDatabase.GUIDToAssetPath(ppGuid));
                    rso.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            var asset = UniversalRenderPipelineAsset.Create(renderer);
            AssetDatabase.CreateAsset(asset, assetPath);

            var so = new SerializedObject(asset);
            SetProp(so, "m_SupportsHDR", true);
            SetProp(so, "m_MSAA", 4);
            SetProp(so, "m_RequireDepthTexture", true);
            SetProp(so, "m_RequireOpaqueTexture", true);
            SetProp(so, "m_MainLightShadowmapResolution", 2048);
            SetProp(so, "m_AdditionalLightShadowsSupported", true);
            SetProp(so, "m_AdditionalLightsShadowmapResolution", 2048);
            SetProp(so, "m_AdditionalLightsPerObjectLimit", 8);
            SetProp(so, "m_SoftShadowsSupported", true);
            SetProp(so, "m_ShadowDistance", 80f);
            SetProp(so, "m_ShadowCascadeCount", 4);
            SetProp(so, "m_ReflectionProbeBlending", true);
            SetProp(so, "m_ReflectionProbeBoxProjection", true);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            Log("Created " + assetPath + " + " + rendererPath + (ppGuid == null ? "  (!! PostProcessData not found)" : ""));
            return asset;
        }

        static void SetProp(SerializedObject so, string name, object value)
        {
            var p = so.FindProperty(name);
            if (p == null) { Log("   (URP asset has no field " + name + ", skipped)"); return; }
            switch (value)
            {
                case bool b: p.boolValue = b; break;
                case int i: p.intValue = i; break;
                case float f: p.floatValue = f; break;
            }
        }

        static void AssignPipeline(RenderPipelineAsset asset)
        {
            GraphicsSettings.defaultRenderPipeline = asset;
            int current = QualitySettings.GetQualityLevel();
            var names = QualitySettings.names;
            for (int i = 0; i < names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = asset;
            }
            QualitySettings.SetQualityLevel(current, false);
            GraphicsSettings.lightsUseLinearIntensity = true;
            GraphicsSettings.lightsUseColorTemperature = true;
            Log($"Graphics + {names.Length} quality levels ({string.Join(", ", names)}) -> URP_Asset");
        }

        static VolumeProfile CreateVolumeProfile()
        {
            string path = OutDir + "/URP_GlobalVolumeProfile.asset";
            var p = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (p) return p;
            p = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(p, path);
            // Matches HDRP's default profile in this project: ACES tonemapping, bloom 0.2.
            var tm = p.Add<Tonemapping>();
            tm.mode.Override(TonemappingMode.ACES);
            var bloom = p.Add<Bloom>();
            bloom.intensity.Override(0.2f);
            bloom.threshold.Override(0.9f);
            foreach (var c in p.components)
            {
                c.name = c.GetType().Name;
                AssetDatabase.AddObjectToAsset(c, p);
            }
            EditorUtility.SetDirty(p);
            AssetDatabase.SaveAssets();
            Log("Created " + path + " (ACES tonemapping, Bloom 0.2)");
            return p;
        }

        const string SkyMaterialPath = "Assets/Fantasy Skybox FREE/Cubemaps/Classic/FS000_Day_01.mat";

        static Material CreateSkybox()
        {
            // HDRP's HDRI Sky used the FS000_Day_01 cubemap, so use that pack's own skybox material.
            var mat = AssetDatabase.LoadAssetAtPath<Material>(SkyMaterialPath);
            if (mat) { Log("Skybox: " + SkyMaterialPath); return mat; }
            string path = OutDir + "/URP_ProceduralSky.mat";
            mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat) { mat = new Material(Shader.Find("Skybox/Procedural")); AssetDatabase.CreateAsset(mat, path); }
            Log("Skybox: FS000_Day_01.mat not found, using a procedural sky.");
            return mat;
        }

        static Material GetTerrainMaterial()
        {
            var g = AssetDatabase.FindAssets("TerrainLit t:Material", new[] { "Packages/com.unity.render-pipelines.universal" }).FirstOrDefault();
            if (g != null) return AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g));
            string path = OutDir + "/URP_TerrainLit.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Universal Render Pipeline/Terrain/Lit")); AssetDatabase.CreateAsset(m, path); }
            return m;
        }

        // ---------------------------------------------------------------- materials

        static void ConvertMaterials()
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            var particles = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            var guids = AssetDatabase.FindAssets("t:Material", new[] { "Assets" });
            Log("\n== Materials");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (path.Contains("~") || path.StartsWith("Assets/Plugins/PrimeTween") || path.StartsWith(OutDir)) continue;
                EditorUtility.DisplayProgressBar("URP migration", "Materials: " + path, (float)i / guids.Length);
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!m || !m.shader) continue;
                string sh = m.shader.name;
                try
                {
                    if (!path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                    {
                        // Material embedded in a model: read-only, so reimport the model under URP instead.
                        if (sh.StartsWith("HDRP/") && modelsToReimport.Add(path)) Log("  (reimport model) " + path);
                        continue;
                    }
                    if (sh.StartsWith("HDRP/Arnold")) ConvertArnold(m, sh);
                    else if (sh.StartsWith("HDRP/")) ConvertHDMaterial(m, sh, lit, unlit);
                    else if (sh == "Standard" || sh == "Standard (Specular setup)") ConvertStandard(m, lit);
                    else if (sh.StartsWith("Particles/")) ConvertParticle(m, particles);
                    else continue;
                    EditorUtility.SetDirty(m);
                    matCount++;
                    Log($"  {sh,-28} -> {m.shader.name,-38} {path}");
                }
                catch (Exception e) { Log("  !! " + path + ": " + e.Message); }
            }
            AssetDatabase.SaveAssets();
            foreach (var model in modelsToReimport)
                AssetDatabase.ImportAsset(model, ImportAssetOptions.ForceUpdate);
        }

        static readonly HashSet<string> modelsToReimport = new HashSet<string>();

        // URP ships its own Arnold Standard Surface graphs with the same property names as HDRP's.
        static void ConvertArnold(Material m, string sh)
        {
            bool transparent = F(m, "_SurfaceType", 0f) > 0.5f || sh.Contains("Transparent");
            string guid = transparent ? "30fa68ce467463643a86b839ca0eb195" : "3739e562a03fc0b4982d8aa66cc50865";
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
            if (!shader) throw new Exception("URP ArnoldStandardSurface shader not found");
            m.shader = shader;
            if (transparent) m.renderQueue = (int)RenderQueue.Transparent;
        }

        static Texture T(Material m, string n) => m.HasProperty(n) ? m.GetTexture(n) : null;
        static float F(Material m, string n, float d) => m.HasProperty(n) ? m.GetFloat(n) : d;
        static Color C(Material m, string n, Color d) => m.HasProperty(n) ? m.GetColor(n) : d;

        static void ConvertHDMaterial(Material m, string sh, Shader lit, Shader unlit)
        {
            bool isUnlit = sh.StartsWith("HDRP/Unlit");
            string baseName = isUnlit ? "_UnlitColorMap" : "_BaseColorMap";
            Texture baseMap = T(m, baseName);
            Vector2 scale = m.HasProperty(baseName) ? m.GetTextureScale(baseName) : Vector2.one;
            Vector2 offset = m.HasProperty(baseName) ? m.GetTextureOffset(baseName) : Vector2.zero;
            Color baseCol = isUnlit ? C(m, "_UnlitColor", Color.white) : C(m, "_BaseColor", Color.white);
            Texture normal = T(m, "_NormalMap");
            float normalScale = F(m, "_NormalScale", 1f);
            Texture mask = T(m, "_MaskMap");
            float metallic = F(m, "_Metallic", 0f), smooth = F(m, "_Smoothness", 0.5f), smoothMax = F(m, "_SmoothnessRemapMax", 1f);
            Texture emisMap = T(m, "_EmissiveColorMap");
            Color emis = C(m, "_EmissiveColor", Color.black);
            float weight = F(m, "_EmissiveExposureWeight", 1f);
            bool clip = F(m, "_AlphaCutoffEnable", 0f) > 0.5f;
            float cutoff = F(m, "_AlphaCutoff", 0.5f);
            bool transparent = F(m, "_SurfaceType", 0f) > 0.5f;
            int hdBlend = (int)F(m, "_BlendMode", 0f);
            bool twoSided = F(m, "_DoubleSidedEnable", 0f) > 0.5f;
            int queueOffset = (int)F(m, "_TransparentSortPriority", 0f);

            m.shader = isUnlit ? unlit : lit;
            m.shaderKeywords = Array.Empty<string>();

            SetTex(m, "_BaseMap", baseMap, scale, offset);
            SetTex(m, "_MainTex", baseMap, scale, offset);
            SetCol(m, "_BaseColor", baseCol);
            SetCol(m, "_Color", baseCol);

            if (!isUnlit)
            {
                SetFloat(m, "_WorkflowMode", 1f);
                if (normal) { SetTex(m, "_BumpMap", normal, scale, offset); SetFloat(m, "_BumpScale", normalScale); m.EnableKeyword("_NORMALMAP"); }
                // HDRP mask: R metallic, G AO, B detail, A smoothness.
                // URP reads metallic from R / smoothness from A of _MetallicGlossMap and AO from G of _OcclusionMap.
                if (mask)
                {
                    SetTex(m, "_MetallicGlossMap", mask, scale, offset); m.EnableKeyword("_METALLICSPECGLOSSMAP");
                    SetTex(m, "_OcclusionMap", mask, scale, offset); SetFloat(m, "_OcclusionStrength", 1f); m.EnableKeyword("_OCCLUSIONMAP");
                    SetFloat(m, "_Smoothness", smoothMax);
                }
                else SetFloat(m, "_Smoothness", smooth);
                SetFloat(m, "_Metallic", metallic);
                SetFloat(m, "_SmoothnessTextureChannel", 0f);

                // HDRP emissive is in nits; on screen it is nits * lerp(1, exposure, weight).
                float exposure = 1f / (1.2f * Mathf.Pow(2f, EmissiveEV100));
                Color e = emis * Mathf.Lerp(1f, exposure, weight);
                e.a = 1f;
                if (emisMap || e.maxColorComponent > 0.002f)
                {
                    SetTex(m, "_EmissionMap", emisMap, scale, offset);
                    SetCol(m, "_EmissionColor", e);
                    m.EnableKeyword("_EMISSION");
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                }
                else m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }

            int urpBlend = hdBlend == 1 ? 2 : hdBlend == 4 ? 1 : 0; // HDRP Additive -> URP Additive, Premultiply -> Premultiply
            SetupSurface(m, transparent, urpBlend, clip, cutoff, twoSided, queueOffset);
        }

        static void ConvertStandard(Material m, Shader lit)
        {
            Texture albedo = T(m, "_MainTex");
            Vector2 scale = m.GetTextureScale("_MainTex"), offset = m.GetTextureOffset("_MainTex");
            Color col = C(m, "_Color", Color.white);
            Texture bump = T(m, "_BumpMap"); float bumpScale = F(m, "_BumpScale", 1f);
            Texture mg = T(m, "_MetallicGlossMap"); Texture occ = T(m, "_OcclusionMap");
            Texture emisMap = T(m, "_EmissionMap"); Color emis = C(m, "_EmissionColor", Color.black);
            bool emisOn = m.IsKeywordEnabled("_EMISSION");
            float metallic = F(m, "_Metallic", 0f), gloss = F(m, "_Glossiness", 0.5f), glossScale = F(m, "_GlossMapScale", 1f);
            int mode = (int)F(m, "_Mode", 0f); float cutoff = F(m, "_Cutoff", 0.5f);

            m.shader = lit;
            m.shaderKeywords = Array.Empty<string>();
            SetTex(m, "_BaseMap", albedo, scale, offset); SetCol(m, "_BaseColor", col);
            if (bump) { SetTex(m, "_BumpMap", bump, scale, offset); SetFloat(m, "_BumpScale", bumpScale); m.EnableKeyword("_NORMALMAP"); }
            if (mg) { SetTex(m, "_MetallicGlossMap", mg, scale, offset); m.EnableKeyword("_METALLICSPECGLOSSMAP"); SetFloat(m, "_Smoothness", glossScale); }
            else SetFloat(m, "_Smoothness", gloss);
            SetFloat(m, "_Metallic", metallic);
            if (occ) { SetTex(m, "_OcclusionMap", occ, scale, offset); m.EnableKeyword("_OCCLUSIONMAP"); }
            if (emisOn) { SetTex(m, "_EmissionMap", emisMap, scale, offset); SetCol(m, "_EmissionColor", emis); m.EnableKeyword("_EMISSION"); }
            SetupSurface(m, mode >= 2, mode == 3 ? 1 : 0, mode == 1, cutoff, false, 0);
        }

        static void ConvertParticle(Material m, Shader particles)
        {
            Texture tex = T(m, "_MainTex");
            Color col = C(m, "_Color", C(m, "_TintColor", Color.white));
            int mode = (int)F(m, "_Mode", m.shader.name.Contains("Additive") ? 4 : 2);
            m.shader = particles;
            m.shaderKeywords = Array.Empty<string>();
            SetTex(m, "_BaseMap", tex, Vector2.one, Vector2.zero); SetCol(m, "_BaseColor", col);
            // Built-in particle modes: 0 opaque, 1 cutout, 2 fade, 3 transparent, 4 additive, 5 subtractive, 6 modulate
            int blend = mode == 4 ? 2 : mode == 6 ? 3 : mode == 3 ? 1 : 0;
            SetupSurface(m, mode >= 2, blend, mode == 1, F(m, "_Cutoff", 0.5f), true, 0);
        }

        static void SetupSurface(Material m, bool transparent, int blend, bool clip, float cutoff, bool twoSided, int queueOffset)
        {
            SetFloat(m, "_Surface", transparent ? 1 : 0);
            SetFloat(m, "_Blend", blend);
            SetFloat(m, "_AlphaClip", clip ? 1 : 0);
            SetFloat(m, "_Cutoff", cutoff);
            SetFloat(m, "_Cull", twoSided ? 0 : 2);
            SetFloat(m, "_QueueOffset", queueOffset);
            if (clip) m.EnableKeyword("_ALPHATEST_ON"); else m.DisableKeyword("_ALPHATEST_ON");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.DisableKeyword("_ALPHAMODULATE_ON");
            if (!transparent)
            {
                m.SetOverrideTag("RenderType", clip ? "TransparentCutout" : "Opaque");
                SetFloat(m, "_SrcBlend", (float)BlendMode.One); SetFloat(m, "_DstBlend", (float)BlendMode.Zero);
                SetFloat(m, "_SrcBlendAlpha", (float)BlendMode.One); SetFloat(m, "_DstBlendAlpha", (float)BlendMode.Zero);
                SetFloat(m, "_ZWrite", 1);
                m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (clip ? (int)RenderQueue.AlphaTest : (int)RenderQueue.Geometry) + queueOffset;
                m.SetShaderPassEnabled("DepthOnly", true);
                m.SetShaderPassEnabled("ShadowCaster", true);
            }
            else
            {
                m.SetOverrideTag("RenderType", "Transparent");
                BlendMode src = BlendMode.SrcAlpha, dst = BlendMode.OneMinusSrcAlpha;
                if (blend == 1) { src = BlendMode.One; m.EnableKeyword("_ALPHAPREMULTIPLY_ON"); }
                else if (blend == 2) { dst = BlendMode.One; }
                else if (blend == 3) { src = BlendMode.DstColor; dst = BlendMode.Zero; m.EnableKeyword("_ALPHAMODULATE_ON"); }
                SetFloat(m, "_SrcBlend", (float)src); SetFloat(m, "_DstBlend", (float)dst);
                SetFloat(m, "_SrcBlendAlpha", (float)BlendMode.One); SetFloat(m, "_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                SetFloat(m, "_ZWrite", 0);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)RenderQueue.Transparent + queueOffset;
                m.SetShaderPassEnabled("DepthOnly", false);
                m.SetShaderPassEnabled("ShadowCaster", false);
            }
        }

        static void SetTex(Material m, string n, Texture t, Vector2 s, Vector2 o)
        {
            if (!m.HasProperty(n)) return;
            m.SetTexture(n, t); m.SetTextureScale(n, s); m.SetTextureOffset(n, o);
        }
        static void SetCol(Material m, string n, Color c) { if (m.HasProperty(n)) m.SetColor(n, c); }
        static void SetFloat(Material m, string n, float f) { if (m.HasProperty(n)) m.SetFloat(n, f); }

        // ---------------------------------------------------------------- objects

        static bool ConvertHierarchy(GameObject root, VolumeProfile profile, Material terrain, string where)
        {
            bool changed = false;

            foreach (var cam in root.GetComponentsInChildren<Camera>(true))
            {
                var hd = cam.GetComponents<Component>().FirstOrDefault(c => IsHD(c) && c.GetType().Name == "HDAdditionalCameraData");
                var urp = cam.GetComponent<UniversalAdditionalCameraData>();
                if (!hd && urp) continue;
                if (hd)
                {
                    object mode = hd.GetType().GetField("clearColorMode")?.GetValue(hd);
                    int clear = mode != null ? Convert.ToInt32(mode) : 0; // Sky, Color, None
                    if (clear == 0) cam.clearFlags = CameraClearFlags.Skybox;
                    else if (clear == 1)
                    {
                        cam.clearFlags = CameraClearFlags.SolidColor;
                        if (hd.GetType().GetField("backgroundColorHDR")?.GetValue(hd) is Color bg) cam.backgroundColor = bg;
                    }
                    else cam.clearFlags = CameraClearFlags.Depth;
                }
                if (!urp) urp = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
                urp.renderPostProcessing = true;
                urp.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                camCount++; changed = true;
                Log($"  camera  {where} :: {GetPath(cam.transform)}  clear={cam.clearFlags}");
            }

            foreach (var light in root.GetComponentsInChildren<Light>(true))
            {
                if (!light.GetComponents<Component>().Any(c => IsHD(c) && c.GetType().Name == "HDAdditionalLightData")) continue;
                float before = light.intensity;
                if (light.type == LightType.Directional)
                    light.intensity = Mathf.Clamp(before / SunLuxForIntensityOne, 0.2f, 3f);
                else // punctual (candela) / area (nits)
                    light.intensity = before / ((light.type == LightType.Spot || light.type == LightType.Point ? Mathf.PI : 1f) * 1.2f * Mathf.Pow(2f, PunctualEV100));
                lightCount++; changed = true;
                Log($"  light   {where} :: {GetPath(light.transform)}  {light.type}  {before:0.##} -> {light.intensity:0.###}");
            }

            foreach (var vol in root.GetComponentsInChildren<Volume>(true))
            {
                var p = vol.sharedProfile;
                bool hdProfile = p != null && p.components.Any(c => c == null || (c.GetType().Namespace ?? "").StartsWith(HDNamespace));
                if (p == null || hdProfile)
                {
                    Log($"  volume  {where} :: {GetPath(vol.transform)}  {(p ? p.name : "none")} -> {profile.name}");
                    vol.sharedProfile = profile;
                    volumeCount++; changed = true;
                }
            }

            foreach (var t in root.GetComponentsInChildren<Terrain>(true))
            {
                if (t.materialTemplate == null || t.materialTemplate.shader.name.StartsWith("HDRP"))
                {
                    t.materialTemplate = terrain;
                    changed = true;
                    Log($"  terrain {where} :: {GetPath(t.transform)} -> {terrain.name}");
                }
            }

            // Several passes, since one HDRP component can require another on the same object.
            var pending = root.GetComponentsInChildren<Component>(true).Where(IsHD).ToList();
            for (int pass = 0; pass < 4 && pending.Count > 0; pass++)
            {
                foreach (var c in pending)
                {
                    string desc = $"{GetPath(c.transform)}  {c.GetType().Name}";
                    UnityEngine.Object.DestroyImmediate(c, true);
                    if (c == null) { Log($"  remove  {where} :: {desc}"); removedCount++; changed = true; }
                }
                pending = pending.Where(c => c != null).ToList();
            }
            foreach (var c in pending) Log($"  !! could not remove {where} :: {GetPath(c.transform)}  {c.GetType().Name}");
            return changed;
        }

        static string GetPath(Transform t) => t.parent ? GetPath(t.parent) + "/" + t.name : t.name;

        static void ConvertPrefabs(VolumeProfile profile, Material terrain)
        {
            Log("\n== Prefabs");
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (path.Contains("~") || !FileMentionsHD(path)) continue;
                EditorUtility.DisplayProgressBar("URP migration", "Prefabs: " + path, (float)i / guids.Length);
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    if (ConvertHierarchy(root, profile, terrain, path))
                    {
                        PrefabUtility.SaveAsPrefabAsset(root, path);
                        prefabCount++;
                    }
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
        }

        static void ConvertScenes(VolumeProfile profile, Material terrain, Material sky)
        {
            Log("\n== Scenes");
            string skyPath = AssetDatabase.GetAssetPath(sky), terrainPath = AssetDatabase.GetAssetPath(terrain);
            var guids = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (path.Contains("~")) continue;
                bool gameScene = path.StartsWith("Assets/Scenes/");
                if (!gameScene && !FileMentionsHD(path)) continue;
                EditorUtility.DisplayProgressBar("URP migration", "Scenes: " + path, (float)i / guids.Length);

                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(OutDir + "/URP_GlobalVolumeProfile.asset");
                sky = AssetDatabase.LoadAssetAtPath<Material>(skyPath);
                terrain = AssetDatabase.LoadAssetAtPath<Material>(terrainPath);
                foreach (var root in scene.GetRootGameObjects())
                    ConvertHierarchy(root, profile, terrain, path);

                if (gameScene)
                {
                    // HDRP drew the sky from its volume profile; URP uses the Lighting window's skybox.
                    if (RenderSettings.skybox == null) { RenderSettings.skybox = sky; Log($"  sky     {path} -> {sky.name}"); }
                    RenderSettings.ambientMode = AmbientMode.Skybox;
                    var sun = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                        .Where(l => l.type == LightType.Directional).OrderByDescending(l => l.intensity).FirstOrDefault();
                    if (sun) RenderSettings.sun = sun;

                    bool hasGlobal = UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None).Any(v => v.isGlobal);
                    if (!hasGlobal)
                    {
                        var go = new GameObject("Global Volume (URP)");
                        var v = go.AddComponent<Volume>();
                        v.isGlobal = true;
                        v.sharedProfile = profile;
                        Log($"  volume  {path} :: added Global Volume (URP)");
                    }
                    DynamicGI.UpdateEnvironment();
                }
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                sceneCount++;
            }
        }
    }
}
