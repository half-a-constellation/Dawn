// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Generic;
using UnityEngine;

public partial class DawnPlugin
{
    class ScreenMaterial
    {
        public Material Material;
        public Color Emissive;
        public Texture EmissiveTexture;
    }

    static readonly int EmissiveTex = Shader.PropertyToID("_Emissive_Tex");
    static readonly string[] ScreenMaterialNames = { "M_LaptopScreen", "M_TabletScreen", "M_DeckScreen" };
    static readonly string[] DeviceNames = { "Laptop", "Tablet", "Cellphone", "Phone", "Reader", "Console" };
    static readonly Color ScreenLightColor = new Color(0.72f, 0.82f, 1f);
    static readonly Color ScreenGlowColor = new Color(0.85f, 0.9f, 1f);
    const int MaxScreenLights = 12;
    const float ScreenLightStrength = 0.45f, ScreenLightRange = 1.8f;

    readonly List<ScreenMaterial> _screens = new List<ScreenMaterial>();
    readonly List<Light> _screenLights = new List<Light>();
    readonly List<Renderer> _rendererBuffer = new List<Renderer>();
    PlayerFocusController[] _players = new PlayerFocusController[0];
    GameObject _screenRoot;
    float _appliedScreenGlow = -1f, _nextPlayerScan, _nextScreenLightUpdate;

    static bool IsScreenMaterial(string name)
    {
        foreach (var screen in ScreenMaterialNames) if (name.StartsWith(screen)) return true;
        return false;
    }

    static bool IsDevice(string name)
    {
        foreach (var device in DeviceNames) if (name.Contains(device)) return true;
        return false;
    }

    void AddScreen(Material material)
    {
        if (!material.HasProperty(EmissiveColor) || !material.HasProperty(EmissiveTex)) return;
        _screens.Add(new ScreenMaterial { Material = material, Emissive = material.GetColor(EmissiveColor), EmissiveTexture = material.GetTexture(EmissiveTex) });
        if (material.HasProperty(MainTex)) material.SetTexture(EmissiveTex, material.GetTexture(MainTex));
        _appliedScreenGlow = -1f;
    }

    void SetupScreens()
    {
        _screenRoot = new GameObject("Dawn Screens");
        for (int i = 0; i < MaxScreenLights; i++)
        {
            var go = new GameObject("Screen Light");
            go.transform.SetParent(_screenRoot.transform, false);
            var light = go.AddComponent<Light>();
            light.type = LightType.Spot;
            light.spotAngle = 120f;
            light.innerSpotAngle = 50f;
            light.range = ScreenLightRange;
            light.color = ScreenLightColor;
            light.shadows = LightShadows.None;
            light.renderMode = LightRenderMode.ForcePixel;
            light.enabled = false;
            _screenLights.Add(light);
        }
        _nextPlayerScan = 0f;
    }

    void TeardownScreens()
    {
        foreach (var s in _screens)
        {
            if (s.Material == null) continue;
            s.Material.SetColor(EmissiveColor, s.Emissive);
            s.Material.SetTexture(EmissiveTex, s.EmissiveTexture);
        }
        _screens.Clear();
        if (_screenRoot != null) Destroy(_screenRoot);
        _screenRoot = null;
        _screenLights.Clear();
        _players = new PlayerFocusController[0];
        _appliedScreenGlow = -1f;
    }

    float ScreenGlow() => Ramp(2f, -8f, _sunElevation);

    void TickScreens()
    {
        float glow = ScreenGlow();
        if (Mathf.Abs(glow - _appliedScreenGlow) > 0.003f)
        {
            _appliedScreenGlow = glow;
            foreach (var s in _screens)
                if (s.Material != null) s.Material.SetColor(EmissiveColor, Color.Lerp(s.Emissive, ScreenGlowColor, Mathf.Clamp01(glow)));
        }

        float now = Time.unscaledTime;
        if (now < _nextScreenLightUpdate) return;
        _nextScreenLightUpdate = now + 0.5f;
        int used = 0;
        if (glow > 0.01f && _forwardPlus)
        {
            if (now >= _nextPlayerScan)
            {
                _nextPlayerScan = now + 3f;
                _players = FindObjectsByType<PlayerFocusController>(FindObjectsSortMode.None);
            }
            foreach (var player in _players)
            {
                if (used >= _screenLights.Count) break;
                if (player == null || !player.IsFocus || !TryFindHeldScreen(player, out var screen)) continue;
                var head = player.transform.position + Vector3.up * 1.3f;
                var light = _screenLights[used++];
                var aim = head - screen;
                if (aim.sqrMagnitude < 0.0001f) aim = Vector3.up;
                light.transform.SetPositionAndRotation(screen + aim.normalized * 0.05f, Quaternion.LookRotation(aim));
                light.intensity = ScreenLightStrength * glow;
                light.enabled = true;
            }
        }
        for (int i = used; i < _screenLights.Count; i++) _screenLights[i].enabled = false;
    }

    bool TryFindHeldScreen(PlayerFocusController player, out Vector3 position)
    {
        player.GetComponentsInChildren(false, _rendererBuffer);
        foreach (var renderer in _rendererBuffer)
        {
            var material = renderer.sharedMaterial;
            if ((material != null && IsScreenMaterial(material.name)) || IsDevice(renderer.gameObject.name))
            {
                position = renderer.bounds.center;
                return true;
            }
        }
        position = default;
        return false;
    }
}
