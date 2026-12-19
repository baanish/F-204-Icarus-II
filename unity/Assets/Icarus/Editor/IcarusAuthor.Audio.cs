using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Icarus.Editor
{
    public static partial class IcarusAuthor
    {
        // The engine is cut from the F110 hush-house recording (Audio/CREDITS.md, tools/engine_loops.py) and built as a
        // turbojet: the exhaust carries the sound, the whine sits under it. The F110 takes the spool, the low and high
        // exhaust and the reheat, each with its own cockpit cut where the game has a cockpit clip; the Revoker's turbine
        // intake and turbine air layers stay stock outside and in, as the bed of moving air around the jet, and so do the
        // airflow and distant layers. The game's layer laws drive every clip, with the Revoker's spool law unchanged,
        // since the stock intake shares it; the spool clip is slowed to suit it (tools/engine_loops.py), and SpoolGain
        // (src/Icarus) sets and holds the whine's level.
        private const string AudioFolder = ModFolder + "/Audio";
        private const string TurbineClipPath = AudioFolder + "/engine_turbine_f110.wav";
        private const string TurbineCockpitClipPath = AudioFolder + "/engine_turbine_cockpit_f110.wav";
        private const string ExhaustLowClipPath = AudioFolder + "/engine_exhaust_low_f110.wav";
        private const string ExhaustHighClipPath = AudioFolder + "/engine_exhaust_high_f110.wav";
        private const string ReheatClipPath = AudioFolder + "/engine_reheat_f110.wav";
        private const string ReheatCockpitClipPath = AudioFolder + "/engine_reheat_cockpit_f110.wav";
        private const string ReheatLightClipPath = AudioFolder + "/engine_reheat_light_f110.wav";
        private const string Reheat = "afterburners.Array.data[0].";
        private static readonly (string type, string field, string clip)[] EngineClips =
        {
            ("Turbojet", "exteriorSpoolSound", TurbineClipPath), ("Turbojet", "interiorSpoolSound", TurbineCockpitClipPath),
            ("Turbojet", "turbineSpoolAudio", TurbineClipPath),
            ("Aircraft", "exhaustAirMinAudio", ExhaustLowClipPath), ("Aircraft", "exhaustAirMaxAudio", ExhaustHighClipPath),
            ("JetNozzle", Reheat + "exteriorSound", ReheatClipPath), ("JetNozzle", Reheat + "interiorSound", ReheatCockpitClipPath),
            ("JetNozzle", Reheat + "source", ReheatClipPath),
        };
        private static readonly (string type, string field, string clip)[] StockEngineClips =
        {
            ("Turbojet", "turbineIntakeAudio", "Jet_Beef1_Turbine_Intake"),
            ("Aircraft", "turbineAirExteriorSound", "Jet_Beef1_Turbine_Air"), ("Aircraft", "turbineAirInteriorSound", "Jet_Beef1_Turbine_Air_Cockpit"),
            ("Aircraft", "intakeAirAudio", "Jet_Beef1_Front"),
        };
        // SpoolGain, ReheatAudio and SourceGain (src/Icarus) scale their GameObject's samples, so the spool, reheat, both
        // exhaust and light-up sources each live alone on one.
        private const string SpoolAudioName = "turbine_spool_audio", ReheatAudioName = "afterburner_audio", ReheatLightName = "afterburner_light";
        private const string ExhaustHighAudioName = "exhaust_high_audio", ExhaustLowAudioName = "exhaust_low_audio";

        private const string GearTravelClipPath = AudioFolder + "/gear_fold_icarus.wav";
        private const string GearLockClipPath = AudioFolder + "/gear_latch_icarus.wav";
        private static readonly string[] DonorAircraftClips = { "gearfold", "latch1" };
        // LandingGear plays fold and latch at these volumes (stock 0.3 each). The travel file matches the donor
        // gearfold's loudness, so 0.379 sits 2.0 dB over the donor in game, as the owner asked. The lock file is
        // 1.88 LU under the donor latch1 with its peak already at -1 dBTP, so 0.373 brings it level.
        private const float GearTravelVolume = 0.379f, GearLockVolume = 0.373f;
        // A leg opens its doors for 1 s before extending and closes them for 1 s after retracting, then latches, which
        // stops the travel clip (LandingGear.cs:369-446). The clip must last the slowest leg's cycle, 1 s +
        // foldDegrees / foldSpeed (the nose: 1 + 90 / 30 = 4 s), or the leg goes quiet before its lock.
        private const float GearDoorSeconds = 1f;
        // The kept stock clips, by component and field: the owner heard the new ones and chose these.
        private static readonly (string type, string field, string clip)[] StockAircraftClips =
        {
            ("Aircraft", "scrapeSound", "runway scrape"),
            ("LandingGear", "tireNoiseSound", "wheelRollingRoad"), ("LandingGear", "tireSkidSound", "wheelSlidingRoad"),
            ("Airbrake", "airbrakeSound", "airbrake"), ("Canopy", "ejectSound", "canopyJettison"), ("FlareEjector", "ejectionSound", "flare1"),
        };

        private static void BuildEngineAudio(Build b)
        {
            var engine = b.Root.GetComponent(GameType("Turbojet"));
            var jet = b.Root.GetComponentsInChildren(GameType("JetNozzle"), true).Single();
            MoveSource(b, engine, "turbineSpoolAudio", engine.transform, SpoolAudioName);
            var reheat = MoveSource(b, jet, Reheat + "source", jet.transform, ReheatAudioName);
            var aircraft = b.Root.GetComponent(GameType("Aircraft"));
            MoveSource(b, aircraft, "exhaustAirMaxAudio", ((AudioSource)GetRef(aircraft, "exhaustAirMaxAudio")).transform, ExhaustHighAudioName);
            MoveSource(b, aircraft, "exhaustAirMinAudio", ((AudioSource)GetRef(aircraft, "exhaustAirMinAudio")).transform, ExhaustLowAudioName);

            foreach (var (type, field, path) in EngineClips)
            {
                var clip = ImportEngineClip(path);
                var c = b.Root.GetComponentsInChildren(GameType(type), true).Single();
                if (GetRef(c, field) is AudioSource s) s.clip = clip;
                else Set(c, field, clip);
            }

            var light = CopySource(b, reheat, jet.transform, ReheatLightName);
            light.clip = ImportEngineClip(ReheatLightClipPath);
            light.loop = false;
            light.playOnAwake = false;
            light.enabled = true;
            b.Report.Add($"engine audio: {EngineClips.Length} F110 slots, {StockEngineClips.Length} kept stock, spool on {SpoolAudioName}, reheat on {jet.name}/{ReheatAudioName} with {ReheatLightName}");
        }

        // The game's source, moved alone onto a new child of parent with every setting kept, and the field pointed at it.
        private static AudioSource MoveSource(Build b, Component owner, string field, Transform parent, string name)
        {
            var so = new SerializedObject(owner);
            var prop = Prop(so, field);
            var donor = (AudioSource)prop.objectReferenceValue;
            var moved = CopySource(b, donor, parent, name);
            prop.objectReferenceValue = moved;
            so.ApplyModifiedPropertiesWithoutUndo();
            Object.DestroyImmediate(donor);
            return moved;
        }

        private static AudioSource CopySource(Build b, AudioSource from, Transform parent, string name)
        {
            var holder = new GameObject(name) { layer = parent.gameObject.layer };
            holder.transform.SetParent(parent, false);
            var copy = holder.AddComponent<AudioSource>();
            if (!ComponentUtility.CopyComponent(from) || !ComponentUtility.PasteComponentValues(copy))
                throw new InvalidOperationException($"A17: couldn't copy the AudioSource {from.name} onto {name}");
            b.Placed.Add(holder.transform);
            return copy;
        }

        private static void BuildAircraftSounds(Build b)
        {
            var travel = ImportEngineClip(GearTravelClipPath);
            var lockClip = ImportEngineClip(GearLockClipPath);
            foreach (var gear in b.Root.GetComponentsInChildren(GameType("LandingGear"), true))
            {
                Set(gear, "foldSound", travel);
                Set(gear, "foldVolume", GearTravelVolume);
                Set(gear, "latchSound", lockClip);
                Set(gear, "latchVolume", GearLockVolume);
            }
            b.Report.Add($"aircraft sounds: {Path.GetFileName(GearTravelClipPath)} at {GearTravelVolume}, {Path.GetFileName(GearLockClipPath)} at {GearLockVolume}");
        }

        // PCM, decompressed on load: the loops are seamless and the reheat sits at its clean -1.2 dBTP ceiling, so no
        // lossy re-encode. The aircraft sounds load the same way.
        private static AudioClip ImportEngineClip(string path)
        {
            if (!(AssetImporter.GetAtPath(path) is AudioImporter importer))
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                importer = AssetImporter.GetAtPath(path) as AudioImporter ?? throw new FileNotFoundException("Icarus clip missing; see Audio/CREDITS.md", path);
            }
            var settings = importer.defaultSampleSettings;
            if (settings.loadType != AudioClipLoadType.DecompressOnLoad || settings.compressionFormat != AudioCompressionFormat.PCM
                || settings.sampleRateSetting != AudioSampleRateSetting.PreserveSampleRate)
            {
                settings.loadType = AudioClipLoadType.DecompressOnLoad;
                settings.compressionFormat = AudioCompressionFormat.PCM;
                settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
                importer.defaultSampleSettings = settings;
                importer.SaveAndReimport();
            }
            return Load<AudioClip>(path);
        }

        private static string CheckEngineAudio(Build b, List<string> p)
        {
            Object Clip(string type, string field)
            {
                var r = GetRef(b.Root.GetComponentsInChildren(GameType(type), true).Single(), field);
                return r is AudioSource source ? source.clip : r;
            }
            foreach (var (type, field, path) in EngineClips)
            {
                var clip = Clip(type, field);
                if (AssetDatabase.GetAssetPath(clip) != path) p.Add($"{type}.{field} plays {(clip == null ? "nothing" : clip.name)}, not {Path.GetFileName(path)}");
            }
            foreach (var (type, field, stock) in StockEngineClips)
            {
                var clip = Clip(type, field);
                if (clip == null || !clip.name.StartsWith(stock + "_PLACEHOLDER", StringComparison.Ordinal)) p.Add($"{type}.{field} plays {(clip == null ? "nothing" : clip.name)}, not the kept stock {stock}");
            }
            var engine = b.Root.GetComponent(GameType("Turbojet"));
            void Alone(AudioSource s, string name, Transform parent)
            {
                if (s == null || s.name != name || s.transform.parent != parent || s.GetComponents<AudioSource>().Length != 1)
                    p.Add($"{name} doesn't hold its source alone under {parent.name}, so its gain would scale more than it");
            }
            var jet = b.Root.GetComponentsInChildren(GameType("JetNozzle"), true).Single();
            Alone(GetRef(engine, "turbineSpoolAudio") as AudioSource, SpoolAudioName, engine.transform);
            Alone(GetRef(jet, Reheat + "source") as AudioSource, ReheatAudioName, jet.transform);
            var aircraft = b.Root.GetComponent(GameType("Aircraft"));
            foreach (var (field, name) in new[] { ("exhaustAirMaxAudio", ExhaustHighAudioName), ("exhaustAirMinAudio", ExhaustLowAudioName) })
                if (GetRef(aircraft, field) is AudioSource exhaust) Alone(exhaust, name, exhaust.transform.parent);
            var light = jet.transform.Find(ReheatLightName);
            var lightSource = light == null ? null : light.GetComponent<AudioSource>();
            Alone(lightSource, ReheatLightName, jet.transform);
            if (lightSource != null && (AssetDatabase.GetAssetPath(lightSource.clip) != ReheatLightClipPath || lightSource.loop || lightSource.playOnAwake))
                p.Add($"{ReheatLightName} isn't the one-shot {Path.GetFileName(ReheatLightClipPath)}");
            foreach (var path in EngineClips.Select(e => e.clip).Append(ReheatLightClipPath).Distinct())
            {
                var s = ((AudioImporter)AssetImporter.GetAtPath(path)).defaultSampleSettings;
                if (s.compressionFormat != AudioCompressionFormat.PCM || s.loadType != AudioClipLoadType.DecompressOnLoad) p.Add(Path.GetFileName(path) + " isn't PCM decompressed on load");
            }
            return $"{EngineClips.Length} F110 engine slots and {StockEngineClips.Length} kept stock, spool, reheat, both exhausts and light-up each alone on their source";
        }

        private static string CheckAircraftSounds(Build b, List<string> p)
        {
            static string ClipName(Object o) => o == null ? "nothing" : o.name;
            static bool IsStock(Object o, string stock) => o != null && o.name.StartsWith(stock + "_PLACEHOLDER", StringComparison.Ordinal);
            var donor = b.Root.GetComponentsInChildren<Component>(true).Where(c => c != null && !(c is Transform))
                .SelectMany(c => { var it = new SerializedObject(c).GetIterator(); var refs = new List<string>();
                    while (it.Next(true)) if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue is AudioClip clip
                        && DonorAircraftClips.Any(n => IsStock(clip, n))) refs.Add($"{c.name}.{it.propertyPath} = {clip.name}");
                    return refs; }).ToArray();
            p.AddRange(donor.Select(d => "donor aircraft clip: " + d));

            var travel = Load<AudioClip>(GearTravelClipPath);
            var gears = b.Root.GetComponentsInChildren(GameType("LandingGear"), true);
            if (gears.Length != 3) p.Add($"{gears.Length} LandingGear, expected 3");
            var slowest = 0f;
            foreach (var gear in gears)
            {
                if (AssetDatabase.GetAssetPath(GetRef(gear, "foldSound")) != GearTravelClipPath) p.Add($"{gear.name} foldSound is {ClipName(GetRef(gear, "foldSound"))}");
                if (AssetDatabase.GetAssetPath(GetRef(gear, "latchSound")) != GearLockClipPath) p.Add($"{gear.name} latchSound is {ClipName(GetRef(gear, "latchSound"))}");
                if (GetFloat(gear, "foldVolume") != GearTravelVolume || GetFloat(gear, "latchVolume") != GearLockVolume)
                    p.Add($"{gear.name} fold/latch volume {GetFloat(gear, "foldVolume")}/{GetFloat(gear, "latchVolume")}, expected {GearTravelVolume}/{GearLockVolume}");
                slowest = Mathf.Max(slowest, GearDoorSeconds + Mathf.Abs(GetFloat(gear, "foldDegrees")) / GetFloat(gear, "foldSpeed"));
            }
            if (travel.length <= slowest) p.Add($"gear travel clip {travel.length:F2} s ends before the slowest leg's {slowest:F2} s cycle");

            var kept = 0;
            foreach (var (type, field, stock) in StockAircraftClips)
            {
                var holders = b.Root.GetComponentsInChildren(GameType(type), true);
                if (holders.Length == 0) p.Add($"no {type} left to keep the stock {stock}");
                foreach (var c in holders)
                {
                    var r = GetRef(c, field);
                    var clip = r is AudioSource source ? source.clip : r;
                    if (!IsStock(clip, stock)) p.Add($"{type}.{field} on {c.name} plays {ClipName(clip)}, not the kept stock {stock}");
                    else kept++;
                }
            }
            foreach (var path in new[] { GearTravelClipPath, GearLockClipPath })
            {
                var s = ((AudioImporter)AssetImporter.GetAtPath(path)).defaultSampleSettings;
                if (s.compressionFormat != AudioCompressionFormat.PCM || s.loadType != AudioClipLoadType.DecompressOnLoad) p.Add(Path.GetFileName(path) + " isn't PCM decompressed on load");
            }
            return $"{gears.Length} legs play the Icarus travel ({travel.length:F2} s, slowest cycle {slowest:F2} s) at {GearTravelVolume} and lock at {GearLockVolume}, {kept} kept stock slots, no donor gearfold or latch1";
        }
    }
}
