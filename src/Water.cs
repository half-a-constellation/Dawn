// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Generic;
using UnityEngine;

public partial class DawnPlugin
{
    class WaterMaterial
    {
        public Material Material;
        public Color Base, Shallow, Foam, Intersection;
    }

    static readonly int WaterShallow = Shader.PropertyToID("_ShallowColor");
    static readonly int WaterFoam = Shader.PropertyToID("_FoamColor");
    static readonly int WaterIntersection = Shader.PropertyToID("_IntersectionColor");
    const float MidnightFoamBrightness = 0.5f;

    readonly List<WaterMaterial> _water = new List<WaterMaterial>();

    void AddWater(Material material)
    {
        _water.Add(new WaterMaterial
        {
            Material = material,
            Base = material.GetColor(BaseColor),
            Shallow = material.GetColor(WaterShallow),
            Foam = material.GetColor(WaterFoam),
            Intersection = material.GetColor(WaterIntersection),
        });
    }

    void RestoreWater()
    {
        foreach (var w in _water)
        {
            if (w.Material == null) continue;
            w.Material.SetColor(BaseColor, w.Base);
            w.Material.SetColor(WaterShallow, w.Shallow);
            w.Material.SetColor(WaterFoam, w.Foam);
            w.Material.SetColor(WaterIntersection, w.Intersection);
        }
    }

    void TickWater()
    {
        if (!_portraitRendering) WriteWater();
    }

    void WriteWater()
    {
        if (_water.Count == 0) return;
        if (_skybox == null) { RestoreWater(); return; }

        var horizon = SkyHorizon(_currentSky);
        var change = SkyRatio(SkyHorizon(_daySky), horizon);
        float skyMatch = Ramp(_daySky.Elevation, GoldenHourSky.Elevation, _sunElevation);

        float fadeStart = Mathf.Max(1f, _noonElevation.Value * Mathf.Cos(SunHourAngle(_sunset.Value - 1f) * Mathf.Deg2Rad));
        float day = Mathf.Pow(1f - Mathf.InverseLerp(fadeStart, 0f, _sunElevation), 3f);
        float foamLevel = Mathf.Lerp(MidnightFoamBrightness, 1f, day);
        float grey = 1f - day;

        foreach (var w in _water)
        {
            if (w.Material == null) continue;
            w.Material.SetColor(BaseColor, WaterColor(w.Base, change, horizon, skyMatch));
            w.Material.SetColor(WaterShallow, WaterColor(w.Shallow, change, horizon, skyMatch));

            // Foam only affects the squiggly lines
            w.Material.SetColor(WaterFoam, FoamColor(w.Foam, foamLevel, grey));
            w.Material.SetColor(WaterIntersection, FoamColor(w.Intersection, foamLevel, grey));
        }
    }

    static Color SkyHorizon(SkyKey key)
    {
        var c = key.Bottom.linear + key.Horizon.linear * key.HorizonAmount;
        return new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b));
    }

    static Color SkyRatio(Color day, Color now) =>
        new Color(now.r / Mathf.Max(day.r, 0.02f), now.g / Mathf.Max(day.g, 0.02f), now.b / Mathf.Max(day.b, 0.02f));

    static Color WaterColor(Color original, Color change, Color sky, float skyMatch)
    {
        var c = Color.Lerp(new Color(original.r * change.r, original.g * change.g, original.b * change.b), sky, skyMatch);
        c.a = original.a;
        return c;
    }

    static Color FoamColor(Color original, float level, float grey)
    {
        float g = original.grayscale;
        var c = Color.Lerp(original, new Color(g, g, g), grey) * level;
        c.a = original.a;
        return c;
    }
}
