using UnityEngine;

namespace Icarus;

/// <summary>
/// Sets the turbine whine's level and holds it across the throttle range. Turbojet.Animate sets the spool source's
/// volume to (1 - (1 - n)^4 - 0.95 n) x 2.05 x turbineAudioVolume (n the rpm ratio), which fades the whine to a tenth
/// by full power, so acceleration goes quiet. The stock intake shares that law, so it stays; this scales the spool's
/// samples instead, after Unity's volume, to IdleTrim of the law's idle level with a gentle 4 dB fall to full rpm, so
/// the rising pitch stays audible under the exhaust.
/// It sits alone with the spool source on turbine_spool_audio (authored by IcarusAuthor.Audio).
/// </summary>
sealed class SpoolGain : MonoBehaviour
{
    const float IdleTrim = 0.8f, IdleRpm = 0.34f, FallAtFull = 0.63f, MaxGain = 12f;

    Turbojet engine = null!;
    volatile float target = IdleTrim;
    float applied = IdleTrim;

    internal void Bind(Turbojet turbojet) => engine = turbojet;

    static float Law(float n) => (1f - Mathf.Pow(1f - n, 4f) - 0.95f * n) * 2.05f;

    void Update()
    {
        float n = engine.GetRPMRatio();
        float wanted = Law(IdleRpm) * Mathf.Lerp(1f, FallAtFull, Mathf.InverseLerp(IdleRpm, 1f, n));
        target = IdleTrim * (n < IdleRpm ? 1f : Mathf.Min(MaxGain, wanted / Law(n)));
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
