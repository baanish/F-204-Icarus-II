using UnityEngine;

namespace Icarus;

/// <summary>
/// A fixed trim on the one AudioSource of its GameObject, past Unity's volume limit of 1, by scaling its float samples
/// (linear, so clean). The light-up burst takes 8 dB, so it stands over the dry roar it lights against; the high
/// exhaust takes 5 dB, the weight its clip can't hold under its true-peak ceiling once its low end is raised.
/// </summary>
sealed class SourceGain : MonoBehaviour
{
    internal const float LightUp = 2.5f, ExhaustHigh = 1.8f;

    internal float Gain = 1f;

    void OnAudioFilterRead(float[] data, int channels)
    {
        for (var i = 0; i < data.Length; i++)
        {
            data[i] *= Gain;
        }
    }
}
