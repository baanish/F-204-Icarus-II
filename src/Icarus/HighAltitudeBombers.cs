using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Icarus;

/// <summary>
/// Lets a mission ask for level bombing from altitude: an AI plane whose UniqueName starts with <see cref="Marker"/>
/// keeps the altitude the mission placed it at until its first salvo is away. The stock pilot chooses the target, the
/// heading and the release point, and flies on as usual afterwards.
/// The autopilot patch is in place only while a mission with a marked plane is loaded.
/// </summary>
static class HighAltitudeBombers
{
    internal const string Marker = "hold_altitude ";

    /// <summary>Distance ahead of the aim point. An 87 m altitude error commands one degree of climb or descent.</summary>
    const float LookAheadM = 5000f;
    const float MaxCorrectionM = 500f;

    /// <summary>The correction uses the altitude expected this far ahead, which damps the climb and descent.</summary>
    const float PredictionS = 8f;

    static readonly Harmony autopilotPatch = new(IcarusPlugin.Guid + ".high-altitude-bombers");

    internal static readonly PatchTarget[] PatchTargets =
    {
        new("high-altitude-bombers", typeof(Mission), nameof(Mission.OnSceneLoaded),
            prefix: AccessTools.Method(typeof(HighAltitudeBombers), nameof(BeforeSceneLoaded))),
    };

    static void BeforeSceneLoaded(Mission __instance)
    {
        autopilotPatch.UnpatchSelf();
        int count = __instance.aircraft.FindAll(a => a.UniqueName.StartsWith(Marker)).Count;
        if (count == 0) return;

        autopilotPatch.Patch(AccessTools.DeclaredMethod(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim)),
            prefix: new HarmonyMethod(typeof(HighAltitudeBombers), nameof(BeforeAutoAim)));
        IcarusPlugin.Log.Info($"high altitude bombers: {count} hold their altitude until they release");
    }

    static void BeforeAutoAim(Aircraft ___aircraft, ref GlobalPosition toDestination, ref bool aimVelocity, ref bool followTerrain)
    {
        if (!___aircraft.UniqueName.StartsWith(Marker, System.StringComparison.Ordinal) || ___aircraft.SavedUnit == null
            || ___aircraft.pilots[0].currentState is not AIPilotCombatModes || HasReleased(___aircraft.weaponStations)) return;

        GlobalPosition position = ___aircraft.GlobalPosition();
        Vector3 course = toDestination - position;
        course.y = 0f;
        course = course.normalized * LookAheadM;
        float expected = position.y + ___aircraft.rb.linearVelocity.y * PredictionS;
        course.y = Mathf.Clamp(___aircraft.SavedUnit.globalPosition.y - expected, -MaxCorrectionM, MaxCorrectionM);
        toDestination = position + course;
        aimVelocity = true;
        followTerrain = false;
    }

    static bool HasReleased(List<WeaponStation> stations)
    {
        foreach (WeaponStation station in stations)
        {
            if (station.Ammo < station.FullAmmo && !station.SalvoInProgress) return true;
        }

        return false;
    }
}
