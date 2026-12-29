using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Icarus;

/// <summary>
/// A new round inherits the jet's velocity but the first collision check sees a stationary nose. In a push the
/// 25 mm pod's rounds can therefore hit their own aircraft. Keep the trajectory and the nearest other contact.
/// </summary>
static class GunPodClearance
{
    internal const string MountKey = "baanish_icarus_gunpod_25mm";

    internal static readonly PatchTarget[] PatchTargets =
    {
        new("gun-pod-clearance", typeof(BulletSim.Bullet), nameof(BulletSim.Bullet.TrajectoryTrace),
            transpiler: AccessTools.Method(typeof(GunPodClearance), nameof(ReplaceFlightCast))),
    };

    static IEnumerable<CodeInstruction> ReplaceFlightCast(IEnumerable<CodeInstruction> instructions)
    {
        var linecast = AccessTools.Method(typeof(Physics), nameof(Physics.Linecast),
            new[] { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(int) });
        bool replaced = false;
        foreach (var instruction in instructions)
        {
            if (!replaced && instruction.Calls(linecast))
            {
                replaced = true;
                yield return new CodeInstruction(OpCodes.Ldarg_1);
                yield return new CodeInstruction(OpCodes.Ldarg_3);
                instruction.operand = AccessTools.Method(typeof(GunPodClearance), nameof(FlightCast));
            }
            yield return instruction;
        }
        if (!replaced) throw new InvalidOperationException("Bullet flight linecast not found");
    }

    static bool FlightCast(Vector3 start, Vector3 end, out RaycastHit hit, int mask, Transform muzzle, Unit owner)
    {
        if (!Physics.Linecast(start, end, out hit, mask)) return false;
        if (muzzle is null || owner is not Aircraft aircraft || aircraft.definition.jsonKey != IcarusPlugin.JsonKey
            || !OwnPart(hit, aircraft) || !IsPod(muzzle, aircraft)) return true;

        Vector3 path = end - start;
        float nearest = float.PositiveInfinity;
        foreach (var contact in Physics.RaycastAll(start, path, path.magnitude, mask))
        {
            if (contact.distance >= nearest || OwnPart(contact, aircraft)) continue;
            hit = contact;
            nearest = contact.distance;
        }
        return nearest < float.PositiveInfinity;
    }

    static bool OwnPart(RaycastHit hit, Aircraft aircraft) =>
        hit.collider.TryGetComponent<UnitPart>(out var part) && part.parentUnit == aircraft && !part.IsDetached();

    static bool IsPod(Transform muzzle, Aircraft aircraft)
    {
        foreach (var set in aircraft.weaponManager.hardpointSets)
        {
            if (set.mount.WeaponMount?.jsonKey != MountKey) continue;
            foreach (var point in set.hardpoints)
                if (muzzle.IsChildOf(point.transform)) return true;
        }
        return false;
    }
}
