// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public partial class DawnPlugin
{
    class TintedColor
    {
        public Material Material;
        public int Property;
        public Color Original;
    }

    class LightColorFlag
    {
        public Material Material;
        public int Property;
        public float Original;
    }

    class ToonShadeStep
    {
        public Material Material;
        public float Base, Shade;
    }

    class SwappedShader
    {
        public Material Material;
        public Shader Shader;
        public int Queue;
    }

    static readonly int[] LightColorFlags = Array.ConvertAll(new[]
    {
        "_Is_LightColor_Base", "_Is_LightColor_1st_Shade", "_Is_LightColor_2nd_Shade", "_Is_LightColor_HighColor",
        "_Is_LightColor_RimLight", "_Is_LightColor_Ap_RimLight", "_Is_LightColor_MatCap", "_Is_LightColor_Outline", "_Is_LightColor_AR",
    }, Shader.PropertyToID);
    static readonly int BaseStep = Shader.PropertyToID("_BaseColor_Step");
    static readonly int ShadeStep = Shader.PropertyToID("_ShadeColor_Step");
    static readonly int ColorProperty = Shader.PropertyToID("_Color");
    static readonly int OutlineColor = Shader.PropertyToID("_OutlineColor");
    static readonly int MainTex = Shader.PropertyToID("_MainTex");
    static readonly int[] FireBandColors = Array.ConvertAll(new[] { "_Color_1", "_Color_2", "_Color_3", "_Color_4" }, Shader.PropertyToID);

    class FireBands
    {
        public Material Material;
        public Color[] Original;
    }

    readonly List<TintedColor> _tintedColors = new List<TintedColor>();
    readonly List<LightColorFlag> _lightColorFlags = new List<LightColorFlag>();
    readonly List<LightColorFlag> _fireLightFlags = new List<LightColorFlag>();
    readonly List<FireBands> _fireBands = new List<FireBands>();
    readonly List<ToonShadeStep> _toonSteps = new List<ToonShadeStep>();
    readonly List<SwappedShader> _swappedShaders = new List<SwappedShader>();
    readonly HashSet<Material> _seenMaterials = new HashSet<Material>();
    readonly HashSet<string> _loggedPortraitCameras = new HashSet<string>();
    Shader _unlitShader;
    Color _worldTint = Color.white, _appliedTint = Color.clear;
    float _appliedShadeScale = -1f, _nextMaterialScan;
    bool _cameraHooked, _portraitRendering;

    void SetupTint()
    {
        _unlitShader = FindShader("Universal Render Pipeline/Unlit");
        _worldTint = Color.white;
        ScanMaterials();
        _nextMaterialScan = Time.unscaledTime + 10f;
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        RenderPipelineManager.endCameraRendering += OnEndCamera;
        _cameraHooked = true;
        Logger.LogInfo($"Night tint: colors={_tintedColors.Count} toonFlags={_lightColorFlags.Count} toonSteps={_toonSteps.Count} swapped={_swappedShaders.Count} water={_water.Count} fireBands={_fireBands.Count} fireFlags={_fireLightFlags.Count}");
    }

    void TeardownTint()
    {
        if (_cameraHooked)
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            RenderPipelineManager.endCameraRendering -= OnEndCamera;
            _cameraHooked = false;
        }
        foreach (var t in _tintedColors) if (t.Material != null) t.Material.SetColor(t.Property, t.Original);
        foreach (var f in _lightColorFlags) if (f.Material != null) f.Material.SetFloat(f.Property, f.Original);
        WriteFires(Color.white, 0f);
        WriteShadeScale(1f);
        RestoreWater();
        foreach (var s in _swappedShaders)
        {
            if (s.Material == null) continue;
            s.Material.shader = s.Shader;
            s.Material.renderQueue = s.Queue;
        }
        _tintedColors.Clear();
        _lightColorFlags.Clear();
        _fireLightFlags.Clear();
        _fireBands.Clear();
        _toonSteps.Clear();
        _swappedShaders.Clear();
        _water.Clear();
        _seenMaterials.Clear();
        _appliedShadeScale = -1f;
        _portraitRendering = false;
    }

    void ScanMaterials()
    {
        foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (material == null || !_seenMaterials.Add(material)) continue;
            var shader = material.shader;
            if (shader == null || material.name.StartsWith("Dawn")) continue;
            if (material.name.StartsWith("Fire ")) { TrackFire(material); continue; }
            switch (shader.name)
            {
                case "Toon":
                    if (IsScreenMaterial(material.name)) AddScreen(material);
                    if (material.HasProperty(BaseStep) && material.HasProperty(ShadeStep))
                        _toonSteps.Add(new ToonShadeStep { Material = material, Base = material.GetFloat(BaseStep), Shade = material.GetFloat(ShadeStep) });
                    foreach (int id in LightColorFlags)
                    {
                        if (!material.HasProperty(id)) continue;
                        float value = material.GetFloat(id);
                        if (value < 0.999f) _lightColorFlags.Add(new LightColorFlag { Material = material, Property = id, Original = value });
                    }
                    break;
                case "Unlit/Transparent":
                    if (SwapToUrpUnlit(material)) TrackTint(material, BaseColor);
                    break;
                case "Universal Render Pipeline/Unlit":
                case "Universal Render Pipeline/Particles/Unlit":
                case "Shader Graphs/TransparentShader":
                    if (!material.name.Contains("Light")) TrackTint(material, BaseColor);
                    break;
                case "Shader Graphs/TransparentShader Test Ilgin":
                    TrackTint(material, ColorProperty);
                    break;
                case "Shader Graphs/OutlineShader":
                case "Shader Graphs/OutlineShaderTransparent":
                    TrackTint(material, OutlineColor);
                    break;
                case "Stylized Water 3/Standard":
                    if (material.IsKeywordEnabled("_UNLIT")) AddWater(material);
                    break;
            }
        }
        _appliedTint = Color.clear;
        _appliedShadeScale = -1f;
    }

    void TrackFire(Material material)
    {
        if (Array.TrueForAll(FireBandColors, material.HasProperty))
        {
            _fireBands.Add(new FireBands { Material = material, Original = Array.ConvertAll(FireBandColors, material.GetColor) });
            return;
        }
        foreach (int id in LightColorFlags)
            if (material.HasProperty(id)) _fireLightFlags.Add(new LightColorFlag { Material = material, Property = id, Original = material.GetFloat(id) });
    }

    void WriteFires(Color tint, float night)
    {
        foreach (var f in _fireBands)
        {
            if (f.Material == null) continue;
            var lit = f.Original[1];
            var glowing = new Color(lit.r / Mathf.Max(0.05f, tint.r), lit.g / Mathf.Max(0.05f, tint.g), lit.b / Mathf.Max(0.05f, tint.b), lit.a);
            for (int i = 0; i < FireBandColors.Length; i++) f.Material.SetColor(FireBandColors[i], Color.Lerp(f.Original[i], glowing, night));
        }
        foreach (var f in _fireLightFlags)
            if (f.Material != null) f.Material.SetFloat(f.Property, Mathf.Lerp(f.Original, 0f, night));
    }

    void TrackTint(Material material, int property)
    {
        if (!material.HasProperty(property)) return;
        _tintedColors.Add(new TintedColor { Material = material, Property = property, Original = material.GetColor(property) });
    }

    bool SwapToUrpUnlit(Material material)
    {
        if (_unlitShader == null) return false;
        bool hasTexture = material.HasProperty(MainTex);
        var texture = hasTexture ? material.GetTexture(MainTex) : null;
        var scale = hasTexture ? material.GetTextureScale(MainTex) : Vector2.one;
        var offset = hasTexture ? material.GetTextureOffset(MainTex) : Vector2.zero;
        int queue = material.renderQueue;
        _swappedShaders.Add(new SwappedShader { Material = material, Shader = material.shader, Queue = queue });
        material.shader = _unlitShader;
        material.SetTexture(BaseMap, texture);
        material.SetTextureScale(BaseMap, scale);
        material.SetTextureOffset(BaseMap, offset);
        material.SetColor(BaseColor, Color.white);
        MakeTransparent(material, false, 2f);
        material.renderQueue = queue;
        return true;
    }

    static void MakeTransparent(Material material, bool additive, float cull)
    {
        material.SetOverrideTag("RenderType", "Transparent");
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", additive ? 2f : 0f);
        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.SetFloat("_Cull", cull);
    }

    void UpdateWorldTint(Color light)
    {
        _worldTint = new Color(
            Mathf.Clamp01(light.r / Mathf.Max(0.01f, _originalSunColor.r)),
            Mathf.Clamp01(light.g / Mathf.Max(0.01f, _originalSunColor.g)),
            Mathf.Clamp01(light.b / Mathf.Max(0.01f, _originalSunColor.b)), 1f);
    }

    void TickTint()
    {
        if (Time.unscaledTime >= _nextMaterialScan)
        {
            _nextMaterialScan = Time.unscaledTime + 10f;
            ScanMaterials();
        }
        float shadeScale = ShadeScale();
        if (Mathf.Abs(shadeScale - _appliedShadeScale) > 0.003f)
        {
            _appliedShadeScale = shadeScale;
            WriteShadeScale(shadeScale);
        }
        var d = _worldTint - _appliedTint;
        if (Mathf.Max(Mathf.Abs(d.r), Mathf.Abs(d.g), Mathf.Abs(d.b)) < 0.004f) return;
        _appliedTint = _worldTint;
        WriteTint(_worldTint);
    }

    void WriteTint(Color tint)
    {
        float night = Mathf.Clamp01((1f - (tint.r + tint.g + tint.b) / 3f) * 3f);
        foreach (var t in _tintedColors)
        {
            if (t.Material == null) continue;
            var c = t.Original * tint;
            c.a = t.Original.a;
            t.Material.SetColor(t.Property, c);
        }
        foreach (var f in _lightColorFlags)
            if (f.Material != null) f.Material.SetFloat(f.Property, Mathf.Lerp(f.Original, 1f, night));
        WriteFires(tint, night);
    }

    float ShadeScale() => 0.5f + 0.5f * Mathf.Clamp01(_lightHeight);

    void WriteShadeScale(float scale)
    {
        foreach (var s in _toonSteps)
        {
            if (s.Material == null) continue;
            s.Material.SetFloat(BaseStep, s.Base * scale);
            s.Material.SetFloat(ShadeStep, s.Shade * scale);
        }
    }

    bool IsPortrait(Camera camera) =>
        camera != null && camera.cameraType == CameraType.Game && camera != _camera
        && (camera.name == "CustomizationCamera" || (camera.cullingMask & 1) == 0);

    void OnBeginCamera(ScriptableRenderContext context, Camera camera)
    {
        if (!_active || _sunLight == null || !IsPortrait(camera)) return;
        if (_loggedPortraitCameras.Add(camera.name)) Logger.LogInfo($"Daylight for portrait camera '{camera.name}'");
        _portraitRendering = true;
        _sunLight.transform.rotation = _originalSunRotation;
        _sunLight.color = _originalSunColor;
        _sunLight.shadowStrength = _originalShadowStrength;
        RenderSettings.ambientProbe = _originalAmbient;
        WriteDaySky();
        WriteTint(Color.white);
        WriteShadeScale(1f);
        RestoreWater();
    }

    void OnEndCamera(ScriptableRenderContext context, Camera camera)
    {
        if (!_portraitRendering) return;
        _portraitRendering = false;
        if (!_active) return;
        ApplySun();
        ApplySky();
        _appliedTint = _worldTint;
        WriteTint(_worldTint);
        _appliedShadeScale = ShadeScale();
        WriteShadeScale(_appliedShadeScale);
        WriteWater();
    }
}
