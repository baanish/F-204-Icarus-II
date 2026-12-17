using System;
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
        // Joint strength classes, after the Revoker's own joints (fuselage 100 kN, wing roots 50, wingtips 35, ailerons 30,
        // flaps and cheeks 10; torque equal to force): frames and spars hold, panels shed. The game multiplies them by 10
        // on the simulating peer and weakens them with the part's hit points (AeroPart.ApplyDamage), and nothing else
        // breaks a joint, so an undamaged stock jet keeps its wings and tail under any load its fly-by-wire allows. The
        // Revoker spreads each wing over pieces on two to four joints of 30 to 50 kN at their own lift points; each Icarus
        // wing spar, and the aft section with the engine and the T-tail, hang on one joint anchored where the parts meet,
        // so that joint takes the whole bending moment and gets the Revoker's fuselage strength: at 50 and 60 kN the aft
        // section tore off at hp 100 in a full-stick 8.4 g pull at Mach 1.25, the tailless jet then shedding its wings
        // (tests/scenarios/full_stick_low_fast.scenario.jsonc). The forward section broke at 60 and the cockpit at the VT-7
        // Vagrant's 50 when they carried 0.2.0's nose; the heavier radar (art/blender/parts.py radar_tray, 65 kg then, 260
        // now) left them each the weakest joint for its load (an AI launch off the Hyperion's ski jump broke both, and the
        // forward section's came to 0.61 of its limit in a full-stick pull, from 0.53). Each is now that strength times
        // the larger of the growth in the mass and in the first moment it carries about its joint, as both force and torque
        // break it: the cockpit's 910 kg and 1,723 kg m from 715 and 1,084 (x1.59, so 80 kN), the forward section's 1,595
        // kg and 3,525 kg m empty from 1,400 and 2,753 (x1.28, so 77).
        // OuterWing joins the outer wing box to the inner at the crank: stock outer wing joints are 35 to 50 kN, and at 9 g
        // and 8 t the outer box's lift about 0.6 m out from the crank is about 81 kN, with up to 690 kg of tip tank and box
        // on it (art/blender/parts.py TREE, the breakup design's joint table).
        // Section is the tail cone's joint, which the speed brakes load alone (their drag sits on the tail cone): at 50 kN
        // they tore it off from about Mach 1.62 at 0.3 km; 55 kN moves that to about Mach 1.70, the owner's call to make
        // the breakup harder to reach.
        // CockpitBrace is the Revoker cockpit's own joint to its root (30 kN, its fuselage as tensor) by the same rule: the
        // Icarus cockpit carries its radome, canopy and nose gear, 921 kg, where the Revoker's carries its nose, 430 kg
        // (x2.14, so 64 kN; A22 recomputes it from the donor). At the Revoker's 30 kN the brace ran at 0.91 to 0.98 of its
        // limit in the full-stick pulls (tests/scenarios/full_stick_*), at 64 kN 0.43 to 0.46. It is pinned where the hulls
        // meet, as every Icarus joint is, not at the cockpit's origin as the Revoker's: there it took half the nose's load,
        // and missile hits broke the forward section's joint more often.
        private enum JointClass { Frame, ForwardSection, Cockpit, CockpitBrace, Section, Spar, OuterWing, Primary, Surface, Flap, Panel }

        private static readonly Dictionary<JointClass, float> JointForces = new Dictionary<JointClass, float>
        {
            { JointClass.Frame, 100000f }, { JointClass.ForwardSection, 77000f }, { JointClass.Cockpit, 80000f }, { JointClass.CockpitBrace, 64000f },
            { JointClass.Section, 55000f }, { JointClass.Spar, 100000f }, { JointClass.OuterWing, 60000f }, { JointClass.Primary, 40000f },
            { JointClass.Surface, 30000f }, { JointClass.Flap, 15000f }, { JointClass.Panel, 10000f },
        };
        // The Revoker runs 6 to 8; the light skins and dry tanks hang off cores ten to sixty times their mass.
        private const int JointSolverIterations = 12;
        // The stabilator (120 kg), the fin skin and the rudder (185 kg together) hang on fin_spar, a 100 kg slab with little
        // inertia, and PhysX's iterative joint solver can't hold them stiff on it: on their own joints the three sat 8 deg
        // rolled off the root in a 9 g pull, swinging through 8 deg, while fin_spar stayed within 0.2 (check A18). Each
        // also joins fuselage_aft, as the Revoker joins every fin piece to its root. The cross joint is the part's own, at
        // its own class, so its hit points weaken it, and its tensor is fin_spar (the stock rule: the owner's ancestor
        // under the two parts' common ancestor), so it lets go when the fin does. Each outer wing box (117 kg, its fuel and
        // up to a 570 kg tip tank) hangs on an inner box of 113, the heavy child on a light link the solver holds worst, so
        // it also joins the root, as the Revoker's wing2 does, with the inner box as its tensor (check A18 benches the crank).
        // That brace takes the most of the outer wing's load: 0.98 of an OuterWing joint's limit in a full-stick pull with
        // full tip tanks and fuel (tests/scenarios/full_stick_low_fast_tip_tanks.scenario.jsonc), so it holds at Spar class.
        // fuselage_aft carries the tail cone and the fin: on their own joints, in a 9 g pull, the tail cone sat 1.4 deg off it,
        // and the fin turned 1.0 deg in a rolling pull. Each also joins the root, with fuselage_aft as its tensor, which held
        // them to 0.1 and 0.3 deg (check A18). The cockpit also joins the root, as the Revoker's cockpit does, with the
        // forward section as its tensor: on its own joint the whole nose (cockpit, radome, canopy and nose gear, 1.9 t with
        // the forward section at half fuel) hung on the forward section's one joint to the root, which the blast's shoves on
        // the wings and tail broke by torque in about half of the missile hits that left the Revoker's forward fuselage on,
        // some at full HP, and a belly landing broke at full HP (tests/scenarios/breakup_missile_hit.scenario.jsonc). A brace
        // with no class of its own takes its owner's.
        private static readonly (string Owner, string To, string Tensor, JointClass? Class)[] Braces =
        {
            ("cockpit_cell", RootPart, "fuselage_forward", JointClass.CockpitBrace),
            ("stabilator", "fuselage_aft", "fin_spar", null), ("rudder", "fuselage_aft", "fin_spar", null), ("fin_skin", "fuselage_aft", "fin_spar", null),
            ("wing_spar_outer_L", RootPart, "wing_spar_L", JointClass.Spar), ("wing_spar_outer_R", RootPart, "wing_spar_R", JointClass.Spar),
            ("fuselage_tail", RootPart, "fuselage_aft", null), ("fin_spar", RootPart, "fuselage_aft", null),
        };

        // The strength class of a part's joint i: its own for its parent joint, its brace's for a brace.
        private static JointClass JointClassOf(PartSpec spec, int i) =>
            i == 0 ? spec.Joint : Braces.Where(t => t.Owner == spec.Name).ElementAt(i - 1).Class ?? spec.Joint;

        private sealed class PartSpec
        {
            public string Name, Parent, Armour, Reuse;
            public JointClass Joint;
        }

        private static PartSpec P(string name, string parent, JointClass joint, string armour, string reuse = null) =>
            new PartSpec { Name = name, Parent = parent, Joint = joint, Armour = armour, Reuse = reuse };

        // Where a part takes its impact damage and fragments (AeroPart impactDamage, disintegrationEffects) from a Revoker
        // part of its kind other than its armour class's (AuthorDamage): the outer wing box is the Revoker's wing2, the
        // outer wing panel that carries fuel (impact 30 x 1, small fragments), though it takes the wingtip's armour. The
        // gear legs keep what they have (the template's), as the 0.4.0 damage pass leaves the gear alone.
        private static readonly Dictionary<string, string> ImpactKinds = new Dictionary<string, string>
        {
            ["wing_spar_outer_L"] = "fuselage/wing1a_L/wing2_L", ["wing_spar_outer_R"] = "fuselage/wing1a_L/wing2_L",
        };
        private static readonly string[] KeepImpact = { "gear_leg_N", "gear_leg_L", "gear_leg_R" };

        // Each tank's Revoker tank of the same role (leak threshold and rate, fire, fireball, ignition ranges; capacity and
        // part are its own): the root's main fuselage tank the root's, the forward section's the fuselage's, the inner
        // wing boxes' the inner wing's (wing1a), the outer boxes' the outer wing panel's (wing2). The Revoker has a tank in
        // each role, so the Ifrit's (Multirole1) aren't needed.
        private static readonly Dictionary<string, string> TankKinds = new Dictionary<string, string>
        {
            [RootPart] = "", ["fuselage_forward"] = "fuselage", ["wing_spar_L"] = "fuselage/wing1a_L", ["wing_spar_R"] = "fuselage/wing1a_L",
            ["wing_spar_outer_L"] = "fuselage/wing1a_L/wing2_L", ["wing_spar_outer_R"] = "fuselage/wing1a_L/wing2_L",
        };

        // Designed damage tree, with the stabilator as one all-moving piece; parents before children. Armour is the
        // Revoker part whose armour class the part takes. Reuse is the Revoker GameObject that becomes the part, carrying
        // its systems: the root holds the aircraft, engine and countermeasures, the fuselage its vapour cone, the cockpit
        // the weapon manager, fly-by-wire, autopilot, crew and displays, the nose the radar and cameras, the tail the
        // JetNozzle and flare points.
        private static readonly PartSpec[] Tree =
        {
            P(RootPart, null, JointClass.Frame, "", ""),
            P("fuselage_forward", RootPart, JointClass.ForwardSection, "fuselage", "fuselage"),
            P("cockpit_cell", "fuselage_forward", JointClass.Cockpit, "fuselage/cockpit", "fuselage/cockpit"),
            P("radome", "cockpit_cell", JointClass.Panel, "fuselage/cockpit/nose", "fuselage/cockpit/nose"),
            P("canopy", "cockpit_cell", JointClass.Panel, "fuselage/cockpit/nose"),
            P("gear_leg_N", "cockpit_cell", JointClass.Primary, "fuselage/intake_L"),
            P("fuselage_aft", RootPart, JointClass.Frame, "tail", "tail"),
            P("fuselage_tail", "fuselage_aft", JointClass.Section, "tail"),
            P("fin_spar", "fuselage_aft", JointClass.Spar, "vstab1"),
            P("fin_skin", "fin_spar", JointClass.Panel, "vstab1/vstab2"),
            P("rudder", "fin_spar", JointClass.Surface, "vstab1/vstab2/rudder"),
            P("stabilator", "fin_spar", JointClass.Surface, "vstab1/vstab2"),
            P("wing_spar_L", RootPart, JointClass.Spar, "fuselage/wing1a_L"),
            P("wing_spar_outer_L", "wing_spar_L", JointClass.OuterWing, "fuselage/wing1a_L/wing2_L/wingtip_L"),
            P("aileron_L", "wing_spar_outer_L", JointClass.Surface, "fuselage/wing1a_L/wing2_L/wingtip_L/aileron_L"),
            P("flap_L", "wing_spar_L", JointClass.Flap, "fuselage/wing1a_L/wing2_L/flap_L"),
            P("lef_L", "wing_spar_outer_L", JointClass.Flap, "fuselage/wing1a_L/wing2_L/wingtip_L/aileron_L"),
            P("wing_spar_R", RootPart, JointClass.Spar, "fuselage/wing1a_L"),
            P("wing_spar_outer_R", "wing_spar_R", JointClass.OuterWing, "fuselage/wing1a_L/wing2_L/wingtip_L"),
            P("aileron_R", "wing_spar_outer_R", JointClass.Surface, "fuselage/wing1a_L/wing2_L/wingtip_L/aileron_L"),
            P("flap_R", "wing_spar_R", JointClass.Flap, "fuselage/wing1a_L/wing2_L/flap_L"),
            P("lef_R", "wing_spar_outer_R", JointClass.Flap, "fuselage/wing1a_L/wing2_L/wingtip_L/aileron_L"),
            P("gear_leg_L", RootPart, JointClass.Primary, "fuselage/intake_L"),
            P("gear_leg_R", RootPart, JointClass.Primary, "fuselage/intake_L"),
            P("fuselage_truss_front", RootPart, JointClass.Primary, ""),
            P("fuselage_truss_rear", RootPart, JointClass.Primary, ""),
            // The intakes, parts of their own as the Revoker's (fuselage/intake_L: 150 kg, joints to the fuselage and the
            // weapon bay at 40 kN, the cheek at 20, the cockpit at 10), and engine-critical (Turbojet criticalParts). Each
            // Icarus intake is its fairing's outside chunk, the lip and the skin round it, with the duct behind it on the
            // root, so the root is its one joint, the Revoker intake's strongest, to the fuselage, 40 kN.
            P("intake_duct_L", RootPart, JointClass.Primary, "fuselage/intake_L"),
            P("intake_duct_R", RootPart, JointClass.Primary, "fuselage/intake_L"),
        };
        private const string BellyPart = "fuselage_belly";
        private const int DesignedParts = 29;

        // A part's export entry: its mesh, or for a hinged surface the hinge empty whose _visible child is the mesh.
        private static BlockoutPart MeshEntry(Blockout blockout, string name) =>
            blockout.Parts[name].IsHinge ? blockout.Parts[name + "_visible"] : blockout.Parts[name];

        private static void BuildParts(Build b)
        {
            PlanParts(b);
            SplitBelly(b);
            var aeroType = GameType("AeroPart");
            var reused = b.Specs.Where(s => s.Reuse != null).ToDictionary(s => s.Name, s => s.Reuse == "" ? b.Root : b.Find(s.Reuse).gameObject);
            foreach (var spec in b.Specs)
            {
                GameObject go;
                if (spec.Reuse != null)
                {
                    go = reused[spec.Name];
                    go.name = spec.Parent == null ? PrefabName : spec.Name;
                }
                else
                {
                    go = new GameObject(spec.Name) { layer = b.Root.layer };
                    EditorUtility.CopySerialized(b.Donor.AeroTemplate, go.AddComponent(aeroType));
                }
                b.Parts[spec.Name] = go;
                if (spec.Parent != null)
                {
                    go.transform.SetParent(b.Parts[spec.Parent].transform, true);
                    go.transform.SetPositionAndRotation(b.Blockout.Local(spec.Name), b.Blockout.Rotation(spec.Name));
                }
                var entry = MeshEntry(b.Blockout, spec.Name);
                if (entry != b.Blockout.Parts[spec.Name] && (Vector3.Distance(entry.Pivot, b.Blockout.Parts[spec.Name].Pivot) > 1e-4f
                    || Quaternion.Angle(entry.Rotation, b.Blockout.Rotation(spec.Name)) > 0.01f))
                    throw new InvalidDataException($"{spec.Name}: its _visible mesh doesn't sit at its hinge, so its colliders can't sit on the part.");
                SetColliders(b, go, entry.Name);
                if (Intakes.Contains(spec.Name))
                    foreach (var col in go.GetComponents<MeshCollider>())
                        col.sharedMaterial = IntakeSlide();
                if (!b.Blockout.Parts[spec.Name].IsHinge && b.Blockout.Parts[spec.Name].Drawn)
                {
                    Ensure<MeshFilter>(go).sharedMesh = b.Meshes[spec.Name].Render;
                    Ensure<MeshRenderer>(go).sharedMaterials = b.Meshes[spec.Name].Materials;
                }
                ConfigurePart(b, go, spec.Name, b.Mass[spec.Name]);
                if (spec.Parent != null)
                    b.Joints[spec.Name] = new List<string> { spec.Parent };
                var fuel = b.Blockout.Parts[spec.Name].Number("fuel_kg");
                if (fuel > 0)
                {
                    // On the part's own GameObject, for Unit.RpcFuelTankStatus's same-transform lookup; leak, fire,
                    // fireball and ignition from the stock tank of its role (TankKinds).
                    var tank = go.AddComponent(GameType("FuelTank"));
                    EditorUtility.CopySerialized(b.Donor.TankTemplates[TankKinds[spec.Name]], tank);
                    var so = new SerializedObject(tank);
                    Prop(so, "fuelCapacity").floatValue = fuel;
                    Prop(so, "part").objectReferenceValue = go.GetComponent(aeroType);
                    Prop(so, "connectedTanks").arraySize = 0;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            foreach (var brace in Braces)
                b.Joints[brace.Owner].Add(brace.To);
            b.Report.Add($"parts: {b.Specs.Count} AeroParts ({Tree.Length} on the base tree), {b.Mass.Values.Sum():0} kg dry, " +
                $"tanks {string.Join(", ", b.Tanks.Select(t => t + " " + b.Blockout.Parts[t].Number("fuel_kg")))}");
        }

        private static void SplitBelly(Build b)
        {
            const float skinMass = 45f, seam = -0.30f;
            var hull = b.Meshes[RootPart].Colliders.Single();
            var pivot = hull.bounds.center;
            pivot.y = (hull.bounds.min.y + seam) / 2;
            var box = new List<object> { -pivot.x, -pivot.z, pivot.y, -pivot.x, -pivot.z, pivot.y };
            var root = b.Blockout.Parts[RootPart];
            b.Blockout.Parts.Add(BellyPart, new BlockoutPart
            {
                Name = BellyPart, Pivot = root.Pivot + pivot, Rotation = Quaternion.identity, Drawn = false,
                Props = new Dictionary<string, object>
                {
                    ["family"] = RootPart, ["family_mass_kg"] = root.Number("family_mass_kg"),
                    ["mass_box_local"] = box, ["mass_box_world"] = box,
                },
            });
            b.Specs.Add(P(BellyPart, RootPart, JointClass.Primary, ""));
            b.Mass[RootPart] -= skinMass;
            b.Mass[BellyPart] = skinMass;
            foreach (var half in new[] { "front", "rear" })
                foreach (var side in new[] { "L", "R" })
                    b.Blockout.Parts[$"skin_mid_{half}_belly_{side}"].Props["folded_into"] = BellyPart;
            b.Meshes[RootPart].Colliders = new[] { Cut(RootPart, Vector3.zero, false) };
            b.Meshes.Add(BellyPart, new PartMeshes { Colliders = new[] { Cut(BellyPart, pivot, true) } });

            Mesh Cut(string name, Vector3 origin, bool below)
            {
                var vertices = hull.vertices;
                var triangles = hull.triangles;
                var points = new List<Vector3>();
                var faces = new List<int>();
                for (var i = 0; i < triangles.Length; i += 3)
                {
                    var start = points.Count;
                    for (var j = 0; j < 3; j++)
                    {
                        var a = vertices[triangles[i + j]];
                        var c = vertices[triangles[i + (j + 1) % 3]];
                        if ((a.y < seam) == below) points.Add(a - origin);
                        if ((a.y < seam) != (c.y < seam))
                            points.Add(Vector3.Lerp(a, c, (seam - a.y) / (c.y - a.y)) - origin);
                    }
                    for (var k = start + 2; k < points.Count; k++)
                        faces.AddRange(new[] { start, k - 1, k });
                }
                var mesh = new Mesh { name = name + "_hull" };
                mesh.SetVertices(points);
                mesh.SetTriangles(faces, 0);
                return SaveMesh(mesh);
            }
        }

        // The export must hold every base part, each under its designed parent through its Blender parents; the only other parts
        // it may add are fuel cells. Plans the part list (base tree, then the extra cells under their hosts) and dry masses.
        private static void PlanParts(Build b)
        {
            var problems = new List<string>();
            var names = new HashSet<string>(Tree.Select(s => s.Name));
            b.Specs.AddRange(Tree);
            foreach (var spec in Tree.Where(s => b.Blockout.Has(s.Name)))
                b.Mass[spec.Name] = MeshEntry(b.Blockout, spec.Name).Number("mass_kg");
            b.Tanks.AddRange(b.Specs.Where(s => b.Blockout.Has(s.Name) && b.Blockout.Parts[s.Name].Number("fuel_kg") > 0).Select(s => s.Name));
            foreach (var spec in Tree)
            {
                if (!b.Blockout.Has(spec.Name))
                {
                    problems.Add(spec.Name + " is missing from the export");
                    continue;
                }
                var part = b.Blockout.Parts[spec.Name];
                if (part.IsHinge && !b.Blockout.HasMesh(spec.Name + "_visible"))
                    problems.Add(spec.Name + " is a hinge without a _visible mesh");
                else if (!part.IsHinge && part.Fbx == null)
                    problems.Add(spec.Name + " has no mesh");
                var parent = part.BlenderParent;
                while (parent != null && !names.Contains(parent))
                    parent = b.Blockout.Parts[parent].BlenderParent;
                if (parent != spec.Parent)
                    problems.Add($"{spec.Name} hangs under {parent ?? "nothing"} in the export, under {spec.Parent ?? "nothing"} in the designed tree");
                if (MeshEntry(b.Blockout, spec.Name).Number("mass_kg") <= 0)
                    problems.Add(spec.Name + " has no mass_kg");
            }
            // Any other massive mesh would be a part the tree doesn't know: a folded one carries none (art/blender/chunks.py).
            var planned = new HashSet<string>(b.Specs.Select(s => s.Name));
            foreach (var part in b.Blockout.Parts.Values.Where(p => p.Number("mass_kg") > 0 && !planned.Contains(p.Name)
                         && !(p.Name.EndsWith("_visible", StringComparison.Ordinal) && names.Contains(p.Name.Substring(0, p.Name.Length - 8)))))
                problems.Add($"{part.Name} carries {part.Number("mass_kg")} kg but isn't a base-tree part");
            var dry = b.Mass.Values.Sum();
            if (Mathf.Abs(dry - EmptyMass) > 1f)
                problems.Add($"the parts' mass_kg add up to {dry}, not the designed {EmptyMass}");
            if (b.Mass.Values.Any(m => m <= 0))
                problems.Add("a part is left without mass: " + string.Join(", ", b.Mass.Where(m => m.Value <= 0).Select(m => m.Key)));
            var fuel = b.Tanks.Sum(t => b.Blockout.Parts[t].Number("fuel_kg"));
            if (Mathf.Abs(fuel - FuelMass) > 1f)
                problems.Add($"the tanks' fuel_kg add up to {fuel}, not the design load {FuelMass}");
            if (problems.Count > 0)
                throw new InvalidDataException("Designed part tree check failed:\n  " + string.Join("\n  ", problems));
            Debug.Log($"[Icarus] check base tree PASS: {Tree.Length} parts, {dry:0} kg dry, {b.Tanks.Count} tanks with {fuel:0} kg");
        }

        // A freed intake rests on its wing box: it is the fairing's outside chunk, above the wing root, where the Revoker's
        // hangs under its wing root and falls away. Its drag at 10 km is about half its weight, under the default friction
        // of that rest, so its hulls are frictionless and the airflow slides it the 0.5 m AeroPart.CheckAttachment needs.
        private static readonly string[] Intakes = { "intake_duct_L", "intake_duct_R" };
        private const string IntakeSlidePath = ModFolder + "/IntakeSlide.physicMaterial";

        private static PhysicsMaterial IntakeSlide() => SaveAsset(new PhysicsMaterial("IntakeSlide")
        {
            dynamicFriction = 0f, staticFriction = 0f, bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Minimum, bounceCombine = PhysicsMaterialCombine.Minimum,
        }, IntakeSlidePath);

        // The export's convex pieces, in the part's own frame (the part sits where its mesh does).
        private static void SetColliders(Build b, GameObject go, string meshName)
        {
            foreach (var old in go.GetComponents<MeshCollider>())
                Object.DestroyImmediate(old);
            var pieces = b.Meshes[meshName].Colliders;
            if (pieces.Length == 0)
                throw new InvalidDataException(meshName + " has no collider pieces; a part's Rigidbody with no collider gets a unit inertia tensor.");
            foreach (var piece in pieces)
            {
                var col = go.AddComponent<MeshCollider>();
                col.sharedMesh = piece;
                col.convex = true;
                col.sharedMaterial = b.Donor.HullMaterial;
            }
        }

        private static void ConfigurePart(Build b, GameObject go, string name, float mass)
        {
            var so = new SerializedObject(go.GetComponent(GameType("AeroPart")));
            Prop(so, "parentUnit").objectReferenceValue = b.Aircraft;
            Prop(so, "mass").floatValue = mass;
            Prop(so, "wingArea").floatValue = 0;
            Prop(so, "dragArea").floatValue = 0;
            Prop(so, "airfoil").intValue = BodyAirfoil;
            Prop(so, "streamlining").floatValue = 0;
            Prop(so, "centerOfLift").vector3Value = Vector3.zero;
            Prop(so, "connectedAnchor").objectReferenceValue = null;
            Prop(so, "liftNormal").objectReferenceValue = null;
            Prop(so, "disintegrateObjects").arraySize = 0;
            Prop(so, "joints").arraySize = 0;
            var renderers = Prop(so, "damageMaterial").FindPropertyRelative("renderers");
            var own = go.GetComponent<MeshRenderer>();
            SetList(renderers, own != null ? new Object[] { own } : new Object[0]);
            // The mass centre for UnitPart.ModifyMass (fuel, stores): the centre of the hulls' bounds, as they stood before
            // the clearance carve.
            var com = go.transform.Find("CoM") ?? new GameObject("CoM") { layer = go.layer }.transform;
            com.SetParent(go.transform, false);
            com.position = PreCarveBox(b, name, "mass_box_local").center;
            Prop(so, "centerOfMass").objectReferenceValue = com;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // The skin panels and internals the export folded into the parts they sit in (art/blender/chunks.py folded_into):
        // each one's mesh under its part, where it was, as a stock part's skin and contents are part of its chunk.
        // ListLiveryRenderers puts a skin on the part's livery and damage; a LOD1 hull hangs on its mesh (AddLods).
        private static void PlaceSkins(Build b)
        {
            var placed = 0;
            foreach (var panel in b.Blockout.Parts.Values.Where(p => p.Fbx != null && p.Text("folded_into") != null).OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                var host = b.Parts[panel.Text("folded_into")].transform;
                var mesh = new GameObject(panel.Name) { layer = b.Root.layer };
                mesh.transform.SetParent(host, true);
                mesh.transform.SetPositionAndRotation(b.Blockout.Local(panel.Name), b.Blockout.Rotation(panel.Name));
                mesh.AddComponent<MeshFilter>().sharedMesh = b.Meshes[panel.Name].Render;
                mesh.AddComponent<MeshRenderer>().sharedMaterials = b.Meshes[panel.Name].Materials;
                b.Visuals[panel.Name] = mesh.transform;
                placed++;
            }
            b.Report.Add($"folded: {placed} panels and internals placed on the parts they fold into");
        }

        // One mesh per part, as stock: each part's folded skin panels and internals (art/blender/chunks.py folded_into) and
        // its skeleton (art/blender/skeleton.py skeleton_owner) join the part's own mesh, or a hinged surface's _visible
        // mesh, or the plain mesh a skeleton rides (the ventral fins, which the hook's loadout swaps), the skin as slot 0
        // and the rest as one slot a material. Runs after everything that measures a piece by its own mesh (aero, lights,
        // stations, rest pose), so those still read the pieces, and each piece keeps its transform, without a renderer,
        // for what hangs on it (lenses, LOD1 hulls) and the checks that place by it. The renderers the cockpit view hides
        // on their own (Aircraft.exteriorRenderers: the trays) keep theirs. Twins were made per piece on import
        // (SkinFirst), so a single-sided piece stays single-sided inside a joined mesh. Hinged and animated children
        // (surfaces, doors, petals, actuation, gear, lenses, pylons, glass) stay their own renderers, as on stock jets.
        private static void JoinPartMeshes(Build b)
        {
            var hidden = new HashSet<Object>(GetList(Prop(new SerializedObject(b.Aircraft), "exteriorRenderers")));
            var joins = new Dictionary<Transform, List<(string Name, MeshRenderer Renderer)>>();
            var hosts = new Dictionary<Transform, string>();
            foreach (var piece in b.Blockout.Parts.Values.Where(p => p.Fbx != null && p.Drawn).OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                var target = piece.Text("folded_into") ?? piece.Text("skeleton_owner");
                if (target == null || !b.Visuals.TryGetValue(piece.Name, out var at) || !at.TryGetComponent<MeshRenderer>(out var renderer) || hidden.Contains(renderer))
                    continue;
                while (b.Blockout.Parts[target].Text("folded_into") != null)
                    target = b.Blockout.Parts[target].Text("folded_into");
                var hostName = b.Blockout.Parts[target].IsHinge ? target + "_visible" : target;
                var host = b.Parts.TryGetValue(hostName, out var part) && !b.Blockout.Parts[hostName].IsHinge ? part.transform
                    : b.Visuals.TryGetValue(hostName, out var visual) ? visual : throw new InvalidDataException($"{piece.Name} joins {hostName}, which has no place in the prefab");
                if (!joins.TryGetValue(host, out var list))
                    joins[host] = list = new List<(string, MeshRenderer)>();
                list.Add((piece.Name, renderer));
                hosts[host] = hostName;
            }
            var doomed = new List<Object>();
            var before = b.Root.GetComponentsInChildren<MeshRenderer>(true).Count(r => r.gameObject.layer != 3);
            foreach (var entry in joins.OrderBy(e => hosts[e.Key], StringComparer.Ordinal))
            {
                var host = entry.Key;
                var filter = Ensure<MeshFilter>(host.gameObject);
                var own = host.GetComponent<MeshRenderer>();
                var sources = new List<(Mesh Mesh, Material[] Materials, Matrix4x4 ToHost)>();
                if (filter.sharedMesh != null && own != null)
                    sources.Add((filter.sharedMesh, own.sharedMaterials, Matrix4x4.identity));
                foreach (var (_, renderer) in entry.Value)
                    sources.Add((renderer.GetComponent<MeshFilter>().sharedMesh, renderer.sharedMaterials, host.worldToLocalMatrix * renderer.transform.localToWorldMatrix));
                var (mesh, materials) = JoinMeshes(hosts[entry.Key] + "_joined", sources, b.Skin);
                filter.sharedMesh = SaveMesh(mesh);
                own = own != null ? own : host.gameObject.AddComponent<MeshRenderer>();
                own.sharedMaterials = materials;
                b.DrawnFrom[own] = (sources.Count > entry.Value.Count ? new[] { hosts[entry.Key] } : new string[0]).Concat(entry.Value.Select(p => p.Name)).ToArray();
                foreach (var (_, renderer) in entry.Value)
                    doomed.AddRange(new Object[] { renderer, renderer.GetComponent<MeshFilter>() });
            }
            // Every list that named a piece's renderer (a part's damage renderers) drops it; ListLiveryRenderers lists the
            // joined one.
            DestroyWithReferences(b, doomed);
            var after = b.Root.GetComponentsInChildren<MeshRenderer>(true).Count(r => r.gameObject.layer != 3);
            b.Report.Add($"one mesh per part: {joins.Values.Sum(l => l.Count)} pieces joined into {joins.Count} meshes; {before} renderers before, {after} after (LOD1 hulls not yet placed)");
        }

        // The sources' meshes, each moved into the host's frame by its matrix, as one mesh with a submesh a material: the
        // skin first, then the rest in the order they first appear.
        private static (Mesh Mesh, Material[] Materials) JoinMeshes(string name, IList<(Mesh Mesh, Material[] Materials, Matrix4x4 ToHost)> sources, Material skin)
        {
            var materials = sources.SelectMany(s => s.Materials).Distinct().OrderBy(m => m == skin ? 0 : 1).ToList();
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var tangents = new List<Vector4>();
            var colors = new List<Color>();
            var hasColors = sources.Any(s => s.Mesh.colors.Length > 0);
            var channels = Enumerable.Range(0, 8).Where(c => sources.Any(s => s.Mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0 + c))).ToArray();
            var uvs = Enumerable.Range(0, 8).Select(_ => new List<Vector2>()).ToArray();
            var triangles = materials.Select(_ => new List<int>()).ToArray();
            foreach (var (mesh, slots, toHost) in sources)
            {
                var start = vertices.Count;
                var count = mesh.vertexCount;
                vertices.AddRange(mesh.vertices.Select(v => toHost.MultiplyPoint3x4(v)));
                var n = mesh.normals;
                normals.AddRange(n.Length == count ? n.Select(v => toHost.MultiplyVector(v).normalized) : Enumerable.Repeat(Vector3.up, count));
                var t = mesh.tangents;
                tangents.AddRange(t.Length == count ? t.Select(v =>
                {
                    var d = toHost.MultiplyVector(new Vector3(v.x, v.y, v.z));
                    return new Vector4(d.x, d.y, d.z, v.w);
                }) : Enumerable.Repeat(new Vector4(1f, 0f, 0f, 1f), count));
                if (hasColors)
                    colors.AddRange(mesh.colors.Length == count ? mesh.colors : Enumerable.Repeat(Color.white, count).ToArray());
                foreach (var channel in channels)
                {
                    var attribute = UnityEngine.Rendering.VertexAttribute.TexCoord0 + channel;
                    if (mesh.HasVertexAttribute(attribute) && mesh.GetVertexAttributeDimension(attribute) != 2)
                        throw new InvalidDataException($"{mesh.name}: UV channel {channel} isn't 2D");
                    var list = new List<Vector2>();
                    mesh.GetUVs(channel, list);
                    uvs[channel].AddRange(list.Count == count ? list : Enumerable.Repeat(Vector2.zero, count));
                }
                for (var i = 0; i < mesh.subMeshCount && i < slots.Length; i++)
                    triangles[materials.IndexOf(slots[i])].AddRange(mesh.GetTriangles(i).Select(k => k + start));
            }
            var joined = new Mesh { name = name };
            if (vertices.Count > ushort.MaxValue)
                joined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            joined.SetVertices(vertices);
            joined.SetNormals(normals);
            joined.SetTangents(tangents);
            if (hasColors)
                joined.SetColors(colors);
            foreach (var channel in channels)
                joined.SetUVs(channel, uvs[channel]);
            joined.subMeshCount = materials.Count;
            for (var i = 0; i < materials.Count; i++)
                joined.SetTriangles(triangles[i], i, false);
            joined.RecalculateBounds();
            return (joined, materials.ToArray());
        }

        // Armour, thresholds and hit points from each part's Revoker armour class; every part starts at 100 HP by design.
        private static void AuthorDamage(Build b)
        {
            foreach (var spec in b.Specs)
            {
                var so = new SerializedObject(b.Part(spec.Name));
                foreach (var value in b.Donor.Armour[spec.Armour])
                    Prop(so, value.Key).floatValue = value.Value;
                // Impact damage and fragments from the Revoker part of its kind, its armour class's unless ImpactKinds
                // names another: the Revoker damages only its root, fuselage, tail and wing boxes on impact and sheds
                // fragments only from its sections, wing boxes, cheeks and bays.
                if (!KeepImpact.Contains(spec.Name))
                {
                    var (threshold, multiplier, fragments) = b.Donor.Impact[ImpactKinds.TryGetValue(spec.Name, out var kind) ? kind : spec.Armour];
                    var impact = Prop(so, "impactDamage");
                    impact.FindPropertyRelative("threshold").floatValue = threshold;
                    impact.FindPropertyRelative("multiplier").floatValue = multiplier;
                    SetList(Prop(so, "disintegrationEffects"), fragments);
                }
                Num(so, "hitPoints", 100f);
                var critical = Prop(so, "criticalPart");
                if (critical.propertyType == SerializedPropertyType.Boolean)
                    critical.boolValue = false;
                else
                    Num(critical, 0);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            b.Report.Add("damage: armour from " + string.Join("; ", b.Specs.GroupBy(s => s.Armour).Select(g => (g.Key == "" ? "Fighter1" : g.Key) + " -> " + string.Join(", ", g.Select(s => s.Name)))));
        }

        // Serialized PartJoints: one per part to its parent part (AeroPart.Awake reads joints[0]), then its Braces, each
        // pinned where the two parts' colliders meet. No other cross joints: parts with no joint between them stand apart
        // (art/blender/clearance.py), and a section shed in a breakup takes nothing but its children with it.
        private static void WriteJoints(Build b)
        {
            var aeroType = GameType("AeroPart");
            var donorJoints = Prop(new SerializedObject(b.Donor.AeroTemplate), "joints");
            var sound = donorJoints.arraySize > 0 ? donorJoints.GetArrayElementAtIndex(0).FindPropertyRelative("breakSound").objectReferenceValue : null;
            var spec = b.Specs.ToDictionary(s => s.Name);
            Physics.SyncTransforms();
            foreach (var entry in b.Parts)
            {
                var so = new SerializedObject(entry.Value.GetComponent(aeroType));
                var joints = Prop(so, "joints");
                var list = b.Joints.TryGetValue(entry.Key, out var l) ? l : new List<string>();
                joints.arraySize = list.Count;
                for (var i = 0; i < list.Count; i++)
                {
                    var force = JointForces[JointClassOf(spec[entry.Key], i)];
                    var joint = joints.GetArrayElementAtIndex(i);
                    joint.FindPropertyRelative("connectedPart").objectReferenceValue = b.Part(list[i]);
                    joint.FindPropertyRelative("tensor").objectReferenceValue = i == 0 ? null : b.Part(Braces.Single(t => t.Owner == entry.Key && t.To == list[i]).Tensor);
                    joint.FindPropertyRelative("solverIterations").intValue = JointSolverIterations;
                    joint.FindPropertyRelative("breakForce").floatValue = force;
                    joint.FindPropertyRelative("breakTorque").floatValue = force;
                    joint.FindPropertyRelative("anchor").objectReferenceValue = JointAnchor(entry.Value, b.Parts[list[i]]);
                    joint.FindPropertyRelative("breakSound").objectReferenceValue = sound;
                    joint.FindPropertyRelative("joint").objectReferenceValue = null;
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            b.Report.Add("joints: " + string.Join(", ", Enum.GetValues(typeof(JointClass)).Cast<JointClass>().Select(c => $"{c} {JointForces[c] / 1000:0} kN")) + $", {JointSolverIterations} solver iterations; " +
                "cross joints " + string.Join(", ", Braces.Select(t => $"{t.Owner} -> {t.To} (tensor {t.Tensor})")));
        }

        // Where two parts meet: the middle of their colliders' common bounds, or of the gap between them.
        private static Transform JointAnchor(GameObject part, GameObject other)
        {
            Bounds Hull(GameObject go) => go.GetComponents<Collider>().Where(c => !(c is MeshCollider m && m.sharedMesh == null)).Select(c => c.bounds).Aggregate((a, c) => { a.Encapsulate(c); return a; });
            var a = Hull(part);
            var o = Hull(other);
            var lo = Vector3.Max(a.min, o.min);
            var hi = Vector3.Min(a.max, o.max);
            var name = "joint_" + other.name;
            var anchor = part.transform.Find(name) ?? new GameObject(name) { layer = part.layer }.transform;
            anchor.SetParent(part.transform, false);
            anchor.position = (lo + hi) / 2;
            return anchor;
        }
    }
}
