// SPDX-License-Identifier: AGPL-3.0-or-later
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

public partial class DawnPlugin
{
    struct SkyKey
    {
        public float Elevation, HorizonAmount, HaloAmount;
        public Color Top, Bottom, Horizon, Halo;

        public static SkyKey Lerp(SkyKey a, SkyKey b, float t) => new SkyKey
        {
            Elevation = Mathf.Lerp(a.Elevation, b.Elevation, t),
            HorizonAmount = Mathf.Lerp(a.HorizonAmount, b.HorizonAmount, t),
            HaloAmount = Mathf.Lerp(a.HaloAmount, b.HaloAmount, t),
            Top = Color.Lerp(a.Top, b.Top, t),
            Bottom = Color.Lerp(a.Bottom, b.Bottom, t),
            Horizon = Color.Lerp(a.Horizon, b.Horizon, t),
            Halo = Color.Lerp(a.Halo, b.Halo, t),
        };
    }

    static readonly int SkyTop = Shader.PropertyToID("_SkyGradientTop");
    static readonly int SkyBottom = Shader.PropertyToID("_SkyGradientBottom");
    static readonly int HorizonColor = Shader.PropertyToID("_HorizonLineColor");
    static readonly int HorizonAmount = Shader.PropertyToID("_HorizonLineContribution");
    static readonly int HaloColor = Shader.PropertyToID("_SunHaloColor");
    static readonly int HaloAmount = Shader.PropertyToID("_SunHaloContribution");
    static readonly int SunDiscColor = Shader.PropertyToID("_SunDiscColor");
    static readonly int SunDiscMultiplier = Shader.PropertyToID("_SunDiscMultiplier");

    static readonly SkyKey BlueHourSky = new SkyKey
    {
        Elevation = -6f,
        Top = new Color(0.10f, 0.14f, 0.32f),
        Bottom = new Color(0.36f, 0.32f, 0.50f),
        Horizon = new Color(0.48f, 0.36f, 0.50f),
        HorizonAmount = 0.3f,
        Halo = new Color(0.7f, 0.45f, 0.5f),
        HaloAmount = 0f,
    };
    static readonly SkyKey SunsetSky = new SkyKey
    {
        Elevation = 0f,
        Top = new Color(0.30f, 0.42f, 0.68f),
        Bottom = new Color(1f, 0.58f, 0.38f),
        Horizon = new Color(1f, 0.52f, 0.32f),
        HorizonAmount = 0.45f,
        Halo = new Color(1f, 0.55f, 0.3f),
        HaloAmount = 0.5f,
    };
    static readonly SkyKey GoldenHourSky = new SkyKey
    {
        Elevation = 6f,
        Top = new Color(0.48f, 0.72f, 0.88f),
        Bottom = new Color(0.98f, 0.86f, 0.70f),
        Horizon = new Color(1f, 0.80f, 0.58f),
        HorizonAmount = 0.3f,
        Halo = new Color(1f, 0.78f, 0.5f),
        HaloAmount = 0.25f,
    };

    ConfigEntry<float> _nightBrightness, _shootingStarSeconds;
    ConfigEntry<bool> _stars, _twinkle, _shootingStars, _snowfallEnabled, _groundSnowEnabled, _plantSnowEnabled;
    ConfigEntry<int> _starCount;
    ConfigEntry<AuroraMode> _aurora;

    Material _originalSkybox, _skybox;
    SkyKey _daySky, _currentSky;
    Color _originalSunDiscColor;
    float _originalSunDiscMultiplier, _originalReflection;
    SphericalHarmonicsL2 _originalAmbient;
    bool _ambientSaved;
    Scene _skyScene;
    readonly SkyKey[] _skyKeys = new SkyKey[5];

    void BindSky()
    {
        _nightBrightness     = Config.Bind("Sky", "NightBrightness", 0.55f, "How bright the world stays on the darkest night (0 to 1).");
        _stars               = Config.Bind("Sky", "Stars", true, "Show stars at night.");
        _twinkle             = Config.Bind("Sky", "Twinkle", true, "Stars twinkle.");
        _starCount           = Config.Bind("Sky", "StarCount", 1500, "Number of stars, 0 to 6000 (applies on next world load).");
        _shootingStars       = Config.Bind("Sky", "ShootingStars", true, "Show shooting stars at night.");
        _shootingStarSeconds = Config.Bind("Sky", "ShootingStarSeconds", 60f, "Average seconds between shooting stars at night (5 or more).");
        _aurora              = Config.Bind("Sky", "Aurora", AuroraMode.Sometimes, "Sometimes = about one night in three.");
        _snowfallEnabled     = Config.Bind("Seasons", "Snowfall", true, "Snow falls around you.");
        _groundSnowEnabled   = Config.Bind("Seasons", "SnowCoveredGround", true, "Snow covers the ground, grass and paths.");
        _plantSnowEnabled    = Config.Bind("Seasons", "SnowCoveredPlants", true, "Snow covers trees, bushes and potted plants.");
    }

    void SetupSky()
    {
        _originalAmbient = RenderSettings.ambientProbe;
        _originalReflection = RenderSettings.reflectionIntensity;
        _ambientSaved = true;
        _skyScene = SceneManager.GetActiveScene();
        _originalSkybox = RenderSettings.skybox;
        if (_originalSkybox == null || !_originalSkybox.HasProperty(SkyTop)) { Logger.LogWarning("Sky material not recognised, sky colors off."); return; }
        _skybox = new Material(_originalSkybox) { name = "Dawn Sky" };
        RenderSettings.skybox = _skybox;
        _daySky = new SkyKey
        {
            Elevation = 15f,
            Top = _originalSkybox.GetColor(SkyTop),
            Bottom = _originalSkybox.GetColor(SkyBottom),
            Horizon = _originalSkybox.GetColor(HorizonColor),
            HorizonAmount = _originalSkybox.GetFloat(HorizonAmount),
            Halo = _originalSkybox.GetColor(HaloColor),
            HaloAmount = _originalSkybox.GetFloat(HaloAmount),
        };
        _originalSunDiscColor = _originalSkybox.GetColor(SunDiscColor);
        _originalSunDiscMultiplier = _originalSkybox.GetFloat(SunDiscMultiplier);
        _skyKeys[1] = BlueHourSky;
        _skyKeys[2] = SunsetSky;
        _skyKeys[3] = GoldenHourSky;
        _skyKeys[4] = _daySky;
    }

    void TeardownSky()
    {
        if (_ambientSaved && SceneManager.GetActiveScene() == _skyScene)
        {
            RenderSettings.ambientProbe = _originalAmbient;
            RenderSettings.reflectionIntensity = _originalReflection;
        }
        _ambientSaved = false;
        if (_skybox == null) return;
        if (RenderSettings.skybox == _skybox) RenderSettings.skybox = _originalSkybox;
        Destroy(_skybox);
        _skybox = null;
    }

    SkyKey NightSkyKey() => new SkyKey
    {
        Elevation = -14f,
        Top = Color.Lerp(new Color(0.012f, 0.02f, 0.055f), new Color(0.035f, 0.06f, 0.14f), Moonlight),
        Bottom = Color.Lerp(new Color(0.04f, 0.06f, 0.12f), new Color(0.08f, 0.12f, 0.22f), Moonlight),
        Horizon = Color.Lerp(new Color(0.07f, 0.09f, 0.16f), new Color(0.12f, 0.15f, 0.25f), Moonlight),
        HorizonAmount = 0.15f,
        Halo = new Color(0.55f, 0.62f, 0.8f),
        HaloAmount = 0.25f * Moonlight,
    };

    SkyKey SkyAt(float elevation)
    {
        if (elevation <= _skyKeys[0].Elevation) return _skyKeys[0];
        for (int i = 1; i < _skyKeys.Length; i++)
            if (elevation <= _skyKeys[i].Elevation)
                return SkyKey.Lerp(_skyKeys[i - 1], _skyKeys[i], Ramp(_skyKeys[i - 1].Elevation, _skyKeys[i].Elevation, elevation));
        return _skyKeys[_skyKeys.Length - 1];
    }

    void ApplySky()
    {
        _skyKeys[0] = NightSkyKey();
        if (_skybox != null)
        {
            _currentSky = SkyAt(_sunElevation);
            WriteSky(_currentSky);
            _skybox.SetColor(SunDiscColor, Color.Lerp(new Color(1f, 0.7f, 0.45f), _originalSunDiscColor, Ramp(0f, 10f, _sunElevation)));
            _skybox.SetFloat(SunDiscMultiplier, _originalSunDiscMultiplier * Ramp(-1.5f, 0.5f, _sunElevation));
        }

        float day = Ramp(-10f, 10f, _sunElevation);
        var nightAmbient = new Color(0.10f, 0.12f, 0.20f) * (_nightBrightness.Value / 0.4f) * (1f + Moonlight);
        var nightProbe = new SphericalHarmonicsL2();
        nightProbe.AddAmbientLight(nightAmbient);
        RenderSettings.ambientProbe = _originalAmbient * day + nightProbe * (1f - day);
        RenderSettings.reflectionIntensity = Mathf.Lerp(0.2f, _originalReflection, day);
    }

    void WriteDaySky()
    {
        if (_skybox == null) return;
        WriteSky(_daySky);
        _skybox.SetColor(SunDiscColor, _originalSunDiscColor);
        _skybox.SetFloat(SunDiscMultiplier, _originalSunDiscMultiplier);
    }

    void WriteSky(SkyKey key)
    {
        _skybox.SetColor(SkyTop, key.Top);
        _skybox.SetColor(SkyBottom, key.Bottom);
        _skybox.SetColor(HorizonColor, key.Horizon);
        _skybox.SetFloat(HorizonAmount, key.HorizonAmount);
        _skybox.SetColor(HaloColor, key.Halo);
        _skybox.SetFloat(HaloAmount, key.HaloAmount);
    }
}
