// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

public partial class DawnPlugin
{
    class ScreenMaterial
    {
        public Material Material;
        public Color Emissive;
        public Texture EmissiveTexture;
    }

    class ScreenLightSource : MonoBehaviour
    {
        public Light Light;
        public Transform Head;
        public Vector3 HeadOffset;
        public bool Aimed;

        void OnEnable()
        {
            Aimed = false;
            if (Light != null) Light.enabled = false;
            Invoke(nameof(Aim), ScreenLightAimDelay);
        }

        void OnDisable()
        {
            CancelInvoke();
            Aimed = false;
        }

        void Aim()
        {
            if (Light == null || Head == null) return;
            var screen = Light.transform.parent.GetComponent<Renderer>();
            var center = screen != null ? screen.bounds.center : Light.transform.parent.position;
            var aim = Head.position + HeadOffset - center;
            if (aim.sqrMagnitude < 0.0001f) aim = Vector3.up;
            Light.transform.SetPositionAndRotation(center + aim.normalized * 0.05f, Quaternion.LookRotation(aim));
            Aimed = true;
            if (_instance == null) return;
            Light.intensity = ScreenLightStrength * Mathf.Clamp01(_instance._appliedScreenGlow);
            Light.enabled = _instance._screenLightsLit;
        }
    }

    static readonly int EmissiveTex = Shader.PropertyToID("_Emissive_Tex");
    static readonly string[] ScreenMaterialNames = { "M_LaptopScreen", "M_TabletScreen", "M_DeckScreen" };
    static readonly PropType[] DeviceProps =
    {
        PropType.Laptop, PropType.Tablet, PropType.Console, PropType.GameDeck, PropType.Reader, PropType.Cellphone, PropType.CellphoneBrowse,
        PropType.LaptopGround, PropType.BedLaptop, PropType.FloaterLaptop, PropType.WaterReader, PropType.WaterPhone, PropType.GroundLaptopS, PropType.LaptopBrowsing,
    };
    static readonly FieldInfo FocusPropsField = typeof(PlayerFocusController).GetField("_props", BindingFlags.NonPublic | BindingFlags.Instance);
    static readonly Color ScreenLightColor = new Color(0.72f, 0.82f, 1f);
    static readonly Color ScreenGlowColor = new Color(0.85f, 0.9f, 1f);
    const float ScreenLightStrength = 0.45f, ScreenLightRange = 1.8f, ScreenLightAimDelay = 0.3f;

    readonly List<ScreenMaterial> _screens = new List<ScreenMaterial>();
    readonly List<ScreenLightSource> _screenSources = new List<ScreenLightSource>();
    float _appliedScreenGlow = -1f;
    bool _screenLightsLit;

    static bool IsScreenMaterial(string name)
    {
        foreach (var screen in ScreenMaterialNames) if (name.StartsWith(screen)) return true;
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
        foreach (var player in FindObjectsByType<PlayerFocusController>(FindObjectsSortMode.None)) AttachScreenLights(player);
    }

    static void HandlePlayerSpawn(PlayerFocusController __instance)
    {
        if (_instance != null && _instance._active) _instance.Safe(() => _instance.AttachScreenLights(__instance));
    }

    void AttachScreenLights(PlayerFocusController player)
    {
        if (!(FocusPropsField?.GetValue(player) is List<FocusProps> props)) return;
        var head = player.TryGetComponent<PlayerController>(out var body) ? body.HeadPos : null;
        foreach (var type in DeviceProps)
        {
            int index = (int)type - 1;
            if (index >= props.Count || props[index]._GameObjects == null) continue;
            foreach (var prop in props[index]._GameObjects)
            {
                if (prop == null || prop.GetComponent<ScreenLightSource>() != null) continue;
                var screen = prop.GetComponentInChildren<Renderer>(true);
                if (screen == null) continue;
                var source = prop.AddComponent<ScreenLightSource>();
                source.Light = NewScreenLight(screen.transform);
                source.Head = head != null ? head : player.transform;
                source.HeadOffset = head != null ? Vector3.zero : Vector3.up * 1.3f;
                _screenSources.Add(source);
            }
        }
    }

    static Light NewScreenLight(Transform parent)
    {
        var go = new GameObject("Screen Light");
        go.transform.SetParent(parent, false);
        var light = go.AddComponent<Light>();
        light.type = LightType.Spot;
        light.spotAngle = 120f;
        light.innerSpotAngle = 50f;
        light.range = ScreenLightRange;
        light.color = ScreenLightColor;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.ForcePixel;
        light.enabled = false;
        return light;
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
        foreach (var source in _screenSources)
        {
            if (source == null) continue;
            if (source.Light != null) Destroy(source.Light.gameObject);
            Destroy(source);
        }
        _screenSources.Clear();
        _screenLightsLit = false;
        _appliedScreenGlow = -1f;
    }

    float ScreenGlow() => Ramp(2f, -8f, _sunElevation);

    void TickScreens()
    {
        float glow = ScreenGlow();
        bool lit = glow > 0.01f && _forwardPlus;
        if (Mathf.Abs(glow - _appliedScreenGlow) <= 0.003f && lit == _screenLightsLit) return;
        _appliedScreenGlow = glow;
        _screenLightsLit = lit;
        foreach (var s in _screens)
            if (s.Material != null) s.Material.SetColor(EmissiveColor, Color.Lerp(s.Emissive, ScreenGlowColor, Mathf.Clamp01(glow)));
        _screenSources.RemoveAll(s => s == null);
        foreach (var source in _screenSources)
        {
            if (source.Light == null) continue;
            source.Light.intensity = ScreenLightStrength * glow;
            source.Light.enabled = lit && source.Aimed;
        }
    }
}
