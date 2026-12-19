using UnityEngine;

namespace Icarus;

/// <summary>
/// Gives the outside idle its exhaust body. Aircraft sets the low exhaust's volume to (1 - (1 - t)^4 - t) x 2.1 x facing
/// (t the nozzle's thrust ratio), a fifth of its peak at idle, where the stock intake and turbine air beds bury it.
/// This scales the source's samples after Unity's volume by IdleGain at idle thrust, easing to 1 by TaperEnd, so the
/// spool-up, where the law peaks, and intermediate, where it reaches 0, keep their level.
/// It sits alone with the low exhaust source on exhaust_low_audio (authored by IcarusAuthor.Audio).
/// </summary>
sealed class ExhaustLowGain : MonoBehaviour
{
    const float IdleGain = 3.2f, TaperStart = 0.1f, TaperEnd = 0.5f;

    JetNozzle nozzle = null!;
    volatile float target = IdleGain;
    float applied = IdleGain;

    internal void Bind(JetNozzle jetNozzle) => nozzle = jetNozzle;

    void Update() => target = Mathf.Lerp(IdleGain, 1f, Mathf.InverseLerp(TaperStart, TaperEnd, nozzle.thrustRatio));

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
