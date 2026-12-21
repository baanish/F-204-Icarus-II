using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Blueprinter;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Icarus.Editor
{
    // Authors the F-204 Icarus II blockout into the mod folder from two inputs: the FS-12 Revoker (Fighter1), whose
    // systems are kept, and the export of tools/export_blockout.py (art/export), which replaces its airframe, aero tree,
    // damage structure, engine rig and stations. Rerunnable: every asset is rewritten in place at a fixed path, so GUIDs
    // survive a rerun. Game types live in the imported Assembly-CSharp, which an asmdef can't reference, so their fields
    // are set through SerializedObject by name; a renamed field throws.
    public static partial class IcarusAuthor
    {
        private const string ModFolder = "Assets/Blueprinter/Mods/icarus";
        private const string BlockoutFolder = ModFolder + "/Blockout";
        private const string MeshFolder = ModFolder + "/Meshes";
        private const string SkinFolder = ModFolder + "/Skin";
        private const string LiveryFolder = ModFolder + "/Liveries";
        private const string PrefabName = "Icarus";
        private const string PrefabPath = ModFolder + "/" + PrefabName + ".prefab";
        private const string DefinitionPath = ModFolder + "/Icarus.asset";
        private const string ParametersPath = ModFolder + "/Icarus_Parameters.asset";
        private const string StatusDisplayPath = ModFolder + "/Icarus_StatusDisplay.prefab";
        private const string Stock = "Assets/Blueprinter/_donotship/";
        private const string DonorPrefab = Stock + "GameObject/Fighter1_PLACEHOLDER.prefab";
        private const string DonorDefinition = Stock + "MonoBehaviour/FS-12_PLACEHOLDER.asset";
        private const string DonorParameters = Stock + "MonoBehaviour/Fighter1Parameters_PLACEHOLDER.asset";
        private const string DonorStatusDisplay = Stock + "GameObject/StatusDisplay_Fighter1_PLACEHOLDER.prefab";
        private const string DonorHudExtras = Stock + "GameObject/Fighter1_HUDExtras_PLACEHOLDER.prefab";

        public const string JsonKey = "baanish_icarus";
        private const string RootPart = "fuselage_mid";
        // Empty mass near the F-104G's 6,348 kg, which the export's mass_kg props must add up to, and the
        // internal fuel the fuel_kg props must: what the cells hold round the gear wells and the Y-duct (internals.py
        // design_fuel_kg).
        private const float EmptyMass = 6356f, FuelMass = 3082f;

        private static string RepoRoot => Directory.GetParent(Application.dataPath).Parent.FullName;
        private static string ExportFolder => Path.Combine(RepoRoot, "art", "export");

        [MenuItem("Icarus/Author aircraft")]
        private static void AuthorFromMenu()
        {
            IcarusBuild.InitializeGameTasks();
            Author();
        }

        public static void Author()
        {
            var blockout = Blockout.Load(ExportFolder);
            Debug.Log($"[Icarus] stage: blockout {blockout.Parts.Count} entries from {blockout.Source}");
            foreach (var folder in new[] { BlockoutFolder, MeshFolder, SkinFolder, LiveryFolder })
                BlueprinterAssets.EnsureFolder(folder);
            SavedMeshes.Clear();
            var donor = Load<GameObject>(DonorPrefab);
            var skin = AuthorSkin();
            var meshes = ImportBlockout(blockout, SlotMaterialMap(skin, donor));
            var stations = ReadDonorStations(donor);
            var liveries = AuthorLiveries((Texture2D)skin.GetTexture("_Livery"));
            var statusDisplay = AuthorStatusDisplay();
            var hudExtras = AuthorHudExtras();
            var parameters = AuthorParameters(stations, liveries, statusDisplay, hudExtras);
            var definition = AuthorDefinition(parameters);
            var prefab = AuthorPrefab(blockout, meshes, definition, parameters);
            Set(definition, "unitPrefab", prefab);
            foreach (var guid in AssetDatabase.FindAssets("t:Mesh", new[] { MeshFolder }))
                if (!SavedMeshes.Contains(AssetDatabase.GUIDToAssetPath(guid)))
                    AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid));
            AssetDatabase.SaveAssets();

            OpReferenceIndex.Refresh();
            AuthorOps(stations);
            AssetDatabase.SaveAssets();
            Debug.Log("[Icarus] Authored " + PrefabPath + " from " + blockout.Source);
        }

        // ---------- blockout ----------

        private sealed class BlockoutPart
        {
            public string Name, Fbx, Sha256, BlenderParent;
            public Vector3 Pivot, Min, Max;
            public Quaternion Rotation;
            public string[] Materials = Array.Empty<string>();
            public int[] MaterialTris = Array.Empty<int>();
            public int ColliderCount;
            public bool HasLod1, IsHinge;
            // False for a part the skeleton is drawn in place of (art/blender/skeleton.py REPLACED): its FBX holds only
            // its colliders.
            public bool Drawn = true;
            public Dictionary<string, object> Props;

            public float Number(string key) => Props.TryGetValue(key, out var v) ? Convert.ToSingle(v) : 0f;
            public string Text(string key) => Props.TryGetValue(key, out var v) ? v as string : null;
            public bool Flag(string key) => Props.TryGetValue(key, out var v) && v is bool f && f;
        }

        private sealed class Blockout
        {
            public string Source;
            public readonly Dictionary<string, BlockoutPart> Parts = new Dictionary<string, BlockoutPart>();
            public Vector3 Origin;

            public bool Has(string name) => Parts.ContainsKey(name);
            public bool HasMesh(string name) => Parts.TryGetValue(name, out var p) && p.Fbx != null;

            // Prefab space: the root is the fuselage_mid pivot, so a blockout position u lands at u - Origin.
            public Vector3 Local(string name) => Parts[name].Pivot - Origin;
            public Quaternion Rotation(string name) => Parts[name].Rotation;

            public static Blockout Load(string folder)
            {
                var path = Path.Combine(folder, "blockout.json");
                if (!File.Exists(path))
                    throw new FileNotFoundException("Run tools/export_blockout.py first.", path);
                var json = (Dictionary<string, object>)MiniJson.Parse(File.ReadAllText(path));
                var result = new Blockout { Source = (string)json["source_generator"] + " " + ((string)json["source_sha256"]).Substring(0, 12) };
                foreach (var entry in (Dictionary<string, object>)json["parts"])
                {
                    var part = (Dictionary<string, object>)entry.Value;
                    var bounds = part["bounds_unity"] as List<object>;
                    var axes = (Dictionary<string, object>)part["axes_unity"];
                    var slots = part.TryGetValue("materials", out var m) ? ((List<object>)m).Cast<List<object>>().ToArray() : new List<object>[0];
                    var props = (Dictionary<string, object>)part["props"];
                    result.Parts[entry.Key] = new BlockoutPart
                    {
                        Name = entry.Key, Fbx = part["fbx"] as string, Sha256 = part.TryGetValue("sha256", out var sha) ? (string)sha : null,
                        Pivot = Vec(part["pivot_unity"]), Min = bounds != null ? Vec(bounds[0]) : Vector3.zero, Max = bounds != null ? Vec(bounds[1]) : Vector3.zero,
                        Rotation = Quaternion.LookRotation(Vec(axes["forward"]), Vec(axes["up"])),
                        BlenderParent = part["blender_parent"] as string,
                        Materials = slots.Select(s => (string)s[0]).ToArray(),
                        MaterialTris = slots.Select(s => Convert.ToInt32(s[1])).ToArray(),
                        ColliderCount = part.TryGetValue("colliders", out var c) && c is List<object> list ? list.Count : 0,
                        HasLod1 = part.TryGetValue("lod1", out var l) && l is Dictionary<string, object>,
                        IsHinge = props.ContainsKey("hinge_axis"),
                        Drawn = !(part.TryGetValue("drawn", out var d) && d is bool drawn && !drawn),
                        Props = props,
                    };
                }
                if (!result.Parts.ContainsKey(RootPart))
                    throw new InvalidDataException($"The blockout has no {RootPart}, the root part; the export isn't on the designed part tree yet.");
                result.Origin = result.Parts[RootPart].Pivot;
                return result;
            }

            private static Vector3 Vec(object value)
            {
                var list = (List<object>)value;
                return new Vector3(Convert.ToSingle(list[0]), Convert.ToSingle(list[1]), Convert.ToSingle(list[2]));
            }
        }

        private sealed class PartMeshes
        {
            public Mesh Render, Lod1;
            public Mesh[] Colliders;
            public Material[] Materials, Lod1Materials; // one per submesh, as the importer remapped them
        }

        private static Dictionary<string, PartMeshes> ImportBlockout(Blockout blockout, Dictionary<string, Material> slots)
        {
            var slotOf = slots.GroupBy(s => s.Value).ToDictionary(g => g.Key, g => g.Select(s => s.Key).ToArray());
            // Remapped only where some export mesh wears the slot (a LOD1 hull wears its part's): a remap makes its
            // material a dependency of the model, and the bundle would carry every stock material whether a mesh uses it or not.
            var worn = new HashSet<string>(blockout.Parts.Values.SelectMany(p => p.Materials));
            var remaps = slots.Where(s => worn.Contains(s.Key)).ToDictionary(s => s.Key, s => s.Value);
            var meshParts = blockout.Parts.Values.Where(p => p.Fbx != null).ToArray();
            var wanted = new HashSet<string>(meshParts.Select(p => BlockoutFolder + "/" + p.Fbx));
            foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { BlockoutFolder }))
            {
                var stale = AssetDatabase.GUIDToAssetPath(guid);
                if (!wanted.Contains(stale))
                    AssetDatabase.DeleteAsset(stale);
            }

            var result = new Dictionary<string, PartMeshes>();
            foreach (var part in meshParts.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                var source = Path.Combine(ExportFolder, part.Fbx);
                var target = BlockoutFolder + "/" + part.Fbx;
                var bytes = File.ReadAllBytes(source);
                if (Sha256(bytes) != part.Sha256)
                    throw new InvalidDataException(part.Fbx + " doesn't match blockout.json; rerun the export.");
                if (!File.Exists(target) || !File.ReadAllBytes(target).SequenceEqual(bytes))
                {
                    File.WriteAllBytes(target, bytes);
                    AssetDatabase.ImportAsset(target, ImportAssetOptions.ForceSynchronousImport);
                }
                var modelRemaps = remaps.Where(s => s.Key != NavFairingSlot || part.Materials.Contains(s.Key))
                    .ToDictionary(s => s.Key, s => s.Value);
                ConfigureModelImporter(target, modelRemaps);

                var assets = AssetDatabase.LoadAllAssetsAtPath(target).OfType<Mesh>().ToArray();
                // Blender suffixes a node whose name is taken in its scene (".001"); the FBX is still that node.
                Mesh Named(string name) => assets.SingleOrDefault(m => Regex.Replace(m.name, @"\.\d{3}$", "") == name);
                var meshes = new PartMeshes
                {
                    Render = part.Drawn ? Named(part.Name) : null,
                    Colliders = Enumerable.Range(0, part.ColliderCount).Select(i => Named(part.Name + "_colmesh" + i)).ToArray(),
                    Lod1 = part.HasLod1 ? Named(part.Name + "_lod1") : null,
                };
                if (part.Drawn && meshes.Render == null || meshes.Colliders.Contains(null) || part.HasLod1 && meshes.Lod1 == null)
                    throw new InvalidDataException($"{target} lacks the {part.Name} mesh, one of its {part.ColliderCount} collider pieces or its LOD1 hull; it holds [{string.Join(", ", assets.Select(a => a.name))}].");
                // Catches an axis or scale slip in the FBX round trip before it reaches the prefab.
                var bounds = part.Drawn ? meshes.Render.bounds : new Bounds(part.Min, Vector3.zero);
                if ((bounds.min - part.Min).magnitude > 0.02f || (bounds.max - part.Max).magnitude > 0.02f)
                    throw new InvalidDataException($"{part.Name}: imported bounds {bounds.min}..{bounds.max} differ from the export's {part.Min}..{part.Max}.");
                var renderers = AssetDatabase.LoadAssetAtPath<GameObject>(target).GetComponentsInChildren<MeshRenderer>(true);
                Material[] MaterialsOf(Mesh mesh) => renderers.Single(r => r.GetComponent<MeshFilter>().sharedMesh == mesh).sharedMaterials;
                meshes.Materials = part.Drawn ? MaterialsOf(meshes.Render) : new Material[0];
                meshes.Lod1Materials = meshes.Lod1 != null ? MaterialsOf(meshes.Lod1) : null;
                // The importer orders submeshes its own way and remaps each slot to its material by name; every submesh
                // must be one of the export's slots with its triangles, less the few degenerate ones the importer drops.
                var submeshes = Enumerable.Range(0, part.Drawn ? meshes.Render.subMeshCount : 0).Select(i =>
                    (slots: i < meshes.Materials.Length && meshes.Materials[i] != null && slotOf.TryGetValue(meshes.Materials[i], out var s) ? s : new string[0],
                     tris: (int)meshes.Render.GetSubMesh(i).indexCount / 3)).ToArray();
                bool Matches((string[] slots, int tris) sub) => part.Materials.Select((name, i) => (name, i))
                    .Any(e => sub.slots.Contains(e.name) && sub.tris <= part.MaterialTris[e.i] && sub.tris >= 0.97f * part.MaterialTris[e.i]);
                bool matched;
                if (part.Materials.Contains(""))
                {
                    // An unnamed export slot (a Blender slot with no material) comes in as whatever the FBX brought, merged
                    // into a named slot's submesh or on its own: every named slot must arrive, every submesh on a known
                    // material, and the triangles add up.
                    var exported = part.MaterialTris.Sum();
                    var imported = submeshes.Sum(m => m.tris);
                    matched = submeshes.All(m => m.slots.Length > 0) && part.Materials.Where(n => n != "").All(n => submeshes.Any(m => m.slots.Contains(n)))
                        && imported <= exported && imported >= 0.97f * exported;
                    Debug.Log($"[Icarus] note: {part.Name} has an unnamed material slot in blockout.json; it wears {string.Join(", ", meshes.Materials.Select(m => m == null ? "none" : m.name))}");
                }
                else
                    matched = submeshes.Length == part.Materials.Length && submeshes.All(Matches);
                if (!matched)
                    throw new InvalidDataException($"{part.Name}: imported submeshes [{string.Join(", ", submeshes.Select(m => string.Join("/", m.slots) + " " + m.tris))}] " +
                        $"don't match its slots [{string.Join(", ", part.Materials.Zip(part.MaterialTris, (s, n) => s + " " + n))}], or a slot has no material.");
                var dropped = part.MaterialTris.Sum() - submeshes.Sum(m => m.tris);
                if (dropped > 0)
                    Debug.Log($"[Icarus] note: {part.Name} imported {dropped} fewer triangles than exported (degenerate)");
                foreach (var collider in meshes.Colliders)
                {
                    // Flat shading splits vertices per face; the hull limit counts distinct points.
                    var points = collider.vertices.Distinct().Count();
                    if (points > 255 || collider.triangles.Length / 3 > 255)
                        throw new InvalidDataException($"{collider.name} has {points} points and {collider.triangles.Length / 3} triangles; the limit is 255.");
                }
                // Twins only where the skin can be seen from inside: a part marked single_sided_skin (art/blender/skeleton.py
                // SINGLE_SIDED) has an inner face of its own, or is closed.
                if (part.Drawn)
                    (meshes.Render, meshes.Materials) = SkinFirst(meshes.Render, meshes.Materials, slots[SkinSlot], !part.Flag("single_sided_skin"));
                if (meshes.Lod1 != null)
                    (meshes.Lod1, meshes.Lod1Materials) = SkinFirst(meshes.Lod1, meshes.Lod1Materials, slots[SkinSlot], false);
                result[part.Name] = meshes;
            }
            Debug.Log($"[Icarus] stage: imported {result.Count} meshes, {result.Values.Sum(m => m.Colliders.Length)} collider pieces, {result.Values.Count(m => m.Lod1 != null)} LOD1 hulls");
            return result;
        }

        // The mesh with the skin's submesh first (a copy in MeshFolder), or the mesh itself when it already is and needs no
        // twins. The game sets a livery on material slot 0 only (UnitPart.SetLivery). With bothSides, every skin triangle
        // gets a back-facing twin in the same submesh, on the same points and UVs, as 8 of 10 stock jets have: the skin
        // shader culls back faces, so through a damage hole or a break a one-sided skin's far wall shows the sky. The twin
        // shares the skin's material, so the damage map cuts both sides alike. LOD1 hulls are closed and never holed.
        private static (Mesh Mesh, Material[] Materials) SkinFirst(Mesh mesh, Material[] materials, Material skin, bool bothSides)
        {
            var first = Array.IndexOf(materials, skin);
            if (first < 0 || first == 0 && !bothSides)
                return (mesh, materials);
            var order = new[] { first }.Concat(Enumerable.Range(0, materials.Length).Where(i => i != first)).ToArray();
            var copy = Object.Instantiate(mesh);
            copy.name = mesh.name + (bothSides ? "_twosided" : "_skinfirst");
            for (var i = 0; i < order.Length; i++)
                copy.SetTriangles(mesh.GetTriangles(order[i]), i, false);
            if (bothSides)
                AddBackFaces(copy);
            return (SaveMesh(copy), order.Select(i => materials[i]).ToArray());
        }

        // Appends a reversed twin of every submesh 0 triangle on copied vertices: normals turned in, and tangent w flipped so
        // the bitangent, and with it the normal map's V direction, stays where the UVs put it.
        private static void AddBackFaces(Mesh mesh)
        {
            var front = mesh.GetTriangles(0);
            var used = front.Distinct().ToArray();
            var twin = new Dictionary<int, int>();
            var count = mesh.vertexCount;
            for (var i = 0; i < used.Length; i++)
                twin[used[i]] = count + i;
            List<T> Extend<T>(T[] values, Func<T, T> turn) =>
                values.Length == 0 ? new List<T>() : values.Concat(used.Select(i => turn(values[i]))).ToList();
            var vertices = Extend(mesh.vertices, v => v);
            var normals = Extend(mesh.normals, n => -n);
            var tangents = Extend(mesh.tangents, t => new Vector4(t.x, t.y, t.z, -t.w));
            var colors = Extend(mesh.colors, c => c);
            var uvs = Enumerable.Range(0, 8).Select(channel =>
            {
                var attribute = UnityEngine.Rendering.VertexAttribute.TexCoord0 + channel;
                if (mesh.HasVertexAttribute(attribute) && mesh.GetVertexAttributeDimension(attribute) != 2)
                    throw new InvalidDataException($"{mesh.name}: UV channel {channel} isn't 2D");
                var list = new List<Vector2>();
                mesh.GetUVs(channel, list);
                return Extend(list.ToArray(), uv => uv);
            }).ToArray();
            var submeshes = Enumerable.Range(0, mesh.subMeshCount).Select(i => mesh.GetTriangles(i)).ToArray();
            if (vertices.Count > ushort.MaxValue)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            if (normals.Count > 0) mesh.SetNormals(normals);
            if (tangents.Count > 0) mesh.SetTangents(tangents);
            if (colors.Count > 0) mesh.SetColors(colors);
            for (var channel = 0; channel < uvs.Length; channel++)
                if (uvs[channel].Count > 0)
                    mesh.SetUVs(channel, uvs[channel]);
            var back = new int[front.Length];
            for (var i = 0; i < front.Length; i += 3)
            {
                back[i] = twin[front[i]];
                back[i + 1] = twin[front[i + 2]];
                back[i + 2] = twin[front[i + 1]];
            }
            submeshes[0] = front.Concat(back).ToArray();
            for (var i = 0; i < submeshes.Length; i++)
                mesh.SetTriangles(submeshes[i], i, false);
        }

        private static void ConfigureModelImporter(string path, Dictionary<string, Material> slots)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            var changed = false;
            void Apply<T>(T current, T wanted, Action<T> set)
            {
                if (EqualityComparer<T>.Default.Equals(current, wanted))
                    return;
                set(wanted);
                changed = true;
            }
            Apply(importer.globalScale, 1f, v => importer.globalScale = v);
            Apply(importer.useFileScale, true, v => importer.useFileScale = v);
            Apply(importer.bakeAxisConversion, false, v => importer.bakeAxisConversion = v);
            Apply(importer.isReadable, true, v => importer.isReadable = v);
            Apply(importer.meshCompression, ModelImporterMeshCompression.Off, v => importer.meshCompression = v);
            Apply(importer.materialImportMode, ModelImporterMaterialImportMode.ImportStandard, v => importer.materialImportMode = v);
            Apply(importer.materialLocation, ModelImporterMaterialLocation.InPrefab, v => importer.materialLocation = v);
            var remaps = importer.GetExternalObjectMap();
            foreach (var slot in slots)
            {
                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), slot.Key);
                if (!remaps.TryGetValue(id, out var current) || current != slot.Value)
                {
                    importer.AddRemap(id, slot.Value);
                    changed = true;
                }
            }
            Apply(importer.importAnimation, false, v => importer.importAnimation = v);
            Apply(importer.animationType, ModelImporterAnimationType.None, v => importer.animationType = v);
            Apply(importer.importCameras, false, v => importer.importCameras = v);
            Apply(importer.importLights, false, v => importer.importLights = v);
            Apply(importer.importBlendShapes, false, v => importer.importBlendShapes = v);
            Apply(importer.importNormals, ModelImporterNormals.Import, v => importer.importNormals = v);
            Apply(importer.importTangents, ModelImporterTangents.CalculateMikk, v => importer.importTangents = v);
            Apply(importer.addCollider, false, v => importer.addCollider = v);
            if (changed)
                importer.SaveAndReimport();
        }

        // ---------- prefab ----------

        private sealed class Build
        {
            public GameObject Root;
            public Blockout Blockout;
            public Dictionary<string, PartMeshes> Meshes;
            public Material Skin;
            public Component Aircraft;
            public Object Parameters;
            public readonly Dictionary<string, GameObject> Parts = new Dictionary<string, GameObject>();
            public readonly Dictionary<string, Transform> Visuals = new Dictionary<string, Transform>();
            public readonly Dictionary<string, List<string>> Joints = new Dictionary<string, List<string>>(); // part -> parent, then its TailBraces
            public readonly List<Renderer> Lod1 = new List<Renderer>();
            public readonly Dictionary<Renderer, string[]> DrawnFrom = new Dictionary<Renderer, string[]>(); // a joined mesh's export pieces (JoinPartMeshes)
            public readonly HashSet<Transform> Placed = new HashSet<Transform>(); // effects and markers moved off donor offsets
            public readonly List<string> Report = new List<string>();
            public DonorCapture Donor;
            public Vector3 Size; // span, height on the gear at rest, length of the Icarus meshes
            public readonly List<PartSpec> Specs = new List<PartSpec>(); // base tree, then any extra fuel cells
            public readonly Dictionary<string, float> Mass = new Dictionary<string, float>(); // dry kg per part
            public readonly List<string> Tanks = new List<string>();

            public Transform Find(string path) => Root.transform.Find(path) ?? throw new MissingReferenceException("The Revoker has no " + path);
            public Component Part(string name) => Parts[name].GetComponent(GameType("AeroPart"));
        }

        private static GameObject AuthorPrefab(Blockout blockout, Dictionary<string, PartMeshes> meshes, Object definition, Object parameters)
        {
            var root = (GameObject)Object.Instantiate(Load<GameObject>(DonorPrefab), Vector3.zero, Quaternion.identity);
            var templates = new List<GameObject>();
            try
            {
                root.name = Path.GetFileNameWithoutExtension(PrefabPath);
                var b = new Build { Root = root, Blockout = blockout, Meshes = meshes, Parameters = parameters };
                b.Aircraft = root.GetComponent(GameType("Aircraft"));
                b.Skin = Load<Material>(SkinPath);
                Set(b.Aircraft, "definition", definition);

                b.Donor = CaptureDonor(b, templates);
                StripDonor(b);
                BuildParts(b);
                PlaceSkins(b);
                b.Report.Add("family moments: " + string.Join("; ", KeepFamilyMoments(b)));
                BuildSurfaces(b);
                SetAero(b);
                BuildEngine(b);
                BuildEngineAudio(b);
                AuthorDamage(b);
                BuildGear(b);
                BuildCockpit(b);
                PlaceSystems(b);
                BuildAircraftSounds(b);
                AttachLeftovers(b); // the pylon blades and plugs, which BuildStations shows and hides
                BuildStations(b);
                BuildTacScreen(b);
                SetRestPose(b, definition);
                JoinPartMeshes(b); // after everything that measures a piece by its own mesh
                TurnOffHiddenShadows(b);
                AddLods(b);
                ListLiveryRenderers(b);
                FinishRoot(b);
                WriteJoints(b);
                RunChecks(b, definition, parameters);
                foreach (var line in b.Report)
                    Debug.Log("[Icarus] " + line);
                return SavePrefab(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
                foreach (var template in templates.Where(t => t != null))
                    Object.DestroyImmediate(template);
            }
        }

        // Deletes objects after removing every reference to them from the remaining components: a list entry that
        // holds one is removed (a nav light, a gear door), a plain field is cleared and reported.
        private static void DestroyWithReferences(Build b, List<Object> doomedRoots)
        {
            var doomed = new HashSet<Object>();
            foreach (var target in doomedRoots.Where(t => t != null))
            {
                if (target is GameObject go)
                    foreach (var t in go.GetComponentsInChildren<Transform>(true))
                    {
                        doomed.Add(t.gameObject);
                        foreach (var c in t.GetComponents<Component>())
                            doomed.Add(c);
                    }
                else
                    doomed.Add(target);
            }
            foreach (var component in b.Root.GetComponentsInChildren<Component>(true))
            {
                if (component == null || doomed.Contains(component))
                    continue;
                var so = new SerializedObject(component);
                var elements = new List<(string array, int index)>();
                var fields = new List<string>();
                var it = so.GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue == null || !doomed.Contains(it.objectReferenceValue))
                        continue;
                    var match = Regex.Match(it.propertyPath, @"^(.*)\.Array\.data\[(\d+)\][^\[\]]*$");
                    if (match.Success)
                        elements.Add((match.Groups[1].Value, int.Parse(match.Groups[2].Value)));
                    else
                        fields.Add(it.propertyPath);
                }
                foreach (var path in fields)
                {
                    so.FindProperty(path).objectReferenceValue = null;
                    b.Report.Add($"strip: cleared {PathOf(component.transform, b.Root.transform)}:{component.GetType().Name}.{path}");
                }
                foreach (var (array, index) in elements.Distinct().OrderByDescending(e => e.array.Length).ThenByDescending(e => e.index))
                {
                    var list = so.FindProperty(array);
                    if (index >= list.arraySize)
                        continue; // two dead references in one entry
                    var element = list.GetArrayElementAtIndex(index);
                    if (element.propertyType == SerializedPropertyType.ObjectReference)
                        element.objectReferenceValue = null;
                    list.DeleteArrayElementAtIndex(index);
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            foreach (var target in doomedRoots.Where(t => t != null && !(t is GameObject)))
                Object.DestroyImmediate(target);
            foreach (var target in doomedRoots.OfType<GameObject>().Where(t => t != null))
                Object.DestroyImmediate(target);
        }

        // ---------- helpers ----------

        // An export hinge as the game drives one: the frame at the hinge's pose (local X along the hinge, the part itself
        // when the hinge is a part), a "<name>_hinge" child at identity that turns about local X, and the _visible mesh.
        // flip puts the hinge under a "<name>_axis" frame turned 180 degrees about Y, so it turns about the reversed axis.
        private static (Transform Frame, Transform Hinge, MeshRenderer Visible) HingeRig(Build b, string name, Transform parent, Transform frame = null, bool flip = false)
        {
            if (frame == null)
            {
                frame = new GameObject(name) { layer = parent.gameObject.layer }.transform;
                frame.SetParent(parent, false);
                frame.SetPositionAndRotation(b.Blockout.Local(name), b.Blockout.Rotation(name));
                b.Visuals[name] = frame;
            }
            var axis = frame;
            if (flip)
            {
                axis = new GameObject(name + "_axis") { layer = frame.gameObject.layer }.transform;
                axis.SetParent(frame, false);
                axis.localRotation = Quaternion.Euler(0f, 180f, 0f);
            }
            var hinge = new GameObject(name + "_hinge") { layer = frame.gameObject.layer }.transform;
            hinge.SetParent(axis, false);
            var visible = MeshVisual(b, name + "_visible", hinge);
            return (frame, hinge, visible);
        }

        // A blockout mesh as a plain renderer at its export pose under parent.
        private static MeshRenderer MeshVisual(Build b, string name, Transform parent)
        {
            var go = new GameObject(name) { layer = parent.gameObject.layer };
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(b.Blockout.Local(name), b.Blockout.Rotation(name));
            go.AddComponent<MeshFilter>().sharedMesh = b.Meshes[name].Render;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = b.Meshes[name].Materials;
            b.Visuals[name] = go.transform;
            return renderer;
        }

        // travel_deg turns the hinge from its built pose about its local X. Which way a positive turn goes is measured on the
        // mesh: the way that moves its middle further in the wanted direction (score). Returns the signed angle, and
        // whether it kept the export's sign.
        private static (float Angle, bool Kept) Travel(Build b, Transform frame, Vector3 centre, string name, Func<Vector3, float> score)
        {
            var travel = b.Blockout.Parts[name].Number("travel_deg");
            Vector3 Turned(float angle) => frame.position + Quaternion.AngleAxis(angle, frame.right) * (centre - frame.position);
            var kept = score(Turned(travel)) >= score(Turned(-travel));
            return (kept ? travel : -travel, kept);
        }

        private static T Ensure<T>(GameObject go) where T : Component => go.TryGetComponent<T>(out var c) ? c : go.AddComponent<T>();

        private static Transform FindDeep(Transform root, string name) =>
            root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name) ?? throw new MissingReferenceException("No " + name + " under " + root.name);

        private static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            for (var x = t; x != null && x != root; x = x.parent)
                parts.Add(x.name);
            parts.Reverse();
            return parts.Count == 0 ? root.name : string.Join("/", parts);
        }

        private static IEnumerable<Vector3> Corners(Bounds bounds)
        {
            for (var i = 0; i < 8; i++)
                yield return bounds.center + Vector3.Scale(bounds.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
        }

        // A mesh's vertices in world space through the transform that draws it.
        private static Vector3[] WorldVertices(Transform t, Mesh mesh) => mesh.vertices.Select(t.TransformPoint).ToArray();

        // A skin family is cut into pieces named <family>_<piece>_<side> (art/blender/parts.py split_pieces); SkinFamily is
        // parts.family: a skin's name less its piece codes, whole tokens only, and any other name as it is.
        private static readonly string[] PieceCodes = { "front", "rear", "belly", "inner", "outer", "upper", "lower", "intake" };

        private static string SkinFamily(string name) =>
            name.StartsWith("skin_", StringComparison.Ordinal) || name.StartsWith("wing_skin_", StringComparison.Ordinal) || name.StartsWith("dorsal_cover", StringComparison.Ordinal)
                ? string.Join("_", name.Split('_').Where(t => Array.IndexOf(PieceCodes, t) < 0))
                : name;

        // The meshes of one skin family: its pieces, or the family itself where the export keeps it whole. A folded piece
        // is a mesh on the part it hangs on (PlaceSkins), not a part.
        private static string[] FamilyParts(Build b, string family) =>
            b.Blockout.Parts.Values.Where(p => p.Fbx != null && SkinFamily(p.Name) == family && (b.Parts.ContainsKey(p.Name) || b.Visuals.ContainsKey(p.Name)))
                .Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        // Where a part's or a placed skin's mesh sits.
        private static Transform Placed(Build b, string name) => b.Parts.TryGetValue(name, out var part) ? part.transform : b.Visuals[name];

        // The part a mesh belongs to: itself, or the part a folded skin panel went into (art/blender/chunks.py).
        private static string Host(Build b, string name) => b.Blockout.Parts[name].Text("folded_into") ?? name;

        private static Vector3[] FamilyVertices(Build b, string family) =>
            FamilyParts(b, family).SelectMany(n => WorldVertices(Placed(b, n), b.Meshes[n].Render)).ToArray();

        // The area-weighted centroid of several parts' meshes, world space.
        private static Vector3 AreaCentroid(Build b, IEnumerable<string> parts)
        {
            var sum = Vector3.zero;
            var area = 0f;
            foreach (var n in parts)
            {
                var a = PlanformArea(b.Meshes[n].Render);
                sum += a * AreaCentroid(Placed(b, n), b.Meshes[n].Render);
                area += a;
            }
            return sum / area;
        }

        private static Bounds BoundsOf(IEnumerable<Vector3> points)
        {
            var all = points.ToArray();
            var bounds = new Bounds(all[0], Vector3.zero);
            foreach (var p in all)
                bounds.Encapsulate(p);
            return bounds;
        }

        // A part's hull box as the export recorded it before clearance.carve cut its hulls apart from its neighbours'
        // (art/blender/clearance.py mass_box), in world space: "mass_box_local" boxes each hull in the part's own frame
        // and then their corners in world (ConfigurePart's rule), "mass_box_world" boxes their world points
        // (KeepFamilyMoments' and A22's). The export gives both from the root part's origin, where the root sits. The
        // centres of mass stay where the uncut hulls put them.
        private static Bounds PreCarveBox(Build b, string part, string key)
        {
            if (!(MeshEntry(b.Blockout, part).Props.TryGetValue(key, out var value) && value is List<object> box && box.Count == 6))
                throw new InvalidOperationException($"{part} has no {key} (min x y z, max x y z) in the export");
            Vector3 World(int i) => b.Root.transform.TransformPoint(
                new Vector3(-Convert.ToSingle(box[i]), Convert.ToSingle(box[i + 2]), -Convert.ToSingle(box[i + 1])));
            var bounds = new Bounds(World(0), Vector3.zero);
            bounds.Encapsulate(World(3));
            return bounds;
        }

        // Generated meshes written this run; Author deletes the rest of MeshFolder.
        private static readonly HashSet<string> SavedMeshes = new HashSet<string>();

        private static Mesh SaveMesh(Mesh mesh)
        {
            var path = MeshFolder + "/" + mesh.name + ".asset";
            SavedMeshes.Add(path);
            return SaveAsset(mesh, path);
        }

        // Writes into an existing asset when there is one, so its GUID (and every reference to it) survives.
        private static T SaveAsset<T>(T fresh, string path) where T : Object
        {
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(fresh, path);
                return fresh;
            }
            if (existing.GetType() != fresh.GetType())
                throw new InvalidDataException(path + " holds a " + existing.GetType().Name + ", not a " + fresh.GetType().Name);
            var name = fresh.name;
            EditorUtility.CopySerialized(fresh, existing);
            existing.name = name;
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(fresh);
            return (T)existing;
        }

        // Blueprinter re-links each reference to a stock asset by hierarchy path through Transform.Find, which reaches only
        // the first of same-named siblings: a duplicate's stock references would load null.
        private static GameObject SavePrefab(GameObject instance, string path)
        {
            var duplicate = instance.GetComponentsInChildren<Transform>(true)
                .GroupBy(t => AnimationUtility.CalculateTransformPath(t, instance.transform)).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null)
                throw new InvalidDataException(path + " has two transforms at '" + duplicate.Key + "'; Blueprinter would leave the second's stock references null");
            var prefab = PrefabUtility.SaveAsPrefabAsset(instance, path, out var success);
            if (!success)
                throw new InvalidOperationException("Could not save " + path);
            return prefab;
        }

        private static T Load<T>(string path) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new FileNotFoundException("Missing asset", path);

        private static Type GameType(string name) =>
            Type.GetType(name + ", Assembly-CSharp") ?? throw new TypeLoadException("Game type " + name + " isn't loaded");

        private static SerializedProperty Prop(SerializedObject so, string path) =>
            so.FindProperty(path) ?? throw new MissingFieldException(so.targetObject.GetType().Name, path);

        private static void Set(Object target, string path, Object value)
        {
            var so = new SerializedObject(target);
            Prop(so, path).objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Set(Object target, string path, float value)
        {
            var so = new SerializedObject(target);
            Num(Prop(so, path), value);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void Set(Object target, string path, Vector3 value)
        {
            var so = new SerializedObject(target);
            Prop(so, path).vector3Value = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static float GetFloat(Object target, string path) => Prop(new SerializedObject(target), path).floatValue;

        private static Object GetRef(Object target, string path) => Prop(new SerializedObject(target), path).objectReferenceValue;

        private static void Num(SerializedObject so, string path, double value) => Num(Prop(so, path), value);

        // Sets a number whether the game declares the field int or float.
        private static void Num(SerializedProperty property, double value)
        {
            if (property.propertyType == SerializedPropertyType.Integer)
                property.intValue = (int)Math.Round(value);
            else if (property.propertyType == SerializedPropertyType.Float)
                property.floatValue = (float)value;
            else
                throw new InvalidDataException(property.propertyPath + " is " + property.propertyType + ", not a number");
        }

        private static void SetList(SerializedProperty list, IList<Object> values)
        {
            list.arraySize = values.Count;
            for (var i = 0; i < values.Count; i++)
                list.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static Object[] GetList(SerializedProperty list) =>
            Enumerable.Range(0, list.arraySize).Select(i => list.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();

        // A Loadout serializes its mounts as _mounts, one WeaponMount (and an unused cargo load) per hardpoint set.
        private static void SetMounts(SerializedProperty loadout, IList<Object> values)
        {
            var mounts = loadout.FindPropertyRelative("_mounts");
            mounts.arraySize = values.Count;
            for (var i = 0; i < values.Count; i++)
                mounts.GetArrayElementAtIndex(i).FindPropertyRelative("WeaponMount").objectReferenceValue = values[i];
        }

        private static Object[] GetMounts(SerializedProperty loadout)
        {
            var mounts = loadout.FindPropertyRelative("_mounts");
            return Enumerable.Range(0, mounts.arraySize).Select(i => mounts.GetArrayElementAtIndex(i).FindPropertyRelative("WeaponMount").objectReferenceValue).ToArray();
        }

        private static string Sha256(byte[] bytes)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return string.Concat(sha.ComputeHash(bytes).Select(x => x.ToString("x2")));
        }

        // Just enough JSON for blockout.json: objects as dictionaries, arrays as lists, numbers as doubles.
        private static class MiniJson
        {
            public static object Parse(string text)
            {
                var i = 0;
                var value = Value(text, ref i);
                Skip(text, ref i);
                if (i != text.Length)
                    throw new InvalidDataException("Trailing data in JSON at " + i);
                return value;
            }

            private static void Skip(string s, ref int i)
            {
                while (i < s.Length && char.IsWhiteSpace(s[i]))
                    i++;
            }

            private static object Value(string s, ref int i)
            {
                Skip(s, ref i);
                switch (s[i])
                {
                    case '{':
                        var obj = new Dictionary<string, object>();
                        i++;
                        Skip(s, ref i);
                        if (s[i] == '}') { i++; return obj; }
                        while (true)
                        {
                            Skip(s, ref i);
                            var key = (string)Value(s, ref i);
                            Skip(s, ref i);
                            Expect(s, ref i, ':');
                            obj[key] = Value(s, ref i);
                            Skip(s, ref i);
                            if (s[i] == '}') { i++; return obj; }
                            Expect(s, ref i, ',');
                        }
                    case '[':
                        var list = new List<object>();
                        i++;
                        Skip(s, ref i);
                        if (s[i] == ']') { i++; return list; }
                        while (true)
                        {
                            list.Add(Value(s, ref i));
                            Skip(s, ref i);
                            if (s[i] == ']') { i++; return list; }
                            Expect(s, ref i, ',');
                        }
                    case '"':
                        var sb = new StringBuilder();
                        i++;
                        while (s[i] != '"')
                        {
                            if (s[i] == '\\')
                            {
                                i++;
                                var c = s[i];
                                if (c == 'u') { sb.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; }
                                else sb.Append(c == 'n' ? '\n' : c == 't' ? '\t' : c == 'r' ? '\r' : c == 'b' ? '\b' : c == 'f' ? '\f' : c);
                            }
                            else
                            {
                                sb.Append(s[i]);
                            }
                            i++;
                        }
                        i++;
                        return sb.ToString();
                    default:
                        if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
                        if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
                        if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
                        var start = i;
                        while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0)
                            i++;
                        if (start == i)
                            throw new InvalidDataException("Unexpected '" + s[i] + "' in JSON at " + i);
                        return double.Parse(s.Substring(start, i - start), System.Globalization.CultureInfo.InvariantCulture);
                }
            }

            private static void Expect(string s, ref int i, char c)
            {
                if (s[i] != c)
                    throw new InvalidDataException("Expected '" + c + "' in JSON at " + i);
                i++;
            }
        }
    }
}
