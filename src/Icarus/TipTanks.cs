using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using NuclearOption.PhysicalHUD;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Icarus;

/// <summary>
/// The tip tanks' fuel (art/blender/tip_tanks.py, IcarusAuthor.TipTanks.cs). Each tank is a store the game hangs and
/// releases like a bomb; its store mass is the full tank. While a tank hangs, this keeps the internal cells topped up from
/// it and moves the same mass from the tank's hardpoint to the cells, so the jet burns the tank first and its weight
/// follows the fuel; once the tanks run dry the internal fuel goes down. A release or removal takes the full store mass off
/// the wing (MountedMissile.RemoveFromHardpoint), and this gives back what had already moved, so the jet sheds the shell and
/// the fuel left in it. This follows the MiG-29 mods' external-fuel ledger; the internal cells stay stock.
///
/// The ledger runs where the aircraft is simulated (the owner: the player's own client, the host for AI). Other engines
/// use the owner's fuel check, not their unfed cells. The tanks' presence and their release are the game's
/// networked store release (Aircraft.CmdLaunchMissile, RpcLaunchMissile), and the falling tank is a networked round.
/// Other peers' copies show the full store mass until the release, as with any stock store.
///
/// The fuel readouts (HUD gauge, status bar and warnings, the cockpit needle, the AI's fuel check) read
/// Aircraft.GetFuelLevel and GetFuelQuantity, which know only the internal cells: the patches add the tanks' fuel and
/// capacity while they hang. Firing one tank releases the other on the same station, so the pair goes together and the
/// jet never flies with one full tank on one tip. An AI-flown Icarus drops its tanks once dry or when it starts landing.
///
/// Each tank's skin takes the jet's livery. A tank has no nav lights: hung on the tip, it hides the wing's own.
///
/// The Wingtip hardpoints are rolled -90 and +90 degrees and the tank mount undoes the left one's roll
/// (IcarusAuthor.TipTanks.cs), so the right tank spawns upside down. <see cref="AfterSpawnMount"/> turns that tank's rack,
/// and with it the store and the round it spawns, half a roll about the tank's axis, and points its eject rail
/// outboard. It reads only the geometry the game has just built, identical on every peer, so it sends nothing.
/// </summary>
sealed class TipTanks : MonoBehaviour
{
    /// <summary>The round's UnitDefinition.jsonKey (IcarusAuthor.TipTankRound).</summary>
    const string RoundKey = "baanish_icarus_tip_tank_round";
    /// <summary>The tank mount's WeaponMount.jsonKey (IcarusAuthor.TipTank).</summary>
    const string MountKey = "baanish_icarus_tip_tank";
    /// <summary>Fuel a tank holds, kg (art/blender/tip_tanks.py FUEL_KG: 170 US gal of jet fuel).</summary>
    internal const float FuelKg = 500f;
    /// <summary>kg/s into the internal cells: more than full afterburner burns, so the cells stay full while a tank has fuel.</summary>
    const float TransferRate = 30f;
    const float RefreshS = 0.5f, ReportS = 5f;

    internal static readonly PatchTarget[] PatchTargets =
    {
        new("tip-tank-fuel", typeof(NetworkManagerNuclearOption), "OnServerStarted",
            postfix: AccessTools.Method(typeof(TipTanks), nameof(AfterServerStarted))),
        new("tip-tank-fuel", typeof(NetworkManagerNuclearOption), "ClientStarted",
            postfix: AccessTools.Method(typeof(TipTanks), nameof(AfterClientStarted))),
        new("tip-tank-fuel", typeof(Aircraft), nameof(Aircraft.UseFuel), new[] { typeof(float) },
            postfix: AccessTools.Method(typeof(TipTanks), nameof(AfterUseFuel))),
        new("tip-tanks", typeof(Aircraft), nameof(Aircraft.GetFuelLevel), Type.EmptyTypes,
            postfix: AccessTools.Method(typeof(TipTanks), nameof(AfterGetFuelLevel))),
        new("tip-tanks", typeof(Aircraft), nameof(Aircraft.GetFuelQuantity), Type.EmptyTypes,
            postfix: AccessTools.Method(typeof(TipTanks), nameof(AfterGetFuelQuantity))),
        new("tip-tanks", typeof(Aircraft), nameof(Aircraft.CheckNeedsFuel), new[] { typeof(float) },
            prefix: AccessTools.Method(typeof(TipTanks), nameof(BeforeCheckNeedsFuel))),
        new("tip-tanks", typeof(Aircraft), "SetFuelLevel", new[] { typeof(Unit) },
            postfix: AccessTools.Method(typeof(TipTanks), nameof(AfterSetFuelLevel))),
        new("tip-tank-refuel", typeof(FuelTank), nameof(FuelTank.Refuel), new[] { typeof(float) },
            prefix: AccessTools.Method(typeof(TipTanks), nameof(BeforeRefuel))),
        new("tip-tanks", typeof(Missile), "StartMissile", Type.EmptyTypes,
            postfix: AccessTools.Method(typeof(TipTanks), nameof(AfterStartMissile))),
        new("tip-tank-release", typeof(MountedMissile), "RemoveFromHardpoint", Type.EmptyTypes,
            prefix: AccessTools.Method(typeof(TipTanks), nameof(BeforeRemoveFromHardpoint))),
        new("tip-tank-launch", typeof(WeaponStation), nameof(WeaponStation.LaunchMount),
            prefix: AccessTools.Method(typeof(TipTanks), nameof(BeforeLaunchMount))),
        new("tip-tank-ai", typeof(CombatAI), nameof(CombatAI.ChooseHQTarget),
            prefix: AccessTools.Method(typeof(TipTanks), nameof(BeforeChooseHQTarget))),
        new("tip-tank-flip", typeof(Hardpoint), nameof(Hardpoint.SpawnMount), new[] { typeof(Aircraft), typeof(Loadout.Mount), typeof(HardpointSet) },
            postfix: AccessTools.Method(typeof(TipTanks), nameof(AfterSpawnMount))),
        new("tip-tank-hud", typeof(CombatHUD), nameof(CombatHUD.ShowWeaponStation),
            postfix: AccessTools.Method(typeof(TipTanks), nameof(AfterShowWeaponStation))),
    };

    static readonly AccessTools.FieldRef<MountedMissile, MountedMissile.RailDirection> RailOf =
        AccessTools.FieldRefAccess<MountedMissile, MountedMissile.RailDirection>("railDirection");
    static readonly AccessTools.FieldRef<Weapon, Hardpoint> HardpointOf = AccessTools.FieldRefAccess<Weapon, Hardpoint>("hardpoint");
    static readonly AccessTools.FieldRef<FuelTank, UnitPart> CellPart = AccessTools.FieldRefAccess<FuelTank, UnitPart>("part");
    static readonly Dictionary<WeaponInfo, bool> IsTankInfo = new();
    static readonly int LiveryId = Shader.PropertyToID("_Livery"), GlossId = Shader.PropertyToID("_Glossiness"), MetallicId = Shader.PropertyToID("_Metallic");

    sealed class Tank
    {
        public Weapon Weapon = null!;
        public WeaponStation Station = null!;
        public string Side = "";
        public float Fuel, Moved, Returned;
        public bool Attached;
        public Renderer? Skin;
        public Texture? Metallic;
    }

    // The wing skin beside a tip, found by its upper nav lens: the skin mesh that lens sits on.
    sealed class Wing
    {
        public Transform Lens = null!;
        public Renderer? Skin;
    }

    Aircraft aircraft = null!;
    readonly List<Tank> tanks = new();
    // Found once per side, so the refresh doesn't search the airframe's transforms.
    readonly Dictionary<string, Wing?> wings = new();
    readonly MaterialPropertyBlock paint = new();
    float nextRefresh, nextReport, nextPose;

    float External => tanks.Where(t => t.Attached).Sum(t => t.Fuel);
    float ExternalCapacity => tanks.Count(t => t.Attached) * FuelKg;

    /// <summary>The share of a full tank left in the tank hanging on <paramref name="side"/> ("L" or "R"): 0 with none
    /// there, never fitted, dropped or lost with its wing. The cockpit's tip tank tape reads it (StandbyInstruments).</summary>
    internal float Fill(string side) => tanks.Where(t => t.Attached && t.Side == side).Sum(t => t.Fuel) / FuelKg;

    void Start() => aircraft = GetComponent<Aircraft>();

    readonly struct FuelState
    {
        public readonly NetworkIdentity Jet;
        public readonly bool? HasFuel;

        public FuelState(NetworkIdentity jet, bool? hasFuel) => (Jet, HasFuel) = (jet, hasFuel);
    }

    static TipTanks()
    {
        Writer<FuelState>.Write = (w, state) =>
        {
            w.WriteNetworkIdentity(state.Jet);
            w.WriteNullable(state.HasFuel);
        };
        Reader<FuelState>.Read = r => new FuelState(r.ReadNetworkIdentity(), r.ReadNullable<bool>());
    }

    bool? ownerFuel;
    bool fuelRequested;
    readonly HashSet<INetworkPlayer> informed = new();

    static void AfterServerStarted(NetworkManagerNuclearOption __instance)
    {
        __instance.Server.MessageHandler.RegisterHandler<FuelState>((sender, state) =>
        {
            if (!state.HasFuel.HasValue || state.Jet == null || state.Jet.Owner != sender || !state.Jet.TryGetComponent<TipTanks>(out var ledger)
                || !ledger.fuelRequested || ledger.aircraft.LocalSim || ledger.ownerFuel == state.HasFuel) return;
            ledger.ownerFuel = state.HasFuel;
            ledger.informed.Clear();
        }, false);
    }

    static void AfterClientStarted(NetworkManagerNuclearOption __instance)
    {
        __instance.Client.MessageHandler.RegisterHandler<FuelState>((_, state) =>
        {
            if (state.Jet == null || !state.Jet.TryGetComponent<TipTanks>(out var ledger)) return;
            if (!state.HasFuel.HasValue) ledger.fuelRequested = state.Jet.HasAuthority;
            else if (!state.Jet.HasAuthority) ledger.ownerFuel = state.HasFuel;
        }, false);
    }

    static void AfterUseFuel(Aircraft __instance, ref bool __result)
    {
        if (!__instance.TryGetComponent<TipTanks>(out var ledger)) return;
        if (!__instance.LocalSim)
        {
            __result = ledger.ownerFuel ?? __result;
            return;
        }

        if (ledger.ownerFuel == __result || (ledger.tanks.Count == 0 && !ledger.ownerFuel.HasValue)) return;
        if (!__instance.IsServer)
        {
            if (!ledger.fuelRequested || !__instance.HasAuthority) return;
            __instance.Client.Player.Send(new FuelState(__instance.Identity, __result));
        }
        ledger.ownerFuel = __result;
        ledger.informed.Clear();
    }

    void ShareFuel()
    {
        if (!aircraft.IsServer || (tanks.Count == 0 && !ownerFuel.HasValue) || IcarusPlugin.FeaturesOff.Contains("tip-tank-fuel")) return;
        NetworkIdentity jet = aircraft.Identity;
        if (!aircraft.LocalSim && !fuelRequested && jet.Owner != null && jet.observers.Contains(jet.Owner))
        {
            fuelRequested = true;
            jet.Owner.Send(new FuelState(jet, null));
        }
        if (ownerFuel is not bool hasFuel) return;
        informed.IntersectWith(jet.observers);
        foreach (INetworkPlayer observer in jet.observers)
        {
            if (!observer.IsHost && observer != jet.Owner && informed.Add(observer))
                observer.Send(new FuelState(jet, hasFuel));
        }
    }

    static bool IsTank(WeaponInfo? info)
    {
        if (info == null) return false;
        if (!IsTankInfo.TryGetValue(info, out bool tank))
        {
            tank = info.weaponPrefab != null && info.weaponPrefab.TryGetComponent<Missile>(out var round)
                && round.definition != null && round.definition.jsonKey == RoundKey;
            IsTankInfo[info] = tank;
        }

        return tank;
    }

    static void BeforeChooseHQTarget(Unit searcher, ref List<WeaponStation> stationList)
    {
        if (searcher is not Aircraft aircraft || aircraft.definition.jsonKey != IcarusPlugin.JsonKey) return;
        static bool EmptyTank(WeaponStation station) => station.Ammo == 0 && IsTank(station.WeaponInfo);
        if (stationList.Exists(EmptyTank)) stationList = stationList.FindAll(station => !EmptyTank(station));
    }

    void Refresh()
    {
        tanks.RemoveAll(t => t.Weapon == null);
        foreach (WeaponStation station in aircraft.weaponStations)
        {
            if (!IsTank(station.WeaponInfo)) continue;
            foreach (Weapon weapon in station.Weapons)
            {
                if (weapon == null || tanks.Exists(t => t.Weapon == weapon)) continue;
                bool attached = weapon.IsAttached() && weapon.GetAmmoLoaded() > 0;
                var tank = new Tank
                {
                    Weapon = weapon, Station = station, Attached = attached, Fuel = attached ? FuelKg : 0f,
                    Side = aircraft.transform.InverseTransformPoint(weapon.transform.position).x < 0 ? "L" : "R",
                    Skin = weapon.GetComponent<Renderer>(),
                };
                tanks.Add(tank);
                if (IcarusPlugin.Log.StageEnabled)
                    IcarusPlugin.Log.Stage("tip-tanks-" + tank.Side, $"tip tank {tank.Side} on {aircraft.persistentID}: attached {attached}, {tank.Fuel:0} kg, local sim {aircraft.LocalSim}");
            }
        }

        ShareFuel();
        Dress();
        if (!IcarusPlugin.Log.StageEnabled || Time.time < nextPose) return;
        nextPose = Time.time + ReportS;
        foreach (Tank t in tanks.Where(t => t.Attached))
        {
            Vector3 local = aircraft.transform.InverseTransformPoint(t.Weapon.transform.position);
            IcarusPlugin.Log.Stage($"tip-tank-pose {t.Side} {aircraft.persistentID}", $"tip tank {t.Side} hangs at ({local.x:0.000}, {local.y:0.000}, {local.z:0.000}), " +
                $"up {Vector3.Dot(t.Weapon.transform.up, aircraft.transform.up):0.000}, forward {Vector3.Dot(t.Weapon.transform.forward, aircraft.transform.forward):0.000}");
        }
    }

    static void BeforeCheckNeedsFuel(Aircraft __instance, ref float fuelRatio, float ___fuelCapacity)
    {
        if (!__instance.TryGetComponent<TipTanks>(out var ledger)) return;
        float extra = ledger.ExternalCapacity;
        if (extra <= 0f) return;
        float target = __instance.fuelLevel * ___fuelCapacity + extra;
        fuelRatio = __instance.fuelLevel * (fuelRatio * ___fuelCapacity + ledger.External) / target;
    }

    static void BeforeRefuel(FuelTank __instance, Aircraft ___aircraft, ref float ratio)
    {
        float capacity = __instance.GetCapacity();
        if (capacity > 0f && __instance.fuelMass > capacity * ratio
            && ___aircraft.TryGetComponent<TipTanks>(out var ledger) && ledger.ExternalCapacity == 0f)
            ratio = __instance.fuelMass / capacity;
    }

    static void AfterSetFuelLevel(Aircraft __instance, Unit refueler)
    {
        if (refueler == null || !__instance.LocalSim || !__instance.TryGetComponent<TipTanks>(out var ledger)) return;
        foreach (Tank t in ledger.tanks)
        {
            if (!t.Attached || t.Weapon == null) continue;
            ShiftStoreMass(t, t.Moved);
            t.Moved = 0f;
            t.Fuel = FuelKg;
        }
    }

    // The mass the cells took from the hardpoint goes back to it. The game takes the whole store mass off that part in
    // MountedMissile.RemoveFromHardpoint, whether the tank is fired, removed by a mission's ammo change (ForceRemoval) or
    // destroyed with its mount, and sets its rigidbody to what is left with no floor, so with the fuel already moved the
    // part would go below zero and the solver would tear the jet apart: a tank released with under about 130 kg left, on a
    // 368 kg wing spar, did exactly that. Called before the game's subtraction.
    void ReturnMoved(Weapon weapon)
    {
        Tank? t = tanks.Find(x => x.Weapon == weapon);
        if (t == null) return;
        if (aircraft.LocalSim && !weapon.gameObject.activeSelf) t.Attached = false;
        if (t.Moved == 0f) return;
        ShiftStoreMass(t, t.Moved);
        t.Returned = t.Moved;
        t.Moved = 0f;
        if (IcarusPlugin.Log.StageEnabled)
            IcarusPlugin.Log.Stage("tip-tanks-return", $"tip tank {t.Side}: {t.Returned:0} kg given back to its hardpoint ahead of the release", everyOccurrence: true);
    }

    static void BeforeRemoveFromHardpoint(MountedMissile __instance)
    {
        if (IcarusPlugin.FeaturesOff.Contains("tip-tank-release") || __instance.attachedUnit == null) return;
        if (__instance.attachedUnit.TryGetComponent<TipTanks>(out var ledger)) ledger.ReturnMoved(__instance);
    }

    static void BeforeLaunchMount(WeaponStation __instance, Unit owner, ref int ___weaponIndex)
    {
        if (owner.LocalSim || ___weaponIndex != 0 || __instance.Weapons.Count != 2 || !IsTank(__instance.WeaponInfo)) return;
        if (!__instance.Weapons[0].IsAttached()) ___weaponIndex++;
    }

    static void ShiftStoreMass(Tank t, float amount)
    {
        if (amount != 0f) HardpointOf(t.Weapon)?.ModifyMass(amount);
    }

    void FixedUpdate()
    {
        if (aircraft == null || !aircraft.LocalSim) return;
        if (Time.time >= nextRefresh)
        {
            nextRefresh = Time.time + RefreshS;
            Refresh();
        }

        if (tanks.Count == 0) return;
        bool released = false;
        foreach (Tank t in tanks)
        {
            // A tank whose wing box came off left with it: the game keeps its ammo count but never fires a store from a
            // detached part (Weapon.IsAttached), so its fuel is gone and its partner stays on.
            bool lost = !t.Weapon.IsAttached();
            bool attached = !lost && t.Weapon.GetAmmoLoaded() > 0;
            if (t.Attached && !attached)
            {
                if (lost)
                {
                    if (IcarusPlugin.Log.StageEnabled)
                        IcarusPlugin.Log.Stage("tip-tanks-lost", $"tip tank {t.Side} lost with its wing, {t.Fuel:0} kg in it", everyOccurrence: true);
                }
                else
                {
                    // The game took the full store mass off the wing; what already went to the cells came back first (ReturnMoved).
                    if (IcarusPlugin.Log.StageEnabled)
                        IcarusPlugin.Log.Stage("tip-tanks-release", $"tip tank {t.Side} released with {t.Fuel:0} kg; {t.Returned:0} kg had moved to the cells; mass {aircraft.GetMass():0} kg", everyOccurrence: true);
                    released = true;
                }
                t.Returned = 0f;
                t.Fuel = 0f;
            }
            else if (attached && (!t.Attached || t.Returned > 0f))
            {
                // Hung again (rearm). Mass returned with the tank still attached means a mission removed and refilled it
                // between two steps.
                t.Moved = 0f;
                t.Returned = 0f;
                t.Fuel = FuelKg;
            }

            t.Attached = attached;
        }

        if (released) ReleasePairs();
        Transfer(Time.fixedDeltaTime);
        Report();
    }

    // The other tank of a station goes with the first, through the same networked release the trigger uses.
    void ReleasePairs()
    {
        foreach (var station in tanks.Where(t => t.Attached && tanks.Any(o => o.Station == t.Station && !o.Attached)).Select(t => t.Station).Distinct().ToArray())
        {
            station.LaunchMount(aircraft, null, aircraft.GlobalPosition() + aircraft.transform.forward * 1000f);
        }
    }

    static float FreeSpace(FuelTank cell, out UnitPart? part)
    {
        part = null;
        if (cell == null) return 0f;
        part = CellPart(cell);
        if (part == null || part.IsDetached()) return 0f;
        return Mathf.Max(0f, cell.GetCapacity() - cell.fuelMass);
    }

    void Transfer(float dt)
    {
        float external = External;
        if (external <= 0f) return;
        List<FuelTank> cells = aircraft.GetFuelTanks();
        float room = 0f;
        foreach (FuelTank cell in cells) room += FreeSpace(cell, out _);

        float amount = Mathf.Min(room, external, TransferRate * dt);
        if (amount <= 0.0001f) return;
        foreach (FuelTank cell in cells)
        {
            float free = FreeSpace(cell, out var part);
            if (free <= 0f) continue;
            float share = amount * free / room;
            cell.fuelMass += share;
            if (part != null && part.rb != null) part.ModifyMass(share);
        }

        // Out of the tanks by what each holds, so a pair drains together.
        foreach (Tank t in tanks)
        {
            if (!t.Attached || t.Fuel <= 0f) continue;
            float share = amount * t.Fuel / external;
            t.Fuel -= share;
            t.Moved += share;
            ShiftStoreMass(t, -share);
        }
    }

    void Report()
    {
        if (!IcarusPlugin.Log.StageEnabled || Time.time < nextReport || ExternalCapacity <= 0f) return;
        nextReport = Time.time + ReportS;
        float cells = aircraft.GetFuelTanks().Sum(c => c == null ? 0f : c.fuelMass);
        IcarusPlugin.Log.Stage("tip-tanks-fuel", $"tip tanks {External:0} of {ExternalCapacity:0} kg, internal {cells:0} kg, fuel level {aircraft.GetFuelLevel():P1}, mass {aircraft.GetMass():0} kg");
    }

    void Update()
    {
        if (aircraft == null) return;
        if (!aircraft.LocalSim && Time.time >= nextRefresh)
        {
            nextRefresh = Time.time + RefreshS;
            Refresh();
        }

        if (!aircraft.LocalSim || !aircraft.IsServer || GameManager.IsLocalAircraft(aircraft)) return;
        Pilot pilot = aircraft.pilots[0];
        if (pilot == null || pilot.player != null || pilot.playerControlled) return;
        bool landing = pilot.currentState is AIPilotLandingState;
        // ReleasePairs takes the second of each pair after the first station launch.
        if (tanks.Any(t => t.Attached) && (External < 1f || landing))
        {
            foreach (WeaponStation station in tanks.Where(t => t.Attached).Select(t => t.Station).Distinct().ToArray())
            {
                if (!station.SafetyIsOn(aircraft))
                {
                    if (IcarusPlugin.Log.StageEnabled)
                        IcarusPlugin.Log.Stage("tip-tanks-ai-release", $"AI {aircraft.persistentID} releasing tip tanks: {(landing ? "landing" : "dry")}, fuel {External:0} kg, mass {aircraft.GetMass():0} kg", everyOccurrence: true);
                    station.LaunchMount(aircraft, null, aircraft.GlobalPosition() + aircraft.transform.forward * 1000f);
                }
            }
        }
    }

    // BareMetalLivery changes the wing's metallic map. ColorableMount supplies the hanging tank's paint and gloss, but its
    // metallic map still follows the wing.
    void Dress()
    {
        foreach (Tank t in tanks)
        {
            if (!t.Attached) continue;
            if (!wings.TryGetValue(t.Side, out Wing? wing) || wing != null && wing.Lens == null)
                wings[t.Side] = wing = FindWing(IcarusSystems.Parts(aircraft), t.Side);
            if (wing == null) continue;
            Material? livery = wing.Skin != null ? wing.Skin.sharedMaterial : null;
            if (t.Skin == null || livery == null || !livery.HasProperty(MetallicId) ||
                livery.GetTexture(MetallicId) is not Texture metallic || t.Metallic == metallic) continue;
            t.Skin.GetPropertyBlock(paint);
            paint.SetTexture(MetallicId, metallic);
            t.Skin.SetPropertyBlock(paint);
            t.Metallic = metallic;
        }
    }

    static Wing? FindWing(AeroPart[] parts, string side)
    {
        // The lens hangs on the outer wing skin's pieces, on the outer box; the box's one mesh draws those pieces, skin first.
        Transform? upperLens = parts.Where(p => p != null).SelectMany(p => p.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == "navlight_" + side);
        AeroPart? wing = upperLens == null ? null : upperLens.GetComponentInParent<AeroPart>();
        if (wing == null) return null;
        return new Wing
        {
            Lens = upperLens!,
            // the mesh that draws the skin the lens sits on
            Skin = upperLens!.parent != null ? upperLens.parent.GetComponentInParent<Renderer>() : null,
        };
    }

    static (Texture? Paint, Texture? Metallic, float? Gloss)? LiveryOf(Wing wing)
    {
        Material? livery = wing.Skin != null ? wing.Skin.sharedMaterial : null;
        if (livery == null) return null;
        return (livery.HasProperty(LiveryId) ? livery.GetTexture(LiveryId) : null,
            livery.HasProperty(MetallicId) ? livery.GetTexture(MetallicId) : null,
            livery.HasProperty(GlossId) ? livery.GetFloat(GlossId) : null);
    }

    static void Paint(Renderer skin, (Texture? Paint, Texture? Metallic, float? Gloss) livery, MaterialPropertyBlock block)
    {
        skin.GetPropertyBlock(block);
        if (livery.Paint is not null) block.SetTexture(LiveryId, livery.Paint);
        if (livery.Metallic is not null) block.SetTexture(MetallicId, livery.Metallic);
        if (livery.Gloss is float gloss) block.SetFloat(GlossId, gloss);
        skin.SetPropertyBlock(block);
    }

    // The mount's rack carries the store, so turning the rack turns the store with it; the
    // rack's origin is the tank's, so the tank stays where the mount put it. The round spawns where the store is, so it
    // spawns upright too. The rail is authored for the left tip (the store's -X, outboard there); once the store is upright
    // outboard is the store's +X on the right tip.
    static void AfterSpawnMount(Aircraft aircraft, Loadout.Mount mount, GameObject __result)
    {
        if (IcarusPlugin.FeaturesOff.Contains("tip-tank-flip") || __result == null || mount.WeaponMount == null || mount.WeaponMount.jsonKey != MountKey) return;
        foreach (MountedMissile store in __result.GetComponentsInChildren<MountedMissile>(true))
        {
            Transform rack = store.transform.parent;
            Transform root = aircraft.transform;
            bool turned = rack != null && Vector3.Dot(store.transform.up, root.up) < 0f;
            if (turned) rack!.RotateAround(store.transform.position, store.transform.forward, 180f);
            Vector3 local = root.InverseTransformPoint(store.transform.position);
            if (local.x > 0f) RailOf(store) = MountedMissile.RailDirection.Right;
            if (!aircraft.networked)
                store.gameObject.AddComponent<MountMetallic>().Source = FindWing(IcarusSystems.Parts(aircraft), local.x < 0f ? "L" : "R")?.Skin;
            if (IcarusPlugin.Log.StageEnabled)
                IcarusPlugin.Log.Stage("tip-tank-flip", $"tip tank {(local.x < 0f ? "L" : "R")} {(turned ? "turned" : "kept")}: at ({local.x:0.000}, {local.y:0.000}, {local.z:0.000}), " +
                    $"up {Vector3.Dot(store.transform.up, root.up):0.000}, forward {Vector3.Dot(store.transform.forward, root.forward):0.000}, rail {RailOf(store)}", everyOccurrence: true);
        }
    }

    // A released tank falls as its own round, a fresh copy of the round prefab the game spawns on every peer
    // (Spawner.SpawnMissile), not the store that hung: it takes the livery of the wing it left, as the
    // store had them. StartMissile runs on every peer once the round knows its owner.
    static void AfterStartMissile(Missile __instance)
    {
        if (IcarusPlugin.FeaturesOff.Contains("tip-tanks") || __instance.definition == null || __instance.definition.jsonKey != RoundKey
            || __instance.owner is not Aircraft aircraft) return;
        string side = aircraft.transform.InverseTransformPoint(__instance.transform.position).x < 0 ? "L" : "R";
        Wing? wing = FindWing(IcarusSystems.Parts(aircraft), side);
        if (wing != null)
        {
            Renderer? skin = __instance.GetComponent<Renderer>();
            var livery = LiveryOf(wing);
            if (skin != null && livery != null) Paint(skin, livery.Value, new MaterialPropertyBlock());
        }
        Vector3 spawn = aircraft.transform.InverseTransformPoint(__instance.transform.position);
        if (IcarusPlugin.Log.StageEnabled)
            IcarusPlugin.Log.Stage("tip-tanks-round", $"tip tank round {side} from {aircraft.persistentID} dressed in the jet's livery, spawned at ({spawn.x:0.000}, {spawn.y:0.000}, {spawn.z:0.000}), " +
                $"up {Vector3.Dot(__instance.transform.up, aircraft.transform.up):0.000}", everyOccurrence: true);
    }

    // The tank is authored as a bomb (the game releases it like one), so the HUD would draw the bombing sight (pipper, fall
    // line, time of flight). A tank has nothing to aim: swap in the game's no-weapon state, as with no station selected.
    // WeaponInfo.bomb stays set: only this HUD choice and the AI's bombing mode read it, and the AI never picks a tank
    // (zero effectiveness against every role).
    static int hudSwaps;

    static void AfterShowWeaponStation(CombatHUD __instance, WeaponStation weaponStation, ref HUDWeaponState ___weaponState, GameObject ___NoWeaponUI)
    {
        if (IcarusPlugin.FeaturesOff.Contains("tip-tank-hud") || weaponStation == null || !IsTank(weaponStation.WeaponInfo)) return;
        ___weaponState.gameObject.SetActive(false);
        Destroy(___weaponState.gameObject);
        // The same choice of HUD as the stock ShowWeaponStation: the 3D HUD's own no-weapon reticle, or the flat one.
        PhysicalHUDRoot? physical = SceneSingleton<HUDModeManager>.i != null && SceneSingleton<HUDModeManager>.i.IsPhysical3D ? SceneSingleton<PhysicalHUDRoot>.i : null;
        if (physical != null)
        {
            var reticle = Instantiate(physical.GetReticlePrefabForStation(null), physical.GetReticleMountForStation(null)).GetComponent<PhysicalHUDWeaponState>();
            reticle.SetHUDWeaponState(SceneSingleton<PhysicalHMDCenter>.i.TargetDesignator, __instance.aircraft, weaponStation);
            ___weaponState = reticle;
        }
        else
        {
            ___weaponState = Instantiate(___NoWeaponUI, SceneSingleton<FlightHud>.i.GetHUDCenter()).GetComponent<HUDWeaponState>();
            ___weaponState.SetHUDWeaponState(__instance.targetDesignator, __instance.aircraft, weaponStation);
        }
        if (IcarusPlugin.Log.StageEnabled)
            IcarusPlugin.Log.Stage("tip-tank-hud", $"tip tank selected, no weapon sight (selection {++hudSwaps})", everyOccurrence: true);
    }

    static void AfterGetFuelLevel(Aircraft __instance, ref float __result)
    {
        if (!__instance.TryGetComponent<TipTanks>(out var t)) return;
        float extra = t.ExternalCapacity;
        if (extra <= 0f) return;
        float capacity = 0f;
        foreach (FuelTank cell in __instance.GetFuelTanks())
        {
            if (cell != null) capacity += cell.GetCapacity();
        }

        __result = (__result * capacity + t.External) / (capacity + extra);
    }

    static void AfterGetFuelQuantity(Aircraft __instance, ref float __result)
    {
        if (__instance.TryGetComponent<TipTanks>(out var t)) __result += t.External;
    }
}
