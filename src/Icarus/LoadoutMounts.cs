using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace Icarus;

/// <summary>
/// Puts the stock weapon mounts into the Icarus's loadouts as the game loads them. Blueprinter swaps each stock mount in
/// by member path (DefaultPlayerLoadout._mounts[1].WeaponMount), but since 0.35 a loadout's mounts are a list of structs,
/// and Blueprinter's setter writes the mount into a copy of the entry, so the loadouts lose every stock store and keep
/// only the Icarus's own (tip tanks, conformal AAM-29s, hook). This writes the entry back. Limited to the Icarus's
/// parameters, the asset this mod owns.
/// </summary>
static class LoadoutMounts
{
    const string Feature = "loadout-mounts", Parameters = "Icarus_Parameters";

    internal static readonly PatchTarget[] PatchTargets =
    {
        new(Feature, AccessTools.TypeByName("Blueprinter.MemberPathSetter"), "TryApply",
            prefix: AccessTools.Method(typeof(LoadoutMounts), nameof(BeforeTryApply))),
    };

    static readonly Regex MountPath = new(@"^(?<loadout>.+)\._mounts\[(?<index>\d+)\]\.WeaponMount$");
    static readonly Regex Segment = new(@"^(?<name>\w+)(\[(?<index>\d+)\])?$");
    static readonly AccessTools.FieldRef<Loadout, List<Loadout.InspectorMount>> Mounts =
        AccessTools.FieldRefAccess<Loadout, List<Loadout.InspectorMount>>("_mounts");

    static bool BeforeTryApply(object target, string memberPath, object asset, ref bool __result)
    {
        if (!(target is AircraftParameters parameters) || parameters.name != Parameters || !(asset is WeaponMount mount)) return true;
        Match path = MountPath.Match(memberPath);
        if (!path.Success) return true;

        object? node = parameters;
        foreach (string part in path.Groups["loadout"].Value.Split('.'))
        {
            Match segment = Segment.Match(part);
            node = segment.Success && node != null ? Traverse.Create(node).Field(segment.Groups["name"].Value).GetValue() : null;
            if (node == null || !segment.Groups["index"].Success) continue;
            int i = int.Parse(segment.Groups["index"].Value);
            node = node is IList list && i < list.Count ? list[i] : null;
        }
        if (!(node is Loadout loadout)) return true;

        List<Loadout.InspectorMount> mounts = Mounts(loadout);
        int index = int.Parse(path.Groups["index"].Value);
        if (index >= mounts.Count) return true;
        Loadout.InspectorMount entry = mounts[index];
        entry.WeaponMount = mount;
        mounts[index] = entry;
        __result = true;
        return false;
    }
}
