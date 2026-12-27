using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Icarus.Editor
{
    public static partial class IcarusAuthor
    {
        // The generator's slots are remapped by name. Fairings share the wing paint; internals keep stock trims.
        private const string SkinSlot = "Icarus_Body";
        private const string NavFairingSlot = "Icarus_NavFairing";
        // art/blender/uvs.py ATLAS_SIZE: every skin, livery and damage map is this square.
        private const int SkinSize = 4096;
        private const string GlassSlot = "Icarus_Glass";
        private const string SkinPath = SkinFolder + "/Icarus_skin.mat";
        private static readonly (string Slot, Color32 Colour, float Metallic, float Smoothness)[] FlatSlots =
        {
            ("Icarus_Duct", new Color32(13, 13, 13, 255), 0f, 0.2f),
            ("Icarus_FuelCell", new Color32(89, 77, 53, 255), 0f, 0.15f),
            ("Icarus_WellDetail", new Color32(52, 54, 58, 255), 0.5f, 0.35f),
            ("Icarus_Petal", new Color32(180, 175, 170, 255), 0.85f, 0.7f),
            ("Icarus_Seal", new Color32(143, 140, 137, 255), 0.85f, 0.6f),
            ("Icarus_Int_Fuel", new Color32(238, 196, 97, 255), 0f, 0.4f),
            ("Icarus_Int_Engine", new Color32(149, 145, 140, 255), 0.9f, 0.6f),
            ("Icarus_Int_Structure", new Color32(219, 221, 224, 255), 0.6f, 0.5f),
            ("Icarus_Int_Avionics", new Color32(124, 180, 149, 255), 0.1f, 0.4f),
            ("Icarus_Int_Bay", new Color32(89, 89, 92, 255), 0f, 0.2f),
            ("Icarus_Frame", new Color32(50, 52, 55, 255), 0.6f, 0.5f),
            ("Icarus_Strut", new Color32(219, 220, 221, 255), 1f, 0.75f),
            ("Icarus_Tyre", new Color32(49, 49, 49, 255), 0f, 0.1f),
        };
        // The stock slots (materials.py STOCK), each the game material Blueprinter patches in for its placeholder.
        private static readonly string[] StockSlots =
        {
            "jet_mechanical", "aircraft_structure", "honeycomb", "Matte_black", "Mirror", "Aircraft_wheels", "Fighter1_gear", "fighter1_canopy",
            "tacScreenDisplay", "CockpitWarningLight", "hotas", "Seats", "light_red_off", "light_green_off",
            "slimelight_on",
        };
        private static Material AuthorSkin()
        {
            var albedo = ImportSkinTexture("Icarus_livery_1.png", true, false, TextureImporterFormat.DXT1);
            var skin = new Material(Load<Shader>(Stock + "Shader/Shader Graphs_AircraftSkin_PLACEHOLDER.shader")) { name = "Icarus_skin" };
            skin.SetTexture("_Basecolor", albedo);
            skin.SetTexture("_Livery", albedo);
            skin.SetTexture("_Metallic", ImportSkinTexture("Icarus_skin_m.png", false, false, TextureImporterFormat.DXT5));
            skin.SetTexture("_Normal", ImportSkinTexture("Icarus_skin_n.png", false, true, TextureImporterFormat.DXT5));
            skin.SetTexture("_AO", ImportSkinTexture("Icarus_skin_ao.png", false, false, TextureImporterFormat.DXT1));
            skin.SetTexture("_BasecolorDmg", ImportSkinTexture("Icarus_skin_dmg_b.png", true, false, TextureImporterFormat.DXT5));
            skin.SetTexture("_NormalDmg", ImportSkinTexture("Icarus_skin_dmg_n.png", false, true, TextureImporterFormat.DXT5));
            skin.SetFloat("_HitPoints", 100f);
            skin.SetFloat("_Glossiness", 0f);
            return SaveAsset(skin, SkinPath);
        }

        // Slot name -> material. The canopy wears the Revoker canopy's own glass, so the stock Canopy can crack it.
        private static Dictionary<string, Material> SlotMaterialMap(Material skin, GameObject donor)
        {
            var glass = donor.transform.Find("fuselage/cockpit/canopyHingea/canopyHingeb/canopyFrame/canopyGlass_exterior")?.GetComponent<MeshRenderer>()?.sharedMaterial
                ?? throw new MissingReferenceException("The Revoker's canopyGlass_exterior has no material");
            var map = new Dictionary<string, Material> { { SkinSlot, skin }, { GlassSlot, glass } };
            map[NavFairingSlot] = skin;
            foreach (var (slot, colour, metallic, smoothness) in FlatSlots)
                map[slot] = AuthorFlat(slot, colour, metallic, smoothness);
            var nozzle = AuthorFlat("Icarus_Nozzle", new Color32(255, 255, 255, 255), 1f, 1f);
            nozzle.SetTexture("_BaseMap", skin.GetTexture("_Basecolor"));
            nozzle.SetTexture("_MetallicGlossMap", skin.GetTexture("_Metallic"));
            nozzle.SetTexture("_BumpMap", skin.GetTexture("_Normal"));
            nozzle.SetTexture("_OcclusionMap", skin.GetTexture("_AO"));
            nozzle.EnableKeyword("_METALLICSPECGLOSSMAP");
            nozzle.EnableKeyword("_NORMALMAP");
            nozzle.EnableKeyword("_OCCLUSIONMAP");
            EditorUtility.SetDirty(nozzle);
            map.Add(nozzle.name, nozzle);
            foreach (var slot in StockSlots)
                map[slot] = Load<Material>(Stock + "Material/" + slot + "_PLACEHOLDER.mat");
            // The inner panes' slot keeps its old name; the game calls the Revoker's inner glass fighter1_glass_int.
            map["fighter1_canopy_int"] = Load<Material>(Stock + "Material/fighter1_glass_int_PLACEHOLDER.mat");
            AuthorCockpitMaterial(map);
            return map;
        }

        // A copy of the stock Lit material, opaque, untextured, in one colour.
        private static Material AuthorFlat(string name, Color32 colour, float metallic, float smoothness)
        {
            var m = new Material(Load<Material>(Stock + "Material/jet_mechanical_PLACEHOLDER.mat")) { name = name };
            m.SetFloat("_AlphaClip", 0f);
            m.SetFloat("_AlphaToMask", 0f);
            m.DisableKeyword("_ALPHATEST_ON");
            m.SetOverrideTag("RenderType", "Opaque");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
            foreach (var map in new[] { "_BaseMap", "_MainTex", "_MetallicGlossMap", "_BumpMap", "_OcclusionMap" })
                if (m.HasProperty(map))
                    m.SetTexture(map, null);
            foreach (var keyword in new[] { "_METALLICSPECGLOSSMAP", "_NORMALMAP", "_OCCLUSIONMAP" })
                m.DisableKeyword(keyword);
            m.SetColor("_BaseColor", colour);
            m.SetColor("_Color", colour);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smoothness);
            return SaveAsset(m, SkinFolder + "/" + name + ".mat");
        }

        private static Texture2D ImportSkinTexture(string name, bool sRgb, bool normalMap, TextureImporterFormat format)
        {
            string path;
            if (name.StartsWith("Icarus_livery_"))
                path = RequireFactionMarked(name);
            else
            {
                var source = Path.Combine(ExportFolder, "textures", name);
                var gate = (Dictionary<string, object>)MiniJson.Parse(File.ReadAllText(Path.Combine(RepoRoot, "art/textures/gate.json")));
                var hashes = (Dictionary<string, object>)gate["outputs"];
                var bytes = File.ReadAllBytes(source);
                if (!hashes.TryGetValue(name, out var expected) || Sha256(bytes) != (string)expected)
                    throw new InvalidDataException("skin texture differs from gate.json: " + name);
                path = SkinFolder + "/" + name;
                if (!File.Exists(path) || Sha256(File.ReadAllBytes(path)) != (string)expected)
                {
                    File.WriteAllBytes(path, bytes);
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                }
                if (Sha256(File.ReadAllBytes(path)) != (string)expected)
                    throw new InvalidDataException("skin texture copy SHA mismatch: " + name);
            }
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = sRgb;
            importer.maxTextureSize = SkinSize;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaSource = format == TextureImporterFormat.DXT1 ? TextureImporterAlphaSource.None : TextureImporterAlphaSource.FromInput;
            importer.textureCompression = TextureImporterCompression.Compressed;
            // The default platform takes only Automatic; the explicit DXT format goes on the Standalone override.
            var platform = importer.GetDefaultPlatformTextureSettings();
            platform.maxTextureSize = SkinSize;
            platform.format = TextureImporterFormat.Automatic;
            importer.SetPlatformTextureSettings(platform);
            var standalone = importer.GetPlatformTextureSettings("Standalone");
            standalone.overridden = true;
            standalone.maxTextureSize = SkinSize;
            standalone.format = format;
            importer.SetPlatformTextureSettings(standalone);
            importer.SaveAndReimport();
            var texture = Load<Texture2D>(path);
            if (texture.width != SkinSize || texture.height != SkinSize)
                throw new InvalidDataException("skin texture must be " + SkinSize + " square: " + name);
            return texture;
        }

        // The livery textures carry the game's faction roundels, so they are never in the repository:
        // art/textures/faction_marks.py paints them into the Liveries folder and records their hashes. Only those exact
        // files build; a missing or logo-free texture stops B0 here instead of shipping a livery without its roundels.
        private static string RequireFactionMarked(string name)
        {
            const string fix = "run `python art/textures/faction_marks.py` (it reads the roundels from game_export in tools/local-paths.json)";
            var record = Path.Combine(RepoRoot, ".cache/faction-marks/marks.json");
            if (!File.Exists(record))
                throw new InvalidDataException($"no faction-marked livery textures yet: {fix}");
            var marks = (Dictionary<string, object>)MiniJson.Parse(File.ReadAllText(record));
            var inputs = (Dictionary<string, object>)marks["inputs"];
            if ((string)inputs["record"] != Sha256(File.ReadAllBytes(Path.Combine(RepoRoot, "art/textures/faction_marks.json"))))
                throw new InvalidDataException($"the faction-marked textures predate art/textures/faction_marks.json: {fix}");
            var outputs = (Dictionary<string, object>)marks["outputs"];
            var path = LiveryFolder + "/" + name;
            if (!outputs.TryGetValue(name, out var expected) || !File.Exists(path) || Sha256(File.ReadAllBytes(path)) != (string)expected)
                throw new InvalidDataException($"{name} is not the faction-marked texture: {fix}");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return path;
        }

        private sealed class LiveryEntry
        {
            public string Name;
            public Object Faction, Data;
        }

        // Livery specifications as the aircraft's list holds them, by id: a mission saves a jet's livery as its index in
        // this list (SavedAircraft.livery), so the four PALA liveries 0.3.0 shipped keep indices 0 to 3 and BDF's follow
        // as 4 to 6. AircraftParameters.GetFirstLiveryForFaction, the livery a jet wears until its own loads, is
        // therefore PALA Navy and BDF Matte Gray. tests/scenarios/make_missions.py indexes its missions by the same order.
        private static List<Dictionary<string, object>> LiverySpecs() =>
            Directory.GetFiles(Path.Combine(RepoRoot, "art/textures/liveries"), "*.json")
                .Select(f => (Dictionary<string, object>)MiniJson.Parse(File.ReadAllText(f)))
                .OrderBy(s => System.Convert.ToInt32(s["id"]))
                .ToList();

        private static Object FactionAsset(string faction) => faction switch
        {
            "PALA" => Load<Object>(Stock + "MonoBehaviour/Primeva_PLACEHOLDER.asset"),
            "BDF" => Load<Object>(Stock + "MonoBehaviour/Boscali_PLACEHOLDER.asset"),
            _ => throw new InvalidDataException("unknown livery faction " + faction),
        };

        private static List<LiveryEntry> AuthorLiveries(Texture2D skinLivery)
        {
            var result = new List<LiveryEntry>();
            foreach (var old in new[] { "icarus_pala_blockout", "icarus_pala_steel" })
                AssetDatabase.DeleteAsset(LiveryFolder + "/" + old + ".asset");
            var specs = LiverySpecs();
            if (specs.Count != 7) throw new InvalidDataException("expected seven livery specifications, four PALA and three BDF");
            foreach (var spec in specs)
            {
                var id = System.Convert.ToInt32(spec["id"]);
                var faction = (string)spec["faction"];
                var data = ScriptableObject.CreateInstance(GameType("LiveryData"));
                data.name = "icarus_" + faction.ToLowerInvariant() + "_" + id;
                var so = new SerializedObject(data);
                Prop(so, "Texture").objectReferenceValue = id == 1 ? skinLivery : ImportSkinTexture("Icarus_livery_" + id + ".png", true, false, TextureImporterFormat.DXT1);
                Prop(so, "Glossiness").floatValue = System.Convert.ToSingle(spec["glossiness"]);
                var dominant = (List<object>)spec["dominant"];
                var colors = Prop(so, "Colors");
                colors.arraySize = 1;
                colors.GetArrayElementAtIndex(0).FindPropertyRelative("Color").colorValue = new Color32(System.Convert.ToByte(dominant[0]), System.Convert.ToByte(dominant[1]), System.Convert.ToByte(dominant[2]), 255);
                colors.GetArrayElementAtIndex(0).FindPropertyRelative("Count").intValue = 1;
                so.ApplyModifiedPropertiesWithoutUndo();
                result.Add(new LiveryEntry
                {
                    Name = (string)spec["name"],
                    Faction = FactionAsset(faction),
                    Data = SaveAsset(data, LiveryFolder + "/" + data.name + ".asset"),
                });
            }
            return result;
        }

        private static void AuthorLiveryMaterialCarrier(Build b)
        {
            // One material per Bare Metal livery (PALA's 4, BDF's 7) holding its livery and its own metallic map.
            var held = new List<Material> { b.Skin };
            foreach (var id in BareMetalLiveryIds())
            {
                var bare = new Material(b.Skin) { name = id == 4 ? "Icarus_bare_metal" : "Icarus_bare_metal_" + id };
                bare.SetTexture("_Livery", Load<Texture2D>(LiveryFolder + "/Icarus_livery_" + id + ".png"));
                bare.SetTexture("_Metallic", ImportSkinTexture("Icarus_livery_" + id + "_m.png", false, false, TextureImporterFormat.DXT5));
                held.Add(SaveAsset(bare, SkinFolder + "/" + bare.name + ".mat"));
            }
            // BareMetalLivery reads slot 0 as the untouched skin and every later slot as a Bare Metal livery/map pair.
            var carrier = new GameObject("Icarus_livery_materials") { layer = 3 };
            carrier.SetActive(false);
            carrier.transform.SetParent(b.Root.transform, false);
            var renderer = carrier.AddComponent<MeshRenderer>();
            renderer.enabled = false;
            renderer.sharedMaterials = held.ToArray();
        }

        private static int[] BareMetalLiveryIds() =>
            LiverySpecs().Where(s => (string)s["pattern"] == "bands").Select(s => System.Convert.ToInt32(s["id"])).OrderBy(i => i).ToArray();

        // Every mesh renderer wearing the skin goes in its part's damageMaterial.renderers, the only renderers UnitPart.SetLivery
        // paints and tints with damage.
        private static void ListLiveryRenderers(Build b)
        {
            AuthorLiveryMaterialCarrier(b);
            var aeroType = GameType("AeroPart");
            var listed = 0;
            foreach (var renderer in b.Root.GetComponentsInChildren<MeshRenderer>(true)
                .Where(r => r.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh != null && r.sharedMaterials.Contains(b.Skin)))
            {
                var owner = renderer.GetComponentInParent(aeroType, true);
                if (owner == null) throw new InvalidDataException("skin renderer has no part owner: " + renderer.name);
                var so = new SerializedObject(owner);
                var list = so.FindProperty("damageMaterial").FindPropertyRelative("renderers");
                if (GetList(list).Contains(renderer))
                    continue;
                list.arraySize++;
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = renderer;
                so.ApplyModifiedPropertiesWithoutUndo();
                listed++;
            }
            b.Report.Add($"livery: {listed} skin renderers listed on their parts' damageMaterial");
        }
    }
}
