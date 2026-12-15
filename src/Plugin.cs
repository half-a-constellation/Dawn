// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum TimeMode { Cycle, RealClock }
public enum AuroraMode { Sometimes, EveryNight, Off }
public enum PipelineMode { Forward, ForwardPlus }

[BepInPlugin("awe.dawn", "Dawn", "0.1.5")]
public partial class DawnPlugin : BaseUnityPlugin
{
    const int WorldScene = 2;

    static DawnPlugin _instance;

    ConfigEntry<bool> _enabled;
    ConfigEntry<PipelineMode> _pipelineMode;
    ConfigEntry<KeyCode> _menuKey;

    bool _active, _failed, _inWorld;
    Camera _camera;
    float _nextCameraLookup;

    static bool HeadlessLaunch => Application.isBatchMode;

    void Awake()
    {
        BindGeneral();
        BindTime();
        BindSky();
        BindLights();
        NormalizeConfig();

        if (HeadlessLaunch) { Logger.LogInfo("Dawn idle (game launched in headless mode)."); return; }
        _instance = this;
        Safe(() => new Harmony("awe.dawn").Patch(AccessTools.Method(typeof(PlayerFocusController), "OnSpawned"), postfix: new HarmonyMethod(typeof(DawnPlugin), nameof(HandlePlayerSpawn))));
        _enabled.SettingChanged += (_, __) => ApplyEnabled();
        SceneManager.sceneLoaded += OnSceneLoaded;
        Logger.LogInfo($"Dawn loaded. Open the menu with={_menuKey.Value}");
    }

    void BindGeneral()
    {
        _enabled      = Config.Bind("General", "Enabled", true, "Turn the day/night cycle on or off.");
        _pipelineMode = Config.Bind("General", "Rendering", PipelineMode.ForwardPlus, "Switch the unity rendering engine to Forward+. The game's high preset automatically uses this. Medium and below uses Forward");
        _menuKey      = Config.Bind("General", "MenuKey", KeyCode.F8, "Key that opens the menu.");
    }

    void NormalizeConfig()
    {
        _cycleMinutes.Value        = Mathf.Max(1f, _cycleMinutes.Value);
        _startHour.Value           = Mathf.Repeat(_startHour.Value, 24f);
        _sunrise.Value             = Mathf.Repeat(_sunrise.Value, 24f);
        _moonCycleDays.Value       = Mathf.Max(1f, _moonCycleDays.Value);
        _noonElevation.Value       = Mathf.Clamp(_noonElevation.Value, 20f, 85f);
        _nightBrightness.Value     = Mathf.Clamp01(_nightBrightness.Value);
        _starCount.Value           = Mathf.Clamp(_starCount.Value, 0, 6000);
        _shootingStarSeconds.Value = Mathf.Max(5f, _shootingStarSeconds.Value);
        _lightDistance.Value       = _lightDistance.Value <= 0f || _lightDistance.Value >= MaxLightDistance ? 0f : Mathf.Max(10f, _lightDistance.Value);
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive) return;
        CloseMenu();
        Teardown();
        _failed = false;
        _inWorld = scene.buildIndex == WorldScene;
        if (_inWorld && _enabled.Value) Setup();
    }

    void ApplyEnabled()
    {
        if (!_enabled.Value) { Teardown(); return; }
        if (!_active && _inWorld) { _failed = false; Setup(); }
    }

    void Setup()
    {
        try
        {
            SetupClock();
            SetupSun();
            SetupSky();
            SetupTint();
            SetupNightSky();
            SetupAurora();
            SetupGrade();
            SetupLamps();
            SetupScreens();
            SetupSnow();
            _active = true;
            Logger.LogInfo($"Dawn ready. time={Hhmm(_hour)} mode={_mode.Value}");
        }
        catch (Exception e) { Fail("Setup", e); }
    }

    void Teardown()
    {
        _active = false;
        Safe(TeardownSnow);
        Safe(TeardownScreens);
        Safe(TeardownLamps);
        Safe(TeardownGrade);
        Safe(TeardownAurora);
        Safe(TeardownNightSky);
        Safe(TeardownTint);
        Safe(TeardownSky);
        Safe(TeardownSun);
    }

    void Safe(Action action)
    {
        try { action(); }
        catch (Exception e) { Logger.LogWarning(e.Message); }
    }

    void Fail(string where, Exception e)
    {
        Logger.LogError($"{where}: {e}");
        _failed = true;
        Teardown();
    }

    void Update()
    {
        if (Input.GetKeyDown(_menuKey.Value)) ToggleMenu();
        else if (_menuOpen && Input.GetKeyDown(KeyCode.Escape)) CloseMenu();
        if (!_active || _failed) return;
        try
        {
            TickClock();
            ApplySun();
            ApplySky();
            TickTint();
            TickGrade();
            TickLamps();
            TickScreens();
        }
        catch (Exception e) { Fail("Update", e); }
    }

    void LateUpdate()
    {
        if (!_active || _failed) return;
        try
        {
            TickNightSky();
            TickAurora();
            TickWater();
            TickHalos();
            TickLighthouseBeam();
            TickSnow();
        }
        catch (Exception e) { Fail("LateUpdate", e); }
    }

    void OnDestroy()
    {
        CloseMenu();
        Teardown();
    }

    Camera MainCamera()
    {
        if (_camera != null && _camera.isActiveAndEnabled) return _camera;
        if (Time.unscaledTime < _nextCameraLookup) return null;
        _nextCameraLookup = Time.unscaledTime + 1f;
        _camera = Camera.main;
        return _camera;
    }

    static float Ramp(float from, float to, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, x));

    static Vector3 Direction(float azimuth, float elevation)
    {
        float az = azimuth * Mathf.Deg2Rad, el = elevation * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el));
    }

    static string Hhmm(float hour)
    {
        int minutes = Mathf.FloorToInt(Mathf.Repeat(hour, 24f) * 60f);
        return $"{minutes / 60:00}:{minutes % 60:00}";
    }

    static void DestroyAll(params UnityEngine.Object[] objects)
    {
        foreach (var o in objects) if (o != null) Destroy(o);
    }

    static Shader FindShader(string name)
    {
        var shader = Shader.Find(name);
        return shader != null ? shader : Array.Find(Resources.FindObjectsOfTypeAll<Shader>(), s => s.name == name);
    }
}
