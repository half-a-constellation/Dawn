// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using UnityEngine;
using UnityEngine.Rendering;

public partial class DawnPlugin
{
    static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
    static readonly Bounds SkyBounds = new Bounds(Vector3.zero, Vector3.one * 2.2f);
    const float MoonSize = 0.021f;
    const int SkyLayer = 24;
    const int MoonTextureSize = 128;

    Shader _particleShader;
    GameObject _skyRoot;
    Transform _starSphere, _moonTransform;

    Mesh _starMesh, _moonMesh, _shootingStarMesh;
    Material _starMaterial, _moonMaterial, _shootingStarMaterial;
    MeshRenderer _starRenderer, _moonRenderer, _shootingStarRenderer;
    Texture2D _starTexture, _moonTexture, _shootingStarTexture;

    Color32[] _starColors, _starVertexColors, _moonPixels;
    float[] _twinkleSpeed, _twinkleOffset, _moonAlbedo;
    Vector3[] _starDirections;
    float _nextTwinkle, _paintedMoonPhase = -1f, _nextShootingStar;

    bool _shootingStarActive;
    float _shootingStarStart, _shootingStarDuration, _shootingStarArc;
    Vector3 _shootingStarFrom, _shootingStarAxis;
    readonly Vector3[] _shootingStarVertices = new Vector3[4];

    void SetupNightSky()
    {
        _particleShader = FindShader("Universal Render Pipeline/Particles/Unlit");
        if (_particleShader == null) { Logger.LogWarning("Particle shader missing, night sky off."); return; }
        _skyRoot = new GameObject("Dawn Sky");
        _starSphere = new GameObject("Stars").transform;
        _starSphere.SetParent(_skyRoot.transform, false);
        BuildStars();
        BuildMoon();
        BuildShootingStar();
        _nextShootingStar = Time.unscaledTime + 5f;
    }

    void TeardownNightSky()
    {
        if (_skyRoot != null) Destroy(_skyRoot);
        _skyRoot = null;
        DestroyAll(_starMesh, _moonMesh, _shootingStarMesh, _starMaterial, _moonMaterial, _shootingStarMaterial, _starTexture, _moonTexture, _shootingStarTexture);
        _starMesh = _moonMesh = _shootingStarMesh = null;
        _starMaterial = _moonMaterial = _shootingStarMaterial = null;
        _starTexture = _moonTexture = _shootingStarTexture = null;
        _shootingStarActive = false;
        _paintedMoonPhase = -1f;
    }

    Material NewSkyMaterial(Texture texture, bool additive, int queue)
    {
        var material = new Material(_particleShader) { name = "Dawn Sky Part", renderQueue = queue };
        MakeTransparent(material, additive, 0f);
        material.SetTexture(BaseMap, texture);
        material.SetColor(BaseColor, Color.white);
        return material;
    }

    static MeshRenderer NewSkyRenderer(string name, Transform parent, Mesh mesh, Material material)
    {
        var go = new GameObject(name) { layer = SkyLayer };
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        renderer.enabled = false;
        return renderer;
    }

    static Texture2D NewTexture(int width, int height, string name) =>
        new Texture2D(width, height, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };

    static Texture2D PaintTexture(int width, int height, string name, Func<int, int, Color> paint)
    {
        var texture = NewTexture(width, height, name);
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = paint(x, y);
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    static Mesh NewQuadMesh(string name, Vector3[] vertices, Color32[] colors, Func<int, float> uStart, float uWidth)
    {
        int count = vertices.Length / 4;
        var uvs = new Vector2[count * 4];
        var triangles = new int[count * 6];
        for (int i = 0; i < count; i++)
        {
            int v = i * 4, t = i * 6;
            float u0 = uStart(i), u1 = u0 + uWidth;
            uvs[v] = new Vector2(u0, 0f); uvs[v + 1] = new Vector2(u0, 1f); uvs[v + 2] = new Vector2(u1, 1f); uvs[v + 3] = new Vector2(u1, 0f);
            triangles[t] = v; triangles[t + 1] = v + 1; triangles[t + 2] = v + 2;
            triangles[t + 3] = v; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
        }
        var mesh = new Mesh { name = name };
        mesh.MarkDynamic();
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.colors32 = colors;
        mesh.triangles = triangles;
        return mesh;
    }

    static Mesh NewSingleQuad(string name)
    {
        var vertices = new Vector3[4];
        SetQuad(vertices, 0, Vector3.zero, Vector3.right, Vector3.up);
        return NewQuadMesh(name, vertices, WhiteColors(4), _ => 0f, 1f);
    }

    static Color32[] WhiteColors(int count)
    {
        var colors = new Color32[count];
        for (int i = 0; i < count; i++) colors[i] = new Color32(255, 255, 255, 255);
        return colors;
    }

    static void SetQuad(Vector3[] vertices, int index, Vector3 center, Vector3 right, Vector3 up)
    {
        int v = index * 4;
        vertices[v] = center - right - up;
        vertices[v + 1] = center - right + up;
        vertices[v + 2] = center + right + up;
        vertices[v + 3] = center + right - up;
    }

    void BuildStars()
    {
        int count = _starCount.Value;
        var rng = new System.Random(7341);
        var vertices = new Vector3[count * 4];
        _starColors = new Color32[count];
        _starVertexColors = new Color32[count * 4];
        _twinkleSpeed = new float[count];
        _twinkleOffset = new float[count];
        _starDirections = new Vector3[count];

        for (int i = 0; i < count; i++)
        {
            float z = (float)rng.NextDouble() * 2f - 1f, angle = (float)rng.NextDouble() * Mathf.PI * 2f, ring = Mathf.Sqrt(1f - z * z);
            var direction = new Vector3(ring * Mathf.Cos(angle), z, ring * Mathf.Sin(angle));
            float magnitude = Mathf.Pow((float)rng.NextDouble(), 2.6f);
            float size = Mathf.Lerp(0.0013f, 0.0048f, magnitude);
            float pick = (float)rng.NextDouble();
            Color tint = pick < 0.15f ? new Color(0.75f, 0.85f, 1f) : pick < 0.75f ? Color.white : pick < 0.92f ? new Color(1f, 0.95f, 0.8f) : new Color(1f, 0.8f, 0.6f);
            tint.a = Mathf.Lerp(0.25f, 1f, magnitude);
            _starColors[i] = tint;
            _starDirections[i] = direction;
            _twinkleSpeed[i] = Mathf.Lerp(2f, 7f, (float)rng.NextDouble());
            _twinkleOffset[i] = (float)rng.NextDouble() * 100f;

            var right = Vector3.Cross(Mathf.Abs(direction.y) > 0.99f ? Vector3.forward : Vector3.up, direction).normalized;
            var up = Vector3.Cross(direction, right);
            SetQuad(vertices, i, direction, right * size, up * size);
        }

        _starMesh = NewQuadMesh("Dawn Stars", vertices, _starVertexColors, _ => 0f, 1f);
        _starMesh.bounds = SkyBounds;
        _starTexture = PaintTexture(32, 32, "Dawn Star", (x, y) =>
        {
            float dx = (x + 0.5f) / 16f - 1f, dy = (y + 0.5f) / 16f - 1f, r2 = dx * dx + dy * dy;
            return new Color(1f, 1f, 1f, Mathf.Clamp01(Mathf.Exp(-r2 * 9f) + 0.6f * Mathf.Exp(-r2 * 60f)));
        });
        _starMaterial = NewSkyMaterial(_starTexture, true, 2990);
        _starRenderer = NewSkyRenderer("Stars", _starSphere, _starMesh, _starMaterial);
    }

    void BuildMoon()
    {
        const int size = MoonTextureSize, half = size / 2;
        _moonMesh = NewSingleQuad("Dawn Moon");
        _moonTexture = NewTexture(size, size, "Dawn Moon");
        _moonPixels = new Color32[size * size];
        _moonAlbedo = new float[size * size];
        var rng = new System.Random(2210);
        var spots = new Vector4[26];
        for (int i = 0; i < spots.Length; i++)
        {
            bool mare = i < 7;
            spots[i] = new Vector4((float)rng.NextDouble() * 1.4f - 0.7f, (float)rng.NextDouble() * 1.4f - 0.7f,
                mare ? 0.2f + 0.25f * (float)rng.NextDouble() : 0.04f + 0.08f * (float)rng.NextDouble(),
                mare ? 0.22f : 0.12f);
        }
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float px = (x + 0.5f) / half - 1f, py = (y + 0.5f) / half - 1f, albedo = 1f;
                foreach (var s in spots)
                {
                    float d = Mathf.Sqrt((px - s.x) * (px - s.x) + (py - s.y) * (py - s.y)) / s.z;
                    if (d < 1f) albedo -= s.w * (1f - d * d);
                }
                _moonAlbedo[y * size + x] = Mathf.Clamp(albedo, 0.55f, 1f);
            }
        _moonMaterial = NewSkyMaterial(_moonTexture, false, 2993);
        _moonTransform = new GameObject("Moon").transform;
        _moonTransform.SetParent(_skyRoot.transform, false);
        _moonTransform.localScale = Vector3.one * MoonSize;
        _moonRenderer = NewSkyRenderer("Disc", _moonTransform, _moonMesh, _moonMaterial);
    }

    void PaintMoon(float phase)
    {
        const int size = MoonTextureSize, half = size / 2;
        _paintedMoonPhase = phase;
        float phi = phase * Mathf.PI * 2f;
        var sunSide = new Vector3(Mathf.Sin(phi), 0f, -Mathf.Cos(phi));
        var dark = new Color(0.03f, 0.035f, 0.05f);
        var bright = new Color(0.97f, 0.96f, 0.9f);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = y * size + x;
                float px = (x + 0.5f) / half - 1f, py = (y + 0.5f) / half - 1f, r2 = px * px + py * py;
                if (r2 >= 1f) { _moonPixels[i] = new Color32(0, 0, 0, 0); continue; }
                float edge = Mathf.Clamp01((1f - Mathf.Sqrt(r2)) * 48f);
                float z = Mathf.Sqrt(1f - r2);
                float lit = Ramp(-0.04f, 0.08f, px * sunSide.x + z * sunSide.z);
                float albedo = _moonAlbedo[i] * (0.82f + 0.18f * z);
                var c = Color.Lerp(dark, bright * albedo, lit);
                c.a = edge * Mathf.Lerp(0.85f, 1f, lit);
                _moonPixels[i] = c;
            }
        _moonTexture.SetPixels32(_moonPixels);
        _moonTexture.Apply(false, false);
    }

    void BuildShootingStar()
    {
        _shootingStarMesh = NewSingleQuad("Dawn Shooting Star");
        _shootingStarTexture = PaintTexture(128, 16, "Dawn Shooting Star", (x, y) =>
        {
            float u = (x + 0.5f) / 128f, v = (y + 0.5f) / 16f * 2f - 1f;
            float a = Mathf.Pow(u, 2.2f) * Mathf.Exp(-v * v * 5f) + Mathf.Exp(-((1f - u) * (1f - u)) * 900f) * Mathf.Exp(-v * v * 3f);
            return new Color(1f, 0.97f, 0.9f, Mathf.Clamp01(a));
        });
        _shootingStarMaterial = NewSkyMaterial(_shootingStarTexture, true, 2992);
        _shootingStarRenderer = NewSkyRenderer("Shooting Star", _skyRoot.transform, _shootingStarMesh, _shootingStarMaterial);
    }

    void TickNightSky()
    {
        if (_skyRoot == null) return;
        var camera = MainCamera();
        if (camera == null) return;
        _skyRoot.transform.SetPositionAndRotation(camera.transform.position, Quaternion.identity);
        _skyRoot.transform.localScale = Vector3.one * Mathf.Min(900f, camera.farClipPlane * 0.9f);
        TickStars();
        TickMoon();
        TickShootingStar();
    }

    void TickStars()
    {
        var axis = Direction(_noonAzimuth.Value + 180f, 50f);
        _starSphere.localRotation = Quaternion.AngleAxis(_hour / 24f * 360f + _day * (360f / 365.2422f), axis);

        float level = _stars.Value ? _darkness * (1f - 0.35f * Moonlight) : 0f;
        _starRenderer.enabled = level > 0.01f;
        if (!_starRenderer.enabled) return;
        _starMaterial.SetColor(BaseColor, new Color(1f, 1f, 1f, level));

        float time = Time.unscaledTime;
        if (time < _nextTwinkle) return;
        _nextTwinkle = time + 1f / 20f;
        var rotation = _starSphere.localRotation;
        bool twinkle = _twinkle.Value;
        for (int i = 0; i < _starDirections.Length; i++)
        {
            float elevation = (rotation * _starDirections[i]).y;
            float fade = Ramp(-0.02f, 0.12f, elevation);
            float amount = twinkle ? Mathf.Lerp(0.9f, 0.55f, Ramp(0f, 0.6f, elevation)) : 0f;
            float t = time * _twinkleSpeed[i] + _twinkleOffset[i];
            float wave = Mathf.Sin(t) * 0.5f + Mathf.Sin(t * 2.31f + _twinkleOffset[i]) * 0.3f + Mathf.Sin(t * 4.7f) * 0.2f;
            var c = _starColors[i];
            c.a = (byte)(c.a * fade * (1f - amount * Mathf.Clamp01(wave * wave * 1.6f)));
            int v = i * 4;
            _starVertexColors[v] = _starVertexColors[v + 1] = _starVertexColors[v + 2] = _starVertexColors[v + 3] = c;
        }
        _starMesh.colors32 = _starVertexColors;
    }

    void TickMoon()
    {
        float level = Ramp(-1.5f, 1.5f, _moonElevation) * Ramp(-1f, -6f, _sunElevation);
        _moonRenderer.enabled = level > 0.01f;
        if (!_moonRenderer.enabled) return;

        float drift = Mathf.Abs(Mathf.DeltaAngle(_moonPhase * 360f, _paintedMoonPhase * 360f)) / 360f;
        if (_paintedMoonPhase < 0f || drift > 0.004f) PaintMoon(_moonPhase);

        var up = Mathf.Abs(_moonDirection.y) > 0.98f ? Vector3.forward : Vector3.up;
        _moonTransform.SetLocalPositionAndRotation(_moonDirection * 0.97f, Quaternion.LookRotation(_moonDirection, up));
        _moonMaterial.SetColor(BaseColor, new Color(1f, 1f, 1f, level));
    }

    void TickShootingStar()
    {
        float now = Time.unscaledTime;
        if (!_shootingStarActive && now >= _nextShootingStar)
        {
            if (_shootingStars.Value && _darkness > 0.6f) SpawnShootingStar();
            else ScheduleShootingStar();
        }
        if (!_shootingStarActive) { _shootingStarRenderer.enabled = false; return; }

        float progress = (now - _shootingStarStart) / _shootingStarDuration;
        if (progress >= 1f) { _shootingStarActive = false; _shootingStarRenderer.enabled = false; ScheduleShootingStar(); return; }

        float headAngle = _shootingStarArc * progress;
        var head = Quaternion.AngleAxis(headAngle, _shootingStarAxis) * _shootingStarFrom;
        var tail = Quaternion.AngleAxis(Mathf.Max(0f, headAngle - _shootingStarArc * 0.4f), _shootingStarAxis) * _shootingStarFrom;
        var along = (head - tail).sqrMagnitude > 1e-8f ? (head - tail).normalized : Vector3.Cross(_shootingStarAxis, _shootingStarFrom);
        var side = Vector3.Cross(along, head).normalized * 0.0026f;
        _shootingStarVertices[0] = (tail - side * 0.3f) * 0.98f;
        _shootingStarVertices[1] = (tail + side * 0.3f) * 0.98f;
        _shootingStarVertices[2] = (head + side) * 0.98f;
        _shootingStarVertices[3] = (head - side) * 0.98f;
        _shootingStarMesh.vertices = _shootingStarVertices;
        _shootingStarMesh.bounds = SkyBounds;
        _shootingStarMaterial.SetColor(BaseColor, new Color(1f, 1f, 1f, Mathf.Sin(progress * Mathf.PI)));
        _shootingStarRenderer.enabled = true;
    }

    void SpawnShootingStar()
    {
        float yaw = UnityEngine.Random.Range(0f, 360f);
        var camera = MainCamera();
        if (camera != null)
        {
            var forward = camera.transform.forward;
            yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg + UnityEngine.Random.Range(-60f, 60f);
        }
        _shootingStarFrom = Direction(yaw, UnityEngine.Random.Range(40f, 75f));
        var tangent = Vector3.Cross(_shootingStarFrom, UnityEngine.Random.onUnitSphere).normalized;
        if (tangent.y > 0f) tangent = -tangent;
        _shootingStarAxis = Vector3.Cross(_shootingStarFrom, tangent).normalized;
        _shootingStarArc = UnityEngine.Random.Range(30f, 55f);
        _shootingStarDuration = UnityEngine.Random.Range(0.9f, 1.8f);
        _shootingStarStart = Time.unscaledTime;
        _shootingStarActive = true;
    }

    void ScheduleShootingStar()
    {
        float wait = -Mathf.Log(1f - UnityEngine.Random.Range(0f, 0.999f)) * _shootingStarSeconds.Value;
        _nextShootingStar = Time.unscaledTime + Mathf.Max(2f, wait);
    }
}
