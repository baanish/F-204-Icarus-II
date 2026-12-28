using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Icarus;

/// <summary>
/// Lets a mission ask for level bombing from altitude: an AI plane whose UniqueName starts with <see cref="Marker"/>
/// keeps the altitude the mission placed it at until its first salvo is away. The stock pilot chooses the target, the
/// heading and the release point, and flies on as usual afterwards.
/// One enemy missile that goes off at a marked plane finishes it: a fuel tank burns and the crew bails out, as stock crews
/// do from a wreck. Stock blast damage varies enough that a bomber can otherwise fly on and bomb after a direct hit.
/// The patches are in place only while a mission with a marked plane is loaded.
/// </summary>
static class HighAltitudeBombers
{
    internal const string Marker = "hold_altitude ";

    /// <summary>Distance ahead of the aim point. An 87 m altitude error commands one degree of climb or descent.</summary>
    const float LookAheadM = 5000f;
    const float MaxCorrectionM = 500f;

    /// <summary>The correction uses the altitude expected this far ahead, which damps the climb and descent.</summary>
    const float PredictionS = 8f;

    /// <summary>A missile that misses destroys itself well behind its target; one that hits goes off at the airframe.</summary>
    const float HitRangeM = 60f;

    static readonly Harmony missionPatches = new(IcarusPlugin.Guid + ".high-altitude-bombers");

    internal static readonly PatchTarget[] PatchTargets =
    {
        new("high-altitude-bombers", typeof(Mission), nameof(Mission.OnSceneLoaded),
            prefix: AccessTools.Method(typeof(HighAltitudeBombers), nameof(BeforeSceneLoaded))),
    };

    static void BeforeSceneLoaded(Mission __instance)
    {
        missionPatches.UnpatchSelf();
        int count = __instance.aircraft.FindAll(a => a.UniqueName.StartsWith(Marker)).Count;
        if (count == 0) return;

        missionPatches.Patch(AccessTools.DeclaredMethod(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim)),
            prefix: new HarmonyMethod(typeof(HighAltitudeBombers), nameof(BeforeAutoAim)));
        missionPatches.Patch(AccessTools.DeclaredMethod(typeof(Missile), nameof(Missile.Detonate)),
            prefix: new HarmonyMethod(typeof(HighAltitudeBombers), nameof(BeforeDetonate)));
        IcarusPlugin.Log.Info($"high altitude bombers: {count} hold their altitude until they release and fall to one missile");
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

    static void BeforeDetonate(Missile __instance, Unit ___target)
    {
        if (__instance.disabled || !__instance.IsServer || !__instance.IsArmed() || ___target is not Aircraft bomber || bomber.disabled
            || !bomber.UniqueName.StartsWith(Marker, System.StringComparison.Ordinal) || __instance.NetworkHQ == bomber.NetworkHQ
            || !FastMath.InRange(__instance.GlobalPosition(), bomber.GlobalPosition(), HitRangeM)) return;

        bomber.RecordDamage(__instance.ownerID, 1f);
        bomber.StartEjectionSequence();
        FuelTank burning = bomber.GetFuelTanks().Find(tank => tank != null && tank.GetLevel() > 0f && tank.TryGetComponent<UnitPart>(out _));
        if (burning != null) bomber.FuelTankStatus(burning.GetComponent<UnitPart>().id, ruptured: true, onFire: true);
        IcarusPlugin.Log.Info($"high altitude bombers: {bomber.UniqueName} hit, {(burning != null ? "on fire, " : "")}crew bailing out");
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
