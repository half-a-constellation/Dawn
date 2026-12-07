// SPDX-License-Identifier: AGPL-3.0-or-later
using UnityEngine;

public partial class DawnPlugin
{
    struct Curtain
    {
        public float North, East, Lift, Height, Length, Seed;
        public Color Tint;
    }

    const int AuroraColumns = 160, AuroraRows = 6;
    const float EarthRadius = 6371f;
    const float AuroraNorthOffset = 80f, AuroraBottom = 100f, AuroraHeight = 150f, AuroraLength = 2400f;
    static readonly Curtain[] Curtains =
    {
        new Curtain { North = 70f, East = -150f, Lift = 10f, Height = 0.8f, Length = 0.8f, Seed = 0.37f, Tint = new Color(0.8f, 1f, 0.9f) },
        new Curtain { North = 0f, East = 0f, Lift = 0f, Height = 1f, Length = 1f, Seed = 0.11f, Tint = Color.white },
        new Curtain { North = -55f, East = 200f, Lift = 5f, Height = 0.7f, Length = 0.6f, Seed = 0.73f, Tint = new Color(0.9f, 0.85f, 1f) },
    };

    Mesh _auroraMesh;
    Material _auroraMaterial;
    MeshRenderer _auroraRenderer;
    Texture2D _auroraTexture;
    Vector3[] _auroraVertices;
    Vector2[] _auroraUvs;
    Color32[] _auroraColors;
    float _nextAuroraUpdate;

    void SetupAurora()
    {
        if (_skyRoot == null) return;
        int count = Curtains.Length * AuroraColumns * AuroraRows;
        _auroraVertices = new Vector3[count];
        _auroraUvs = new Vector2[count];
        _auroraColors = new Color32[count];
        var triangles = new int[Curtains.Length * (AuroraColumns - 1) * (AuroraRows - 1) * 6];
        int t = 0;
        for (int c = 0; c < Curtains.Length; c++)
            for (int i = 0; i < AuroraColumns - 1; i++)
                for (int r = 0; r < AuroraRows - 1; r++)
                {
                    int v = (c * AuroraColumns + i) * AuroraRows + r, next = v + AuroraRows;
                    triangles[t++] = v; triangles[t++] = v + 1; triangles[t++] = next + 1;
                    triangles[t++] = v; triangles[t++] = next + 1; triangles[t++] = next;
                }
        _auroraMesh = new Mesh { name = "Dawn Aurora" };
        _auroraMesh.MarkDynamic();
        _auroraMesh.vertices = _auroraVertices;
        _auroraMesh.uv = _auroraUvs;
        _auroraMesh.colors32 = _auroraColors;
        _auroraMesh.triangles = triangles;

        _auroraTexture = PaintAurora();
        _auroraMaterial = NewSkyMaterial(_auroraTexture, true, 2989);
        _auroraRenderer = NewSkyRenderer("Aurora", _skyRoot.transform, _auroraMesh, _auroraMaterial);
    }

    void TeardownAurora()
    {
        DestroyAll(_auroraMesh, _auroraMaterial, _auroraTexture);
        _auroraMesh = null;
        _auroraMaterial = null;
        _auroraTexture = null;
        _auroraRenderer = null;
    }

    static Texture2D PaintAurora()
    {
        const int width = 512, height = 128;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
        {
            name = "Dawn Aurora", wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4,
        };
        var rng = new System.Random(4096);
        int[] frequencies = { 3, 5, 8, 13, 21, 34, 55, 89 };
        var phases = new float[frequencies.Length];
        for (int k = 0; k < phases.Length; k++) phases[k] = (float)rng.NextDouble() * Mathf.PI * 2f;
        var rays = new float[width];
        for (int x = 0; x < width; x++)
        {
            float sum = 0f, total = 0f;
            for (int k = 0; k < frequencies.Length; k++)
            {
                float amplitude = 1f / Mathf.Sqrt(frequencies[k]);
                sum += amplitude * (0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * frequencies[k] * x / width + phases[k]));
                total += amplitude;
            }
            rays[x] = Mathf.Pow(Mathf.Clamp01((sum / total - 0.25f) / 0.6f), 1.8f);
        }
        var green = new Color(0.25f, 1f, 0.55f);
        var crown = new Color(0.75f, 0.3f, 0.7f);
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            float v = y / (height - 1f);
            float profile = Ramp(0f, 0.05f, v) * (Mathf.Exp(-v * 2.6f) * 0.85f + 0.15f * Ramp(1f, 0.4f, v));
            var color = Color.Lerp(green, crown, Ramp(0.35f, 0.95f, v));
            for (int x = 0; x < width; x++)
            {
                var c = color;
                c.a = Mathf.Clamp01(profile * Mathf.Lerp(1f, 0.35f + 0.65f * rays[x], 0.35f + 0.6f * v));
                pixels[y * width + x] = c;
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return texture;
    }

    int NightIndex() => _hour < 12f ? _day - 1 : _day;

    static float NightRandom(int night, float salt) => Mathf.Repeat(Mathf.Sin(night * 12.9898f + salt) * 43758.5453f, 1f);

    bool AuroraTonight() =>
        _aurora.Value == AuroraMode.EveryNight || (_aurora.Value == AuroraMode.Sometimes && NightRandom(NightIndex(), 4.1f) < 0.34f);

    void TickAurora()
    {
        if (_auroraRenderer == null) return;
        float time = Time.unscaledTime;
        float level = AuroraTonight()
            ? Ramp(-10f, -16f, _sunElevation) * (0.65f + 0.35f * Mathf.Sin(time * 0.05f)) * (1f - 0.4f * Moonlight)
            : 0f;
        _auroraRenderer.enabled = level > 0.01f;
        if (!_auroraRenderer.enabled) return;
        _auroraMaterial.SetColor(BaseColor, new Color(1f, 1f, 1f, level));

        if (time < _nextAuroraUpdate) return;
        _nextAuroraUpdate = time + 1f / 30f;
        var north = Direction(_noonAzimuth.Value + 180f, 0f);
        var east = Direction(_noonAzimuth.Value - 90f, 0f);
        var turn = Quaternion.AngleAxis(NightRandom(NightIndex(), 7.3f) * 140f - 70f, Vector3.up);
        var along = turn * east;
        var across = turn * north;
        var center = north * AuroraNorthOffset;
        float tau = Mathf.PI * 2f;

        for (int c = 0; c < Curtains.Length; c++)
        {
            var curtain = Curtains[c];
            float seed = curtain.Seed;
            float length = AuroraLength * curtain.Length;
            var origin = center + across * curtain.North + along * curtain.East;
            for (int i = 0; i < AuroraColumns; i++)
            {
                float s = i / (AuroraColumns - 1f);
                float fold = 45f * Mathf.Sin(tau * (1.1f * s + 0.017f * time + seed))
                           + 18f * Mathf.Sin(tau * (3.3f * s - 0.04f * time + seed * 2f))
                           + 6f * Mathf.Sin(tau * (7.9f * s + 0.07f * time));
                var ground = origin + along * ((s - 0.5f) * length) + across * fold;
                float distance = ground.magnitude;
                float drop = distance * distance / (2f * EarthRadius);
                float bottom = AuroraBottom + curtain.Lift + 5f * Mathf.Sin(tau * (1.7f * s + 0.023f * time + seed)) - drop;
                float height = AuroraHeight * curtain.Height * (0.75f + 0.25f * Mathf.Sin(tau * (0.9f * s + 0.011f * time + seed * 3f)));
                float edges = Ramp(0f, 0.12f, s) * Ramp(1f, 0.88f, s);
                float glow = edges
                    * (0.55f + 0.45f * Mathf.Sin(tau * (2.3f * s - 0.035f * time + seed)))
                    * (0.75f + 0.25f * Mathf.Sin(tau * (6.1f * s + 0.09f * time)));
                float u = s * length / 90f + time * 0.012f + seed;
                var color = curtain.Tint;
                color.a = Mathf.Clamp01(glow);
                Color32 packed = color;

                for (int r = 0; r < AuroraRows; r++)
                {
                    float f = r / (AuroraRows - 1f);
                    var point = ground + Vector3.up * (bottom + height * f);
                    int v = (c * AuroraColumns + i) * AuroraRows + r;
                    _auroraVertices[v] = point.normalized * 0.995f;
                    _auroraUvs[v] = new Vector2(u, f);
                    _auroraColors[v] = packed;
                }
            }
        }
        _auroraMesh.vertices = _auroraVertices;
        _auroraMesh.uv = _auroraUvs;
        _auroraMesh.colors32 = _auroraColors;
        _auroraMesh.bounds = SkyBounds;
    }
}
