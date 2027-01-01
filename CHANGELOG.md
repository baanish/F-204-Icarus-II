# Changelog

## Unreleased

- Rolling while you pull or push past Mach 1.8 no longer damages the spine or tears off a wing. An engine intake brushing the airframe counted as a crash.

## 0.7.3

- New mission: F-204 Icarus II - Hail Mary, under Missions in the game's mission list.
- The livery list no longer offers FS-12 Revoker liveries on the Icarus.
- The 25mm Rotary Cannon pod no longer hits your own jet when you fire in a push.
- AI Icarus with missiles left stay in the fight after dropping empty tip tanks.
- Refueling after you drop the tip tanks no longer removes fuel.

## 0.7.2

- The nozzle has more detail, and blue and bronze heat stains now spread onto the tail.

## 0.7.1

- Other players now see your afterburner stay lit while you burn tip tank fuel. The pilot, host and viewer all need 0.7.1.
- After you lose a wing, other players see you drop the remaining tip tank.
- A mission that halves your ammo no longer fires the remaining tip tank.
- The 3D HUD now warns of overspeed at 850 m/s instead of 580 m/s.
- Bare Metal tip tanks match the wings in the aircraft menu.
- If Blueprinter is missing, the startup log now says so.

## 0.7.0

Built for Nuclear Option 0.35.4.

- All seven liveries have a more detailed skin: panel joints and fasteners that show at flight distance, access covers, cooling louvers, FUEL, HYD and HOT stencils, light wear, and heat tint around the nozzle.
- The livery kit has the new panel lines and maps. The texture layout is the same, so liveries you already made still fit.
- When a mission takes away part-used tip tanks, the wings stay on. The burned fuel's weight came off the wing twice, which could break the aircraft apart.
- The cockpit stores page shows the wingtip and pylon stores on their own sides.
- The game's log no longer fills with errors before the main menu, which could set off Blueprinter's "broken or incompatible mod" warning.
- The cockpit clock has all its minute marks.
- The tip tank icon no longer shows a nav light, and the aircraft description counts all seven stations.

## 0.6.2

- The Icarus has its own engine sound again, outside and in the cockpit, in place of the FS-12 Revoker's: a turbojet's exhaust roar cut from an F110 recording, a turbine whine that holds its level as it rises with rpm, and an afterburner that lights with a thump before its roar builds.
- The cockpit screens play the Icarus's own boot sequence and wireframe video.
- Liveries built with the livery kit show in the Icarus's livery list again on Nuclear Option 0.35.1. To fix a livery built with an older kit, change the Aircraft line in its meta.json to "Aircraft": "F-204 Icarus II".

## 0.6.1

- Cockpit displays no longer stay blank on Nuclear Option 0.35.

## 0.6.0

- Runs on Nuclear Option 0.35, and needs Blueprinter 2.2.0 or later.
- The Baanish Armory's Lance pod and Karambit racks work on 0.35.
- The Icarus uses the stock FS-12 Revoker engine sound for now.

## 0.5.0

- The landing gear has a new motor sound, and the clunk now comes only as each leg locks.
- The Icarus uses the stock runway scrape in place of its own.
- With the Baanish Armory 0.4.0 installed, the wing pylons take a pod of four AGK-4 Lances, or two or four SAAM-18 Karambits.
- Missiles from the Aryx Weaponry Pack and Meridian Works stay in the conformal troughs after a rearm.
- Fuel service fills the tip tanks, and rearming no longer adds fuel to them.
- A surviving tip tank no longer feeds fuel to a wing that has broken off.
- Conformal and centreline stores keep their drag when the main gear retracts.
- The intakes keep clear of the wing boxes without the fix that ran every time the game moved the world origin, so fast flight loses a short hitch every few seconds.
- A change to the stock mission supply setting takes effect at the next mission load.

## 0.4.4

- The landing lamp no longer lights up the inside of the canopy as the gear comes down.

## 0.4.3

- The main gear springs are twice as stiff, so the Icarus no longer nearly tips over when you turn on the runway at takeoff speed.

## 0.4.2

- The tip tanks no longer carry nav lenses of their own. Those lenses looked lit but gave off no light. With tip tanks fitted, the tanks hide part of the wingtip position lights.

## 0.4.1

- The centreline's 25mm Rotary Cannon pod has a body of its own, drawn for the Icarus. It sits close under the belly, stops short of the conformal troughs and covers the barrels from below, with a rounded nose around them. The gun rides higher, inside it.
- The 20mm Autocannon pod fits the conformal stations as a pair. Each pod sits in its trough, rolled toward the belly.
- The 20mm Autocannon pod also goes on the inner wing pylons and the wingtips. On a wingtip it hides part of the position light from straight ahead.
- Under both Bare Metal liveries, the 25mm pod body and the 20mm pods turn bare metal with the airframe.

## 0.4.0

- The pilot sits 0.75 m farther forward, with the seat reclined 10 degrees, so the helmet sits between the canopy frames. The instrument panel is smaller and sits 3 cm lower.
- Damage holes expose frames, ribs and spars in the fuselage, wings and tail.
- The visible fuel bladders are gone. The fuselage and wing sections still hold fuel.
- Each intake can be shot off on its own, exposing the duct, cone and frames beneath. Losing either intake stops the engine.
- The engine can also die from damage to the centre section or tail cone.
- Missile hits can set the main fuel tank on fire again.
- The forward tank's fire now starts at the fuel cell behind the seat, not under the pilot.
- A brace between the cockpit and centre section keeps the whole nose on in most missile hits. In matched tests the nose came off in 8 of 15 hits before the brace and 7 of 72 with it.
- Seven liveries wear their faction's roundels on the fin and wings. Boscali players see BDF Matte Gray, pixel Gray Camo and Bare Metal in place of the four Primeva liveries.
- Saved missions keep the four original livery numbers, so jets already placed in a mission keep their paint.
- The aircraft menu opens in your side's Bare Metal until you pick another livery.
- The tip tanks and arrestor hook take their paint from the game's own livery system, and both Bare Metal schemes give them the polished finish. Their paint after a rearm has not been checked in the game.
- The [livery kit](docs/livery-kit/README.md) gives you a paint model, templates and all seven liveries as starting points. Build your PNG with the kit's builder in the game's Unity livery project, then pick the installed livery from the Icarus's livery list.
- A centreline station carries one GPO-500 or one GPO-N of either yield. It and the conformal stations block each other in the loadout menu, as they share the belly. It is last in the list, so saved loadouts keep their stations, and missions saved before it keep their Icarus loadouts.
- With the Aryx Weaponry Pack installed, the Icarus carries seven of its weapons: the IRM-S5 Gladius, MRM-S4 Broadsword, ARAD-45, AGM-27 Pyre, AGR-37 Jester, AGM-76 Atlatl and PGM-400LR. The Gladius and Jester also fit the conformal stations, and the PGM-400LR the centreline.
- With Meridian Works installed, the Icarus carries ten of its weapons: the SRM-8 Kukri, SRM-20 Merlin, AAM-120C, AAM-63 Falchion, AAM-90 Estoc, AAM-7 Sparrow, AGM-58, AGM-58F, AGM-190A Black Arrow and AGM-33L. The Kukri and Merlin also go on the wingtips, and the Kukri, Merlin, Falchion, AGM-58, AGM-58F and Black Arrow fit the conformal stations.
- Both packs are optional. Without one, the game log gains a "Weapon not found" line for each of its mounts and nothing else changes.
- The settings page lists only the player options, stock mission supply and helipad spawn. The diagnostics and the tuning knobs are in dev builds only (`tools/Build-Icarus.ps1 -Dev`); a released Icarus flies on its shipped values.
- The Icarus now has the `F-204 Icarus II` Steam Workshop tag the uploader requires for liveries. The tag was checked in game. A Workshop upload has yet to be tested end to end.

The game code falls back to PALA Navy for Primeva and BDF Matte Gray for Boscali when another player lacks your custom livery. This fallback has yet to be tested in multiplayer.

## 0.3.0

- Big missions run at nearly the unmodded frame rate. The mod searched every aircraft in the mission on every frame, even with no Icarus flying, which halved the frame rate in operations like Escalation. It now searches only when the game shifts the world origin.
- Each Icarus costs less to simulate: 32 simple collision shapes instead of 266, about as many as the Revoker, a weight distribution taken from those shapes as stock jets do, and no search for its tip tanks twice a second.
- Diagnostics are off by default. The mod no longer patches the game's bullet code, fixing conflicts with other mods that patch it.
- AI pilots drop the tip tanks when they start landing, even if the tanks still contain fuel.
- In the stock operations, the Primeva factory that built the Icarus instead of the Revoker now builds the two in turn, so Domination and Confrontation keep their Revoker production.
- The stock operations also get their Icarus supply and factory when started after changing their settings in Customize Mission. Before, that skipped them, so the AI had no Icarus to fly.
- AI pilots fly a runway final approach at the Icarus's landing speed for their weight, about 80 m/s when light, instead of coming in at 120 m/s and touching down hard.
- AI pilots taxi the Icarus at no more than 8 m/s, so it no longer tips onto a wingtip in taxiway turns and gets parked before it reaches the runway.
- A bigger engine: 90 kN dry and 135 kN with afterburner (was 65 and 110), afterburner fuel burn up 20%, and the engine weighs 1,500 kg instead of 1,150.
- An interceptor's radar: 60 km range (was 40), a narrower 20 degree cone off the nose (was 30), twice the power draw, and 271 kg instead of 65, which keeps the jet's balance with the heavier engine and the tail hook. Empty weight is 6,356 kg. Maximum takeoff weight is 11,600 kg, covering every standard loadout at full fuel.
- The Icarus can fly from the Hyperion carrier: it spawns on the deck and launches over the ski jump.
- An arrestor hook comes on every standard loadout in its own Tail Hook slot. It lowers itself on a carrier approach and catches the wire.
- Fitting the hook swaps the ventral fin for a longer one with a fairing for the hook. Without the hook the Icarus has its original fin.
- The hook and its fairing weigh 100 kg and add 5% drag, only when fitted.
- The ventral fin, the hook fairing and the hook wear the livery's paint. Bare Metal leaves them bare metal.
- A tip tank gauge in the cockpit, beside the fuel dial, shows the fuel left in each tip tank. A tank that is dropped or lost with its wing reads empty.
- New setting Tuning.AI MinimumCombatAltitude: the least height above the ground the AI holds while it fights the Icarus, live while you play.
- The Air Superiority, Strike and Close Support loadouts carry an MMR-S3 on each wingtip instead of the IRM-S2, every standard loadout carries AAM-29 Scythes on the conformal stations, Air Superiority carries twin racks of Scythes on its pylons instead of MMR-S3s, and Close Support an AGM-68 on each pylon instead of a rocket pod.
- The cockpit and forward fuselage are stronger to carry the heavier radar, so a hard launch or a hard pull doesn't snap the nose off.
- A stiffer nose gear spring, matched to the KR-67 Ifrit's under the heavier nose, so the nose no longer sags on the ski jump, and the nose gear no longer snaps off rolling over the carrier deck.
- The speed brakes produce twice the drag to help AI pilots slow down on carrier approaches. Heavy AI aircraft can still miss the recovery.
- The tail cone's joint is 10% stronger at 55 kN. Opening the speed brakes at top speed below about 5 km can still tear it off, from about Mach 1.70 near sea level, up from 1.62.

## 0.2.0 (2026-10-29)

- The Icarus no longer falls apart in a Boscali hangar's aircraft preview, and Boscali players can fly it from the aircraft menu. With no Boscali livery, the menu failed before it set the preview up; Boscali players now get all four PALA liveries there.
- The aircraft menu picks the Bare Metal livery for the Icarus by default, on both sides, instead of a random one.
- The Icarus unlocks at rank 2, beside the Brawler, instead of rank 3.
- The fuselage breaks up in sections, as a stock jet's does: the nose section, the two upper sections over the tanks, the aft section and the tail cone each come away whole with their skin, showing the tanks and engine inside.
- Pieces that break off collide with the rest of the jet instead of passing through it.
- The fuel tanks, intake ducts, radar and avionics, and the engine with its afterburner and nozzle are part of the section they sit in, as on stock jets, so nothing is left wedged inside a broken section, scraping, and the engine dies with the aft section.
- Full afterburner no longer tears the engine off in hard manoeuvres: the thrust goes into the aft section, as on stock jets, instead of through the engine's own joints.
- The wings no longer strike the aft section in fast rolls. The game's floating-origin shift set each piece of the jet back to its interpolated position, a different distance for each, so in a fast roll the wings jumped up to 13 cm out of place for one frame.
- The fuel cells look like rubberised fuel bladders instead of the generic equipment finish.
- In multiplayer, losing the nose section no longer stops the rest of a breakup from reaching the other players.
- The tail breaks up in more pieces: the tail cone with the speed brakes can come off behind the engine. Braces keep the tail stiff in hard pulls.
- Each wing breaks up in more pieces: the outer wing can come off at the crank, taking its share of the lift with it.
- The skin tears like a stock jet's: panel joints and rivet rows stay standing while damage opens the skin bay by bay with torn edges. It used to lose about half its skin in round holes by 80% health, starting with the clean metal.
- The skin is drawn from both sides, as on most stock jets: a damage hole or a broken section shows the inside of the skin instead of the sky through the far wall.
- The wing's ribs and fuel tanks no longer show through the top of the wing in hard pulls.
- The leading-edge flaps also droop with angle of attack, as the Brawler's slats do: from 10 degrees, fully down by 20, on top of the low-speed droop.
- The wing pylons carry the GPO-N nuclear bomb, at tactical (1.5 kt) or strategic (250 kt) yield, one per pylon.
- Tip tanks have their own line art in the weapon panel and loadout menu, and selecting them no longer brings up the bombing sight.
- The tip tanks hang from the Wingtip station beside the MMR-S3 and IRM-S2, so the loadout menu has one wingtip slot instead of two, and they release outboard from either tip. Mission files that still list a fourth Icarus loadout entry lose their tip tanks.
- Dropping the tip tanks once they are nearly empty no longer tears the jet apart.
- A tip tank lost with its wing no longer keeps feeding its fuel into the jet, and the other tank can still be dropped.
- New setting, off by default: Fun > HelipadSpawn lets players spawn the Icarus on helipads, standing on its tail with the gear up, and full afterburner launches it straight up. It is for the memes and not balanced. The AI never spawns there. Don't use it in multiplayer: a joining player's Icarus breaks apart on the pad as it spawns.

## 0.1.0 (2026-10-27)

The first version of the F-204 Icarus II, a Primeva interceptor based on the F-104 Starfighter.

- A flyable jet with a first-pass damage model, with breakable parts and internal structure. A missile hit tears off wings, the engine and tail surfaces.
- A custom cockpit on the game's own displays and HUD, with a live standby attitude ball, fuel gauge and clock.
- Six stations: wingtip rails, one underwing pylon a side (single store or twin air-to-air rack), and semi-recessed conformal belly stations whose missiles drop clear before their motors light. Four standard loadouts: Interceptor, Air Superiority, Strike and Close Support. No gun.
- Droppable Starfighter tip tanks, 170 US gal each, on the default Interceptor loadout. They burn before the internal fuel and drop as a pair.
- A modern afterburning turbojet: Mach 2.50 at 10 km and Mach 2.78 at 15 km measured in game before the latest tail and fuel changes, with an iris nozzle that opens with afterburner and vectors thrust up to 4 degrees.
- Automatic leading-edge and trailing-edge flaps, speed brakes, and F-104-style landing gear with doors.
- Four PALA liveries: Navy, Black, Desert splinter, and Bare Metal with its own metallic finish.
- Its own engine, gear and belly-scrape sounds.
- Its own map and plane select icon.
- In the stock operations Breakout, Confrontation, Domination, Escalation and Terminal Control (and their co-op versions), Primeva's AI fields the Icarus and one factory per mission builds it, behind the `[Missions] StockMissionSupply` setting, on by default.
- Live tuning of the engine, afterburner, thrust vectoring, wing and drag area and AI speeds from `BepInEx/config/baanish.icarus.cfg`, locked to the shipped values while another player is connected.
