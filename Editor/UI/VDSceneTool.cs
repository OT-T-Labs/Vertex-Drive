// MIT License - Copyright (c) 2026 OT&T Labs - see LICENSE.md
//
// The planner's Scene view (hidden with the Scene view's Gizmos button): lanes drawn in their colours (by type, speed or
// altitude), picked by clicking, the selected
// lane's handles (line ends, loop centre / sides / corner / rotation, hover drift box, dock bay / far end / yaw / hover
// height), the add-lane tool (click points on the working altitude), and the car preview: every car's box where the
// vertex shader will put it at the preview time (VDMotion), thinned by the preview density.

using System.Collections.Generic;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public static class VDSceneTool
    {
        static readonly Color[] TypeColours =
        {
            new Color(0.25f, 0.85f, 1f), new Color(1f, 0.35f, 0.9f), new Color(1f, 0.6f, 0.2f), new Color(0.4f, 1f, 0.45f), new Color(1f, 0.9f, 0.25f),
            new Color(1f, 0.45f, 0.35f),
        };
        static readonly BoxBoundsHandle BoxHandle = new BoxBoundsHandle();
        static readonly List<Vector3> Segs = new List<Vector3>(40000);

        /// <summary>The colour of a lane type (the planner's pills and the Scene view in colour mode Type).</summary>
        public static Color TypeColour(VDLaneType t) => TypeColours[Mathf.Clamp((int)t, 0, TypeColours.Length - 1)];

        public static Color LaneColour(VertexDrivePlanner w, VDLane l)
        {
            switch (w.colourMode)
            {
                case VertexDrivePlanner.ColourMode.Speed:
                    return Color.HSVToRGB(Mathf.Lerp(0.62f, 0f, Mathf.Clamp01(Mathf.Abs(l.speed) / 55f)), 0.85f, 1f);
                case VertexDrivePlanner.ColourMode.Altitude:
                    return Color.HSVToRGB(Mathf.Lerp(0.75f, 0.05f, Mathf.InverseLerp(w.altitudeRange.x, w.altitudeRange.y, l.Altitude)), 0.8f, 1f);
                case VertexDrivePlanner.ColourMode.Signals:
                    return l.Signalled ? new Color(1f, 0.25f, 0.2f) : (l.Straight ? new Color(0.5f, 0.55f, 0.6f) : new Color(0.3f, 0.32f, 0.35f));
                default:
                    return TypeColours[Mathf.Clamp((int)l.type, 0, TypeColours.Length - 1)];
            }
        }

        /// <summary>The renderer's object-to-world matrix (lanes live in its space), identity without one.</summary>
        public static Matrix4x4 LaneMatrix(VertexDriveNetwork net)
        {
            if (net == null || string.IsNullOrEmpty(net.build.rendererPath)) return Matrix4x4.identity;
            var go = VDBuild.FindScenePath(net.build.rendererPath);
            return go != null ? go.transform.localToWorldMatrix : Matrix4x4.identity;
        }

        static Vector4 SizeOf(VertexDriveVehicleSet set, int kind) => VDBuild.KindSize(set, kind);

        public static void ClearSizeCache() => VDBuild.ClearSizeCache();

        public static void OnSceneGUI(VertexDrivePlanner w, SceneView sv)
        {
            var net = w.network;
            if (net == null) return;
            var e = Event.current;
            var M = LaneMatrix(net);
            // The Scene view's Gizmos button hides the planner's drawing like any gizmo: lanes, intersections, the car
            // preview, the selected lane's handles and the status box; hidden lanes cannot be picked, so clicks select
            // scene objects as usual. An add tool the user started stays visible, so its clicks are never blind.
            if (!sv.drawGizmos)
            {
                if (w.addType < 0) return;
                using (new Handles.DrawingScope(M)) AddTool(w, net, sv, M);
                Hud(w, net, sv);
                return;
            }
            using (new Handles.DrawingScope(M))
            {
                var visible = new List<VDLane>();
                foreach (var l in net.lanes) if (w.Visible(l)) visible.Add(l);
                var ids = new int[visible.Count];
                var paths = new List<Vector3>[visible.Count];
                for (int i = 0; i < visible.Count; i++)
                {
                    ids[i] = GUIUtility.GetControlID(FocusType.Passive);
                    paths[i] = VDMotion.Path(visible[i], 6f);
                }
                bool adding = w.addType >= 0;

                // ---- pick lanes
                if (e.type == EventType.Layout && !adding)
                    for (int i = 0; i < visible.Count; i++)
                        if (paths[i].Count >= 2) HandleUtility.AddControl(ids[i], HandleUtility.DistanceToPolyLine(paths[i].ToArray()) - 2f);
                if (!adding)
                    for (int i = 0; i < visible.Count; i++)
                    {
                        if (HandleUtility.nearestControl != ids[i]) continue;
                        if (e.type == EventType.MouseDown && e.button == 0 && !e.alt)
                        {
                            GUIUtility.hotControl = ids[i];
                            w.SelectLane(visible[i].id, e.shift || e.control || e.command);
                            e.Use();
                        }
                    }
                if (e.type == EventType.MouseUp && e.button == 0 && System.Array.IndexOf(ids, GUIUtility.hotControl) >= 0)
                {
                    GUIUtility.hotControl = 0;
                    e.Use();
                }

                // ---- draw lanes
                if (e.type == EventType.Repaint)
                {
                    for (int i = 0; i < visible.Count; i++)
                    {
                        var l = visible[i];
                        bool sel = w.IsSelected(l.id);
                        bool hot = HandleUtility.nearestControl == ids[i] && !adding;
                        var c = LaneColour(w, l);
                        if (!l.enabled) c.a = 0.35f;
                        Handles.color = sel ? Color.white : (hot ? Color.Lerp(c, Color.white, 0.5f) : c);
                        float width = sel ? 5f : (hot ? 4f : 2f);
                        if (paths[i].Count >= 2) Handles.DrawAAPolyLine(width, paths[i].ToArray());
                        DrawDecorations(w, l, paths[i], Handles.color, sel);
                    }
                    DrawIntersections(w, net);
                }

                // ---- handles of the primary selection
                var primary = net.LaneById(w.primaryLane);
                if (primary != null && w.Visible(primary) && !adding) LaneHandles(w, net, primary);

                // ---- car preview
                if (e.type == EventType.Repaint && w.showCars != VertexDrivePlanner.CarPreview.None) DrawCars(w, net, visible);

                // ---- add tool
                if (adding) AddTool(w, net, sv, M);
            }
            if (e.type == EventType.Repaint) DrawCompanions(w, net);
            Hud(w, net, sv);
        }

        // the companion networks (net.companions): their lanes faint, their cars as faint boxes, nothing pickable
        static void DrawCompanions(VertexDrivePlanner w, VertexDriveNetwork net)
        {
            foreach (var comp in net.companions)
            {
                if (comp == null || comp == net) continue;
                using (new Handles.DrawingScope(LaneMatrix(comp)))
                {
                    var built = VDBuild.BuiltLanes(comp);
                    var ranks = VDBuild.Ranks(comp, built);
                    var segs = new List<Vector3>();
                    for (int li = 0; li < built.Count; li++)
                    {
                        var l = built[li];
                        if (!w.Visible(l)) continue;
                        var path = VDMotion.Path(l, 8f);
                        var c = LaneColour(w, l);
                        Handles.color = new Color(c.r, c.g, c.b, 0.28f);
                        if (path.Count >= 2) Handles.DrawAAPolyLine(1.5f, path.ToArray());
                        if (l.type == VDLaneType.Dock) Handles.DrawWireDisc(l.Bay, Vector3.up, 2.5f);
                        if (w.showCars != VertexDrivePlanner.CarPreview.All) continue;
                        for (int ci = 0; ci < l.cars.Count; ci++)
                        {
                            if (ranks[li][ci] >= w.previewDensity) continue;
                            var fr = VDMotion.CarFrame(l, l.cars[ci], comp.vehicles, w.previewTime);
                            if (fr.fade < 0.05f) continue;
                            Segs.Clear();
                            Box(fr.p, fr.f, fr.u, fr.r, SizeOf(comp.vehicles, l.cars[ci].kind), fr.fade);
                            segs.AddRange(Segs);
                        }
                    }
                    if (segs.Count > 0) { Handles.color = new Color(0.85f, 0.85f, 0.9f, 0.45f); Handles.DrawLines(segs.ToArray()); }
                }
            }
        }

        static void DrawDecorations(VertexDrivePlanner w, VDLane l, List<Vector3> path, Color c, bool sel)
        {
            switch (l.type)
            {
                case VDLaneType.Line:
                case VDLaneType.Street:
                {
                    // chevrons along the direction of travel
                    var d = l.Direction; var side = Vector3.Cross(Vector3.up, d).normalized;
                    float step = Mathf.Max(l.Length / 12f, 40f);
                    float size = Mathf.Clamp(l.Length / 120f, 3f, 14f);
                    for (float s = step * 0.5f; s < l.Length; s += step)
                    {
                        var p = l.Start + d * s;
                        Handles.DrawLine(p, p - d * size + side * size * 0.6f);
                        Handles.DrawLine(p, p - d * size - side * size * 0.6f);
                    }
                    if (l.type == VDLaneType.Line && sel && Mathf.Abs(l.Weave) > 0.01f)
                    {
                        Handles.color = new Color(c.r, c.g, c.b, 0.35f);
                        Handles.DrawLine(l.Start + side * l.Weave, l.End + side * l.Weave);
                        Handles.DrawLine(l.Start - side * l.Weave, l.End - side * l.Weave);
                    }
                    if (l.type == VDLaneType.Street && l.Weave > 0f)
                    {
                        Handles.color = new Color(1f, 0.4f, 0.1f, 0.8f);
                        var h = l.Start + d * l.Weave;
                        Handles.DrawLine(h - side * 3f, h + side * 3f);
                    }
                    break;
                }
                case VDLaneType.Loop:
                {
                    int n = path.Count;
                    if (n < 8) break;
                    int k = n / 8;
                    for (int i = k / 2; i + 1 < n; i += k)
                    {
                        var p = path[i]; var d = (path[i + 1] - p).normalized;
                        if (l.speed < 0f) d = -d;
                        var side = Vector3.Cross(Vector3.up, d).normalized;
                        float size = Mathf.Clamp(l.LapLength / 100f, 3f, 10f);
                        Handles.DrawLine(p, p - d * size + side * size * 0.6f);
                        Handles.DrawLine(p, p - d * size - side * size * 0.6f);
                    }
                    break;
                }
                case VDLaneType.Hover:
                {
                    var a = l.Amplitude;
                    if (a.sqrMagnitude > 1e-6f) Handles.DrawWireCube(l.HoverCentre, a * 2f);
                    break;
                }
                case VDLaneType.Dock:
                {
                    Handles.DrawWireDisc(l.Bay, Vector3.up, 2.5f);
                    var f = new Vector3(Mathf.Sin(l.BayYaw), 0f, Mathf.Cos(l.BayYaw));
                    Handles.DrawLine(l.Bay, l.Bay + f * 4f);
                    break;
                }
                case VDLaneType.Rail:
                {
                    // chevrons along the way the trains run, a tick and the name at every stop, the control polygon when selected
                    var rp = VDRail.Path(l);
                    float step = Mathf.Max(rp.length / 14f, 30f);
                    for (float s = step * 0.5f; s < rp.length; s += step)
                    {
                        var p = rp.Point(s); var d = (rp.Point(s + 1f) - p).normalized;
                        if (d.sqrMagnitude < 0.5f) continue;
                        var side = Vector3.Cross(Vector3.up, d).normalized;
                        Handles.DrawLine(p, p - d * 5f + side * 3f);
                        Handles.DrawLine(p, p - d * 5f - side * 3f);
                    }
                    for (int k = 0; k < rp.stopS.Length; k++)
                    {
                        var p = rp.Point(rp.stopS[k]); var d = (rp.Point(rp.stopS[k] + 1f) - rp.Point(rp.stopS[k] - 1f)).normalized;
                        var side = Vector3.Cross(Vector3.up, d).normalized;
                        Handles.color = new Color(1f, 1f, 1f, 0.9f);
                        Handles.DrawLine(p - side * 4f, p + side * 4f);
                        Handles.DrawWireDisc(p, Vector3.up, 2f);
                        string nm = l.stops[rp.stopIndex[k]].name;
                        Handles.Label(p + side * 4f, "  " + (string.IsNullOrEmpty(nm) ? "stop " + (k + 1) : nm));
                    }
                    if (sel && l.points.Count >= 2)
                    {
                        Handles.color = new Color(c.r, c.g, c.b, 0.35f);
                        var poly = new List<Vector3>(l.points);
                        if (rp.closed) poly.Add(l.points[0]);
                        Handles.DrawPolyLine(poly.ToArray());
                    }
                    break;
                }
            }
        }

        static void DrawIntersections(VertexDrivePlanner w, VertexDriveNetwork net)
        {
            Handles.color = new Color(1f, 0.25f, 0.2f, 0.9f);
            foreach (var it in net.intersections)
            {
                if (it.centre.y < w.altitudeRange.x - 1f || it.centre.y > w.altitudeRange.y + 1f) continue;
                Handles.DrawWireDisc(it.centre, Vector3.up, 9f);
                Handles.DrawWireDisc(it.centre, Vector3.up, 9.6f);
                foreach (var ap in it.approaches)
                {
                    var dir = new Vector3(ap.d.x, 0f, ap.d.y);
                    var side = Vector3.Cross(Vector3.up, dir).normalized;
                    Handles.DrawLine(ap.p - side * 3f, ap.p + side * 3f);
                }
            }
        }

        static void Box(Vector3 c, Vector3 f, Vector3 u, Vector3 r, Vector4 size, float fade, float bottom = 0f)
        {
            float zf = size.x * fade, zr = size.y * fade, hx = size.z * fade, y0 = Mathf.Min(bottom, 0f) * fade, y1 = size.w * fade;
            if (bottom < 0f && size.w < 0f) y0 = bottom * fade;                 // a body that hangs under its lane (a suspended carriage)
            var p = new Vector3[8];
            int k = 0;
            for (int yy = 0; yy < 2; yy++)
                for (int zz = 0; zz < 2; zz++)
                    for (int xx = 0; xx < 2; xx++)
                        p[k++] = c + r * (xx == 0 ? -hx : hx) + u * (yy == 0 ? y0 : y1) + f * (zz == 0 ? zr : zf);
            int[] e = { 0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7, 0, 4, 1, 5, 2, 6, 3, 7 };
            foreach (int i in e) Segs.Add(p[i]);
            // nose marker
            Segs.Add(c + f * zf + u * y1 * 0.5f); Segs.Add(c + f * (zf + Mathf.Max(1f, hx)) + u * y1 * 0.5f);
        }

        static void DrawCars(VertexDrivePlanner w, VertexDriveNetwork net, List<VDLane> visible)
        {
            var set = net.vehicles;
            var built = VDBuild.BuiltLanes(net);
            var ranks = VDBuild.Ranks(net, built);
            var index = new Dictionary<VDLane, int>();
            for (int i = 0; i < built.Count; i++) index[built[i]] = i;
            float t = w.previewTime;
            var byKind = new Dictionary<int, List<Vector3>>();
            int shown = 0;
            foreach (var l in visible)
            {
                if (!l.enabled) continue;
                if (w.showCars == VertexDrivePlanner.CarPreview.Selected && !w.IsSelected(l.id)) continue;
                int li = index.TryGetValue(l, out int q) ? q : -1;
                for (int ci = 0; ci < l.cars.Count; ci++)
                {
                    if (li >= 0 && ranks[li][ci] >= w.previewDensity) continue;
                    var car = l.cars[ci];
                    var fr = VDMotion.CarFrame(l, car, set, t);
                    if (fr.fade < 0.05f) continue;
                    Segs.Clear();
                    if (l.type == VDLaneType.Rail) Box(fr.p, fr.f, fr.u, fr.r, VDBuild.CarSize(set, l, car), fr.fade, VDBuild.CarBottom(set, l, car));
                    else Box(fr.p, fr.f, fr.u, fr.r, SizeOf(set, car.kind), fr.fade);
                    if (!byKind.TryGetValue(car.kind, out var list)) byKind[car.kind] = list = new List<Vector3>();
                    list.AddRange(Segs);
                    shown++;
                }
            }
            foreach (var kv in byKind)
            {
                Handles.color = Color.HSVToRGB(Mathf.Repeat(kv.Key * 0.137f + 0.05f, 1f), 0.65f, 1f);
                Handles.DrawLines(kv.Value.ToArray());
            }
            w.previewShown = shown;
        }

        // ------------------------------------------------------------------ handles

        static Vector3 Snap(VertexDrivePlanner w, Vector3 p, float keepY)
        {
            if (w.snapXZ > 0f) { p.x = Mathf.Round(p.x / w.snapXZ) * w.snapXZ; p.z = Mathf.Round(p.z / w.snapXZ) * w.snapXZ; }
            if (!float.IsNaN(keepY)) p.y = keepY;
            else if (w.snapY > 0f) p.y = Mathf.Round(p.y / w.snapY) * w.snapY;
            return p;
        }

        static void LaneHandles(VertexDrivePlanner w, VertexDriveNetwork net, VDLane l)
        {
            switch (l.type)
            {
                case VDLaneType.Line:
                case VDLaneType.Street:
                {
                    EditorGUI.BeginChangeCheck();
                    var s = Handles.PositionHandle(l.Start, Quaternion.identity);
                    var en = Handles.PositionHandle(l.End, Quaternion.identity);
                    if (EditorGUI.EndChangeCheck())
                    {
                        w.Record("Move lane");
                        bool flat = w.keepFlat && Mathf.Abs(l.b.y) < 1e-3f;
                        bool movedStart = (s - l.Start).sqrMagnitude > 1e-8f;
                        if (movedStart)
                        {
                            var end = l.End;
                            s = Snap(w, s, float.NaN);
                            if (flat) end.y = s.y;
                            l.Start = s; l.End = end;
                        }
                        else
                        {
                            en = Snap(w, en, flat ? l.Start.y : float.NaN);
                            l.End = en;
                        }
                        w.Changed();
                    }
                    Handles.Label(l.Start, "  start");
                    Handles.Label(l.End, "  end");
                    break;
                }
                case VDLaneType.Loop:
                {
                    var c = l.LoopCentre;
                    float th = l.Angle;
                    var ax = new Vector3(Mathf.Cos(th), 0f, Mathf.Sin(th));
                    var az = new Vector3(-Mathf.Sin(th), 0f, Mathf.Cos(th));
                    EditorGUI.BeginChangeCheck();
                    var nc = Handles.PositionHandle(c, Quaternion.identity);
                    float hsz = HandleUtility.GetHandleSize(c) * 0.12f;
                    Handles.color = Color.white;
                    var pa = Handles.Slider(c + ax * l.HalfA, ax, hsz, Handles.DotHandleCap, 0f);
                    var pb = Handles.Slider(c + az * l.HalfB, az, hsz, Handles.DotHandleCap, 0f);
                    var corner = c + ax * (l.HalfA - l.Corner) + az * (l.HalfB - l.Corner) + (ax + az).normalized * l.Corner;
                    var diag = (ax + az).normalized;
                    var pc = Handles.Slider(corner, diag, hsz, Handles.DotHandleCap, 0f);
                    Handles.color = new Color(1f, 0.8f, 0.2f);
                    var rot = Handles.Disc(Quaternion.AngleAxis(-th * Mathf.Rad2Deg, Vector3.up), c, Vector3.up, Mathf.Min(l.HalfA, l.HalfB) * 0.35f, false, 0f);
                    if (EditorGUI.EndChangeCheck())
                    {
                        w.Record("Edit loop");
                        if ((nc - c).sqrMagnitude > 1e-8f) l.LoopCentre = Snap(w, nc, float.NaN);
                        l.HalfA = Vector3.Dot(pa - c, ax);
                        l.HalfB = Vector3.Dot(pb - c, az);
                        float cornerMove = Vector3.Dot(pc - corner, diag);
                        if (Mathf.Abs(cornerMove) > 1e-4f) l.Corner = l.Corner - cornerMove / (1.41421356f - 1f);
                        float newTh = -rot.eulerAngles.y * Mathf.Deg2Rad;
                        if (Mathf.Abs(Mathf.DeltaAngle(newTh * Mathf.Rad2Deg, th * Mathf.Rad2Deg)) > 0.01f) l.Angle = Mathf.Repeat(newTh + Mathf.PI, 2f * Mathf.PI) - Mathf.PI;
                        l.Corner = l.Corner;    // clamps to the sides
                        w.Changed();
                    }
                    break;
                }
                case VDLaneType.Hover:
                {
                    EditorGUI.BeginChangeCheck();
                    var nc = Handles.PositionHandle(l.HoverCentre, Quaternion.identity);
                    BoxHandle.center = l.HoverCentre;
                    BoxHandle.size = l.Amplitude * 2f;
                    BoxHandle.SetColor(new Color(0.4f, 1f, 0.45f));
                    BoxHandle.DrawHandle();
                    if (EditorGUI.EndChangeCheck())
                    {
                        w.Record("Edit hover");
                        if ((nc - l.HoverCentre).sqrMagnitude > 1e-8f) l.HoverCentre = Snap(w, nc, float.NaN);
                        else { l.HoverCentre = BoxHandle.center; l.Amplitude = BoxHandle.size * 0.5f; }
                        w.Changed();
                    }
                    break;
                }
                case VDLaneType.Dock:
                {
                    EditorGUI.BeginChangeCheck();
                    var bay = Handles.PositionHandle(l.Bay, Quaternion.identity);
                    var far = Handles.PositionHandle(l.Far, Quaternion.identity);
                    Handles.color = new Color(1f, 0.9f, 0.25f);
                    var up = Handles.Slider(l.Bay + Vector3.up * l.HoverHeight, Vector3.up, HandleUtility.GetHandleSize(l.Bay) * 0.1f, Handles.DotHandleCap, 0f);
                    var rot = Handles.Disc(Quaternion.Euler(0f, l.BayYaw * Mathf.Rad2Deg, 0f), l.Bay, Vector3.up, 3.5f, false, 0f);
                    if (EditorGUI.EndChangeCheck())
                    {
                        w.Record("Edit dock");
                        if ((bay - l.Bay).sqrMagnitude > 1e-8f) l.Bay = Snap(w, bay, float.NaN);
                        if ((far - l.Far).sqrMagnitude > 1e-8f) l.Far = Snap(w, far, float.NaN);
                        l.HoverHeight = Mathf.Max(0.5f, up.y - l.Bay.y);
                        l.BayYaw = Mathf.Repeat(rot.eulerAngles.y * Mathf.Deg2Rad + Mathf.PI, 2f * Mathf.PI) - Mathf.PI;
                        w.Changed();
                    }
                    Handles.Label(l.Bay, "  bay");
                    Handles.Label(l.Far, "  far end");
                    break;
                }
                case VDLaneType.Rail:
                {
                    // a position handle on every control point, a slider on every stop (along the path)
                    for (int i = 0; i < l.points.Count; i++)
                    {
                        EditorGUI.BeginChangeCheck();
                        var p = Handles.PositionHandle(l.points[i], Quaternion.identity);
                        if (EditorGUI.EndChangeCheck())
                        {
                            w.Record("Move rail point");
                            l.points[i] = Snap(w, p, float.NaN);
                            w.Changed();
                        }
                        Handles.Label(l.points[i], "  " + i);
                    }
                    var rp = VDRail.Path(l);
                    for (int k = 0; k < l.stops.Count; k++)
                    {
                        float s = rp.Project(l.stops[k].at);
                        var at = rp.Point(s); var d = (rp.Point(s + 1f) - rp.Point(s - 1f)).normalized;
                        if (d.sqrMagnitude < 0.5f) continue;
                        Handles.color = Color.white;
                        EditorGUI.BeginChangeCheck();
                        var moved = Handles.Slider(at, d, HandleUtility.GetHandleSize(at) * 0.12f, Handles.CubeHandleCap, 0f);
                        if (EditorGUI.EndChangeCheck())
                        {
                            w.Record("Move stop");
                            l.stops[k].at = rp.Point(rp.Project(moved));
                            w.Changed();
                        }
                    }
                    break;
                }
            }
        }

        // ------------------------------------------------------------------ add tool

        static bool PlanePoint(VertexDrivePlanner w, Matrix4x4 M, Vector2 mouse, out Vector3 local)
        {
            var ray = HandleUtility.GUIPointToWorldRay(mouse);
            var inv = M.inverse;
            var o = inv.MultiplyPoint3x4(ray.origin);
            var d = inv.MultiplyVector(ray.direction);
            local = Vector3.zero;
            if (Mathf.Abs(d.y) < 1e-6f) return false;
            float t = (w.workingAltitude - o.y) / d.y;
            if (t <= 0f) return false;
            local = Snap(w, o + d * t, w.workingAltitude);
            return true;
        }

        static void AddTool(VertexDrivePlanner w, VertexDriveNetwork net, SceneView sv, Matrix4x4 M)
        {
            var e = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(id);
            bool ok = PlanePoint(w, M, e.mousePosition, out var p);
            // a dock's bay sits on whatever is under the cursor (a pad's collider); without a hit, the working altitude
            if (w.addType == (int)VDLaneType.Dock && !w.addFirst.HasValue)
            {
                var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
                if (Physics.Raycast(ray, out RaycastHit hit, 5000f, ~0, QueryTriggerInteraction.Ignore))
                {
                    p = M.inverse.MultiplyPoint3x4(hit.point) + Vector3.up * 0.02f;
                    ok = true;
                }
            }
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { w.CancelAdd(); e.Use(); return; }
            if (e.type == EventType.MouseDown && e.button == 1) { w.CancelAdd(); e.Use(); return; }
            if (ok && e.type == EventType.Repaint)
            {
                Handles.color = TypeColours[Mathf.Clamp(w.addType, 0, TypeColours.Length - 1)];
                float s = HandleUtility.GetHandleSize(p) * 0.25f;
                Handles.DrawLine(p - Vector3.right * s, p + Vector3.right * s);
                Handles.DrawLine(p - Vector3.forward * s, p + Vector3.forward * s);
                Handles.DrawWireDisc(p, Vector3.up, s * 0.6f);
                if (w.addFirst.HasValue) Handles.DrawAAPolyLine(4f, w.addFirst.Value, p);
                if (w.addType == (int)VDLaneType.Loop) DrawLoopPreview(p);
            }
            if (ok && e.type == EventType.MouseDown && e.button == 0 && !e.alt)
            {
                var type = (VDLaneType)w.addType;
                bool twoPoints = type == VDLaneType.Line || type == VDLaneType.Street || type == VDLaneType.Dock || type == VDLaneType.Rail;
                if (twoPoints && !w.addFirst.HasValue) w.addFirst = p;
                else
                {
                    w.CreateLane(type, w.addFirst ?? p, p);
                    if (!e.shift) w.CancelAdd();
                    else w.addFirst = null;
                }
                e.Use();
            }
            if (e.type == EventType.MouseMove) sv.Repaint();
        }

        static void DrawLoopPreview(Vector3 c)
        {
            var pts = new List<Vector3>();
            for (int i = 0; i <= 64; i++)
            {
                VDMotion.LoopPoint(80f, 50f, 20f, (4f * 60f + 4f * 30f + 2f * Mathf.PI * 20f) * i / 64f * 0.9999f, out var q, out _, out _, out _);
                pts.Add(new Vector3(c.x + q.x, c.y, c.z + q.y));
            }
            Handles.DrawAAPolyLine(2f, pts.ToArray());
        }

        // ------------------------------------------------------------------ status

        static GUIStyle hudStyle;

        static void Hud(VertexDrivePlanner w, VertexDriveNetwork net, SceneView sv)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (hudStyle == null)
                hudStyle = new GUIStyle(EditorStyles.helpBox) { fontSize = 11, richText = true, alignment = TextAnchor.UpperLeft, padding = new RectOffset(8, 8, 6, 6) };
            string text = "<b>Vertex Drive</b>  " + net.name + "   t " + w.previewTime.ToString("F1") + " s";
            if (w.showCars != VertexDrivePlanner.CarPreview.None) text += "   cars shown " + w.previewShown;
            var lane = net.LaneById(w.primaryLane);
            if (lane != null)
            {
                // a dock's speed field is its parked time; a motionless hover has no speed
                string motion = lane.type == VDLaneType.Dock ? "parked " + lane.speed.ToString("F1") + " s of " + lane.lapPeriod.ToString("F0") + " s"
                              : lane.type == VDLaneType.Hover && lane.Amplitude.sqrMagnitude < 1e-6f ? "parked"
                              : lane.speed.ToString("F1") + " m/s";
                text += "\n" + lane.name + (lane.locked ? " [locked]" : "") + "  (" + lane.type + ", y " + lane.Altitude.ToString("F0") + ", " + motion + ", " + lane.cars.Count + (lane.cars.Count == 1 ? " car)" : " cars)");
            }
            if (w.addType >= 0)
            {
                var t = (VDLaneType)w.addType;
                bool two = t == VDLaneType.Line || t == VDLaneType.Street || t == VDLaneType.Dock || t == VDLaneType.Rail;
                string where = t == VDLaneType.Dock && !w.addFirst.HasValue ? "on the surface under the cursor" : "on y " + w.workingAltitude.ToString("F0");
                text += "\n<color=#ffd24a>Add " + t + ": click " + (two ? (w.addFirst.HasValue ? (t == VDLaneType.Dock ? "the far end (or Plan approach later)" : "the end") : (t == VDLaneType.Dock ? "the bay" : "the start")) : "the centre")
                      + " " + where + "   (shift: keep adding, Esc / right click: stop)</color>";
            }
            Handles.BeginGUI();
            var size = hudStyle.CalcSize(new GUIContent(text));
            float hh = size.y + 4f;
            // bottom left, clear of the tool palette and the orientation gizmo
            GUI.Label(new Rect(10f, sv.position.height - hh - 32f, Mathf.Max(size.x, 260f) + 10f, hh), text, hudStyle);
            Handles.EndGUI();
        }
    }
}
