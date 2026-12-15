// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public partial class DawnPlugin
{
    enum LampKind { Lamp, StringBulb, Lighthouse, CafeteriaRing, Campfire, Mushroom, Crystal }

    struct LampModel
    {
        public string Name, Object, Glass;
        public LampKind Kind;
        public float LightRange, HaloSize;
    }

    static readonly LampModel[] LampModels =
    {
        new LampModel { Name = "Table Lamp", Object = "MD_TableLight", Glass = "White 5", Kind = LampKind.Lamp, LightRange = 0.8f },
        new LampModel { Name = "Side Lamp", Object = "MD_Side_Lamp", Glass = "M_Glass Opaque Halloween Y", Kind = LampKind.Lamp, LightRange = 4f, HaloSize = 0.45f },
        new LampModel { Name = "Tool Shop Lamp", Object = "MD_ToolShop_Building_Lamp", Glass = "M_Glass Opaque Small", Kind = LampKind.Lamp, LightRange = 4f, HaloSize = 0.4f },
        new LampModel { Name = "Tool Shop Bulb", Object = "MD_ToolShop_Building_Deck Light", Glass = "White Light 5", Kind = LampKind.StringBulb, HaloSize = StringBulbHalo },
        new LampModel { Name = "Cafeteria Rings", Object = "MD_SchoolRoof Light", Glass = "M_SchoolBlue", Kind = LampKind.CafeteriaRing, LightRange = 14f },
        new LampModel { Name = "Lighthouse Glass", Object = "LightHouse Base", Glass = "Light Glass", Kind = LampKind.Lighthouse, LightRange = 30f, HaloSize = 2.5f },
        new LampModel { Name = "Campfire", Object = "MD_Tent Fire 1", Kind = LampKind.Campfire, LightRange = 9f },
        new LampModel { Name = "Cave Mushroom Cap", Object = "MushroomTop", Glass = "Cave MushroomTop", Kind = LampKind.Mushroom, LightRange = 4f },
        new LampModel { Name = "Cave Mushroom", Object = "Mushroom", Glass = "Cave Mushroom", Kind = LampKind.Mushroom, LightRange = 4f },
        new LampModel { Name = "Cave Crystal", Object = "FX_Crystal_01", Glass = "CaveCrystal", Kind = LampKind.Crystal, LightRange = 3f },
    };

    static readonly FieldInfo AdditionalLightsModeField =
        typeof(UniversalRenderPipelineAsset).GetField("m_AdditionalLightsRenderingMode", BindingFlags.NonPublic | BindingFlags.Instance);
    static readonly Color LampColor = Color.Lerp(new Color(1f, 0.97f, 0.92f), new Color(1f, 0.6f, 0.28f), 0.4f);
    static readonly Color BulbHotColor = Color.Lerp(LampColor, Color.white, 0.55f);
    static readonly Color CafeteriaLightColor = Color.Lerp(LampColor, Color.white, 0.75f);
    static readonly Color StringLightColor = new Color(1f, 0.85f, 0.6f);
    static readonly Color CampfireColor = new Color(1f, 0.55f, 0.22f);
    static readonly Color MushroomGlowColor = new Color(1f, 0.25f, 0.7f), MushroomLightColor = new Color(1f, 0.4f, 0.8f);
    static readonly Color CrystalGlowColor = new Color(0.45f, 0.2f, 0.42f), CrystalLightColor = new Color(0.95f, 0.55f, 1f);
    static readonly Vector3 StringBulbOffset = new Vector3(0f, -0.065f, 0f);
    const float LampsOnHour = 18.5f;
    const string PlanetObject = "MD_PlayTower_Planet";
    const float StreetLampStrength = 8f, StreetLampRange = 12f, StreetLampHeight = 2.6f, StreetLampSpotAngle = 179f;
    const float SmallLampStrength = 0.3f;
    const float LighthouseStrength = 25f, LighthouseMaxLightHeight = 1.8f;
    const float CafeteriaLightStrength = 6f, CafeteriaLightCutoffAngle = 179f, CafeteriaLightFullAngle = 160f, CafeteriaLightSpread = 0.9f;
    const int CafeteriaLightCount = 6;
    const float StringLightStrength = 0.3f, StringLightRange = 6f, StringClusterRadius = 4f, DuplicateBulbDistance = 0.1f;
    const int BulbsPerStringLight = 5;
    const float CampfireStrength = 3f, CampfireHeight = 0.4f;
    const float MushroomLightStrength = 1f, CrystalLightStrength = 0.5f, CaveClusterRadius = 1.5f;

    ConfigEntry<bool> _lampGlow, _lampLights, _stringLightsEnabled;
    ConfigEntry<float> _lightDistance;

    readonly List<Light> _streetLamps = new List<Light>(), _smallLamps = new List<Light>(), _stringLights = new List<Light>(), _cafeteriaLights = new List<Light>();
    readonly List<Light> _campfires = new List<Light>(), _mushroomLights = new List<Light>(), _crystalLights = new List<Light>();
    readonly List<Vector3> _stringBulbs = new List<Vector3>();
    readonly List<float> _stringLightWeights = new List<float>();
    readonly Dictionary<UniversalRenderPipelineAsset, LightRenderingMode> _originalLightModes = new Dictionary<UniversalRenderPipelineAsset, LightRenderingMode>();
    readonly Dictionary<UniversalRendererData, RenderingMode> _originalRenderingModes = new Dictionary<UniversalRendererData, RenderingMode>();
    readonly Plane[] _frustum = new Plane[6];
    GameObject _lampRoot;
    Light _lighthouse;
    UniversalRenderPipelineAsset _pipeline, _perPixelPipeline;
    bool _lampLightsOn, _stringLightsOn;
    float _appliedLampStrength = -1f, _appliedStringStrength = -1f, _lampLevel, _nextPipelineCheck;

    void BindLights()
    {
        _lampGlow            = Config.Bind("Lights", "LampGlow", true, "Lamp bulbs glow at night.");
        _lampLights          = Config.Bind("Lights", "LampLights", true, "Street, table and side lamps light their surroundings at night.");
        _stringLightsEnabled = Config.Bind("Lights", "StringLights", true, "String lights light their surroundings at night.");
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
        if (_lighthouse != null) BuildLighthouseBeam(_lighthouse.transform.position);
        BuildStringLights();

        _appliedGlow = _appliedLampStrength = -1f;
        _nextPipelineCheck = 0f;
        Logger.LogInfo($"Lamps: street={_streetLamps.Count} small={_smallLamps.Count} cafeteria={_cafeteriaLights.Count} campfires={_campfires.Count} mushrooms={_mushroomLights.Count} crystals={_crystalLights.Count} stringBulbs={_stringBulbs.Count} stringLights={_stringLights.Count} glowSlots={_swappedSlots.Count} halos={_halos.Count}");
    }

    void FindLampModels()
    {
        foreach (var renderer in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (!renderer.enabled) continue;
            string name = renderer.gameObject.name;
            if (name.StartsWith(PlanetObject)) { SwapInPlanetGlow(renderer); continue; }
            foreach (var model in LampModels)
            {
                if (!name.StartsWith(model.Object)) continue;
                if (model.Glass != null && !SwapInGlowMaterials(renderer, model)) break;
                var center = renderer.bounds.center;
                if (model.Kind == LampKind.Lighthouse) center.y = renderer.bounds.max.y - LighthouseMaxLightHeight;
                if (model.Kind == LampKind.StringBulb)
                {
                    center = renderer.transform.TransformPoint(StringBulbOffset);
                    _stringBulbs.Add(center);
                }
                if (model.HaloSize > 0f) AddHalo(center, model.HaloSize, model.Kind == LampKind.StringBulb || model.Kind == LampKind.Lighthouse, model.Kind == LampKind.Lighthouse);
                if (model.Kind == LampKind.Lamp) _smallLamps.Add(NewLight(model.Name, center, model.LightRange, LampColor));
                if (model.Kind == LampKind.Lighthouse) _lighthouse = NewLight(model.Name, center, model.LightRange, LighthouseColor);
                if (model.Kind == LampKind.CafeteriaRing) AddCafeteriaLights(model, renderer.bounds);
                if (model.Kind == LampKind.Campfire) _campfires.Add(NewLight(model.Name, center + Vector3.up * CampfireHeight, model.LightRange, CampfireColor));
                if (model.Kind == LampKind.Mushroom && !AlreadyInCluster(_mushroomLights, center)) _mushroomLights.Add(NewLight(model.Name, center, model.LightRange, MushroomLightColor));
                if (model.Kind == LampKind.Crystal && !AlreadyInCluster(_crystalLights, center)) _crystalLights.Add(NewLight(model.Name, center, model.LightRange, CrystalLightColor));
                break;
            }
        }
    }

    static bool AlreadyInCluster(List<Light> lights, Vector3 position) =>
        lights.Exists(l => (l.transform.position - position).sqrMagnitude < CaveClusterRadius * CaveClusterRadius);

    static bool AlreadyCounted(List<Vector3> bulbs, Vector3 bulb) =>
        bulbs.Exists(b => (b - bulb).sqrMagnitude < DuplicateBulbDistance * DuplicateBulbDistance);

    void AddCafeteriaLights(LampModel model, Bounds ring)
    {
        float radius = Mathf.Min(ring.extents.x, ring.extents.z) * CafeteriaLightSpread;
        for (int i = 0; i < CafeteriaLightCount; i++)
        {
            float angle = i * Mathf.PI * 2f / CafeteriaLightCount;
            var position = new Vector3(ring.center.x + Mathf.Cos(angle) * radius, ring.min.y, ring.center.z + Mathf.Sin(angle) * radius);
            var light = NewLight(model.Name, position, model.LightRange, CafeteriaLightColor);
            light.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            light.type = LightType.Spot;
            light.spotAngle = CafeteriaLightCutoffAngle;
            light.innerSpotAngle = CafeteriaLightFullAngle;
            _cafeteriaLights.Add(light);
        }
    }

    void BuildStringLights()
    {
        var centers = new List<Vector3>();
        var counts = new List<int>();
        var seen = new List<Vector3>();
        foreach (var bulb in _stringBulbs)
        {
            if (AlreadyCounted(seen, bulb)) continue;
            seen.Add(bulb);
            int found = -1;
            for (int i = 0; i < centers.Count && found < 0; i++)
                if (counts[i] < BulbsPerStringLight && (centers[i] - bulb).sqrMagnitude < StringClusterRadius * StringClusterRadius) found = i;
            if (found >= 0) { counts[found]++; continue; }
            centers.Add(bulb);
            counts.Add(1);
        }
        for (int i = 0; i < centers.Count; i++)
        {
            _stringLights.Add(NewLight("String Lights", centers[i], StringLightRange, StringLightColor));
            _stringLightWeights.Add(counts[i]);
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
        RestoreRenderingModes();
        TeardownGlow();
        if (_lampRoot != null) Destroy(_lampRoot);
        _lampRoot = null;
        _lighthouse = null;
        _streetLamps.Clear();
        _smallLamps.Clear();
        _cafeteriaLights.Clear();
        _campfires.Clear();
        _mushroomLights.Clear();
        _crystalLights.Clear();
        _stringLights.Clear();
        _stringBulbs.Clear();
        _stringLightWeights.Clear();
        _lampLightsOn = _stringLightsOn = false;
        _perPixelPipeline = null;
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
            if (_pipelineMode.Value == PipelineMode.ForwardPlus) ForceForwardPlus(_pipeline);
            else RestoreRenderingModes();
        }

        float lampStrength = _lampLights.Value ? _lampLevel : 0f;
        float stringStrength = _stringLightsEnabled.Value ? _lampLevel : 0f;
        bool lampsOn = lampStrength > 0.001f;
        bool stringsOn = stringStrength > 0.001f;

        bool perPixel = _pipeline != null && (lampsOn || stringsOn || ScreenGlow() > 0.01f);
        if (lampsOn != _lampLightsOn || stringsOn != _stringLightsOn || perPixel != (_perPixelPipeline != null) || (perPixel && _pipeline != _perPixelPipeline))
        {
            RestoreLightModes();
            if (perPixel) ForcePerPixelLights(_pipeline);
            _perPixelPipeline = perPixel ? _pipeline : null;
            foreach (var light in _streetLamps) light.enabled = lampsOn;
            foreach (var light in _smallLamps) light.enabled = lampsOn;
            foreach (var light in _cafeteriaLights) light.enabled = lampsOn;
            foreach (var light in _campfires) light.enabled = lampsOn;
            foreach (var light in _mushroomLights) light.enabled = lampsOn;
            foreach (var light in _crystalLights) light.enabled = lampsOn;
            if (_lighthouse != null) _lighthouse.enabled = lampsOn;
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
        foreach (var light in _cafeteriaLights) light.intensity = CafeteriaLightStrength * lampStrength;
        foreach (var light in _campfires) light.intensity = CampfireStrength * lampStrength;
        foreach (var light in _mushroomLights) light.intensity = MushroomLightStrength * lampStrength;
        foreach (var light in _crystalLights) light.intensity = CrystalLightStrength * lampStrength;
        if (_lighthouse != null) _lighthouse.intensity = LighthouseStrength * lampStrength;
        for (int i = 0; i < _stringLights.Count; i++) _stringLights[i].intensity = StringLightStrength * _stringLightWeights[i] * stringStrength;
    }

    void ForceForwardPlus(UniversalRenderPipelineAsset pipeline)
    {
        if (pipeline == null) return;
        var renderers = pipeline.rendererDataList;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] is not UniversalRendererData data || data.renderingMode == RenderingMode.ForwardPlus) continue;
            _originalRenderingModes[data] = data.renderingMode;
            data.renderingMode = RenderingMode.ForwardPlus;
        }
    }

    void RestoreRenderingModes()
    {
        foreach (var entry in _originalRenderingModes)
            if (entry.Key != null) entry.Key.renderingMode = entry.Value;
        _originalRenderingModes.Clear();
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
        foreach (var light in _cafeteriaLights) ShowIfSeen(light, lampsOn, eye, lampReach);
        foreach (var light in _campfires) ShowIfSeen(light, lampsOn, eye, lampReach);
        foreach (var light in _mushroomLights) ShowIfSeen(light, lampsOn, eye, lampReach);
        foreach (var light in _crystalLights) ShowIfSeen(light, lampsOn, eye, lampReach);
        if (_lighthouse != null) ShowIfSeen(_lighthouse, lampsOn, eye, float.PositiveInfinity);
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
