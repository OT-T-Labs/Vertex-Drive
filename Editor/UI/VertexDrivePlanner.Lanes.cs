// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// The planner's Lanes tab: add lanes, the lane list, one lane's details (by type), batch edits of several lanes.

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public partial class VertexDrivePlanner
    {
        static readonly string[] TypeNames = { "Line", "Loop", "Street", "Hover", "Dock", "Rail" };
        static readonly string[] TypeTips =
        {
            "A straight lane between two points. Cars run its length and fade out far away, then come round again: avenues, skyways.",
            "A rounded rectangle the cars circle forever, banking in the corners.",
            "A straight lane whose two ends hide inside buildings: short streets between towers.",
            "Vehicles that drift around one spot (drones, a blimp). With no drift they stand parked.",
            "A car that flies in, lands on a bay, waits there and leaves again, once per period.",
            "A track through control points for trains: carriages keep to the rail, stop at stations and swing in the curves.",
        };

        List<VDLane> SelectedLanes()
        {
            var list = new List<VDLane>();
            foreach (int id in selected) { var l = network.LaneById(id); if (l != null) list.Add(l); }
            return list;
        }

        void LanesTab()
        {
            if (typeMaskVersion < 1) { typeMask |= 32; typeMaskVersion = 1; }
            AddCard();
            var vis = network.lanes.Where(Visible).ToList();
            LaneListCard(vis);
            var sl = SelectedLanes();
            if (sl.Count == 1) LaneDetails(sl[0]);
            else if (sl.Count > 1) BatchDetails(sl);
            else
                using (new VDGui.Card(null))
                    GUILayout.Label("Select a lane in the list or click one in the Scene view to edit it. Double-click a row to frame it.", VDGui.MutedWrap);
        }

        void AddCard()
        {
            using (new VDGui.Card("Add a lane", "Pick a type, then click its points in the Scene view on the working height. Shift-click keeps adding; Esc or a right click stops.", "Toolbar Plus"))
            {
                for (int row = 0; row < 2; row++)
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        for (int t = row * 3; t < row * 3 + 3; t++)
                        {
                            bool on = addType == t;
                            var r = GUILayoutUtility.GetRect(new GUIContent("    " + TypeNames[t]), EditorStyles.miniButton, GUILayout.Height(22f), GUILayout.MinWidth(80f));
                            bool now = GUI.Toggle(r, on, new GUIContent("     " + TypeNames[t], TypeTips[t]), EditorStyles.miniButton);
                            VDGui.Swatch(new Rect(r.x + 8f, r.y + r.height * 0.5f - 4f, 8f, 8f), VDSceneTool.TypeColour((VDLaneType)t));
                            if (now != on) { addType = now ? t : -1; addFirst = null; SceneView.RepaintAll(); if (now) SceneView.lastActiveSceneView?.Focus(); }
                        }
                    }
                if (addType >= 0)
                {
                    var t = (VDLaneType)addType;
                    bool two = t == VDLaneType.Line || t == VDLaneType.Street || t == VDLaneType.Dock || t == VDLaneType.Rail;
                    string what = two ? (addFirst.HasValue ? (t == VDLaneType.Dock ? "the far end it comes from" : "the end") : (t == VDLaneType.Dock ? "the bay where it lands" : "the start")) : "the centre";
                    EditorGUILayout.HelpBox("Adding a " + TypeNames[addType].ToLowerInvariant() + ": click " + what + " in the Scene view" + (t == VDLaneType.Dock && !addFirst.HasValue ? " (on the surface under the cursor)." : " (on y " + workingAltitude.ToString("F0", CI) + ").") + "\n" + TypeTips[addType], MessageType.Info);
                    if (GUILayout.Button("Stop adding", EditorStyles.miniButton)) CancelAdd();
                }
                GUILayout.Space(2f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    workingAltitude = EditorGUILayout.FloatField(new GUIContent("Working height (m)", "New lanes are placed on this height; their points are clicked on it in the Scene view."), workingAltitude);
                    GUILayout.Space(6f);
                    GUILayout.Label(new GUIContent("Snap (m)", "Snap new and moved points to this grid (0 = off)."), GUILayout.Width(56f));
                    snapXZ = EditorGUILayout.FloatField(snapXZ, GUILayout.Width(44f));
                }
                keepFlat = EditorGUILayout.ToggleLeft(new GUIContent("Keep lines flat while their ends are moved", "Moving a line's start moves its end to the same height."), keepFlat);
            }
        }

        void LaneListCard(List<VDLane> vis)
        {
            void Right() => VDGui.Chip(vis.Count == network.lanes.Count ? vis.Count + (vis.Count == 1 ? " lane" : " lanes") : vis.Count + " of " + network.lanes.Count + " shown");
            using (new VDGui.Card("Lanes", null, "LineRenderer Icon", Right))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField, GUILayout.MinWidth(80f));
                    GUILayout.Label(new GUIContent("Types", "Which lane types are listed and drawn."), GUILayout.Width(38f));
                    typeMask = EditorGUILayout.MaskField(typeMask, TypeNames, GUILayout.Width(92f));
                    showDisabled = GUILayout.Toggle(showDisabled, new GUIContent("Disabled", "Also list and draw lanes that are switched off."), EditorStyles.miniButton, GUILayout.Width(62f));
                    if (EditorGUI.EndChangeCheck()) SceneView.RepaintAll();
                }
                GUILayout.Space(2f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(22f);
                    GUILayout.Label("Name", VDGui.MutedLabel, GUILayout.MinWidth(110f));
                    GUILayout.Label("Type", VDGui.MutedLabel, GUILayout.Width(52f));
                    GUILayout.Label(new GUIContent("Height", "m"), VDGui.MutedLabel, GUILayout.Width(42f));
                    GUILayout.Label(new GUIContent("Speed", "m/s (docks: seconds parked)"), VDGui.MutedLabel, GUILayout.Width(42f));
                    GUILayout.Label("Cars", VDGui.MutedLabel, GUILayout.Width(34f));
                    GUILayout.Label(new GUIContent("Lap", "Lap period in seconds, for signalled lanes, docks and rails"), VDGui.MutedLabel, GUILayout.Width(34f));
                }
                listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.Height(Mathf.Clamp(vis.Count * 20f + 6f, 26f, 280f)));
                for (int i = 0; i < vis.Count; i++)
                {
                    var l = vis[i];
                    bool sel = IsSelected(l.id);
                    var r = EditorGUILayout.BeginHorizontal(GUILayout.Height(20f));
                    VDGui.RowBackground(r, i, sel, l.id == primaryLane);
                    EditorGUI.BeginChangeCheck();
                    bool en = EditorGUILayout.Toggle(new GUIContent("", "Enabled: switched-off lanes are not built"), l.enabled, GUILayout.Width(16f));
                    if (EditorGUI.EndChangeCheck()) { Record("Enable lane"); l.enabled = en; Changed(); }
                    var dot = GUILayoutUtility.GetRect(8f, 18f, GUILayout.Width(8f));
                    VDGui.Swatch(new Rect(dot.x, dot.y + 6f, 7f, 7f), VDSceneTool.LaneColour(this, l));
                    var nameStyle = l.enabled ? EditorStyles.label : VDGui.MutedLabel;
                    GUILayout.Label(new GUIContent(" " + l.name, l.locked ? VDGui.IconTexture("LockIcon-On") : null,
                        l.locked ? "Locked: kept when the network is imported again" : null), nameStyle, GUILayout.MinWidth(110f), GUILayout.Height(18f));
                    VDGui.Pill(TypeNames[(int)l.type], VDSceneTool.TypeColour(l.type), 50f);
                    GUILayout.Space(2f);
                    GUILayout.Label(l.Altitude.ToString("F0", CI), GUILayout.Width(42f));
                    GUILayout.Label(l.type == VDLaneType.Dock ? l.speed.ToString("F0", CI) + " s" : l.type == VDLaneType.Hover ? "-" : Mathf.Abs(l.speed).ToString("F1", CI), GUILayout.Width(42f));
                    GUILayout.Label(l.cars.Count.ToString(CI), GUILayout.Width(34f));
                    GUILayout.Label(l.lapPeriod > 0f ? l.lapPeriod.ToString("F0", CI) : "", GUILayout.Width(34f));
                    EditorGUILayout.EndHorizontal();
                    var e = Event.current;
                    if (e.type == EventType.MouseDown && r.Contains(e.mousePosition) && e.mousePosition.x > r.x + 20f)
                    {
                        if (e.shift && primaryLane >= 0)
                        {
                            int a = vis.FindIndex(x => x.id == primaryLane), b = vis.IndexOf(l);
                            if (a >= 0) for (int k = Mathf.Min(a, b); k <= Mathf.Max(a, b); k++) if (!selected.Contains(vis[k].id)) selected.Add(vis[k].id);
                            primaryLane = l.id;
                        }
                        else SelectLane(l.id, e.control || e.command);
                        if (e.clickCount == 2) Frame(SelectedLanes());
                        e.Use();
                        Repaint();
                        SceneView.RepaintAll();
                    }
                }
                if (vis.Count == 0) GUILayout.Label(network.lanes.Count == 0 ? "No lanes yet: add one above." : "No lane matches the filters.", VDGui.MutedWrap);
                EditorGUILayout.EndScrollView();
                if (Help && vis.Count > 0) GUILayout.Label("Click to select, ctrl-click to add to the selection, shift-click for a range, double-click to frame.", VDGui.MutedWrap);
                var sl = SelectedLanes();
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUI.enabled = sl.Count > 0;
                    if (GUILayout.Button(VDGui.Icon("ViewToolZoom", "Frame", "Show the selected lanes in the Scene view."), EditorStyles.miniButton)) Frame(sl);
                    if (GUILayout.Button(VDGui.Icon("TreeEditor.Duplicate", "Duplicate", "Copy the selected lanes (moved aside a little)."), EditorStyles.miniButton)) Duplicate(sl);
                    if (GUILayout.Button(VDGui.Icon("Refresh", "Reverse", "Lines and streets drive the other way (start and end swap); loops turn round; rails run backwards."), EditorStyles.miniButton)) Reverse(sl);
                    if (GUILayout.Button(VDGui.Icon("TreeEditor.Trash", "Delete", "Delete the selected lanes and their cars."), EditorStyles.miniButton)) Delete(sl);
                    GUI.enabled = true;
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(new GUIContent("Select all shown", "Select every lane in the list."), EditorStyles.miniButton)) { selected = vis.Select(x => x.id).ToList(); primaryLane = selected.Count > 0 ? selected[0] : -1; SceneView.RepaintAll(); }
                }
            }
        }

        static bool Help => VDGui.Help;

        void Frame(List<VDLane> lanes)
        {
            if (lanes.Count == 0 || SceneView.lastActiveSceneView == null) return;
            var M = VDSceneTool.LaneMatrix(network);
            var b = new Bounds(M.MultiplyPoint3x4(VDMotion.Path(lanes[0])[0]), Vector3.one);
            foreach (var l in lanes) foreach (var p in VDMotion.Path(l, 20f)) b.Encapsulate(M.MultiplyPoint3x4(p));
            b.Expand(20f);
            SceneView.lastActiveSceneView.Frame(b, false);
        }

        void Duplicate(List<VDLane> lanes)
        {
            Record("Duplicate lanes");
            var made = new List<int>();
            foreach (var l in lanes)
            {
                var c = l.Clone();
                c.id = network.nextLaneId++;
                c.name = l.name + " copy";
                c.sig = new float[0];
                c.lapPeriod = l.type == VDLaneType.Dock || l.type == VDLaneType.Rail ? l.lapPeriod : 0f;
                foreach (var car in c.cars) car.stops = Vector4.zero;
                if (c.type == VDLaneType.Rail)
                {
                    for (int i = 0; i < c.points.Count; i++) c.points[i] += new Vector3(8f, 0f, 8f);
                    foreach (var st in c.stops) st.at += new Vector3(8f, 0f, 8f);
                }
                // offset sideways so the copy is visible
                if (c.Straight) { var side = Vector3.Cross(Vector3.up, c.Direction).normalized * 12f; c.Start += side; }
                else if (c.type == VDLaneType.Loop) c.LoopCentre += new Vector3(20f, 0f, 20f);
                else if (c.type == VDLaneType.Hover) c.HoverCentre += new Vector3(15f, 0f, 0f);
                network.lanes.Insert(network.lanes.IndexOf(l) + 1, c);
                made.Add(c.id);
            }
            selected = made; primaryLane = made[made.Count - 1];
            report = "duplicated " + made.Count + " lanes";
            Changed();
        }

        void Reverse(List<VDLane> lanes)
        {
            Record("Reverse lanes");
            foreach (var l in lanes)
            {
                if (l.Straight)
                {
                    var s = l.Start; var e = l.End;
                    l.Start = e; l.Direction = s - e;
                    l.sig = new float[0]; l.lapPeriod = 0f;
                    foreach (var c in l.cars) { c.phase = Mathf.Repeat(1f - c.phase, 1f); c.stops = Vector4.zero; }
                }
                else if (l.type == VDLaneType.Loop) l.speed = -l.speed;
                else if (l.type == VDLaneType.Rail) { l.points.Reverse(); l.radii.Reverse(); while (l.radii.Count < l.points.Count) l.radii.Insert(0, 0f); }
            }
            report = "reversed " + lanes.Count + " lanes (simulate the signals again if any was signalled)";
            Changed();
        }

        void PlanDocks(List<VDLane> lanes)
        {
            Record("Plan approaches");
            try { report = VDDocks.PlanApproaches(network, lanes, p => EditorUtility.DisplayProgressBar("Vertex Drive", "Planning approaches", p)); }
            finally { EditorUtility.ClearProgressBar(); }
            Changed();
        }

        void Delete(List<VDLane> lanes)
        {
            if (!EditorUtility.DisplayDialog("Delete lanes", "Delete " + lanes.Count + " lane(s) and their cars?", "Delete", "Cancel")) return;
            Record("Delete lanes");
            foreach (var l in lanes) network.lanes.Remove(l);
            selected.Clear(); primaryLane = -1;
            report = "deleted " + lanes.Count + " lanes";
            Changed();
        }

        // ------------------------------------------------------------------ one lane

        void LaneDetails(VDLane l)
        {
            void Right()
            {
                if (l.locked) VDGui.Chip("locked", VDGui.Warn, "Kept when the network is imported again");
                if (!l.enabled) VDGui.Chip("off", VDGui.Muted, "Switched off: not built");
                VDGui.Pill(TypeNames[(int)l.type], VDSceneTool.TypeColour(l.type), 50f);
            }
            using (new VDGui.Card(l.name, TypeTips[(int)l.type], null, Right))
            {
                VDGui.Sub("General");
                T("Name", l.name, v => l.name = v);
                T("Corridor", l.corridor, v => l.corridor = v, "Lanes of one corridor (both directions of a road) share a signal phase. Empty = the lane's name.");
                using (new EditorGUILayout.HorizontalScope())
                {
                    B("Enabled", l.enabled, v => l.enabled = v, "A lane that is off is not built.");
                }
                B("Locked", l.locked, v => l.locked = v, "Kept as it is when the network is imported again (planner or parking JSON).");

                VDGui.Sub("Shape");
                switch (l.type)
                {
                    case VDLaneType.Line:
                    case VDLaneType.Street:
                        V3("Start", l.Start, v => { var e = l.End; l.Start = v; l.End = e; });
                        V3("End", l.End, v => l.End = v);
                        F("Length (m)", l.Length, v => l.Length = v, "Metres; the end moves.");
                        F("Heading (deg)", Mathf.Atan2(l.b.x, l.b.z) * Mathf.Rad2Deg, v =>
                        {
                            var d = l.Direction; float hor = new Vector2(d.x, d.z).magnitude;
                            float a = v * Mathf.Deg2Rad;
                            l.Direction = new Vector3(Mathf.Sin(a) * hor, d.y, Mathf.Cos(a) * hor);
                        }, "0 = +z (north), 90 = +x (east).");
                        if (l.type == VDLaneType.Line) F("Side drift (m)", l.Weave, v => l.Weave = v, "How far the cars drift sideways as they go (weave).");
                        else F("Hidden start (m)", l.Weave, v => l.Weave = Mathf.Max(0f, v), "Cars stay collapsed until this far along: the stretch inside a solid.");
                        B("Signals", l.signals, v => l.signals = v, "Takes part in signalled intersections where it crosses other lanes on its level (straight flat lanes).");
                        break;
                    case VDLaneType.Loop:
                        V3("Centre", l.LoopCentre, v => l.LoopCentre = v);
                        V2("Size (m)", new Vector2(l.HalfA * 2f, l.HalfB * 2f), v => { l.HalfA = v.x * 0.5f; l.HalfB = v.y * 0.5f; l.Corner = l.Corner; });
                        F("Corner radius (m)", l.Corner, v => l.Corner = v);
                        F("Rotation (deg)", l.Angle * Mathf.Rad2Deg, v => l.Angle = v * Mathf.Deg2Rad);
                        F("Height wobble (m)", l.Wobble, v => l.Wobble = v, "A slow rise and fall of the cars.");
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUILayout.PrefixLabel("Direction");
                            int dir = l.speed < 0f ? 1 : 0;
                            int nd = GUILayout.Toolbar(dir, new[] { "Counter-clockwise", "Clockwise" }, EditorStyles.miniButton);
                            if (nd != dir) { Record("Direction"); l.speed = -l.speed; Changed(); }
                        }
                        break;
                    case VDLaneType.Hover:
                        V3("Centre", l.HoverCentre, v => l.HoverCentre = v);
                        V3("Drift (m)", l.Amplitude, v => l.Amplitude = v, "Half sizes of the box the vehicle drifts in; zero = parked.");
                        F("Drift speed (Hz)", l.Frequency, v => l.Frequency = v, "Drift cycles per second (the three axes run at x1, x1.37, x0.83).");
                        F("Heading (deg)", l.Yaw * Mathf.Rad2Deg, v => l.Yaw = v * Mathf.Deg2Rad, "Where the nose points while there is no drift.");
                        B("Parked lights", l.parkedLights, v => l.parkedLights = v, "Head lights, beams and thrusters off, tail lights dim.");
                        break;
                    case VDLaneType.Dock:
                        V3("Bay", l.Bay, v => l.Bay = v, "Where the car stands parked.");
                        F("Bay heading (deg)", l.BayYaw * Mathf.Rad2Deg, v => l.BayYaw = v * Mathf.Deg2Rad);
                        V3("Far end", l.Far, v => l.Far = v, "Where the car comes from and leaves to (collapsed there between visits).");
                        F("Hover height (m)", l.HoverHeight, v => l.HoverHeight = Mathf.Max(0.5f, v), "Height above the bay where it turns before landing.");
                        VDGui.Sub("Visit");
                        F("Period (s)", l.lapPeriod, v => l.lapPeriod = Mathf.Max(1f, Mathf.Round(v)), "One visit per period.");
                        F("Parked (s)", l.speed, v => l.speed = Mathf.Max(0f, v), "How long the car stands on the bay.");
                        var d = l.dockTimes;
                        EditorGUI.BeginChangeCheck();
                        d.x = EditorGUILayout.FloatField(new GUIContent("Approach (s)", "Flying in from the far end."), d.x);
                        d.y = EditorGUILayout.FloatField(new GUIContent("Settle (s)", "Coming down onto the bay."), d.y);
                        d.z = EditorGUILayout.FloatField(new GUIContent("Lift and turn (s)", "Rising off the bay and turning to leave."), d.z);
                        d.w = EditorGUILayout.FloatField(new GUIContent("Away (s)", "Flying off to the far end."), d.w);
                        if (EditorGUI.EndChangeCheck()) { Record("Dock times"); l.dockTimes = d; Changed(); }
                        float busy = d.x + d.y + d.z + d.w + l.speed;
                        if (busy > l.lapPeriod) EditorGUILayout.HelpBox(string.Format(CI, "The visit takes {0:F0} s, longer than its period of {1:F0} s.", busy, l.lapPeriod), MessageType.Warning);
                        if (GUILayout.Button(new GUIContent("Plan approach", "Find a clear straight path from above the bay to a far end (Build tab: dock planning, clearance obstacles); sets the far end, the approach and away times and, if needed, the period.")))
                            PlanDocks(new List<VDLane> { l });
                        break;
                    case VDLaneType.Rail:
                        RailDetails(l);
                        break;
                }
                if (l.type != VDLaneType.Hover && l.type != VDLaneType.Dock && l.type != VDLaneType.Rail)
                {
                    VDGui.Sub("Motion");
                    SpeedField(l);
                    float lap = l.LapLength;
                    if (lap > 0f && Mathf.Abs(l.speed) > 0.01f)
                        VDGui.Info("Lap", string.Format(CI, "{0:F0} m, {1:F0} s per lap{2}", lap, lap / Mathf.Abs(l.speed),
                            l.Signalled ? string.Format(CI, "; signalled: every {0:F0} s, {1} stop line(s)", l.lapPeriod, l.sig.Length / 3) : ""));
                }
                if (l.parkedLights && l.type != VDLaneType.Hover) B("Parked lights", l.parkedLights, v => l.parkedLights = v);
                VDGui.Sub("Advanced");
                S("Density share", l.RankScale, 0.05f, 1f, v => l.rankScale = Mathf.Clamp(v, 0.05f, 1f),
                    "At 0.7 every car of this lane is already shown from a traffic density of 0.7 on, and a higher density adds none (a far lane that needs no reserve for busy traffic). 1 = spread over the whole range.");
                GUILayout.Space(4f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(VDGui.Icon("PreMatCube", "Edit its cars", "Open the Cars tab on this lane."), EditorStyles.miniButton)) tab = 1;
                    if (GUILayout.Button(new GUIContent("Move to working height", "Move the lane to the working height of the Add card."), EditorStyles.miniButton)) { Record("Snap altitude"); SetAltitude(l, workingAltitude); Changed(); }
                }
            }
        }

        void SpeedField(VDLane l)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginDisabledGroup(l.Signalled);
                F("Speed (m/s)", Mathf.Abs(l.speed), v => { float sgn = l.speed < 0f ? -1f : 1f; l.speed = sgn * Mathf.Max(0.1f, v); l.baseSpeed = Mathf.Abs(l.speed); },
                  l.Signalled ? "Signalled lanes keep the speed their queues were simulated with: change it, then simulate again." : "Also becomes the base speed of the speed rules.");
                EditorGUI.EndDisabledGroup();
                GUILayout.Label((Mathf.Abs(l.speed) * 3.6f).ToString("F0", CI) + " km/h", VDGui.MutedLabel, GUILayout.Width(56f));
            }
            if (l.Signalled) VDGui.Explain("Signalled: the speed is the one the queues were simulated with. Change it, then simulate the signals again.");
            if (l.baseSpeed > 0f && Mathf.Abs(Mathf.Abs(l.speed) - l.baseSpeed) > 0.01f)
                VDGui.Info("Base speed", l.baseSpeed.ToString("F2", CI) + " m/s (speed rules x" + (Mathf.Abs(l.speed) / l.baseSpeed).ToString("F2", CI) + ")");
        }

        // A rail lane: the track (control points and corner radii, a circuit or open ends), how the carriages ride (speed,
        // stops ramps, swing), the stops and the timetable.
        readonly Dictionary<int, (int key, float deg, float at)> swingCache = new Dictionary<int, (int, float, float)>();

        (float deg, float at) MaxSwing(VDLane l, VDRailPath p)
        {
            int key = (Mathf.Abs(l.speed), l.RailSwing, l.wheelbase, p.length, p.pts.Length, l.closed).GetHashCode();
            if (swingCache.TryGetValue(l.id, out var c) && c.key == key) return (c.deg, c.at);
            float a = Mathf.Max(l.wheelbase * 0.5f, 0.1f), v = Mathf.Abs(l.speed), best = 0f, at = 0f;
            for (float s = 0f; s < p.length; s += 2f)
            {
                float r = Mathf.Abs(VDRail.Swing(p, p.closed, s, a, v, l.RailSwing));
                if (r > best) { best = r; at = s; }
            }
            swingCache[l.id] = (key, best * Mathf.Rad2Deg, at);
            return (best * Mathf.Rad2Deg, at);
        }

        void RailDetails(VDLane l)
        {
            var rp = VDRail.Path(l);
            B("Closed circuit", l.closed, v => l.closed = v, "The track returns to its first point. An open track hides its trains before the start and past the end.");
            F("Corner radius (m)", l.cornerRadius, v => l.cornerRadius = Mathf.Max(0f, v), "Every corner is rounded by an arc of this radius in the plane of its two legs: turns and changes of grade alike. A point can have its own.");
            if (!l.closed)
            {
                F("Fade in (m)", l.RailFadeIn, v => l.RailFadeIn = v, "Trains grow from nothing over this stretch at the start: put it where nobody sees it.");
                F("Fade out (m)", l.RailFadeOut, v => l.RailFadeOut = v, "And shrink away over this stretch at the end.");
            }
            VDGui.Info("Path", string.Format(CI, "{0:F0} m through {1} points{2}", rp.length, rp.pts.Length, rp.warning.Length > 0 ? " - " + rp.warning : ""));

            VDGui.Sub("Control points", "The corners of the track; the number after a point is its own corner radius (0 = the lane's). Drag them in the Scene view.");
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("#", VDGui.MutedLabel, GUILayout.Width(20f));
                GUILayout.Label("Position (x, y, z)", VDGui.MutedLabel, GUILayout.MinWidth(120f));
                GUILayout.Label(new GUIContent("Radius", "Corner radius at this point (0 = the lane's)."), VDGui.MutedLabel, GUILayout.Width(44f));
                GUILayout.Space(44f);
            }
            for (int i = 0; i < l.points.Count; i++)
            {
                int k = i;
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(i.ToString(CI), GUILayout.Width(20f));
                    EditorGUI.BeginChangeCheck();
                    var p = EditorGUILayout.Vector3Field(GUIContent.none, l.points[i]);
                    float r = EditorGUILayout.FloatField(new GUIContent("", "Corner radius of this point (0 = the lane's)."), i < l.radii.Count ? l.radii[i] : 0f, GUILayout.Width(44f));
                    if (EditorGUI.EndChangeCheck())
                    {
                        Record("Rail point");
                        l.points[k] = p;
                        while (l.radii.Count <= k) l.radii.Add(0f);
                        l.radii[k] = Mathf.Max(0f, r);
                        Changed();
                    }
                    if (GUILayout.Button(new GUIContent("+", "Insert a point half way to the next."), EditorStyles.miniButton, GUILayout.Width(20f)))
                    {
                        Record("Insert rail point");
                        var next = k + 1 < l.points.Count ? l.points[k + 1] : l.points[k] + (k > 0 ? l.points[k] - l.points[k - 1] : Vector3.forward * 50f);
                        l.points.Insert(k + 1, (l.points[k] + next) * 0.5f);
                        if (l.radii.Count > k + 1) l.radii.Insert(k + 1, 0f);
                        Changed();
                        break;
                    }
                    if (GUILayout.Button(new GUIContent("x", "Remove this point (a track keeps at least two)."), EditorStyles.miniButton, GUILayout.Width(20f)) && l.points.Count > 2)
                    {
                        Record("Remove rail point");
                        l.points.RemoveAt(k);
                        if (l.radii.Count > k) l.radii.RemoveAt(k);
                        Changed();
                        break;
                    }
                }
            }

            VDGui.Sub("How the trains ride");
            SpeedField(l);
            F("Wheelbase (m)", l.wheelbase, v => l.wheelbase = Mathf.Max(0.2f, v), "Distance between the two points a carriage keeps on the track: its bogies.");
            F("Stop ramp (s)", l.RailStopRamp, v => l.RailStopRamp = v, "Braking into a stop and pulling away from it each take this long.");
            S("Swing", l.RailSwing, 0f, 1f, v => l.RailSwing = Mathf.Clamp01(v),
                "How far a carriage swings out in a curve, as a share of what a free pendulum would do at the train's speed (and at most 15 degrees). It swings out gradually after the curve begins and back after it ends. 0 = never; 0.3 to 0.5 looks calm.");
            var (deg, at) = MaxSwing(l, rp);
            var tight = rp.Point(at);
            string verdict = deg < 0.5f ? "they hang straight" : deg <= 6f ? "a calm sway" : deg <= 10f ? "a clear sway" : "a strong swing";
            VDGui.Info("Swings up to", string.Format(CI, "{0:F1} deg ({1}), in the curve near ({2:F0}, {3:F0}, {4:F0})", deg, verdict, tight.x, tight.y, tight.z),
                "The largest swing anywhere on the track at the lane's speed (the trains slow down at stops and swing less there).");

            VDGui.Sub("Stops", "The train's front stands where the track comes closest to the stop. Drag a stop along the rail in the Scene view.");
            if (l.stops.Count > 0)
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("Name", VDGui.MutedLabel, GUILayout.Width(90f));
                    GUILayout.Label(new GUIContent("At (m)", "Metres along the track where the train's front stands."), VDGui.MutedLabel, GUILayout.Width(60f));
                    GUILayout.Label(new GUIContent("Wait (s)", "Seconds the train stands (braking and pulling away come on top)."), VDGui.MutedLabel, GUILayout.Width(48f));
                }
            for (int i = 0; i < l.stops.Count; i++)
            {
                var st = l.stops[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    string nm = EditorGUILayout.DelayedTextField(st.name, GUILayout.Width(90f));
                    float shown = Mathf.Round(rp.Project(st.at) * 10f) / 10f;
                    float atS = EditorGUILayout.FloatField(new GUIContent("", "Where the train's front stands (metres along the track)."), shown, GUILayout.Width(60f));
                    float dw = EditorGUILayout.FloatField(new GUIContent("", "Seconds the train stands."), st.dwell, GUILayout.Width(48f));
                    if (EditorGUI.EndChangeCheck())
                    {
                        Record("Stop"); st.name = nm; st.dwell = Mathf.Max(0f, dw);
                        if (atS != shown) st.at = rp.Point(atS);
                        Changed();
                    }
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(new GUIContent("x", "Remove this stop."), EditorStyles.miniButton, GUILayout.Width(20f))) { Record("Remove stop"); l.stops.RemoveAt(i); Changed(); break; }
                }
            }
            if (GUILayout.Button(new GUIContent("+ stop", "A stop in the middle of the track: drag it along the rail in the Scene view."), EditorStyles.miniButton, GUILayout.Width(60f)))
            {
                Record("Add stop");
                l.stops.Add(new VDRailStop { name = "stop " + (l.stops.Count + 1), at = rp.Point(rp.length * 0.5f), dwell = 12f });
                Changed();
            }

            VDGui.Sub("Timetable");
            using (new EditorGUILayout.HorizontalScope())
            {
                F("Lap period (s)", l.lapPeriod, v => l.lapPeriod = Mathf.Max(0f, Mathf.Round(v)), "Seconds until a train starts its next run. Open tracks: for the rest of it the train waits hidden at the end. 0 = free running (no stops).");
                if (GUILayout.Button(new GUIContent("Fit lap", "Open tracks: the shortest lap that holds the run, the stops and a few hidden seconds. Circuits: the lap, and the speed that makes run plus stops exactly one lap."), EditorStyles.miniButton, GUILayout.Width(56f)))
                {
                    Record("Fit lap");
                    report = VDRail.FitLap(l);
                    Changed();
                }
            }
            float run = rp.length / Mathf.Max(Mathf.Abs(l.speed), 0.01f) + rp.TotalDelay;
            VDGui.Info("One run", string.Format(CI, "{0:F0} s with {1} stop(s)", run, rp.stopS.Length));
        }

        static void SetAltitude(VDLane l, float y)
        {
            switch (l.type)
            {
                case VDLaneType.Rail:
                {
                    if (l.points.Count == 0) break;
                    float dy = y - l.points[0].y;
                    for (int i = 0; i < l.points.Count; i++) l.points[i] += Vector3.up * dy;
                    foreach (var st in l.stops) st.at += Vector3.up * dy;
                    break;
                }
                case VDLaneType.Loop: l.b.z = y; break;
                case VDLaneType.Dock: { float dy = y - l.a.y; l.a.y = y; l.b.y += dy; break; }
                default: l.a.y = y; break;
            }
        }

        // ------------------------------------------------------------------ several lanes

        void BatchDetails(List<VDLane> lanes)
        {
            using (new VDGui.Card(lanes.Count + " lanes selected", "Changes here apply to every selected lane that they fit (signalled lanes keep their speed; docks and hovers have none).", null,
                () => { foreach (var g in lanes.GroupBy(x => x.type)) VDGui.Pill(g.Count() + " " + TypeNames[(int)g.Key].ToLowerInvariant(), VDSceneTool.TypeColour(g.Key), 62f); }))
            {
                VDGui.Sub("Speed");
                using (new EditorGUILayout.HorizontalScope())
                {
                    batchSpeed = EditorGUILayout.FloatField("Set to (m/s)", batchSpeed);
                    if (GUILayout.Button("Set", EditorStyles.miniButton, GUILayout.Width(56f)))
                    {
                        Record("Batch speed");
                        foreach (var l in lanes) if (!l.Signalled && l.type != VDLaneType.Dock && l.type != VDLaneType.Hover) { l.speed = Mathf.Sign(l.speed == 0f ? 1f : l.speed) * batchSpeed; l.baseSpeed = batchSpeed; }
                        Changed();
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    batchFactor = EditorGUILayout.FloatField("Multiply by", batchFactor);
                    if (GUILayout.Button("Apply", EditorStyles.miniButton, GUILayout.Width(56f)))
                    {
                        Record("Batch speed factor");
                        foreach (var l in lanes) if (!l.Signalled && l.type != VDLaneType.Dock && l.type != VDLaneType.Hover) l.speed *= batchFactor;
                        Changed();
                    }
                }
                VDGui.Sub("Height and drift");
                using (new EditorGUILayout.HorizontalScope())
                {
                    batchLift = EditorGUILayout.FloatField("Move up (m)", batchLift);
                    if (GUILayout.Button("Move", EditorStyles.miniButton, GUILayout.Width(56f)))
                    {
                        Record("Batch altitude");
                        foreach (var l in lanes) SetAltitude(l, l.Altitude + batchLift);
                        Changed();
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    batchWeave = EditorGUILayout.FloatField(new GUIContent("Side drift (m)", "Lines only."), batchWeave);
                    if (GUILayout.Button("Set", EditorStyles.miniButton, GUILayout.Width(56f)))
                    {
                        Record("Batch weave");
                        foreach (var l in lanes) if (l.type == VDLaneType.Line) l.Weave = batchWeave;
                        Changed();
                    }
                }
                VDGui.Sub("State");
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Enable", EditorStyles.miniButton)) { Record("Enable"); foreach (var l in lanes) l.enabled = true; Changed(); }
                    if (GUILayout.Button("Disable", EditorStyles.miniButton)) { Record("Disable"); foreach (var l in lanes) l.enabled = false; Changed(); }
                    if (GUILayout.Button(VDGui.Icon("LockIcon-On", "Lock", "Keep them when the network is imported again."), EditorStyles.miniButton)) { Record("Lock"); foreach (var l in lanes) l.locked = true; Changed(); }
                    if (GUILayout.Button("Unlock", EditorStyles.miniButton)) { Record("Unlock"); foreach (var l in lanes) l.locked = false; Changed(); }
                }
                if (GUILayout.Button(new GUIContent("One corridor (the first lane's name)", "Both directions of a road share a signal phase."), EditorStyles.miniButton)) { Record("Corridor"); foreach (var l in lanes) l.corridor = lanes[0].name; Changed(); }
                int docks = lanes.FindAll(x => x.type == VDLaneType.Dock).Count;
                int bays = lanes.FindAll(x => x.type == VDLaneType.Dock || (x.type == VDLaneType.Hover && x.Amplitude.sqrMagnitude < 1e-6f)).Count;
                if (docks > 0 || bays > 0)
                {
                    VDGui.Sub("Docks and parked cars");
                    GUI.enabled = docks > 0;
                    if (GUILayout.Button(new GUIContent("Plan approaches (" + docks + " docks)", "Find a clear straight path from above each bay to a far end."), EditorStyles.miniButton)) PlanDocks(lanes);
                    GUI.enabled = bays > 0;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        backOffMax = EditorGUILayout.FloatField(new GUIContent("Back off up to (m)", "Largest shift along the parked heading."), backOffMax);
                        if (GUILayout.Button(new GUIContent("Back off bays (" + bays + ")", "Move docks and parked cars along their heading until the car's body clears the pad's fixtures (Build tab: clearance obstacles); moved lanes are locked."), EditorStyles.miniButton))
                        {
                            Record("Back off bays");
                            try { report = VDDocks.BackOffBays(network, lanes, backOffMax, p => EditorUtility.DisplayProgressBar("Vertex Drive", "Backing off bays", p)); }
                            finally { EditorUtility.ClearProgressBar(); }
                            Changed();
                        }
                    }
                    GUI.enabled = true;
                }
            }
        }
        float batchSpeed = 15f, batchFactor = 1.2f, batchLift = 10f, batchWeave = 0.4f, backOffMax = 1.5f;
    }
}
