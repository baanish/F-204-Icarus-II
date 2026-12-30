using System.IO;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Icarus;

/// <summary>
/// Lists the missions in <c>src/Icarus/Missions</c> on the Missions tab beside the game's own. The build embeds each file
/// under its name, which is the name the list shows. The game fills that tab once per run, so the setting is read at startup.
/// </summary>
static class BuiltInMissions
{
    internal static void Install(ConfigFile config, Harmony harmony)
    {
        if (!config.Bind("Missions", "Hail Mary", true,
                "Show the mission F-204 Icarus II - Hail Mary in the game's mission list. Restart the game after changing this").Value) return;
        harmony.Patch(AccessTools.DeclaredConstructor(typeof(MissionGroup.ResourceGroup), new[] { typeof(string), typeof(string) }),
            postfix: new HarmonyMethod(typeof(BuiltInMissions), nameof(AfterResourceGroup)));
    }

    static void AfterResourceGroup(MissionGroup.ResourceGroup __instance, string path, ref TextAsset[] ___assets, ref MissionKey[] ___names)
    {
        if (path != "Missions") return;
        var assembly = typeof(BuiltInMissions).Assembly;
        var added = assembly.GetManifestResourceNames().Select(name =>
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name));
            return new TextAsset(reader.ReadToEnd()) { name = name };
        }).ToArray();
        ___assets = ___assets.Concat(added).ToArray();
        ___names = ___names.Concat(added.Select(asset => new MissionKey(asset.name, __instance))).ToArray();
    }
}
