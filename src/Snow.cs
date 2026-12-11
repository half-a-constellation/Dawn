// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.Collections.Generic;
using UnityEngine;

public partial class DawnPlugin
{
    class SnowedColor
    {
        public Material Material;
        public int Property;
        public Color Original, Snowed;
    }

    static readonly int FirstShade = Shader.PropertyToID("_1st_ShadeColor");
    static readonly int[] WaveBands = Array.ConvertAll(new[] { "_Color_1", "_Color_2", "_Color_3", "_Color_4" }, Shader.PropertyToID);
    static readonly string[] ColorWhiteGround = { "M_GroundGrass 30", "M_GroundGrass 10", "M_Grass_01" };
    static readonly string[] ColorWhitePlants = { "M_Tree_02", "Green 10", "WaveTree", "WavePalm" };
    static readonly string[] ColorGrayObjects = { "M_PathNature 1", "M_PathNature Long", "M_PathNature Mid", "M_PathNature Short", "M_GroundStone" };
    static readonly Color SlushColor = new Color(0.64f, 0.65f, 0.68f);
    static readonly Color SlushShade = new Color(0.56f, 0.57f, 0.61f);
    const string SnowMaterial = "M_Rock_01 l", SnowfallSource = "fx_snow (1)";
    const int SnowfallMaxParticles = 8000;
    const float SnowfallRadius = 25f, SnowfallDepth = 24f, SnowfallSourceDepth = 6f, SnowfallFadeIn = 0.15f;
    const float SnowCheckSeconds = 0.5f, SnowRayLength = 60f;

    readonly List<SnowedColor> _snowedGround = new List<SnowedColor>();
    readonly List<SnowedColor> _snowedPlants = new List<SnowedColor>();
    readonly List<BushInstancing> _snowedBushes = new List<BushInstancing>();
    Vector4[] _bushWhite;
    ParticleSystem _snowfall, _snowfallSource;
    bool _snowfallOn, _groundSnowOn, _plantSnowOn, _snowRoofed, _bushesPending;
    float _snowGround, _nextSnowCheck;

    static bool StartsWithAny(string name, string[] prefixes)
    {
        foreach (var prefix in prefixes) if (name.StartsWith(prefix)) return true;
        return false;
    }

    void SetupSnow()
    {
        var materials = Resources.FindObjectsOfTypeAll<Material>();
        var snow = Array.Find(materials, material => material.name == SnowMaterial);
        if (snow != null && snow.HasProperty(BaseColor) && snow.HasProperty(FirstShade))
        {
            Color white = snow.GetColor(BaseColor), whiteShade = snow.GetColor(FirstShade);
            foreach (var material in materials)
            {
                if (StartsWithAny(material.name, ColorWhiteGround)) SnowOver(_snowedGround, material, white, whiteShade);
                else if (StartsWithAny(material.name, ColorWhitePlants)) SnowOver(_snowedPlants, material, white, whiteShade);
                else if (StartsWithAny(material.name, ColorGrayObjects)) SnowOver(_snowedGround, material, SlushColor, SlushShade);
            }
            SnowOverInstanced(white, whiteShade);
        }

        _snowfallSource = Array.Find(FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None), particles => particles.name == SnowfallSource);
        if (_snowfallSource != null) BuildSnowfall();

        ApplySnowfall(_snowfallEnabled.Value);
        ApplyGroundSnow(_groundSnowEnabled.Value);
        ApplyPlantSnow(_plantSnowEnabled.Value);
        Logger.LogInfo($"Snow: ground={_snowedGround.Count} plants={_snowedPlants.Count} bushes={_snowedBushes.Count} snowfall={_snowfall != null}");
    }

    void SnowOverInstanced(Color white, Color whiteShade)
    {
        foreach (var trees in FindObjectsByType<TreeBasesInstancing>(FindObjectsSortMode.None)) SnowOver(_snowedPlants, trees.ToonInstanceMat, white, whiteShade);
        foreach (var palms in FindObjectsByType<PalmCrownInstancing>(FindObjectsSortMode.None)) SnowOver(_snowedPlants, palms.ToonInstanceMat, white, whiteShade);
        foreach (var grass in FindObjectsByType<GrassbaseInstancing>(FindObjectsSortMode.None)) SnowOver(_snowedGround, grass.ToonInstanceMat, white, whiteShade);
        foreach (var pots in FindObjectsByType<CircleBushPotInstancing>(FindObjectsSortMode.None)) SnowOver(_snowedPlants, pots.BushMat, white, whiteShade);
        _bushWhite = new Vector4[ConstData.BatchLimit];
        Array.Fill(_bushWhite, white);
        foreach (var bush in FindObjectsByType<BushInstancing>(FindObjectsSortMode.None))
        {
            SnowOver(_snowedPlants, bush.ToonInstanceMat, white, whiteShade);
            if (bush.BushBatches != null) _snowedBushes.Add(bush);
        }
    }

    static void SnowOver(List<SnowedColor> colors, Material material, Color color, Color shade)
    {
        if (material == null) return;
        AddSnowed(colors, material, BaseColor, color);
        AddSnowed(colors, material, ColorProperty, color);
        AddSnowed(colors, material, FirstShade, shade);
        foreach (int band in WaveBands) AddSnowed(colors, material, band, color);
    }

    static void AddSnowed(List<SnowedColor> colors, Material material, int property, Color snowed)
    {
        if (!material.HasProperty(property)) return;
        var original = material.GetColor(property);
        snowed.a = original.a;
        colors.Add(new SnowedColor { Material = material, Property = property, Original = original, Snowed = snowed });
    }

    void BuildSnowfall()
    {
        _snowfallSource.gameObject.SetActive(false);
        _snowfall = Instantiate(_snowfallSource);
        _snowfall.name = "Dawn Snowfall";
        Destroy(_snowfall.GetComponent<LODGroup>());

        float sourceRadius = Mathf.Max(0.1f, _snowfallSource.shape.radius);
        var main = _snowfall.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = SnowfallMaxParticles;
        var emission = _snowfall.emission;
        emission.rateOverTimeMultiplier *= 4f * SnowfallRadius * SnowfallRadius / (Mathf.PI * sourceRadius * sourceRadius) * SnowfallDepth / SnowfallSourceDepth;
        var shape = _snowfall.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.rotation = Vector3.zero;
        shape.scale = new Vector3(SnowfallRadius * 2f, SnowfallDepth, SnowfallRadius * 2f);
        var color = _snowfall.colorOverLifetime;
        if (color.enabled && color.color.mode == ParticleSystemGradientMode.Gradient) color.color = FadeIn(color.color.gradient);
    }

    static Gradient FadeIn(Gradient gradient)
    {
        var alpha = new List<GradientAlphaKey> { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(gradient.Evaluate(SnowfallFadeIn).a, SnowfallFadeIn) };
        foreach (var key in gradient.alphaKeys) if (key.time > SnowfallFadeIn) alpha.Add(key);
        var faded = new Gradient { mode = gradient.mode };
        faded.SetKeys(gradient.colorKeys, alpha.ToArray());
        return faded;
    }

    void TeardownSnow()
    {
        ApplySnowfall(false);
        ApplyGroundSnow(false);
        ApplyPlantSnow(false);
        if (_snowfall != null) Destroy(_snowfall.gameObject);
        _snowfall = _snowfallSource = null;
        _snowedGround.Clear();
        _snowedPlants.Clear();
        _snowedBushes.Clear();
    }

    static void Recolor(List<SnowedColor> colors, bool on)
    {
        foreach (var snowed in colors)
            if (snowed.Material != null) snowed.Material.SetColor(snowed.Property, on ? snowed.Snowed : snowed.Original);
    }

    void ApplyGroundSnow(bool on)
    {
        _groundSnowOn = on;
        Recolor(_snowedGround, on);
    }

    void ApplyPlantSnow(bool on)
    {
        _plantSnowOn = on;
        Recolor(_snowedPlants, on);
        WriteBushes(on);
    }

    void ApplySnowfall(bool on)
    {
        _snowfallOn = on;
        if (_snowfallSource != null) _snowfallSource.gameObject.SetActive(!on || _snowfall == null);
        if (_snowfall == null) return;
        _nextSnowCheck = 0f;
        _snowRoofed = false;
        if (on) PlaceSnowfall();
        _snowfall.gameObject.SetActive(on);
    }

    void WriteBushes(bool on)
    {
        _bushesPending = false;
        foreach (var bush in _snowedBushes)
        {
            if (bush == null) continue;
            if (bush.MatProp == null) { _bushesPending = on; continue; }
            bush.MatProp.SetVectorArray(WaveBands[0], on ? _bushWhite : bush.BushBatches.Color1);
            bush.MatProp.SetVectorArray(WaveBands[1], on ? _bushWhite : bush.BushBatches.Color2);
        }
    }

    void TickSnow()
    {
        if (_snowfallEnabled.Value != _snowfallOn) ApplySnowfall(_snowfallEnabled.Value);
        if (_groundSnowEnabled.Value != _groundSnowOn) ApplyGroundSnow(_groundSnowEnabled.Value);
        if (_plantSnowEnabled.Value != _plantSnowOn) ApplyPlantSnow(_plantSnowEnabled.Value);
        if (_bushesPending) WriteBushes(true);
        if (_snowfallOn) PlaceSnowfall();
    }

    void PlaceSnowfall()
    {
        var camera = MainCamera();
        if (_snowfall == null || camera == null) return;
        var eye = camera.transform.position;
        float now = Time.unscaledTime;
        if (now >= _nextSnowCheck)
        {
            _nextSnowCheck = now + SnowCheckSeconds;
            _snowGround = Physics.Raycast(eye, Vector3.down, out var floor, SnowRayLength, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                ? floor.point.y : eye.y - SnowfallSourceDepth;
            bool roofed = Physics.Raycast(new Vector3(eye.x, _snowGround + 0.5f, eye.z), Vector3.up, SnowRayLength, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (roofed != _snowRoofed)
            {
                _snowRoofed = roofed;
                var emission = _snowfall.emission;
                emission.enabled = !roofed;
                if (roofed) _snowfall.Clear();
            }
        }
        _snowfall.transform.position = new Vector3(eye.x, _snowGround + SnowfallDepth * 0.5f, eye.z);
    }
}
