using HarmonyLib;
using UnityEngine;

namespace Icarus;

/// <summary>
/// The reheat source's mix trim and its light-up. The game sets the source's volume to afterburner amount x facing and
/// Unity clamps it at 1, so the trim scales the float samples after it instead (linear, so clean). On each light, the
/// afterburner amount crossing 0.01 from below, it plays the ignition burst once and eases the reheat in from
/// RiseFrom over RiseSeconds, so the burst reads as the light and the loop rises out of it over the dry roar,
/// which the game keeps playing. It sits alone with the reheat source on thrust_vector/afterburner_audio (authored by
/// IcarusAuthor.Audio), so the dry layers and the afterburner's distant source stay at file level.
/// </summary>
sealed class ReheatAudio : MonoBehaviour
{
    const float Gain = 2.5f;
    const float RiseFrom = 0.2f, RiseSeconds = 0.4f;
    const float LightVolume = 1f, CockpitLightVolume = 0.8f;

    static readonly System.Reflection.FieldInfo Afterburners = AccessTools.Field(typeof(JetNozzle), "afterburners");

    object afterburner = null!;
    System.Reflection.FieldInfo amount = null!;
    AudioSource light = null!;
    bool lit;
    float litAt = float.NegativeInfinity;
    volatile float target;
    float applied;

    internal void Bind(JetNozzle nozzle, AudioSource lightSource)
    {
        afterburner = ((System.Array)Afterburners.GetValue(nozzle)).GetValue(0);
        amount = AccessTools.Field(afterburner.GetType(), "afterburnerAmount");
        light = lightSource;
    }

    void Update()
    {
        bool now = (float)amount.GetValue(afterburner) >= 0.01f;
        if (now && !lit)
        {
            litAt = Time.time;
            var cameras = SceneSingleton<CameraStateManager>.i;
            light.volume = cameras != null && cameras.currentState == cameras.cockpitState ? CockpitLightVolume : LightVolume;
            light.Play();
        }
        lit = now;
        float rise = Mathf.SmoothStep(0f, 1f, (Time.time - litAt) / RiseSeconds);
        target = Gain * Mathf.Lerp(RiseFrom, 1f, rise);
    }

    void OnAudioFilterRead(float[] data, int channels)
    {
        float from = applied, to = target;
        int frames = data.Length / channels;
        for (var f = 0; f < frames; f++)
        {
            float g = from + (to - from) * f / frames;
            for (var c = 0; c < channels; c++)
            {
                data[f * channels + c] *= g;
            }
        }
        applied = to;
    }
}
