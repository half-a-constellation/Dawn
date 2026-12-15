// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using UnityEngine;

public partial class DawnPlugin
{
    const int MenuWindowId = 0x0DA7;
    const float MenuWidth = 460f, MenuIconSize = 36f, ToastSeconds = 2.5f, MaxLightDistance = 150f;
    static readonly string[] ClockModes = { "Cycle", "Real clock" };
    static readonly string[] AuroraModes = { "Sometimes", "Every night", "Off" };
    static readonly string[] PipelineModes = { "Forward", "Forward+" };

    bool _menuOpen, _restoreWriting, _cursorVisible;
    CursorLockMode _cursorLock;
    Rect _menuRect = new Rect(40f, 40f, MenuWidth, 10f);
    Vector2 _menuScroll;
    float _menuScale = 1f, _menuContentHeight = 2000f, _toastUntil;
    readonly Dictionary<string, float> _slides = new Dictionary<string, float>();
    Texture2D _menuIcon;
    GUIStyle _panel, _shadow, _title, _chip, _section, _label, _value, _body, _note, _row, _button, _buttonShadow,
        _switchOff, _switchOn, _knob, _segmentTrack, _segmentThumb, _segmentText, _segmentTextOn,
        _sliderTrack, _sliderFill, _sliderThumb, _scrollbar;

    void ToggleMenu()
    {
        if (_menuOpen) CloseMenu();
        else if (_inWorld) OpenMenu();
        else _toastUntil = Time.unscaledTime + ToastSeconds;
    }

    void OpenMenu()
    {
        _menuOpen = true;
        _cursorLock = Cursor.lockState;
        _cursorVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        SetWriting(true);
    }

    void CloseMenu()
    {
        if (!_menuOpen) return;
        _menuOpen = false;
        if (_draggingTime) EndTimeDrag();
        Cursor.lockState = _cursorLock;
        Cursor.visible = _cursorVisible;
        SetWriting(false);
    }

    void SetWriting(bool on)
    {
        try
        {
            var tasks = MonoSingleton<TaskManager>.I;
            if (tasks == null) return;
            if (on)
            {
                _restoreWriting = !tasks.IsWriting;
                if (_restoreWriting) tasks.IsWriting = true;
            }
            else if (_restoreWriting)
            {
                tasks.IsWriting = false;
                _restoreWriting = false;
            }
        }
        catch (Exception e) { Logger.LogWarning("Input lock: " + e.Message); }
    }

    void EndTimeDrag()
    {
        _draggingTime = false;
        SetHour(_hour);
    }

    void OnGUI()
    {
        bool toast = Time.unscaledTime < _toastUntil;
        if (!_menuOpen && !toast) return;
        if (_panel == null || _panel.normal.background == null) BuildStyles();
        _menuScale = Mathf.Max(1f, Screen.height / 1080f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(_menuScale, _menuScale, 1f));
        if (toast) DrawToast();
        if (!_menuOpen) return;
        if (_draggingTime && !Input.GetMouseButton(0)) EndTimeDrag();
        GUI.Box(new Rect(_menuRect.x, _menuRect.y + 6f, _menuRect.width, _menuRect.height), GUIContent.none, _shadow);
        _menuRect = GUILayout.Window(MenuWindowId, _menuRect, DrawMenu, GUIContent.none, _panel, GUILayout.Width(MenuWidth));
    }

    void DrawToast()
    {
        var content = new GUIContent("Enter a world first");
        var size = _label.CalcSize(content);
        var box = new Rect((Screen.width / _menuScale - size.x - 40f) / 2f, 24f, size.x + 40f, 54f);
        GUI.Box(new Rect(box.x, box.y + 5f, box.width, box.height), GUIContent.none, _shadow);
        GUI.Box(box, GUIContent.none, _panel);
        GUI.Label(new Rect(box.x + 20f, box.y + 12f, size.x, 30f), content, _label);
    }

    void DrawMenu(int id)
    {
        DrawHeader();
        float available = Screen.height / _menuScale - 140f;
        _menuScroll = GUILayout.BeginScrollView(_menuScroll, false, false, GUIStyle.none, _scrollbar, GUIStyle.none,
            GUILayout.Height(Mathf.Min(_menuContentHeight, available)));
        GUILayout.BeginVertical();
        if (_failed) GUILayout.Label("Dawn hit an error and turned itself off. See BepInEx/LogOutput.log.", _body);
        SwitchRow("Enabled", _enabled);
        BeginRow("Rendering");
        int pipeline = Segmented("pipeline", (int)_pipelineMode.Value, PipelineModes);
        if (pipeline != (int)_pipelineMode.Value) _pipelineMode.Value = (PipelineMode)pipeline;
        EndRow();
        GUILayout.Label("Floor lighting is unavailable on Forward. The High preset in the game automatically uses Forward+.", _note);
        DrawTime();
        DrawSky();
        DrawSeasons();
        DrawLights();
        GUILayout.EndVertical();
        if (Event.current.type == EventType.Repaint) _menuContentHeight = GUILayoutUtility.GetLastRect().height;
        GUILayout.EndScrollView();
        GUI.DragWindow(new Rect(0f, 0f, MenuWidth, 64f));
    }

    void DrawHeader()
    {
        GUILayout.BeginHorizontal(GUILayout.Height(MenuIconSize));
        var iconRect = GUILayoutUtility.GetRect(MenuIconSize, MenuIconSize, GUILayout.Width(MenuIconSize), GUILayout.Height(MenuIconSize));
        if (_menuIcon != null) GUI.DrawTexture(iconRect, _menuIcon);
        GUILayout.Space(10f);
        Centered(() => GUILayout.Label("Dawn", _title));
        GUILayout.Space(10f);
        Centered(() => GUILayout.Label($"v{Info.Metadata.Version}", _chip));
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        GUILayout.Space(6f);
    }

    static void Centered(Action draw)
    {
        GUILayout.BeginVertical();
        GUILayout.FlexibleSpace();
        draw();
        GUILayout.FlexibleSpace();
        GUILayout.EndVertical();
    }

    void DrawTime()
    {
        Section("Time");
        GUI.enabled = _active;
        GUILayout.BeginVertical(_row);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Time of day", _label);
        GUILayout.FlexibleSpace();
        GUILayout.Label(Hhmm(_hour), _value);
        GUILayout.EndHorizontal();
        float hour = Slider(_hour, 0f, 24f);
        if (Mathf.Abs(hour - _hour) > 0.0001f)
        {
            _draggingTime = true;
            SetHour(hour);
        }
        GUILayout.Space(10f);
        float noon = Mathf.Repeat(_sunrise.Value + Mathf.Repeat(_sunset.Value - _sunrise.Value, 24f) * 0.5f, 24f);
        GUILayout.BeginHorizontal();
        if (RaisedButton("Sunrise")) SetHour(_sunrise.Value);
        if (RaisedButton("Noon")) SetHour(noon);
        if (RaisedButton("Sunset")) SetHour(_sunset.Value);
        if (RaisedButton("Midnight")) SetHour(noon + 12f);
        GUILayout.EndHorizontal();
        GUILayout.Space(8f);
        GUILayout.EndVertical();
        GUILayout.Space(6f);

        BeginRow("Freeze time");
        bool frozen = Switch("freeze", _frozen);
        if (frozen != _frozen)
        {
            _frozen = frozen;
            if (!frozen) SetHour(_hour);
        }
        EndRow();
        GUI.enabled = true;

        BeginRow("Clock");
        int mode = Segmented("clock", (int)_mode.Value, ClockModes);
        if (mode != (int)_mode.Value)
        {
            _mode.Value = (TimeMode)mode;
            _realClockShift = 0f;
        }
        EndRow();

        BeginRow("Day length");
        float minutes = _cycleMinutes.Value, step = minutes > 10f ? 4f : 1f;
        if (RaisedButton("-", GUILayout.Width(36f))) _cycleMinutes.Value = Mathf.Max(1f, minutes - step);
        GUILayout.Label($"{minutes:0} min", _value, GUILayout.Width(76f));
        if (RaisedButton("+", GUILayout.Width(36f))) _cycleMinutes.Value = Mathf.Min(1440f, minutes + step);
        EndRow();
    }

    void DrawSky()
    {
        Section("Sky");
        SwitchRow("Stars", _stars);
        SwitchRow("Stars Twinkle", _twinkle);
        SwitchRow("Shooting stars", _shootingStars);
        BeginRow("Aurora");
        int aurora = Segmented("aurora", (int)_aurora.Value, AuroraModes);
        if (aurora != (int)_aurora.Value) _aurora.Value = (AuroraMode)aurora;
        EndRow();
    }

    void DrawSeasons()
    {
        Section("Seasons");
        SwitchRow("Snowfall", _snowfallEnabled);
        SwitchRow("Snow covered ground", _groundSnowEnabled);
        SwitchRow("Snow covered plants", _plantSnowEnabled);
    }

    void DrawLights()
    {
        Section("Lights");
        SwitchRow("Lamp glow", _lampGlow);
        SwitchRow("Street, table and side lamps give light", _lampLights);
        SwitchRow("String lights give light", _stringLightsEnabled);
        GUILayout.BeginVertical(_row);
        GUILayout.BeginHorizontal();
        GUILayout.Label("Light render distance", _label);
        GUILayout.FlexibleSpace();
        float distance = _lightDistance.Value;
        GUILayout.Label(distance > 0f ? $"{distance:0} m" : "Unlimited", _value);
        GUILayout.EndHorizontal();
        float picked = Mathf.Round(Slider(distance > 0f ? distance : MaxLightDistance, 10f, MaxLightDistance));
        float stored = picked >= MaxLightDistance ? 0f : picked;
        if (stored != distance) _lightDistance.Value = stored;
        GUILayout.Space(6f);
        GUILayout.EndVertical();
    }

    void Section(string title)
    {
        GUILayout.Space(10f);
        GUILayout.Label(title, _section);
        GUILayout.Space(6f);
    }

    void BeginRow(string label)
    {
        GUILayout.BeginHorizontal(_row);
        GUILayout.Label(label, _label);
        GUILayout.FlexibleSpace();
    }

    static void EndRow()
    {
        GUILayout.EndHorizontal();
        GUILayout.Space(6f);
    }

    void SwitchRow(string label, ConfigEntry<bool> entry)
    {
        BeginRow(label);
        bool value = Switch(label, entry.Value);
        if (value != entry.Value) entry.Value = value;
        EndRow();
    }

    bool Switch(string key, bool on)
    {
        var rect = GUILayoutUtility.GetRect(52f, 30f, GUILayout.Width(52f), GUILayout.Height(30f));
        if (GUI.Button(rect, GUIContent.none, GUIStyle.none)) on = !on;
        if (Event.current.type != EventType.Repaint) return on;
        float t = Slide(key, on ? 1f : 0f);
        _switchOff.Draw(rect, false, false, false, false);
        var color = GUI.color;
        GUI.color = new Color(color.r, color.g, color.b, color.a * t);
        _switchOn.Draw(rect, false, false, false, false);
        GUI.color = color;
        _knob.Draw(new Rect(rect.x + 4f + t * (rect.width - 30f), rect.y + 4f, 22f, 22f), false, false, false, false);
        return on;
    }

    int Segmented(string key, int index, string[] options)
    {
        float width = 0f;
        foreach (var option in options) width = Mathf.Max(width, _segmentText.CalcSize(new GUIContent(option)).x + 24f);
        float total = width * options.Length + 8f;
        var rect = GUILayoutUtility.GetRect(total, 34f, GUILayout.Width(total), GUILayout.Height(34f));
        for (int i = 0; i < options.Length; i++)
            if (GUI.Button(SegmentRect(rect, width, i), GUIContent.none, GUIStyle.none)) index = i;
        if (Event.current.type != EventType.Repaint) return index;
        _segmentTrack.Draw(rect, false, false, false, false);
        _segmentThumb.Draw(SegmentRect(rect, width, Slide(key, index)), false, false, false, false);
        for (int i = 0; i < options.Length; i++)
            (i == index ? _segmentTextOn : _segmentText).Draw(SegmentRect(rect, width, i), new GUIContent(options[i]), false, false, false, false);
        return index;
    }

    static Rect SegmentRect(Rect track, float width, float slot) => new Rect(track.x + 4f + slot * width, track.y + 4f, width, track.height - 8f);

    float Slider(float value, float min, float max)
    {
        var rect = GUILayoutUtility.GetRect(100f, 22f, GUILayout.ExpandWidth(true), GUILayout.Height(22f));
        if (Event.current.type == EventType.Repaint)
        {
            var track = new Rect(rect.x, rect.y + 7f, rect.width, 8f);
            _sliderTrack.Draw(track, false, false, false, false);
            float fill = 11f + Mathf.InverseLerp(min, max, value) * (rect.width - 22f);
            _sliderFill.Draw(new Rect(track.x, track.y, Mathf.Max(8f, fill), track.height), false, false, false, false);
        }
        return GUI.HorizontalSlider(rect, value, min, max, GUIStyle.none, _sliderThumb);
    }

    bool RaisedButton(string text, params GUILayoutOption[] options)
    {
        var all = new List<GUILayoutOption>(options) { GUILayout.Height(30f) };
        var rect = GUILayoutUtility.GetRect(new GUIContent(text), _button, all.ToArray());
        if (Event.current.type == EventType.Repaint) _buttonShadow.Draw(new Rect(rect.x, rect.y + 3f, rect.width, rect.height), false, false, false, false);
        return GUI.Button(rect, text, _button);
    }

    float Slide(string key, float target)
    {
        if (!_slides.TryGetValue(key, out float value)) value = target;
        value = Mathf.Lerp(value, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 14f));
        if (Mathf.Abs(value - target) < 0.001f) value = target;
        _slides[key] = value;
        return value;
    }

    void BuildStyles()
    {
        Color ink = Hex("#4a2f36"), plum = Hex("#744f58"), cream = Hex("#f3ece1"), paper = Hex("#f8f2e9"), well = Hex("#ede3d6");
        _menuIcon = LoadIcon((int)MenuIconSize);
        _panel = Surface(Rounded(20, 3, cream, plum), 20);
        _panel.onNormal.background = _panel.normal.background;
        _panel.padding = new RectOffset(20, 20, 16, 16);
        _shadow = Surface(Rounded(20, 0, ink, ink), 20);
        _title = Text(21, ink);
        _chip = Text(13, ink);
        _chip.normal.background = Rounded(11, 2, paper, plum);
        _chip.border = new RectOffset(11, 11, 11, 11);
        _chip.padding = new RectOffset(10, 10, 0, 0);
        _chip.alignment = TextAnchor.MiddleCenter;
        _chip.fixedHeight = 24f;
        _section = Text(15, plum);
        _label = Text(15, ink);
        _label.alignment = TextAnchor.MiddleLeft;
        _label.fixedHeight = 30f;
        _value = Text(15, plum);
        _value.alignment = TextAnchor.MiddleCenter;
        _value.fixedHeight = 30f;
        _body = Text(14, plum, wrap: true);
        _body.margin = new RectOffset(0, 0, 0, 8);
        _note = new GUIStyle(_body) { padding = new RectOffset(14, 14, 0, 0) };
        _row = Surface(Rounded(14, 0, well, well), 14);
        _row.padding = new RectOffset(14, 14, 6, 6);
        _button = Button(paper, well, Hex("#e9dfd1"), plum, ink);
        _buttonShadow = Surface(Rounded(12, 0, plum, plum), 12);
        _switchOff = Surface(Rounded(14, 3, Hex("#c9b5aa"), plum), 14);
        _switchOn = Surface(Rounded(14, 3, Hex("#b3d17f"), plum), 14);
        _knob = Surface(Rounded(10, 2, paper, plum), 10);
        _segmentTrack = Surface(Rounded(12, 0, Hex("#e6dacb"), Hex("#e6dacb")), 12);
        _segmentThumb = Surface(Rounded(9, 2, paper, plum), 9);
        _segmentText = Text(14, plum);
        _segmentText.alignment = TextAnchor.MiddleCenter;
        _segmentTextOn = Text(14, ink);
        _segmentTextOn.alignment = TextAnchor.MiddleCenter;
        _sliderTrack = Surface(Rounded(4, 2, Hex("#e9dfd1"), plum), 4);
        _sliderFill = Surface(Rounded(4, 2, Hex("#eec295"), plum), 4);
        _sliderThumb = Surface(Rounded(11, 3, paper, plum), 11);
        _sliderThumb.fixedWidth = 22f;
        _sliderThumb.fixedHeight = 22f;
        _scrollbar = Surface(Rounded(6, 2, Hex("#e9dfd1"), plum), 6);
        _scrollbar.name = "DawnScrollbar";
        _scrollbar.fixedWidth = 12f;
        _scrollbar.margin = new RectOffset(8, 0, 0, 0);
        var scrollThumb = Surface(Rounded(6, 2, Hex("#eec295"), plum), 6);
        scrollThumb.name = _scrollbar.name + "thumb";
        scrollThumb.padding = new RectOffset(0, 0, 20, 20);
        var skinStyles = new List<GUIStyle>(Array.FindAll(GUI.skin.customStyles, style => !style.name.StartsWith(_scrollbar.name)))
        {
            _scrollbar, scrollThumb,
            new GUIStyle { name = _scrollbar.name + "upbutton" },
            new GUIStyle { name = _scrollbar.name + "downbutton" }
        };
        GUI.skin.customStyles = skinStyles.ToArray();
    }

    static Color Hex(string hex)
    {
        ColorUtility.TryParseHtmlString(hex, out var color);
        return color;
    }

    static Texture2D Rounded(int radius, int edge, Color fill, Color line)
    {
        int size = radius * 2 + 2;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontUnloadUnusedAsset
        };
        float center = size / 2f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(Mathf.Abs(x + 0.5f - center) - 1f, 0f);
                float dy = Mathf.Max(Mathf.Abs(y + 0.5f - center) - 1f, 0f);
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                var color = Color.Lerp(line, fill, Mathf.Clamp01(radius - edge - distance + 0.5f));
                color.a *= Mathf.Clamp01(radius - distance + 0.5f);
                texture.SetPixel(x, y, color);
            }
        texture.Apply();
        return texture;
    }

    static GUIStyle Surface(Texture2D background, int radius) =>
        new GUIStyle { normal = { background = background }, border = new RectOffset(radius, radius, radius, radius) };

    static GUIStyle Text(int size, Color color, bool wrap = false)
    {
        var style = new GUIStyle(GUI.skin.label)
        {
            fontSize = size,
            fontStyle = FontStyle.Bold,
            wordWrap = wrap,
            padding = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0)
        };
        style.normal.textColor = color;
        return style;
    }

    static GUIStyle Button(Color normal, Color hover, Color active, Color line, Color ink)
    {
        var style = new GUIStyle
        {
            fontSize = 14,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            border = new RectOffset(12, 12, 12, 12),
            padding = new RectOffset(12, 12, 0, 0),
            margin = new RectOffset(3, 3, 0, 3)
        };
        style.normal.background = style.focused.background = Rounded(12, 3, normal, line);
        style.hover.background = Rounded(12, 3, hover, line);
        style.active.background = Rounded(12, 3, active, line);
        style.normal.textColor = style.hover.textColor = style.active.textColor = style.focused.textColor = ink;
        return style;
    }

    static Texture2D LoadIcon(int size)
    {
        using var stream = typeof(DawnPlugin).Assembly.GetManifestResourceStream("Dawn.icon.png");
        if (stream == null) return null;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!source.LoadImage(bytes.ToArray())) return null;

        int samples = Mathf.CeilToInt((float)source.width / size) * 2;
        var icon = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float r = 0f, g = 0f, b = 0f, a = 0f;
                for (int j = 0; j < samples; j++)
                    for (int i = 0; i < samples; i++)
                    {
                        var c = source.GetPixelBilinear((x + (i + 0.5f) / samples) / size, (y + (j + 0.5f) / samples) / size);
                        r += c.r * c.a; g += c.g * c.a; b += c.b * c.a; a += c.a;
                    }
                icon.SetPixel(x, y, a > 0f ? new Color(r / a, g / a, b / a, a / (samples * samples)) : Color.clear);
            }
        icon.Apply();
        Destroy(source);
        return icon;
    }
}
