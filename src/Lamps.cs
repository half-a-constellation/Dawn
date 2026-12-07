// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public partial class DawnPlugin
{
    enum LampKind { Lamp, StringBulb, Lighthouse }

    struct LampModel
    {
        public string Name, Object, Glass;
        public LampKind Kind;
        public float LightRange, HaloSize;
    }

    static readonly LampModel[] LampModels =
    {
        new LampModel { Name = "Table Lamp", Object = "MD_TableLight", Glass = "White 5", Kind = LampKind.Lamp, LightRange = 0.9f, HaloSize = 0.3f },
        new LampModel { Name = "Side Lamp", Object = "MD_Side_Lamp", Glass = "M_Glass Opaque Halloween Y", Kind = LampKind.Lamp, LightRange = 4f, HaloSize = 0.45f },
        new LampModel { Name = "Tool Shop Lamp", Object = "MD_ToolShop_Building_Lamp", Glass = "M_Glass Opaque Small", Kind = LampKind.Lamp, LightRange = 4f, HaloSize = 0.4f },
        new LampModel { Name = "Tool Shop Bulb", Object = "MD_ToolShop_Building_Deck Light", Glass = "White Light 5", Kind = LampKind.StringBulb, HaloSize = StringBulbHalo },
        new LampModel { Name = "Lighthouse Glass", Object = "LightHouse Base", Glass = "Light Glass", Kind = LampKind.Lighthouse },
    };

    static readonly FieldInfo AdditionalLightsModeField =
        typeof(UniversalRenderPipelineAsset).GetField("m_AdditionalLightsRenderingMode", BindingFlags.NonPublic | BindingFlags.Instance);
    static readonly Color LampColor = Color.Lerp(new Color(1f, 0.97f, 0.92f), new Color(1f, 0.6f, 0.28f), 0.4f);
    static readonly Color BulbHotColor = Color.Lerp(LampColor, Color.white, 0.55f);
    static readonly Color StringLightColor = new Color(1f, 0.85f, 0.6f);
    static readonly Vector3 StringBulbOffset = new Vector3(0f, -0.065f, 0f);
    const float LampsOnHour = 19f + 10f / 60f;
    const float StreetLampStrength = 8f, StreetLampRange = 12f, StreetLampHeight = 2.6f, StreetLampSpotAngle = 179f;
    const float SmallLampStrength = 0.3f;
    const float StringLightStrength = 0.2f, StringLightRange = 6f, StringClusterRadius = 4f;

    ConfigEntry<bool> _lampGlow, _lampLights, _stringLightsEnabled;
    ConfigEntry<float> _lightDistance;

    readonly List<Light> _streetLamps = new List<Light>(), _smallLamps = new List<Light>(), _stringLights = new List<Light>();
    readonly List<Vector3> _stringBulbs = new List<Vector3>();
    readonly List<float> _stringLightWeights = new List<float>();
    readonly Dictionary<UniversalRenderPipelineAsset, LightRenderingMode> _originalLightModes = new Dictionary<UniversalRenderPipelineAsset, LightRenderingMode>();
    readonly Plane[] _frustum = new Plane[6];
    GameObject _lampRoot;
    UniversalRenderPipelineAsset _pipeline, _perPixelPipeline;
    bool _forwardPlus, _lampLightsOn, _stringLightsOn;
    float _appliedLampStrength = -1f, _appliedStringStrength = -1f, _lampLevel, _nextPipelineCheck;

    void BindLights()
    {
        _lampGlow            = Config.Bind("Lights", "LampGlow", true, "Lamp bulbs glow at night.");
        _lampLights          = Config.Bind("Lights", "LampLights", true, "Street, table and side lamps light their surroundings at night (High preset only).");
        _stringLightsEnabled = Config.Bind("Lights", "StringLights", true, "String lights light their surroundings at night (High preset only).");
        _lightDistance       = Config.Bind("Lights", "LightDistance", 0f, "Lamps farther than this many meters only glow (10 to 150). 0 = unlimited.");
    }

    void SetupLamps()
    {
        var street = FindAnyObjectByType<StreetLampInstancing>();
        var strings = FindAnyObjectByType<DeckLightInstancing>();
        AddInstancedBulb(street != null ? street.ToonInstanceMat2 : null);
        AddInstancedBulb(strings != null ? strings.ToonInstanceMat2 : null);

        _lampRoot = new GameObject("Dawn Lamps");
        if (street != null && street.StreetLampBatches != null)
            for (int i = 0; i < street.StreetLampBatches.Count; i++)
            {
                var ground = street.StreetLampBatches.Matrices[i].MultiplyPoint3x4(Vector3.zero);
                var lamp = NewLight("Street Lamp", ground + Vector3.up * StreetLampHeight, StreetLampRange, LampColor);
                lamp.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                lamp.type = LightType.Spot;
                lamp.spotAngle = StreetLampSpotAngle;
                lamp.innerSpotAngle = StreetLampSpotAngle * 0.5f;
                _streetLamps.Add(lamp);
            }
        if (strings != null && strings.DeckLightBatches != null)
            for (int i = 0; i < strings.DeckLightBatches.Count; i++)
                _stringBulbs.Add(strings.DeckLightBatches.Matrices[i].MultiplyPoint3x4(StringBulbOffset));

        FindLampModels();
        if (street != null && street.StreetLampBatches != null)
            for (int i = 0; i < street.StreetLampBatches.Count; i++)
                AddHalo(street.StreetLampBatches.Matrices[i].MultiplyPoint3x4(new Vector3(0f, 1.94f, 0f)), 0.9f);
        if (strings != null && strings.DeckLightBatches != null)
            for (int i = 0; i < strings.DeckLightBatches.Count; i++)
                AddHalo(strings.DeckLightBatches.Matrices[i].MultiplyPoint3x4(StringBulbOffset), StringBulbHalo, true);
        BuildHalos();
        BuildStringLights();

        _appliedGlow = _appliedLampStrength = -1f;
        _nextPipelineCheck = 0f;
        Logger.LogInfo($"Lamps: street={_streetLamps.Count} small={_smallLamps.Count} stringBulbs={_stringBulbs.Count} stringLights={_stringLights.Count} glowSlots={_swappedSlots.Count} halos={_halos.Count}");
    }

    void FindLampModels()
    {
        foreach (var renderer in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (!renderer.enabled) continue;
            string name = renderer.gameObject.name;
            foreach (var model in LampModels)
            {
                if (!name.StartsWith(model.Object)) continue;
                if (!SwapInGlowMaterials(renderer, model)) break;
                var center = renderer.bounds.center;
                if (model.Kind == LampKind.StringBulb)
                {
                    center = renderer.transform.TransformPoint(StringBulbOffset);
                    _stringBulbs.Add(center);
                }
                if (model.HaloSize > 0f) AddHalo(center, model.HaloSize, model.Kind == LampKind.StringBulb);
                if (model.Kind == LampKind.Lamp) _smallLamps.Add(NewLight(model.Name, center, model.LightRange, LampColor));
                break;
            }
        }
    }

    void BuildStringLights()
    {
        var centers = new List<Vector3>();
        var counts = new List<int>();
        foreach (var bulb in _stringBulbs)
        {
            int found = centers.FindIndex(c => (c - bulb).sqrMagnitude < StringClusterRadius * StringClusterRadius);
            if (found < 0) { centers.Add(bulb); counts.Add(1); continue; }
            counts[found]++;
            centers[found] += (bulb - centers[found]) / counts[found];
        }
        for (int c = 0; c < centers.Count; c++)
        {
            _stringLights.Add(NewLight("String Lights", centers[c], StringLightRange, StringLightColor));
            _stringLightWeights.Add(Mathf.Pow(counts[c], 0.7f));
        }
    }

    Light NewLight(string name, Vector3 position, float range, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(_lampRoot.transform, false);
        go.transform.position = position;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.range = range;
        light.color = color;
        light.intensity = 0f;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.ForcePixel;
        light.enabled = false;
        return light;
    }

    void TeardownLamps()
    {
        RestoreLightModes();
        TeardownGlow();
        if (_lampRoot != null) Destroy(_lampRoot);
        _lampRoot = null;
        _streetLamps.Clear();
        _smallLamps.Clear();
        _stringLights.Clear();
        _stringBulbs.Clear();
        _stringLightWeights.Clear();
        _lampLightsOn = _stringLightsOn = false;
        _perPixelPipeline = null;
    }

    static bool IsForwardPlus(UniversalRenderPipelineAsset pipeline)
    {
        if (pipeline == null || pipeline.rendererDataList.Length == 0) return false;
        return pipeline.rendererDataList[0] is UniversalRendererData data && data.renderingMode == RenderingMode.ForwardPlus;
    }

    void TickLamps()
    {
        _lampLevel = Ramp(4f, -2f, _sunElevation) * (_hour < 12f ? 1f : Ramp(LampsOnHour, LampsOnHour + 1f / 12f, _hour));
        TickGlow(_lampGlow.Value ? _lampLevel : 0f);

        float now = Time.unscaledTime;
        if (now >= _nextPipelineCheck)
        {
            _nextPipelineCheck = now + 0.5f;
            _pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            _forwardPlus = IsForwardPlus(_pipeline);
        }

        float lampStrength = _lampLights.Value ? _lampLevel : 0f;
        float stringStrength = _stringLightsEnabled.Value ? _lampLevel : 0f;
        bool lampsOn = lampStrength > 0.001f && _forwardPlus;
        bool stringsOn = stringStrength > 0.001f && _forwardPlus;

        bool perPixel = _forwardPlus && (lampsOn || stringsOn || ScreenGlow() > 0.01f);
        if (lampsOn != _lampLightsOn || stringsOn != _stringLightsOn || perPixel != (_perPixelPipeline != null) || (perPixel && _pipeline != _perPixelPipeline))
        {
            RestoreLightModes();
            if (perPixel) ForcePerPixelLights(_pipeline);
            _perPixelPipeline = perPixel ? _pipeline : null;
            foreach (var light in _streetLamps) light.enabled = lampsOn;
            foreach (var light in _smallLamps) light.enabled = lampsOn;
            foreach (var light in _stringLights) light.enabled = stringsOn;
            _lampLightsOn = lampsOn;
            _stringLightsOn = stringsOn;
            _appliedLampStrength = _appliedStringStrength = -1f;
        }

        if (!lampsOn && !stringsOn) return;
        CullLights(lampsOn, stringsOn);
        if (Mathf.Abs(lampStrength - _appliedLampStrength) <= 0.003f && Mathf.Abs(stringStrength - _appliedStringStrength) <= 0.003f) return;
        _appliedLampStrength = lampStrength;
        _appliedStringStrength = stringStrength;
        foreach (var light in _streetLamps) light.intensity = StreetLampStrength * lampStrength;
        foreach (var light in _smallLamps) light.intensity = SmallLampStrength * lampStrength;
        for (int i = 0; i < _stringLights.Count; i++) _stringLights[i].intensity = StringLightStrength * _stringLightWeights[i] * stringStrength;
    }

    void ForcePerPixelLights(UniversalRenderPipelineAsset pipeline)
    {
        _originalLightModes[pipeline] = pipeline.additionalLightsRenderingMode;
        AdditionalLightsModeField?.SetValue(pipeline, LightRenderingMode.PerPixel);
    }

    void RestoreLightModes()
    {
        foreach (var entry in _originalLightModes)
            if (entry.Key != null) AdditionalLightsModeField?.SetValue(entry.Key, entry.Value);
        _originalLightModes.Clear();
    }

    void CullLights(bool lampsOn, bool stringsOn)
    {
        var camera = MainCamera();
        if (camera == null) return;
        GeometryUtility.CalculateFrustumPlanes(camera, _frustum);
        var eye = camera.transform.position;
        float distance = _lightDistance.Value > 0f ? _lightDistance.Value : float.PositiveInfinity;
        float lampReach = distance * distance, stringReach = lampReach * 0.64f;
        foreach (var light in _streetLamps) ShowIfSeen(light, lampsOn, eye, lampReach);
        foreach (var light in _smallLamps) ShowIfSeen(light, lampsOn, eye, lampReach);
        foreach (var light in _stringLights) ShowIfSeen(light, stringsOn, eye, stringReach);
    }

    void ShowIfSeen(Light light, bool on, Vector3 eye, float maxSqrDistance)
    {
        var position = light.transform.position;
        bool seen = on && (position - eye).sqrMagnitude < maxSqrDistance
            && GeometryUtility.TestPlanesAABB(_frustum, new Bounds(position, Vector3.one * (light.range * 2f)));
        if (light.enabled != seen) light.enabled = seen;
    }
}
