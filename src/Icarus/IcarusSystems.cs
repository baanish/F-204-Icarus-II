using System.Linq;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace Icarus;

/// <summary>
/// First sight of an Icarus. The game calls Aircraft.SetLocalSim(bool) on every peer from OnStartClient, after every
/// component's Awake and before the loadout spawns, and again on an authority change, so the attach is idempotent.
/// </summary>
static class IcarusSystems
{
    internal static readonly PatchTarget[] PatchTargets =
    {
        new("systems", typeof(Aircraft), nameof(Aircraft.SetLocalSim), new[] { typeof(bool) },
            postfix: AccessTools.Method(typeof(IcarusSystems), nameof(AfterSetLocalSim))),
        new("physical-overspeed", typeof(PhysicalSpeedGauge), nameof(PhysicalSpeedGauge.Initialize), new[] { typeof(Aircraft) },
            postfix: AccessTools.Method(typeof(IcarusSystems), nameof(AfterSpeedGaugeInitialize))),
    };

    static void AfterSpeedGaugeInitialize(PhysicalSpeedGauge __instance, Aircraft aircraft)
    {
        if (aircraft == null || aircraft.definition.jsonKey != IcarusPlugin.JsonKey) return;
        var legacy = aircraft.GetAircraftParameters().HUDExtras.GetComponentInChildren<SpeedGauge>(true);
        __instance.OverspeedThreshold = (float)AccessTools.Field(typeof(SpeedGauge), "overspeedThreshold").GetValue(legacy);
    }

    static void AfterSetLocalSim(Aircraft __instance, bool localSim)
    {
        if (IcarusPlugin.FeaturesOff.Contains("systems")) return;
        if (__instance.definition == null || __instance.definition.jsonKey != IcarusPlugin.JsonKey)
        {
            return;
        }

        if (!__instance.TryGetComponent<NozzleDriver>(out _))
        {
            __instance.gameObject.AddComponent<NozzleDriver>();
        }

        if (IcarusPlugin.Log.StageEnabled && !__instance.TryGetComponent<EjectLog>(out _))
        {
            __instance.gameObject.AddComponent<EjectLog>();
        }

        if (!__instance.TryGetComponent<TipTanks>(out _))
        {
            __instance.gameObject.AddComponent<TipTanks>();
        }

        if (__instance.TryGetComponent<StandbyInstruments>(out var instruments))
        {
            instruments.enabled = true;
        }

        Turbojet? engine = Engine(__instance);
        JetNozzle? nozzle = engine == null ? null : Nozzle(engine);
        Transform? spool = engine == null ? null : engine.transform.Find("turbine_spool_audio");
        Transform? reheat = nozzle == null ? null : nozzle.transform.Find("afterburner_audio");
        Transform? light = nozzle == null ? null : nozzle.transform.Find("afterburner_light");
        if (spool == null || reheat == null || light == null)
        {
            IcarusPlugin.Log.Error("engine audio: no turbine_spool_audio, afterburner_audio or afterburner_light; the whine fades and reheat plays without its trim or light-up");
        }
        else
        {
            if (!spool.TryGetComponent<SpoolGain>(out _))
            {
                spool.gameObject.AddComponent<SpoolGain>().Bind(engine!);
            }

            if (!reheat.TryGetComponent<ReheatAudio>(out _))
            {
                var lightSource = light.GetComponent<AudioSource>();
                __instance.RegisterDopplerSound(lightSource);
                light.gameObject.AddComponent<SourceGain>().Gain = SourceGain.LightUp;
                reheat.gameObject.AddComponent<ReheatAudio>().Bind(nozzle!, lightSource);
            }
        }

        var exhaustHigh = (AudioSource)ExhaustAirMax.GetValue(__instance);
        if (exhaustHigh.name != "exhaust_high_audio")
        {
            IcarusPlugin.Log.Error("engine audio: the high exhaust isn't alone on exhaust_high_audio; it plays 5 dB light");
        }
        else if (!exhaustHigh.TryGetComponent<SourceGain>(out _))
        {
            exhaustHigh.gameObject.AddComponent<SourceGain>().Gain = SourceGain.ExhaustHigh;
        }

        var exhaustLow = (AudioSource)ExhaustAirMin.GetValue(__instance);
        if (exhaustLow.name != "exhaust_low_audio" || nozzle == null)
        {
            IcarusPlugin.Log.Error("engine audio: the low exhaust isn't alone on exhaust_low_audio or has no nozzle; idle plays without its body");
        }
        else if (!exhaustLow.TryGetComponent<ExhaustLowGain>(out _))
        {
            exhaustLow.gameObject.AddComponent<ExhaustLowGain>().Bind(nozzle);
        }

        Tuning.Track(__instance);
    }

    static readonly System.Reflection.FieldInfo ExhaustAirMax = AccessTools.Field(typeof(Aircraft), "exhaustAirMaxAudio");
    static readonly System.Reflection.FieldInfo ExhaustAirMin = AccessTools.Field(typeof(Aircraft), "exhaustAirMinAudio");

    // Complex physics (the local player's and the host's AI aircraft) unparents every part but the root when SetLocalSim
    // runs (Aircraft.SetComplexPhysics, AeroPart.CreateRB), so the root's descendants no longer hold the airframe:
    // parts come from the aircraft's part list and the engine's own references.
    internal static AeroPart[] Parts(Aircraft aircraft) => aircraft.GetAllParts().OfType<AeroPart>().ToArray();

    internal static Turbojet? Engine(Aircraft aircraft) =>
        aircraft.GetComponent<Turbojet>() ?? Parts(aircraft).Select(p => p.GetComponent<Turbojet>()).FirstOrDefault(t => t != null);

    internal static JetNozzle? Nozzle(Turbojet engine) =>
        ((JetNozzle[])AccessTools.Field(typeof(Turbojet), "nozzles").GetValue(engine)).FirstOrDefault(n => n != null);
}
