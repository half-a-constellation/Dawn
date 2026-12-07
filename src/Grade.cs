// SPDX-License-Identifier: AGPL-3.0-or-later
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public partial class DawnPlugin
{
    GameObject _gradeObject;
    Volume _gradeVolume;
    VolumeProfile _gradeProfile;

    void SetupGrade()
    {
        _gradeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        _gradeProfile.name = "Dawn Night";

        var adjust = _gradeProfile.Add<ColorAdjustments>(true);
        adjust.postExposure.value = 0f;
        adjust.contrast.value = 10f;
        adjust.hueShift.value = 0f;
        adjust.saturation.value = -12f;
        adjust.colorFilter.value = Color.Lerp(Color.white, new Color(0.8f, 0.87f, 1f), 0.5f);

        var split = _gradeProfile.Add<SplitToning>(true);
        split.shadows.value = new Color(0.32f, 0.42f, 0.72f);
        split.highlights.value = new Color(0.5f, 0.5f, 0.5f);
        split.balance.value = -25f;

        var mixer = _gradeProfile.Add<ChannelMixer>(true);
        mixer.redOutRedIn.value = 92f;
        mixer.redOutGreenIn.value = 0f;
        mixer.redOutBlueIn.value = 0f;
        mixer.greenOutRedIn.value = 0f;
        mixer.greenOutGreenIn.value = 100f;
        mixer.greenOutBlueIn.value = 0f;
        mixer.blueOutRedIn.value = 0f;
        mixer.blueOutGreenIn.value = 0f;
        mixer.blueOutBlueIn.value = 100f;

        var vignette = _gradeProfile.Add<Vignette>(true);
        vignette.color.value = Color.black;
        vignette.center.value = new Vector2(0.5f, 0.5f);
        vignette.intensity.value = 0.3f;
        vignette.smoothness.value = 0.45f;
        vignette.rounded.value = false;

        _gradeProfile.Add<FilmGrain>().intensity.Override(0f);

        _gradeObject = new GameObject("Dawn Night Grade") { layer = 0 };
        _gradeVolume = _gradeObject.AddComponent<Volume>();
        _gradeVolume.isGlobal = true;
        _gradeVolume.priority = 200f;
        _gradeVolume.sharedProfile = _gradeProfile;
        _gradeVolume.weight = 0f;
    }

    void TeardownGrade()
    {
        if (_gradeObject != null) Destroy(_gradeObject);
        _gradeObject = null;
        _gradeVolume = null;
        if (_gradeProfile != null) Destroy(_gradeProfile);
        _gradeProfile = null;
    }

    void TickGrade()
    {
        if (_gradeVolume != null) _gradeVolume.weight = Ramp(1f, -12f, _sunElevation);
    }
}
