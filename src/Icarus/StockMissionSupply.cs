using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;

namespace Icarus;

/// <summary>
/// Puts the Icarus into Primeva's AI supply in the stock operations and has one Primeva Revoker factory in each build
/// the Icarus and the Revoker in turn, behind Missions.StockMissionSupply, default on (owner, 2026-10-20). The host's
/// setting decides, read at each mission load. Only the built-in missions in <see cref="Factories"/> change: the
/// numbered scenarios, Altercation and Carrier Duel keep their stock supply, and the mission editor is left alone, since
/// it saves a factory's live production type back into the mission (Building.CreateBuiltInSavedUnit).
/// The reserve goes in from the delayed server pass after <see cref="AiSupplyRepair"/>, once FactionHQ.OnMissionLoad has
/// reset the inventory and the Icarus is surely in Encyclopedia.Lookup. The factory is repointed in a prefix on its
/// first ChangeProductionType, the one SetFactory makes at mission load; after each unit it builds, a postfix on Produce
/// swaps its production to the other type, which the next production reads. The factory alternates instead of a second factory being added, since the Icarus at rank 2 joins the Revoker
/// rather than replacing it (owner, 2026-10-29).
/// </summary>
static class StockMissionSupply
{
    public const string Faction = "Primeva";

    /// <summary>Icarus added to Primeva's starting supply: as many as stock Domination gives it Revokers.</summary>
    public const int StartingReserve = 4;

    const string Revoker = "Fighter1";

    /// <summary>
    /// Built-in mission name (MissionKey.Name) to the UniqueName of the Primeva factory whose Revoker production becomes
    /// shared with the Icarus, alternating at the factory's own interval. Co-op variants carry the same buildings.
    /// </summary>
    internal static readonly Dictionary<string, string> Factories = new()
    {
        ["Breakout"] = "factory_large_4",
        ["Confrontation"] = "DsrtFac",
        ["Confrontation Co-op as PALA"] = "DsrtFac",
        ["Confrontation Co-op as BDF"] = "DsrtFac",
        ["Domination"] = "IslandFac1",
        ["Domination Co-op as PALA"] = "IslandFac1",
        ["Domination Co-op as BDF"] = "IslandFac1",
        ["Escalation"] = "RearFac1",
        ["Escalation Co-op as PALA"] = "RearFac1",
        ["Escalation Co-op as BDF"] = "RearFac1",
        ["Terminal Control"] = "PALA_northFac4",
        ["Terminal Control Co-op as PALA"] = "PALA_northFac4",
        ["Terminal Control Co-op as BDF"] = "PALA_northFac4",
    };

    internal static readonly PatchTarget[] PatchTargets =
    {
        new("stock-supply", typeof(Mission), nameof(Mission.OnSceneLoaded),
            prefix: AccessTools.Method(typeof(StockMissionSupply), nameof(BeforeSceneLoaded))),
        new("stock-supply", typeof(Factory), nameof(Factory.ChangeProductionType), new[] { typeof(string) },
            prefix: AccessTools.Method(typeof(StockMissionSupply), nameof(BeforeChangeProductionType))),
        new("stock-supply", typeof(Factory), "Produce",
            prefix: AccessTools.Method(typeof(StockMissionSupply), nameof(BeforeProduce)),
            postfix: AccessTools.Method(typeof(StockMissionSupply), nameof(AfterProduce))),
    };

    static ConfigEntry<bool> enabled = null!;
    static string? factoryName;
    static Factory? rotatingFactory;

    internal static void Install(ConfigFile config, IcarusLog log)
    {
        enabled = config.Bind("Missions", "StockMissionSupply", true,
            $"In the stock operations (Breakout, Confrontation, Domination, Escalation, Terminal Control and their co-op variants), add {StartingReserve} Icarus to {Faction}'s AI supply and have one {Faction} Revoker factory build the Icarus and the Revoker in turn. The host's setting applies, from the next mission load");
        log.Info($"Missions.StockMissionSupply={enabled.Value}");
    }

    /// <summary>Choose the supply for this load before the mission sets up its factories.</summary>
    /// A built-in mission opened in the Customize Mission menu loads as its Temp copy (CustomizeMissionMenu saves it as
    /// "CurrentMission" under the original Name), so the Temp group counts too.
    static void BeforeSceneLoaded(Mission __instance)
    {
        rotatingFactory = null;
        factoryName = enabled.Value && GameManager.gameState != GameState.Editor && __instance.LoadKey is { } key
            && (key.Group == MissionGroup.BuiltIn || key.Group == MissionGroup.Temp)
            && Factories.TryGetValue(key.Name, out string factory) ? factory : null;
    }

    public static void Apply(IcarusLog log)
    {
        Mission? mission = MissionManager.CurrentMission;
        if (IcarusPlugin.FeaturesOff.Contains("stock-supply") || !NetworkManagerNuclearOption.i.Server.Active || factoryName == null)
        {
            return;
        }

        if (!Encyclopedia.Lookup.TryGetValue(IcarusPlugin.JsonKey, out UnitDefinition definition) || definition is not AircraftDefinition icarus)
        {
            log.Warning($"stock supply: {IcarusPlugin.JsonKey} is not in the encyclopedia, so {mission!.Name} keeps its stock supply");
            return;
        }

        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq.faction?.factionName != Faction)
            {
                continue;
            }

            // Already there means the mission lists it or this pass ran for this load: leave the count alone.
            if (hq.AircraftSupply.ContainsKey(icarus))
            {
                log.Info($"stock supply: {Faction} already holds {hq.AircraftSupply[icarus].Count} {IcarusPlugin.JsonKey} in {mission!.Name}, left alone");
                continue;
            }

            hq.ModifyUnitSupply(icarus, StartingReserve);
            log.Info($"stock supply: added {StartingReserve} {IcarusPlugin.JsonKey} to {Faction} in {mission!.Name}");
        }
    }

    static void BeforeChangeProductionType(Factory __instance, ref string productionType)
    {
        if (IcarusPlugin.FeaturesOff.Contains("stock-supply") || productionType != Revoker || rotatingFactory is not null)
        {
            return;
        }

        Mission? mission = MissionManager.CurrentMission;
        if (factoryName == null || __instance.attachedUnit == null || __instance.attachedUnit.UniqueName != factoryName)
        {
            return;
        }

        rotatingFactory = __instance;
        // An unknown key would leave the factory building nothing (ChangeProductionType stops it), so it keeps the Revoker.
        if (!Encyclopedia.Lookup.ContainsKey(IcarusPlugin.JsonKey))
        {
            IcarusPlugin.Log.Warning($"stock supply: {IcarusPlugin.JsonKey} is not in the encyclopedia yet, so {factoryName} in {mission!.Name} keeps building {Revoker}");
            return;
        }

        productionType = IcarusPlugin.JsonKey;
        IcarusPlugin.Log.Info($"stock supply: {factoryName} in {mission!.Name} builds {IcarusPlugin.JsonKey} and {Revoker} in turn");
    }

    static void BeforeProduce(Factory __instance, out float __state) => __state = __instance.lastProductionTime;

    /// <summary>Produce runs every second and moves lastProductionTime only when it adds a unit.</summary>
    static void AfterProduce(Factory __instance, float __state)
    {
        if (IcarusPlugin.FeaturesOff.Contains("stock-supply") || !ReferenceEquals(__instance, rotatingFactory)
            || __instance.lastProductionTime == __state
            || __instance.attachedUnit == null || __instance.attachedUnit.NetworkHQ == null)
        {
            return;
        }

        string next = __instance.productionUnit?.jsonKey == IcarusPlugin.JsonKey ? Revoker : IcarusPlugin.JsonKey;
        if (!Encyclopedia.Lookup.TryGetValue(next, out UnitDefinition unit))
        {
            return;
        }

        __instance.NetworkproductionUnit = unit;
        if (IcarusPlugin.Log.StageEnabled)
            IcarusPlugin.Log.Info($"stock supply: {__instance.attachedUnit.UniqueName} built {(next == Revoker ? IcarusPlugin.JsonKey : Revoker)}, builds {next} next");
    }
}
