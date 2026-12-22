// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// The planner's Cars tab: a lane's fleet (how cars are placed, the mix of kinds, trains on rails), every car of it, and
// the census of the whole network.

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public partial class VertexDrivePlanner
    {
        string[] KindNames()
        {
            var set = network.vehicles;
            if (set == null) return new[] { "(no vehicle set)" };
            return set.kinds.Select((k, i) => i + " " + k.name).ToArray();
        }

        /// <summary>A stable colour per vehicle kind (the mix bar and the census).</summary>
        static Color KindColour(int k) => Color.HSVToRGB(Mathf.Repeat(0.58f + k * 0.137f, 1f), 0.5f, EditorGUIUtility.isProSkin ? 0.85f : 0.75f);

        void CarsTab()
        {
            var sl = SelectedLanes();
            if (network.vehicles == null)
            {
                using (new VDGui.Card("No vehicle set", null, "console.warnicon.sml"))
                {
                    GUILayout.Label("The network has no vehicle set yet: pick or create one in the Vehicles tab.", VDGui.Value);
                    if (GUILayout.Button("Go to Vehicles", EditorStyles.miniButton, GUILayout.Width(110f))) tab = 3;
                }
                return;
            }
            if (sl.Count == 0)
            {
                using (new VDGui.Card(null))
                    GUILayout.Label("Select one or more lanes (Lanes tab or the Scene view) to set up their cars.", VDGui.MutedWrap);
                Census();
                return;
            }
            var l = network.LaneById(primaryLane) ?? sl[0];
            void Right()
            {
                if (sl.Count > 1) VDGui.Chip(sl.Count + " lanes selected", VDGui.Accent, "Populate all / Copy this fleet act on all of them; the fields show the bold lane's fleet.");
                VDGui.Pill(TypeNames[(int)l.type], VDSceneTool.TypeColour(l.type), 50f);
            }
            using (new VDGui.Card("Fleet: " + l.name, l.type == VDLaneType.Rail ? "Trains are carriages that share one timetable: how many trains, how many carriages each and which bodies go first, between and last."
                                                         : "How the lane is filled: the rule that spaces its cars and which kinds of vehicle they are. Populate replaces its cars (locked cars stay).", "PreMatCube", Right))
            {
                Fleet(l);
                GUILayout.Space(4f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (VDGui.Primary(new GUIContent("Populate", "Replace the lane's unlocked cars with a new fleet from these settings.")))
                    {
                        Record("Populate"); report = VDFleets.Populate(network, l);
                        if (l.Signalled) report += " - the lane is signalled: simulate the signals again";
                        Changed();
                    }
                    if (GUILayout.Button(new GUIContent("Spread evenly", "Space the lane's cars evenly around the lap, keeping their order."), VDGui.Big)) { Record("Spread"); VDFleets.SpreadEvenly(l); Changed(); }
                }
                if (sl.Count > 1)
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button(new GUIContent("Copy this fleet to the selected lanes", "Give every selected lane this lane's fleet settings (each keeps its own seed)."), EditorStyles.miniButton))
                        {
                            Record("Copy fleet");
                            string json = JsonUtility.ToJson(l.fleet);
                            foreach (var o in sl) { if (o == l) continue; int seed = o.fleet.seed; o.fleet = JsonUtility.FromJson<VDFleet>(json); o.fleet.seed = seed; }
                            Changed();
                        }
                        if (GUILayout.Button(new GUIContent("Populate all " + sl.Count + " lanes", "Populate every selected lane from its own fleet settings."), EditorStyles.miniButton))
                        {
                            Record("Populate selected");
                            var lines = new List<string>();
                            foreach (var o in sl) lines.Add(VDFleets.Populate(network, o));
                            report = string.Join("\n", lines);
                            Changed();
                        }
                    }
            }
            CarTable(l);
            Census();
        }

        void Fleet(VDLane l)
        {
            var f = l.fleet;
            if (l.type == VDLaneType.Rail)
            {
                VDGui.Sub("Trains");
                I("Trains", f.trains, v => f.trains = Mathf.Max(1, v), "Spread evenly over the lap.");
                I("Carriages per train", f.carriages, v => f.carriages = Mathf.Clamp(v, 1, 12));
                F("Carriage spacing (m)", f.pitch, v => f.pitch = Mathf.Max(1f, v), "From one carriage's middle to the next.");
                var set = network.vehicles;
                var kind = f.mix.Count > 0 ? set.Kind(f.mix[0].kind) : null;
                if (kind != null)
                {
                    var names = new List<string> { "from the seed" };
                    names.AddRange(kind.variants.Select(v => v.name));
                    void Body(string label, int v, Action<int> set2, string tip)
                    {
                        EditorGUI.BeginChangeCheck();
                        int n = EditorGUILayout.Popup(new GUIContent(label, tip), Mathf.Clamp(v + 1, 0, names.Count - 1), names.ToArray()) - 1;
                        if (EditorGUI.EndChangeCheck()) { Record(label); set2(n); Changed(); }
                    }
                    Body("First carriage", f.headVariant, v => f.headVariant = v, "Body of the carriage at the front (a head with a cab).");
                    Body("Carriages between", f.midVariant, v => f.midVariant = v, "Body of the carriages between the first and the last.");
                    Body("Last carriage", f.tailVariant, v => f.tailVariant = v, "Body of the carriage at the back (a tail).");
                }
                else
                {
                    I("Front body", f.headVariant, v => f.headVariant = Mathf.Max(-1, v), "Body variant of the first carriage (index in the kind's list; -1 = from the seed).");
                    I("Middle body", f.midVariant, v => f.midVariant = Mathf.Max(-1, v));
                    I("Rear body", f.tailVariant, v => f.tailVariant = Mathf.Max(-1, v));
                }
            }
            else
            {
                VDGui.Sub("Placement");
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.PrefixLabel(new GUIContent("Mode", "Platoons: small groups along lines and streets. Evenly: a fixed number spread around the lap (loops)."));
                    int m = VDGui.Segments((int)f.mode, new[] { "Platoons", "Evenly" }, new[] { "Groups of 1 to 4 cars with gaps between the groups", "A fixed number of cars spread evenly around the lap" });
                    if (m != (int)f.mode) { Record("Fleet mode"); f.mode = (VDFleetMode)m; Changed(); }
                }
                if (f.mode == VDFleetMode.Platoons && l.Straight)
                {
                    F("Metres per car", f.spacing, v => f.spacing = Mathf.Max(5f, v), "The mean distance per car between platoons: lower = denser traffic.");
                    V2("Gap in a platoon (m)", f.platoonGap, v => f.platoonGap = v, "Bumper-to-bumper distance inside a platoon, min / max.");
                    V2("Gap after a platoon", f.platoonSpread, v => f.platoonSpread = v, "The gap after a platoon is metres per car x its size x a random factor in this range.");
                    T("Platoon sizes", string.Join(",", f.platoonSizes ?? new int[0]), v =>
                    {
                        var sizes = new List<int>();
                        foreach (var p in v.Split(',')) if (int.TryParse(p.Trim(), out int n) && n > 0) sizes.Add(Mathf.Min(n, 12));
                        if (sizes.Count > 0) f.platoonSizes = sizes.ToArray();
                    }, "Sizes drawn from this list; repeat a size to make it more likely (1,1,2,3 = mostly single cars).");
                    if (l.LapLength > 0f) VDGui.Info("Expected", string.Format(CI, "about {0:F0} cars on {1:F0} m", l.LapLength / Mathf.Max(f.spacing + 4f, 1f), l.LapLength));
                }
                else
                {
                    I("Cars", f.count, v => f.count = Mathf.Max(0, v), "0 = lap length / metres per car.");
                    if (f.count == 0) F("Metres per car", f.spacing, v => f.spacing = Mathf.Max(1f, v));
                    S("Jitter", f.jitter, 0f, 0.5f, v => f.jitter = Mathf.Clamp(v, 0f, 0.5f), "A random shift of each car, as a share of the lap: 0 = perfectly even.");
                }
                I("Seed", f.seed, v => f.seed = v, "Another seed draws another fleet from the same settings.");
            }

            VDGui.Sub(l.type == VDLaneType.Rail ? "Kind" : "Mix of kinds", l.type == VDLaneType.Rail ? "The vehicle kind its carriages are." : "Which kinds of vehicle the lane gets and how often (weights; the bar shows the shares).");
            var names2 = KindNames();
            float total = f.mix.Sum(m => Mathf.Max(m.weight, 0f));
            if (f.mix.Count > 1 && total > 0f)
                VDGui.SegmentBar(14f, f.mix.Select(m => (Mathf.Max(m.weight, 0f), KindColour(m.kind), network.vehicles.Kind(m.kind)?.name)).ToList());
            for (int i = 0; i < f.mix.Count; i++)
            {
                var m = f.mix[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    var sw = GUILayoutUtility.GetRect(10f, 18f, GUILayout.Width(10f));
                    VDGui.Swatch(new Rect(sw.x, sw.y + 5f, 8f, 8f), KindColour(m.kind));
                    EditorGUI.BeginChangeCheck();
                    int k = EditorGUILayout.Popup(m.kind, names2, GUILayout.MinWidth(110f));
                    float w = l.type == VDLaneType.Rail ? m.weight : EditorGUILayout.Slider(m.weight, 0f, Mathf.Max(5f, m.weight));
                    if (EditorGUI.EndChangeCheck()) { Record("Mix"); m.kind = k; m.weight = w; Changed(); }
                    if (l.type != VDLaneType.Rail)
                        GUILayout.Label(total > 0f ? (100f * Mathf.Max(m.weight, 0f) / total).ToString("F0", CI) + " %" : "", GUILayout.Width(38f));
                    if (GUILayout.Button(new GUIContent("x", "Remove this kind from the mix."), EditorStyles.miniButton, GUILayout.Width(20f))) { Record("Mix"); f.mix.RemoveAt(i); Changed(); break; }
                }
            }
            if (l.type != VDLaneType.Rail || f.mix.Count == 0)
                if (GUILayout.Button(new GUIContent("+ kind", "Add a kind to the mix."), EditorStyles.miniButton, GUILayout.Width(60f))) { Record("Mix"); f.mix.Add(new VDKindWeight(0, 1f)); Changed(); }
        }

        void CarTable(VDLane l)
        {
            var set = network.vehicles;
            var names = KindNames();
            using (new VDGui.Card("Cars on " + l.name, "Every car of the lane: where it is at time 0 (position along the lap), its kind and body, colours and lights. A locked car stays when the lane is populated again.", null,
                () => VDGui.Chip(l.cars.Count + (l.cars.Count == 1 ? " car" : " cars"))))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(new GUIContent("Lock", "Kept when the lane is populated again"), VDGui.MutedLabel, GUILayout.Width(30f));
                    GUILayout.Label(new GUIContent("Position", "Where the car is at time 0: 0..1 of the lap"), VDGui.MutedLabel, GUILayout.Width(58f));
                    GUILayout.Label("Kind", VDGui.MutedLabel, GUILayout.Width(90f));
                    GUILayout.Label(new GUIContent("Body", "auto = picked from the car's seed by the kind's shares"), VDGui.MutedLabel, GUILayout.Width(104f));
                    GUILayout.Label("Paint", VDGui.MutedLabel, GUILayout.Width(40f));
                    GUILayout.Label(new GUIContent("Glow", "Underglow and company band colour"), VDGui.MutedLabel, GUILayout.Width(40f));
                    GUILayout.Label(new GUIContent("U  B", "Underglow, head light beams"), VDGui.MutedLabel, GUILayout.Width(36f));
                    GUILayout.Label(new GUIContent("Stops", "Signalled lanes: where the car stands and for how long (written by the signal simulation)"), VDGui.MutedLabel, GUILayout.MinWidth(60f));
                }
                bool allowLong = VDBuild.AllowLong(l);
                carScroll = EditorGUILayout.BeginScrollView(carScroll, GUILayout.Height(Mathf.Clamp(l.cars.Count * 21f + 4f, 40f, 320f)));
                for (int i = 0; i < l.cars.Count; i++)
                {
                    var c = l.cars[i];
                    var k = set.Kind(c.kind);
                    var r = EditorGUILayout.BeginHorizontal(GUILayout.Height(20f));
                    VDGui.RowBackground(r, i, i == selectedCar, true);
                    EditorGUI.BeginChangeCheck();
                    bool lk = EditorGUILayout.Toggle(c.locked, GUILayout.Width(30f));
                    float ph = EditorGUILayout.FloatField((float)System.Math.Round(c.phase, 4), GUILayout.Width(58f));
                    int kind = EditorGUILayout.Popup(Mathf.Clamp(c.kind, 0, names.Length - 1), names, GUILayout.Width(90f));
                    int autoV = VDBuild.VariantOf(k, c.seed, allowLong);
                    var vnames = new List<string> { "auto: " + k.variants[autoV].name };
                    vnames.AddRange(k.variants.Select(v => v.name));
                    int vi = EditorGUILayout.Popup(c.variant + 1, vnames.ToArray(), GUILayout.Width(104f));
                    var paint = EditorGUILayout.ColorField(GUIContent.none, c.paint, false, false, false, GUILayout.Width(40f));
                    var glow = EditorGUILayout.ColorField(GUIContent.none, c.glow, false, false, false, GUILayout.Width(40f));
                    bool u = EditorGUILayout.Toggle((c.flags & VDCarFlags.Underglow) != 0, GUILayout.Width(16f));
                    bool b = EditorGUILayout.Toggle((c.flags & VDCarFlags.Beams) != 0, GUILayout.Width(16f));
                    if (EditorGUI.EndChangeCheck())
                    {
                        Record("Edit car");
                        c.locked = lk; c.phase = Mathf.Repeat(ph, 1f); c.kind = kind; c.variant = vi - 1; c.paint = paint; c.glow = glow;
                        c.flags = (u ? VDCarFlags.Underglow : 0) | (b ? VDCarFlags.Beams : 0);
                        selectedCar = i;
                        Changed();
                    }
                    string st = c.stops.y > 0f || c.stops.w > 0f ? string.Format(CI, "{0:F0} m {1:F0} s{2}", c.stops.x, c.stops.y, c.stops.w > 0f ? string.Format(CI, " / {0:F0} m {1:F0} s", c.stops.z, c.stops.w) : "") : "";
                    GUILayout.Label(st, EditorStyles.miniLabel, GUILayout.MinWidth(60f));
                    if (GUILayout.Button(VDGui.Icon("ViewToolZoom", VDGui.IconTexture("ViewToolZoom") != null ? "" : ">", "Show this car in the Scene view at the preview time."), EditorStyles.miniButton, GUILayout.Width(24f))) { selectedCar = i; JumpTo(l, c); }
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUILayout.EndScrollView();
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(VDGui.Icon("Toolbar Plus", "Add car", "A car at a random place with a random seed."), EditorStyles.miniButton))
                    {
                        Record("Add car");
                        var c = new VDCar { kind = l.fleet.mix.Count > 0 ? l.fleet.mix[0].kind : 0, phase = UnityEngine.Random.value, seed = (float)Math.Round(UnityEngine.Random.value, 5) };
                        if (set.paints.Count > 0) c.paint = set.paints[UnityEngine.Random.Range(0, set.paints.Count)];
                        if (set.glows.Count > 0) c.glow = set.glows[UnityEngine.Random.Range(0, set.glows.Count)];
                        l.cars.Add(c);
                        selectedCar = l.cars.Count - 1;
                        Changed();
                    }
                    GUI.enabled = selectedCar >= 0 && selectedCar < l.cars.Count;
                    if (GUILayout.Button(VDGui.Icon("Toolbar Minus", "Remove selected", "Remove the highlighted car."), EditorStyles.miniButton)) { Record("Remove car"); l.cars.RemoveAt(selectedCar); selectedCar = -1; Changed(); }
                    if (GUILayout.Button(new GUIContent("New seed", "A new random seed for the highlighted car: another paint variety, roof and body."), EditorStyles.miniButton)) { Record("Seed"); l.cars[selectedCar].seed = (float)Math.Round(UnityEngine.Random.value, 5); Changed(); }
                    GUI.enabled = true;
                }
            }
        }

        // put the preview time where the car is well inside the lane and frame it
        void JumpTo(VDLane l, VDCar c)
        {
            var fr = VDMotion.CarFrame(l, c, network.vehicles, previewTime);
            if (SceneView.lastActiveSceneView != null)
            {
                var M = VDSceneTool.LaneMatrix(network);
                SceneView.lastActiveSceneView.Frame(new Bounds(M.MultiplyPoint3x4(fr.p), Vector3.one * 24f), false);
            }
            SceneView.RepaintAll();
        }

        void Census()
        {
            var set = network.vehicles;
            if (set == null) return;
            var counts = VDBuild.Census(network);
            int all = counts.Values.Sum();
            using (var card = new VDGui.Card("Census", "Every vehicle of the network by kind, and the bodies they have.", "Prefab Icon", () => VDGui.Chip(all + " vehicles"), "census"))
            {
                if (!card.Open) return;
                var parts = new List<(float, Color, string)>();
                var rows = new List<(int k, int total, string detail)>();
                for (int k = 0; k < set.kinds.Count; k++)
                {
                    int total = 0;
                    var bodies = new List<string>();
                    for (int v = 0; v < set.kinds[k].variants.Count; v++)
                        if (counts.TryGetValue((k, v), out int n)) { total += n; bodies.Add(set.kinds[k].variants[v].name + " " + n); }
                    if (total == 0) continue;
                    parts.Add((total, KindColour(k), set.kinds[k].name));
                    rows.Add((k, total, bodies.Count > 1 ? string.Join(", ", bodies) : ""));
                }
                if (parts.Count == 0) { GUILayout.Label("No vehicles yet.", VDGui.MutedWrap); return; }
                VDGui.SegmentBar(14f, parts);
                GUILayout.Space(2f);
                foreach (var (k, total, detail) in rows)
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var sw = GUILayoutUtility.GetRect(10f, 16f, GUILayout.Width(10f));
                        VDGui.Swatch(new Rect(sw.x, sw.y + 4f, 8f, 8f), KindColour(k));
                        GUILayout.Label(set.kinds[k].name, EditorStyles.boldLabel, GUILayout.Width(110f));
                        GUILayout.Label(total.ToString(CI), GUILayout.Width(40f));
                        GUILayout.Label(detail, VDGui.MutedWrap);
                    }
                if (previewDensity < 1f) VDGui.Explain("At the preview density of " + Mathf.RoundToInt(previewDensity * 100f) + " % the Scene view thins the cars as the shader does.");
            }
        }
    }
}
