// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using UnityEngine;

public partial class DawnPlugin
{
    static readonly int WorldSpaceLightPos = Shader.PropertyToID("_WorldSpaceLightPos0");
    static readonly Color GoldenHourColor = new Color(1f, 0.86f, 0.68f);
    static readonly Color SunsetColor = new Color(1f, 0.64f, 0.42f);
    static readonly Color TwilightColor = new Color(0.62f, 0.56f, 0.72f);
    static readonly Color MoonlightColor = new Color(0.72f, 0.8f, 1f);
    static readonly float[] LightColorElevations = { -8f, -3f, 2f, 8f, 20f };

    Light _sunLight;
    Quaternion _originalSunRotation;
    Color _originalSunColor;
    float _originalSunIntensity, _originalShadowStrength, _lightHeight = 1f;
    readonly Color[] _lightColorKeys = new Color[5];

    void SetupSun()
    {
        _sunLight = RenderSettings.sun;
        if (_sunLight == null || _sunLight.type != LightType.Directional)
            _sunLight = Array.Find(FindObjectsByType<Light>(FindObjectsSortMode.None), l => l.type == LightType.Directional);
        if (_sunLight == null) throw new Exception("No directional light in the world.");
        _originalSunRotation = _sunLight.transform.rotation;
        _originalSunColor = _sunLight.color;
        _originalSunIntensity = _sunLight.intensity;
        _originalShadowStrength = _sunLight.shadowStrength;
    }

    void TeardownSun()
    {
        if (_sunLight == null) return;
        _sunLight.transform.rotation = _originalSunRotation;
        _sunLight.color = _originalSunColor;
        _sunLight.intensity = _originalSunIntensity;
        _sunLight.shadowStrength = _originalShadowStrength;
        _sunLight = null;
    }

    Color NightLightColor()
    {
        float floor = _nightBrightness.Value;
        return MoonlightColor * Mathf.Lerp(floor, Mathf.Min(1f, floor + 0.25f), Moonlight);
    }

    Color LightColorAt(float elevation)
    {
        var night = NightLightColor();
        _lightColorKeys[0] = night;
        _lightColorKeys[1] = Color.Lerp(TwilightColor * 0.7f, night, 0.3f);
        _lightColorKeys[2] = SunsetColor;
        _lightColorKeys[3] = GoldenHourColor;
        _lightColorKeys[4] = _originalSunColor;
        if (elevation <= LightColorElevations[0]) return _lightColorKeys[0];
        for (int i = 1; i < LightColorElevations.Length; i++)
            if (elevation <= LightColorElevations[i])
                return Color.Lerp(_lightColorKeys[i - 1], _lightColorKeys[i], Ramp(LightColorElevations[i - 1], LightColorElevations[i], elevation));
        return _lightColorKeys[_lightColorKeys.Length - 1];
    }

    void ApplySun()
    {
        if (_sunLight == null) return;
        Vector3 toLight;
        float shadow;

        if (_sunElevation > -4f)
        {
            toLight = Direction(_sunAzimuth, Mathf.Max(_sunElevation, 4f));
            shadow = Ramp(-4f, 6f, _sunElevation);
        }
        else if (_moonElevation > 2f)
        {
            toLight = Direction(_moonAzimuth, Mathf.Max(_moonElevation, 12f));
            shadow = Ramp(2f, 12f, _moonElevation) * Ramp(-4f, -10f, _sunElevation) * (0.4f + 0.6f * _moonIllumination);
        }
        else
        {
            toLight = Direction(_noonAzimuth.Value + 180f, 70f);
            shadow = 0f;
        }

        var color = LightColorAt(_sunElevation);
        _lightHeight = toLight.y;
        _sunLight.transform.rotation = Quaternion.LookRotation(-toLight);
        _sunLight.color = color;
        UpdateWorldTint(color);
        _sunLight.intensity = _originalSunIntensity;
        _sunLight.shadowStrength = _originalShadowStrength * shadow;

        var glow = _sunElevation > -6f ? _sunDirection : _moonDirection;
        Shader.SetGlobalVector(WorldSpaceLightPos, new Vector4(glow.x, glow.y, glow.z, 0f));
    }
}
