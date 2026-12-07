// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using BepInEx.Configuration;
using UnityEngine;

public partial class DawnPlugin
{
    const double SynodicMonth = 29.530588853;
    static readonly DateTime KnownNewMoon = new DateTime(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc);

    ConfigEntry<TimeMode> _mode;
    ConfigEntry<float> _cycleMinutes, _startHour, _clockOffset, _sunrise, _sunset, _moonCycleDays, _noonElevation, _noonAzimuth;

    float _hour, _realClockShift, _moonPhase, _moonIllumination;
    int _day;
    bool _frozen, _draggingTime;
    float _sunElevation, _sunAzimuth, _moonElevation, _moonAzimuth;
    float _darkness, _moonUp;
    Vector3 _sunDirection, _moonDirection;

    float Moonlight => _moonIllumination * _moonUp;

    void BindTime()
    {
        _mode          = Config.Bind("Time", "Mode", TimeMode.Cycle, "Cycle = accelerated day. RealClock = follows your computer's clock.");
        _cycleMinutes  = Config.Bind("Time", "CycleMinutes", 24f, "Real minutes for one full day in Cycle mode.");
        _startHour     = Config.Bind("Time", "StartHour", 9f, "Hour of day when the world loads in Cycle mode (0 to 24).");
        _clockOffset   = Config.Bind("Time", "ClockOffsetHours", 0f, "Hours added to your clock in RealClock mode.");
        _sunrise       = Config.Bind("Time", "Sunrise", 6.5f, "Hour the sun rises.");
        _sunset        = Config.Bind("Time", "Sunset", 19f, "Hour the sun sets.");
        _moonCycleDays = Config.Bind("Time", "MoonCycleDays", 8f, "In-game days for a full moon cycle in Cycle mode. RealClock uses the real moon.");
        _noonElevation = Config.Bind("Time", "NoonElevation", 70f, "Height of the sun at noon in degrees (20 to 85).");
        _noonAzimuth   = Config.Bind("Time", "SunAzimuth", 180f, "Compass direction of the noon sun in degrees. Sunrise is 90 degrees to the left of it.");
    }

    void SetupClock()
    {
        _day = 0;
        _realClockShift = 0f;
        _hour = _mode.Value == TimeMode.RealClock ? RealHour() : _startHour.Value;
    }

    float RealHour() => (float)DateTime.Now.AddHours(_clockOffset.Value).TimeOfDay.TotalHours;

    void SetHour(float hour)
    {
        _hour = Mathf.Repeat(hour, 24f);
        if (_mode.Value != TimeMode.RealClock) return;
        _realClockShift = Mathf.Repeat(_hour - RealHour() + 12f, 24f) - 12f;
    }

    void TickClock()
    {
        bool hold = _frozen || _draggingTime;
        if (_mode.Value == TimeMode.RealClock)
        {
            var now = DateTime.Now.AddHours(_clockOffset.Value + _realClockShift);
            if (!hold) _hour = (float)now.TimeOfDay.TotalHours;
            _day = (int)(now.Date - new DateTime(2000, 1, 1)).TotalDays;
            double days = (DateTime.UtcNow.AddHours(_clockOffset.Value + _realClockShift) - KnownNewMoon).TotalDays;
            _moonPhase = (float)(days / SynodicMonth % 1.0);
        }
        else
        {
            if (!hold)
            {
                _hour += Time.unscaledDeltaTime * 24f / (_cycleMinutes.Value * 60f);
                while (_hour >= 24f) { _hour -= 24f; _day++; }
            }
            _moonPhase = Mathf.Repeat((_day + _hour / 24f) / _moonCycleDays.Value, 1f);
        }
        _moonIllumination = (1f - Mathf.Cos(_moonPhase * 2f * Mathf.PI)) * 0.5f;

        float sunAngle = SunHourAngle(_hour);
        _sunElevation = _noonElevation.Value * Mathf.Cos(sunAngle * Mathf.Deg2Rad);
        _sunAzimuth = _noonAzimuth.Value + sunAngle;
        _sunDirection = Direction(_sunAzimuth, _sunElevation);

        float moonAngle = sunAngle + 180f;
        _moonElevation = _noonElevation.Value * 0.9f * Mathf.Cos(moonAngle * Mathf.Deg2Rad);
        _moonAzimuth = _noonAzimuth.Value + moonAngle;
        _moonDirection = Direction(_moonAzimuth, _moonElevation);

        _darkness = Ramp(-2f, -12f, _sunElevation);
        _moonUp = Ramp(-1f, 6f, _moonElevation);
    }

    float SunHourAngle(float hour)
    {
        float dayLength = Mathf.Clamp(Mathf.Repeat(_sunset.Value - _sunrise.Value, 24f), 1f, 23f);
        float sinceSunrise = Mathf.Repeat(hour - _sunrise.Value, 24f);
        if (sinceSunrise <= dayLength) return -90f + 180f * sinceSunrise / dayLength;
        return 90f + 180f * (sinceSunrise - dayLength) / (24f - dayLength);
    }
}
