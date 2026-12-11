// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Generic;
using UnityEngine;

public partial class DawnPlugin
{
    class SwappedSlot
    {
        public Renderer Renderer;
        public int Slot;
        public Material Original;
    }

    class GlassBulb
    {
        public Material Material;
        public Color Emissive, Hot;
        public bool AlwaysGlow;
    }

    class Halo
    {
        public Vector3 Position;
        public float Size;
        public Color Color;
        public bool Cut, Standing;
    }

    static readonly int EmissiveColor = Shader.PropertyToID("_Emissive_Color");
    static readonly Color LighthouseColor = new Color(1f, 0.82f, 0.3f);
    const int MaxHalos = 600;
    // String bulb is the .. well, string bulb. Lighthouse is the lighthouse lighting and Planet refers to the planets hanging in the stargazing kind of building in the hill
    const float StringBulbHalo = 0.16f, StandingHaloOffset = 0.9f, PlanetHaloScale = 2f, PlanetHaloAlpha = 0.35f;
    const float LighthouseBeamLength = 60f, LighthouseBeamWidth = 3.5f, LighthouseBeamSpeed = 36f;

    readonly Dictionary<Material, Color> _instancedBulbs = new Dictionary<Material, Color>();
    readonly Dictionary<Material, Material> _glassClones = new Dictionary<Material, Material>();
    readonly List<GlassBulb> _glassBulbs = new List<GlassBulb>();
    readonly List<SwappedSlot> _swappedSlots = new List<SwappedSlot>();
    readonly List<Halo> _halos = new List<Halo>();
    GameObject _haloObject;
    Mesh _haloMesh;
    Material _haloMaterial;
    MeshRenderer _haloRenderer;
    Texture2D _haloTexture;
    Vector3[] _haloVertices;
    float _appliedGlow = -1f, _nextHaloUpdate;
    readonly Vector3[] _beamVertices = new Vector3[8];
    Transform _lighthouseBeam;
    Mesh _beamMesh;
    Material _beamMaterial;
    Texture2D _beamTexture;

    static string BaseName(string name) => name.Replace(" (Instance)", "");

    void AddInstancedBulb(Material material)
    {
        if (material == null || _instancedBulbs.ContainsKey(material) || !material.HasProperty(EmissiveColor)) return;
        _instancedBulbs[material] = material.GetColor(EmissiveColor);
    }

    bool SwapInGlowMaterials(Renderer renderer, LampModel model)
    {
        var materials = renderer.sharedMaterials;
        bool changed = false;
        for (int i = 0; i < materials.Length; i++)
        {
            var original = materials[i];
            if (original == null || BaseName(original.name) != model.Glass || !original.HasProperty(EmissiveColor)) continue;
            _swappedSlots.Add(new SwappedSlot { Renderer = renderer, Slot = i, Original = original });
            materials[i] = GlassClone(original, HotColor(model.Kind), model.Kind == LampKind.Mushroom || model.Kind == LampKind.Crystal);
            changed = true;
        }
        if (changed) renderer.sharedMaterials = materials;
        return changed;
    }

    void SwapInPlanetGlow(Renderer renderer)
    {
        var materials = renderer.sharedMaterials;
        for (int i = 0; i < materials.Length; i++)
        {
            var original = materials[i];
            if (original == null || !original.HasProperty(EmissiveColor) || !original.HasProperty(BaseColor)) continue;
            _swappedSlots.Add(new SwappedSlot { Renderer = renderer, Slot = i, Original = original });
            materials[i] = GlassClone(original, original.GetColor(BaseColor), false);
        }
        renderer.sharedMaterials = materials;
        if (materials.Length == 0 || materials[0] == null || !materials[0].HasProperty(BaseColor)) return;
        var tint = materials[0].GetColor(BaseColor);
        tint.a = PlanetHaloAlpha;
        var bounds = renderer.bounds;
        AddHalo(bounds.center, Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z) * PlanetHaloScale, tint: tint);
    }

    Material GlassClone(Material original, Color hot, bool AlwaysGlow)
    {
        if (_glassClones.TryGetValue(original, out var clone)) return clone;
        clone = new Material(original) { name = "Dawn " + BaseName(original.name) };
        _glassClones[original] = clone;
        _glassBulbs.Add(new GlassBulb { Material = clone, Emissive = original.GetColor(EmissiveColor), Hot = hot, AlwaysGlow = AlwaysGlow });
        return clone;
    }

    static Color HotColor(LampKind kind) =>
        kind == LampKind.Lighthouse ? LighthouseColor : kind == LampKind.Mushroom ? MushroomGlowColor : kind == LampKind.Crystal ? CrystalGlowColor : BulbHotColor;

    void TickGlow(float glow)
    {
        if (Mathf.Abs(glow - _appliedGlow) <= 0.003f) return;
        _appliedGlow = glow;
        float amount = Mathf.Clamp01(glow);
        foreach (var bulb in _instancedBulbs)
            if (bulb.Key != null) bulb.Key.SetColor(EmissiveColor, Color.Lerp(bulb.Value, BulbHotColor, amount));
        foreach (var bulb in _glassBulbs)
            if (bulb.Material != null) bulb.Material.SetColor(EmissiveColor, Color.Lerp(bulb.Emissive, bulb.Hot, bulb.AlwaysGlow ? 1f : amount));
    }

    void AddHalo(Vector3 position, float size, bool cut = false, bool standing = false, Color? tint = null)
    {
        if (_halos.Count < MaxHalos) _halos.Add(new Halo { Position = position, Size = size, Color = tint ?? LampColor, Cut = cut, Standing = standing });
    }

    Color32[] HaloColors()
    {
        var colors = new Color32[_halos.Count * 4];
        for (int i = 0; i < colors.Length; i++) colors[i] = _halos[i / 4].Color;
        return colors;
    }

    void BuildHalos()
    {
        if (_halos.Count == 0 || _particleShader == null) return;
        _haloVertices = new Vector3[_halos.Count * 4];
        _haloMesh = NewQuadMesh("Dawn Halos", _haloVertices, HaloColors(), i => _halos[i].Cut ? 0.505f : 0.005f, 0.49f);
        _haloTexture = PaintTexture(128, 64, "Dawn Halo", (x, y) =>
        {
            float dx = (x % 64 + 0.5f) / 32f - 1f, dy = (y + 0.5f) / 32f - 1f, r2 = dx * dx + dy * dy;
            float a = Mathf.Clamp01(0.55f * Mathf.Exp(-r2 * 5f) + 0.45f * Mathf.Exp(-r2 * 40f)) * Ramp(1f, 0.8f, Mathf.Sqrt(r2));
            if (x >= 64) a *= Ramp(0.25f, 0.15f, dy);
            return new Color(1f, 1f, 1f, a);
        });
        _haloMaterial = NewSkyMaterial(_haloTexture, true, 3050);
        _haloObject = new GameObject("Dawn Halos");
        _haloRenderer = NewSkyRenderer("Halos", _haloObject.transform, _haloMesh, _haloMaterial);
    }

    void BuildLighthouseBeam(Vector3 position)
    {
        if (_particleShader == null) return;
        var colors = new Color32[_beamVertices.Length];
        for (int i = 0; i < colors.Length; i++) colors[i] = LighthouseColor;
        _beamMesh = NewQuadMesh("Dawn Lighthouse Beam", _beamVertices, colors, _ => 0f, 1f);
        _beamTexture = PaintTexture(32, 128, "Dawn Lighthouse Beam", (x, y) =>
        {
            float across = (x + 0.5f) / 16f - 1f, along = (y + 0.5f) / 128f, spread = Mathf.Lerp(0.15f, 1f, along);
            float a = 0.6f * Mathf.Exp(-across * across / (spread * spread) * 4f) * Mathf.Pow(1f - along, 1.5f);
            return new Color(1f, 1f, 1f, a);
        });
        _beamMaterial = NewSkyMaterial(_beamTexture, true, 3040);
        var renderer = NewSkyRenderer("Lighthouse Beam", _lampRoot.transform, _beamMesh, _beamMaterial);
        renderer.enabled = true;
        _lighthouseBeam = renderer.transform;
        _lighthouseBeam.position = position;
        _lighthouseBeam.gameObject.SetActive(false);
    }

    void TeardownGlow()
    {
        foreach (var bulb in _instancedBulbs)
            if (bulb.Key != null) bulb.Key.SetColor(EmissiveColor, bulb.Value);
        _instancedBulbs.Clear();
        foreach (var s in _swappedSlots)
        {
            if (s.Renderer == null) continue;
            var materials = s.Renderer.sharedMaterials;
            if (s.Slot < materials.Length) materials[s.Slot] = s.Original;
            s.Renderer.sharedMaterials = materials;
        }
        _swappedSlots.Clear();
        foreach (var clone in _glassClones.Values) if (clone != null) Destroy(clone);
        _glassClones.Clear();
        _glassBulbs.Clear();
        _halos.Clear();
        if (_haloObject != null) Destroy(_haloObject);
        _haloObject = null;
        DestroyAll(_haloMesh, _haloMaterial, _haloTexture);
        _haloMesh = null;
        _haloMaterial = null;
        _haloTexture = null;
        _haloRenderer = null;
        DestroyAll(_beamMesh, _beamMaterial, _beamTexture);
        _beamMesh = null;
        _beamMaterial = null;
        _beamTexture = null;
        _lighthouseBeam = null;
    }

    void TickHalos()
    {
        if (_haloRenderer == null) return;
        float level = Mathf.Clamp01(_appliedGlow);
        _haloRenderer.enabled = level > 0.01f;
        if (!_haloRenderer.enabled) return;
        var color = Color.white;
        color.a = Mathf.Min(1f, level * 0.8f);
        _haloMaterial.SetColor(BaseColor, color);

        float now = Time.unscaledTime;
        if (now < _nextHaloUpdate) return;
        _nextHaloUpdate = now + 1f / 30f;
        var camera = MainCamera();
        if (camera == null) return;
        var eye = camera.transform.position;
        var right = camera.transform.right;
        var up = camera.transform.up;
        for (int i = 0; i < _halos.Count; i++)
        {
            var halo = _halos[i];
            if (halo.Standing)
            {
                var flat = new Vector3(eye.x - halo.Position.x, 0f, eye.z - halo.Position.z);
                float reach = flat.magnitude;
                var facing = reach > 0.001f ? flat / reach : Vector3.forward;
                var side = new Vector3(-facing.z, 0f, facing.x) * (halo.Size * 0.5f);
                SetQuad(_haloVertices, i, halo.Position + facing * Mathf.Min(StandingHaloOffset, reach * 0.5f), side, Vector3.up * (halo.Size * 0.5f));
                continue;
            }
            var toEye = eye - halo.Position;
            float distance = toEye.magnitude;
            var center = halo.Position + toEye / Mathf.Max(0.001f, distance) * Mathf.Min(halo.Size * 0.5f, distance * 0.5f);
            float size = halo.Size * 0.5f;
            SetQuad(_haloVertices, i, center, right * size, up * size);
        }
        _haloMesh.vertices = _haloVertices;
        _haloMesh.RecalculateBounds();
    }

    void TickLighthouseBeam()
    {
        if (_lighthouseBeam == null) return;
        float level = Mathf.Clamp01(_appliedGlow);
        _lighthouseBeam.gameObject.SetActive(level > 0.01f);
        if (level <= 0.01f) return;
        var color = Color.white;
        color.a = level;
        _beamMaterial.SetColor(BaseColor, color);
        _lighthouseBeam.localRotation = Quaternion.Euler(0f, Time.unscaledTime * LighthouseBeamSpeed, 0f);
        var camera = MainCamera();
        if (camera == null) return;
        var eye = _lighthouseBeam.InverseTransformPoint(camera.transform.position);
        for (int i = 0; i < 2; i++)
        {
            var along = (i == 0 ? Vector3.forward : Vector3.back) * (LighthouseBeamLength * 0.5f);
            var side = Vector3.Cross(along, eye - along).normalized * (LighthouseBeamWidth * 0.5f);
            SetQuad(_beamVertices, i, along, side, along);
        }
        _beamMesh.vertices = _beamVertices;
        _beamMesh.RecalculateBounds();
    }
}
