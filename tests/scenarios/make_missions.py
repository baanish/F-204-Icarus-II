"""Write the runway, carrier, formation and Ignus flight missions from the framework templates.
  python tests/scenarios/make_missions.py
"""
import copy
import json
import math
import os
import pathlib

here = pathlib.Path(__file__).resolve().parent
config_path = here.parents[1] / 'tools/local-paths.json'
config = json.loads(config_path.read_text()) if config_path.is_file() else {}
templates = os.environ.get('ICARUS_MISSION_TEMPLATES') or config.get('mission_templates')
if not templates:
    raise ValueError('Set ICARUS_MISSION_TEMPLATES or mission_templates in tools/local-paths.json to the framework templates folder')
TEMPLATES = pathlib.Path(templates)
if not TEMPLATES.is_absolute():
    TEMPLATES = here.parents[1] / TEMPLATES
if not TEMPLATES.is_dir():
    raise ValueError('The configured mission templates folder does not exist')

AIRCRAFT, TITLE = "baanish_icarus", "F-204 Icarus II"
# The Icarus's AircraftDefinition, as the build's rest-pose report logs it: spawnOffset (0, 1.49, -0.62), restRotation.x
# -0.21 (nose up). Five empty keys fly it clean. Any other length loads the default loadout.
SPAWN_UP, REST_PITCH = 1.49, -0.21
CLEAN = {"Selected": [{"Key": ""} for _ in range(5)]}
HOOK = "baanish_icarus_tail_hook"  # the Tail Hook set's one mount (IcarusAuthor.TailHook.cs)
CENTRELINE = 4

# Sandrift's runway surface under runway_start's spot (x 27877, z -19300) is 136.93 m, as the framework's make_missions.py
# measured it; the origin starts spawnOffset.y plus 0.12 m above it, as runway_start does for the KR-67.
SANDRIFT_SURFACE = 136.93
# Ignus is x -81,920 to 81,920 and z -40,960 to 40,960 (MapSize 163,840 x 81,920, read by the Centurion's map diagnostic).
# Starting 3.9 km in from the west edge, heading east, leaves about 160 km ahead; z -25,000 leaves 66 km north for a turn.
IGNUS = {"Type": "GameWorldPrefab", "Path": "Terrain_naval"}
IGNUS_X, IGNUS_Z = -78000.0, -25000.0


def rotation(yaw_deg, pitch_deg):
    """Unity quaternion for yaw about +y, then pitch about the local x axis (negative x is nose up)."""
    cy, sy = math.cos(math.radians(yaw_deg) / 2), math.sin(math.radians(yaw_deg) / 2)
    cp, sp = math.cos(math.radians(pitch_deg) / 2), math.sin(math.radians(pitch_deg) / 2)
    return {"x": round(cy * sp, 6), "y": round(sy * cp, 6), "z": round(-sy * sp, 6), "w": round(cy * cp, 6)}


def icarus(slot, fuel, position=None, rot=None, speed=None):
    slot.update(type=AIRCRAFT, savedLoadout=copy.deepcopy(CLEAN), fuel=fuel)
    if position:
        slot["globalPosition"] = position
    if rot:
        slot["rotation"] = rot
    if speed is not None:
        slot["startingSpeed"] = speed


def save(m, name, description):
    m["missionSettings"]["description"] = f"{TITLE} test mission: {description}"
    (here / f"{name}.mission.json").write_text(json.dumps(m, indent=2) + "\n", encoding="utf-8")
    print(f"{name}.mission.json: {description}")


def template(name):
    return json.loads((TEMPLATES / f"{name}.mission.json").read_text(encoding="utf-8"))


m = template("runway_start")
icarus(m["aircraft"][0], 1.0, {"x": 27877.0, "y": round(SANDRIFT_SURFACE + SPAWN_UP + 0.12, 2), "z": -19300.0}, rotation(0, REST_PITCH), 0.0)
save(m, "icarus_runway", "the player's Icarus for Primeva parked on Sandrift Airbase's runway (Heartland) facing north, at rest, "
     "full fuel, clean, for fly mode=takeoff; no opponent.")

# Sandrift's runway Start is (27839, -19545), heading 4.3 (the framework's runway read, as its sortie example lands there).
# 19 km out on its extended centreline at 1,200 m is the framework landing example's straight-in hand-over. 23% fuel leaves
# about 20% on final after the roughly 100 s inbound at low throttle (offline fuel model: core fuel 0.45 to 2.5 kg per check).
hdg = math.radians(4.3)
m = template("airborne")
icarus(m["aircraft"][0], 0.23, {"x": round(27839 - math.sin(hdg) * 19000, 1), "y": 1200.0, "z": round(-19545 - math.cos(hdg) * 19000, 1)},
       rotation(4.3, 0), 150.0)
m["aircraft"][0]["savedLoadout"]["Selected"][CENTRELINE]["Key"] = "bomb_500_single"
save(m, "icarus_centreline_final_19km", "the player's Icarus for Primeva with bomb_500_single on its Centreline station, "
     "19 km out on Sandrift Airbase's runway centreline at 1,200 m, 23% fuel, for a straight-in fly mode=land; no opponent.")

m = template("airborne")
m["MapKey"] = IGNUS
icarus(m["aircraft"][0], 0.5, {"x": IGNUS_X, "y": 3000.0, "z": IGNUS_Z}, rotation(90, 0), 300.0)
m["aircraft"][0]["savedLoadout"]["Selected"][CENTRELINE]["Key"] = "bomb_500_single"
save(m, "icarus_centreline_bomb", "the player's Icarus for Primeva with bomb_500_single on its Centreline station, "
     "at 3,000 m MSL and 300 m/s over the sea (Ignus), half fuel, for the release; no opponent.")

for name, alt, speed, fuel, what in [
    ("icarus_ignus_1km_fast", 1000.0, 410.0, 0.5, "half fuel, for full-stick pulls and rolls near Mach 1.2 low down"),
    ("icarus_ignus_10km_half", 10000.0, 400.0, 0.5, "half fuel, for the sustained turn"),
    ("icarus_ignus_13km_40", 13000.0, 520.0, 0.4, "40% fuel, for hands-off pitch hold below half fuel"),
]:
    m = template("airborne")
    m["MapKey"] = IGNUS
    icarus(m["aircraft"][0], fuel, {"x": IGNUS_X, "y": alt, "z": IGNUS_Z}, rotation(90, 0), speed)
    save(m, name, f"the player's Icarus for Primeva airborne over Ignus at {alt:,.0f} m MSL (x {IGNUS_X:.0f}, z {IGNUS_Z:.0f}), heading 090, "
         f"{speed:.0f} m/s, with about 160 km of map ahead; {what}; clean; no opponent.")

m = template("group_airborne")
m["aircraft"] = m["aircraft"][:2]
for slot in m["aircraft"]:
    icarus(slot, 0.5)
save(m, "icarus_group", "two player slots, an Icarus each for Primeva at 3,000 m MSL heading north at 220 m/s, 1 km apart, "
     "7 km south of Sandrift Airbase (Heartland), half fuel, clean, for a loopback host and client; no opponent.")

# The Hyperion, Primeva's, where the game's own Carrier Duel puts it on Ignus (FleetCarrier1, heading about 092, open
# sea), holding still: no waypoints. Primeva's supply holds Icarus airframes for a player who joins on the carrier.
CARRIER = {"type": "FleetCarrier1", "faction": "Primeva", "globalPosition": {"x": -44692.49, "y": 5.63970947, "z": -36468.8672},
           "rotation": {"x": 0.0, "y": 0.719034255, "z": 0.0, "w": 0.6949746}, "CaptureStrength": {"IsOverride": False, "Value": 100.0},
           "CaptureDefense": {"IsOverride": False, "Value": 0.0}, "UniqueName": "Hyperion", "holdPosition": True, "skill": 0.7,
           "waypoints": []}


def carrier_mission(template_name):
    m = template(template_name)
    m["MapKey"] = IGNUS
    m["ships"] = [copy.deepcopy(CARRIER)]
    for faction in m["factions"]:
        if faction["factionName"] == "Primeva":
            faction["supplies"] = [s for s in faction.get("supplies", []) if s["UnitType"] != AIRCRAFT] + [{"UnitType": AIRCRAFT, "Count": 4}]
    return m


# Astern of the Hyperion on its heading, 15 km out at 1,200 m and 150 m/s with the hook and 20% fuel, the landing
# AI's 75 m/s approach weight (IcarusAuthor.Identity.cs LowFuelLandingMass), for fly mode=land onto its deck.
CARRIER_HDG = 2 * math.degrees(math.atan2(CARRIER["rotation"]["y"], CARRIER["rotation"]["w"]))
m = carrier_mission("airborne")
back = 15000.0
c = CARRIER["globalPosition"]
icarus(m["aircraft"][0], 0.2, {"x": round(c["x"] - math.sin(math.radians(CARRIER_HDG)) * back, 1), "y": 1200.0,
                               "z": round(c["z"] - math.cos(math.radians(CARRIER_HDG)) * back, 1)}, rotation(CARRIER_HDG, 0), 150.0)
m["aircraft"][0]["savedLoadout"]["Selected"][3]["Key"] = HOOK
save(m, "icarus_hyperion_final", f"the player's Icarus for Primeva 15 km astern of the Hyperion carrier (Ignus) at 1,200 m MSL, 150 m/s, "
     f"heading {CARRIER_HDG:03.0f} as the carrier, 20% fuel, clean but for its arrestor hook, for fly mode=land onto the deck; no opponent.")

# The Hyperion turned to face north, its Short Ski-jump runway (FleetCarrier1: Start (0.8, 10.2, -51.7), End
# (0.32, 15.4, 132.3) about the carrier's centre) running along +z, and the player's Icarus at rest on it 5 m ahead of its
# Start, at the Icarus's 1.4845788 m spawn height and aimed along the runway, at full fuel with the standard Interceptor
# loadout and the hook, the heaviest it launches: for fly mode=takeoff over the ski jump.
m = carrier_mission("airborne")
m["ships"][0]["rotation"] = {"x": 0.0, "y": 0.0, "z": 0.0, "w": 1.0}
yaw = math.atan2(0.32 - 0.8, 132.3 - -51.7)
icarus(m["aircraft"][0], 1.0, {"x": round(c["x"] + 0.8, 2), "y": round(c["y"] + 10.2 + 1.4845788, 8), "z": round(c["z"] - 51.7 + 5.0, 4)},
       {"x": 0.0, "y": math.sin(yaw / 2), "z": 0.0, "w": math.cos(yaw / 2)}, 0.0)
for station, key in enumerate(("baanish_icarus_tip_tank", "AAM4_single", "baanish_icarus_AAM2_conformal", HOOK)):
    m["aircraft"][0]["savedLoadout"]["Selected"][station]["Key"] = key
save(m, "icarus_hyperion_takeoff", "the player's Icarus for Primeva at rest on the Hyperion carrier's Short Ski-jump (Ignus, the carrier "
     "turned to face north), full fuel, the standard Interceptor loadout with its arrestor hook, for fly mode=takeoff over the ski jump; "
     "no opponent.")
