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
        // The owner's engine (audio research round 7, take A): round 6's steady turbine A, round 7's clean dark F110 dry
        // roar A and round 6's moderately violent reheat, public-domain derived (Audio/CREDITS.md). Each replaces the
        // Revoker clip of the engine layer it stands for, outside and in the cockpit, so the game's own layer laws drive
        // them; the airflow and distant layers keep the Revoker's clips. The spool pitch keeps the law the mix was made
        // for: Turbojet.Animate's base + (rpm ratio - 0.3) / 0.7 x range, at 0.45 and 1.05, is 1.5 x rpm ratio, which puts
        // the fan line at 1,220 Hz at full RPM; 0.4 is the turbine's gain.
        private const string AudioFolder = ModFolder + "/Audio";
        private const string TurbineClipPath = AudioFolder + "/turbine_a_f110_r6.wav";
        private const string DryClipPath = AudioFolder + "/dry_a_f110_r7.wav";
        private const string ReheatClipPath = AudioFolder + "/afterburner_m_f110_r6.wav";
        private const float TurbineVolume = 0.4f, TurbineBasePitch = 0.45f, TurbinePitchRange = 1.05f;
        private const string Reheat = "afterburners.Array.data[0].";
        private static readonly (string type, string field, string clip)[] EngineClips =
        {
            ("Turbojet", "exteriorSpoolSound", TurbineClipPath), ("Turbojet", "interiorSpoolSound", TurbineClipPath),
            ("Turbojet", "turbineSpoolAudio", TurbineClipPath), ("Turbojet", "turbineIntakeAudio", TurbineClipPath),
            ("Aircraft", "turbineAirExteriorSound", DryClipPath), ("Aircraft", "turbineAirInteriorSound", DryClipPath),
            ("Aircraft", "turbineAirAudio", DryClipPath), ("Aircraft", "exhaustAirMinAudio", DryClipPath), ("Aircraft", "exhaustAirMaxAudio", DryClipPath),
            ("JetNozzle", Reheat + "exteriorSound", ReheatClipPath), ("JetNozzle", Reheat + "interiorSound", ReheatClipPath), ("JetNozzle", Reheat + "source", ReheatClipPath),
        };
        // ReheatGain (src/Icarus) scales this GameObject's samples, so the reheat source lives alone on it: the
        // afterburner's distant source stays on thrust_vector at file level.
        private const string ReheatAudioName = "afterburner_audio";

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
            var jet = b.Root.GetComponentsInChildren(GameType("JetNozzle"), true).Single();
            var so = new SerializedObject(jet);
            var source = Prop(so, Reheat + "source");
            var donorReheat = (AudioSource)source.objectReferenceValue;
            var holder = new GameObject(ReheatAudioName) { layer = jet.gameObject.layer };
            holder.transform.SetParent(jet.transform, false);
            var reheat = holder.AddComponent<AudioSource>();
            if (!ComponentUtility.CopyComponent(donorReheat) || !ComponentUtility.PasteComponentValues(reheat))
                throw new InvalidOperationException("A17: couldn't copy the Revoker's afterburner AudioSource");
            source.objectReferenceValue = reheat;
            so.ApplyModifiedPropertiesWithoutUndo();
            Object.DestroyImmediate(donorReheat);
            b.Placed.Add(holder.transform);

            foreach (var (type, field, path) in EngineClips)
            {
                var clip = ImportEngineClip(path);
                var c = b.Root.GetComponentsInChildren(GameType(type), true).Single();
                if (GetRef(c, field) is AudioSource s) s.clip = clip;
                else Set(c, field, clip);
            }
            var engine = b.Root.GetComponent(GameType("Turbojet"));
            Set(engine, "turbineAudioVolume", TurbineVolume);
            Set(engine, "turbineAudioBasePitch", TurbineBasePitch);
            Set(engine, "turbineAudioPitchRange", TurbinePitchRange);
            b.Report.Add($"engine audio: {Path.GetFileName(TurbineClipPath)}, {Path.GetFileName(DryClipPath)}, {Path.GetFileName(ReheatClipPath)} on {EngineClips.Length} slots, reheat on {jet.name}/{ReheatAudioName}");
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
            foreach (var (type, field, path) in EngineClips)
            {
                var r = GetRef(b.Root.GetComponentsInChildren(GameType(type), true).Single(), field);
                var clip = r is AudioSource source ? source.clip : r;
                if (AssetDatabase.GetAssetPath(clip) != path) p.Add($"{type}.{field} plays {(clip == null ? "nothing" : clip.name)}, not {Path.GetFileName(path)}");
            }
            var engine = b.Root.GetComponent(GameType("Turbojet"));
            if (GetFloat(engine, "turbineAudioVolume") != TurbineVolume || GetFloat(engine, "turbineAudioBasePitch") != TurbineBasePitch
                || GetFloat(engine, "turbineAudioPitchRange") != TurbinePitchRange)
                p.Add("turbine pitch law off the researched 1.5 x RPM ratio at gain 0.4");
            var jet = b.Root.GetComponentsInChildren(GameType("JetNozzle"), true).Single();
            var reheat = GetRef(jet, Reheat + "source") as AudioSource;
            if (reheat == null || reheat.name != ReheatAudioName || reheat.GetComponents<AudioSource>().Length != 1)
                p.Add($"the reheat source isn't alone on {ReheatAudioName}, so ReheatGain would raise more than the reheat");
            foreach (var path in new[] { TurbineClipPath, DryClipPath, ReheatClipPath })
            {
                var s = ((AudioImporter)AssetImporter.GetAtPath(path)).defaultSampleSettings;
                if (s.compressionFormat != AudioCompressionFormat.PCM || s.loadType != AudioClipLoadType.DecompressOnLoad) p.Add(Path.GetFileName(path) + " isn't PCM decompressed on load");
            }
            return $"turbine, dry roar and reheat play the round 7 take A loops on {EngineClips.Length} engine slots, spool at 1.5 x RPM ratio and gain 0.4, reheat alone on {ReheatAudioName}";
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
