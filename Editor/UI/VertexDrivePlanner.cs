// MIT License - Copyright (c) 2026 OT&T Labs - see LICENSE.md
//
// The Vertex Drive planner (menu OTT Labs > Vertex Drive > Planner, or double-click a network asset). Tabs:
//   Lanes    add lanes in the Scene view (line, loop, street, hover, dock) on a working altitude, select them in the list
//            or by clicking them, edit shape, speed and corridor; batch edits for multiple lanes
//   Cars     fleet settings per lane (platoons / evenly, spacing, kind mix), populate, edit every car (kind, variant,
//            phase, paint, glow, lights, lock), census and the density preview
//   Signals  the crossing rule, intersections, the queue simulation (lap periods, stop lines, stops) and the gap check
//   Vehicles the vehicle set: kinds, body variants (procedural or model) and their shares, palettes, paint variety,
//            showroom, Blender export / import
//   Build    output (mesh, renderer, bounds, density ranks, JSON export), speed rules, validation and clearance, build
// The preview bar scrubs the traffic time: the Scene view shows every car where the shader puts it, and "Drive renderer"
// freezes the rendered traffic at that time (a MaterialPropertyBlock, never saved).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public class VertexDrivePlanner : EditorWindow
    {
        public enum ColourMode { Type, Speed, Altitude, Signals }
        public enum CarPreview { None, Selected, All }
        static readonly string[] Tabs = { "Lanes", "Cars", "Signals", "Vehicles", "Build" };
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        public VertexDriveNetwork network;
        [SerializeField] int tab;
        [SerializeField] List<int> selected = new List<int>();
        public int primaryLane = -1;
        public float previewTime = 60f;
        [SerializeField] bool playing;
        [SerializeField] float playSpeed = 1f;
        public CarPreview showCars = CarPreview.All;
        public ColourMode colourMode = ColourMode.Type;
        public float previewDensity = 1f;
        [SerializeField] bool driveRenderer;
        public int previewShown;
        // filters
        [SerializeField] string search = "";
        [SerializeField] int typeMask = 63;
        [SerializeField] int typeMaskVersion;          // 1: the rail type's bit was added to masks saved before it existed
        public Vector2 altitudeRange = new Vector2(-1000f, 1000f);
        [SerializeField] bool showDisabled = true;
        // tools
        public int addType = -1;
        public Vector3? addFirst;
        public float workingAltitude = 50f;
        public float snapXZ = 1f;
        public float snapY;
        public bool keepFlat = true;
        // ui state
        Vector2 scroll, listScroll, carScroll;
        int selectedCar = -1;
        string report = "";
        List<VDIssue> issues = new List<VDIssue>();
        VDDetection detection;
        double lastTick;
        bool lastGizmos = true;
        readonly HashSet<int> kindFold = new HashSet<int>();
        GUIStyle rowStyle, rowSelStyle, wrapStyle;

        [MenuItem("OTT Labs/Vertex Drive/Planner", priority = 10)]
        public static VertexDrivePlanner Open()
        {
            // a tab next to the Inspector (falls back to a floating window when there is none)
            var inspector = Type.GetType("UnityEditor.InspectorWindow,UnityEditor");
            var w = inspector != null ? GetWindow<VertexDrivePlanner>("Vertex Drive", true, inspector) : GetWindow<VertexDrivePlanner>("Vertex Drive");
            w.minSize = new Vector2(460f, 360f);
            w.Show();
            return w;
        }

        public static void Open(VertexDriveNetwork net)
        {
            var w = Open();
            w.SetNetwork(net);
        }

        [OnOpenAsset]
        static bool OnOpen(int instanceID, int line)
        {
            var net = EditorUtility.InstanceIDToObject(instanceID) as VertexDriveNetwork;
            if (net == null) return false;
            Open(net);
            return true;
        }

        /// <summary>Opens the planner on a network and sets it up (scripts, tests, screenshots): tab 0..4, the lane to select
        /// by name ('' = none), the preview time, car preview 0 none / 1 selected / 2 all, colour mode 0 type / 1 speed /
        /// 2 altitude / 3 signals, frame the selection in the Scene view.</summary>
        public static string Configure(string networkPath, int tab, string laneName, float time, int cars, int colour, bool frame) =>
            Configure(networkPath, tab, laneName, time, cars, colour, frame, false);

        public static string Configure(string networkPath, int tab, string laneName, float time, int cars, int colour, bool frame, bool drive)
        {
            var net = AssetDatabase.LoadAssetAtPath<VertexDriveNetwork>(networkPath);
            if (net == null) return "no network at " + networkPath;
            var w = Open();
            w.SetNetwork(net);
            w.tab = Mathf.Clamp(tab, 0, Tabs.Length - 1);
            w.previewTime = time;
            w.showCars = (CarPreview)Mathf.Clamp(cars, 0, 2);
            w.colourMode = (ColourMode)Mathf.Clamp(colour, 0, 3);
            w.selected.Clear(); w.primaryLane = -1;
            foreach (var l in net.lanes) if (!string.IsNullOrEmpty(laneName) && l.name == laneName) { w.SelectLane(l.id, false); break; }
            if (frame && w.primaryLane >= 0) w.Frame(w.SelectedLanes());
            if (drive != w.driveRenderer) { w.driveRenderer = drive; if (!drive) w.StopDriving(); }
            if (w.driveRenderer) w.DriveRenderer();
            w.Repaint();
            SceneView.RepaintAll();
            return "planner on " + net.name + ", tab " + Tabs[w.tab] + (w.primaryLane >= 0 ? ", lane " + laneName : "");
        }

        void SetNetwork(VertexDriveNetwork net)
        {
            if (network != net) { StopDriving(); selected.Clear(); primaryLane = -1; detection = null; issues.Clear(); report = ""; }
            network = net;
            if (net != null)
            {
                net.EnsureIds();
                EditorPrefs.SetString("OTTLabs.VertexDrive.Planner.Network", AssetDatabase.GetAssetPath(net));
                var r = AltitudeExtent(net);
                altitudeRange = new Vector2(Mathf.Floor(r.x - 1f), Mathf.Ceil(r.y + 1f));
            }
            Repaint();
            SceneView.RepaintAll();
        }

        static Vector2 AltitudeExtent(VertexDriveNetwork net)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var l in net.lanes) { lo = Mathf.Min(lo, l.Altitude); hi = Mathf.Max(hi, l.Altitude); }
            return lo > hi ? new Vector2(-10f, 100f) : new Vector2(lo, hi);
        }

        void OnEnable()
        {
            SceneView.duringSceneGui += OnScene;
            EditorApplication.update += Tick;
            Undo.undoRedoPerformed += OnUndo;
            AssemblyReloadEvents.beforeAssemblyReload += StopDriving;
            if (network == null)
            {
                string path = EditorPrefs.GetString("OTTLabs.VertexDrive.Planner.Network", "");
                if (!string.IsNullOrEmpty(path)) network = AssetDatabase.LoadAssetAtPath<VertexDriveNetwork>(path);
            }
            lastTick = EditorApplication.timeSinceStartup;
            if (driveRenderer) DriveRenderer();
        }

        void OnDisable()
        {
            SceneView.duringSceneGui -= OnScene;
            EditorApplication.update -= Tick;
            Undo.undoRedoPerformed -= OnUndo;
            AssemblyReloadEvents.beforeAssemblyReload -= StopDriving;
            StopDriving();
        }

        void OnUndo() { Repaint(); SceneView.RepaintAll(); if (driveRenderer) DriveRenderer(); }

        void OnScene(SceneView sv) => VDSceneTool.OnSceneGUI(this, sv);

        void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            float dt = (float)(now - lastTick);
            lastTick = now;
            var sv = SceneView.lastActiveSceneView;
            bool gizmos = sv == null || sv.drawGizmos;
            if (gizmos != lastGizmos) { lastGizmos = gizmos; Repaint(); }      // the status line follows the Gizmos button
            if (!playing || network == null) return;
            previewTime = Mathf.Repeat(previewTime + dt * playSpeed, VDMotion.ClockPeriod);
            if (driveRenderer) DriveRenderer();
            SceneView.RepaintAll();
            Repaint();
        }

        // ------------------------------------------------------------------ selection and edits (also used by the Scene view)

        public bool IsSelected(int id) => selected.Contains(id);

        public void SelectLane(int id, bool toggle)
        {
            if (toggle)
            {
                if (selected.Contains(id)) { selected.Remove(id); if (primaryLane == id) primaryLane = selected.Count > 0 ? selected[selected.Count - 1] : -1; }
                else { selected.Add(id); primaryLane = id; }
            }
            else { selected.Clear(); selected.Add(id); primaryLane = id; }
            selectedCar = -1;
            Repaint();
            SceneView.RepaintAll();
        }

        public bool Visible(VDLane l)
        {
            if (!showDisabled && !l.enabled) return false;
            if ((typeMask & (1 << (int)l.type)) == 0) return false;
            float y = l.Altitude;
            if (y < altitudeRange.x || y > altitudeRange.y) return false;
            if (!string.IsNullOrEmpty(search) && l.name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 && (l.corridor ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }

        public void Record(string what)
        {
            if (network != null) Undo.RecordObject(network, what);
        }

        public void Changed()
        {
            if (network == null) return;
            EditorUtility.SetDirty(network);
            if (driveRenderer) DriveRenderer();
            SceneView.RepaintAll();
            Repaint();
        }

        public void CancelAdd()
        {
            addType = -1;
            addFirst = null;
            Repaint();
            SceneView.RepaintAll();
        }

        public void CreateLane(VDLaneType type, Vector3 a, Vector3 b)
        {
            if (network == null) return;
            Record("Add lane");
            var l = VDFleets.CreateLane(network, type, a, b);
            SelectLane(l.id, false);
            report = "added " + l.name + (l.cars.Count > 0 ? " with " + l.cars.Count + " cars" : "");
            Changed();
        }

        // ------------------------------------------------------------------ the renderer preview

        Renderer TargetRenderer()
        {
            if (network == null || string.IsNullOrEmpty(network.build.rendererPath)) return null;
            var go = VDBuild.FindScenePath(network.build.rendererPath);
            return go != null ? go.GetComponent<Renderer>() : null;
        }

        IEnumerable<Renderer> DrivenRenderers()
        {
            var r = TargetRenderer();
            if (r != null) yield return r;
            if (network != null && network.build.previewRenderers != null)
                foreach (var p in network.build.previewRenderers)
                {
                    if (string.IsNullOrEmpty(p)) continue;
                    var go = VDBuild.FindScenePath(p);
                    var rr = go != null ? go.GetComponent<Renderer>() : null;
                    if (rr != null) yield return rr;
                }
        }

        void DriveRenderer()
        {
            var mpb = new MaterialPropertyBlock();
            foreach (var r in DrivenRenderers())
            {
                r.GetPropertyBlock(mpb);
                mpb.SetFloat("_TimeOverride", Mathf.Max(previewTime, 0.001f));
                mpb.SetFloat("_TrafficDensity", previewDensity);
                r.SetPropertyBlock(mpb);
            }
        }

        void StopDriving()
        {
            if (network == null) return;
            foreach (var r in DrivenRenderers()) r.SetPropertyBlock(null);
        }

        // ------------------------------------------------------------------ GUI

        void Styles()
        {
            if (rowStyle != null) return;
            rowStyle = new GUIStyle(EditorStyles.label) { padding = new RectOffset(4, 4, 1, 1) };
            rowSelStyle = new GUIStyle(rowStyle);
            rowSelStyle.normal.background = Texture2D.whiteTexture;
            rowSelStyle.normal.textColor = Color.black;
            wrapStyle = new GUIStyle(EditorStyles.label) { wordWrap = true, richText = true };
        }

        void OnGUI()
        {
            Styles();
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                EditorGUI.BeginChangeCheck();
                var net = (VertexDriveNetwork)EditorGUILayout.ObjectField(network, typeof(VertexDriveNetwork), false, GUILayout.MinWidth(160f));
                if (EditorGUI.EndChangeCheck()) SetNetwork(net);
                if (GUILayout.Button("New", EditorStyles.toolbarButton, GUILayout.Width(40f))) NewNetwork();
                GUILayout.Space(8f);
                tab = GUILayout.Toolbar(tab, Tabs, EditorStyles.toolbarButton);
            }
            if (network == null)
            {
                EditorGUILayout.HelpBox("Pick a traffic network or create one (New). A network holds lanes, cars and signals and builds into one mesh that the vertex shader drives.", MessageType.Info);
                return;
            }
            PreviewBar();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            switch (tab)
            {
                case 0: LanesTab(); break;
                case 1: CarsTab(); break;
                case 2: SignalsTab(); break;
                case 3: VehiclesTab(); break;
                default: BuildTab(); break;
            }
            EditorGUILayout.EndScrollView();
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                GUILayout.Label(string.Format(CI, "{0} lanes, {1} cars, {2} intersections", network.lanes.Count, network.CarCount, network.intersections.Count), EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                var view = SceneView.lastActiveSceneView;
                if (view != null && !view.drawGizmos)
                    GUILayout.Label(new GUIContent("lanes hidden: Scene view gizmos off", "The planner draws like a gizmo: turn the Scene view's Gizmos button on to see and pick lanes."), EditorStyles.miniBoldLabel);
                if (!string.IsNullOrEmpty(report) && GUILayout.Button("Copy report", EditorStyles.miniButton, GUILayout.Width(80f))) EditorGUIUtility.systemCopyBuffer = report;
            }
        }

        void NewNetwork()
        {
            string path = EditorUtility.SaveFilePanelInProject("New traffic network", "Traffic Network", "asset", "Where to save the network");
            if (string.IsNullOrEmpty(path)) return;
            var net = CreateInstance<VertexDriveNetwork>();
            string dir = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            string setPath = dir + "/" + System.IO.Path.GetFileNameWithoutExtension(path) + " Vehicles.asset";
            var set = AssetDatabase.LoadAssetAtPath<VertexDriveVehicleSet>(setPath);
            if (set == null)
            {
                set = CreateInstance<VertexDriveVehicleSet>();
                VDClassic.Fill(set);
                AssetDatabase.CreateAsset(set, setPath);
            }
            net.vehicles = set;
            net.build.meshPath = dir + "/" + System.IO.Path.GetFileNameWithoutExtension(path) + " Mesh.asset";
            net.build.rendererPath = System.IO.Path.GetFileNameWithoutExtension(path);
            var body = AssetDatabase.LoadAssetAtPath<Material>(VDPackage.Root + "/Materials/Vertex Drive Body.mat");
            var glow = AssetDatabase.LoadAssetAtPath<Material>(VDPackage.Root + "/Materials/Vertex Drive Glow.mat");
            if (body != null && glow != null) net.build.materials = new[] { body, glow };
            AssetDatabase.CreateAsset(net, path);
            AssetDatabase.SaveAssets();
            SetNetwork(net);
        }

        void PreviewBar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button(playing ? "❚❚" : "▶", EditorStyles.toolbarButton, GUILayout.Width(28f))) { playing = !playing; lastTick = EditorApplication.timeSinceStartup; }
                EditorGUI.BeginChangeCheck();
                previewTime = GUILayout.HorizontalSlider(previewTime, 0f, VDMotion.ClockPeriod, GUILayout.MinWidth(80f));
                previewTime = EditorGUILayout.FloatField(previewTime, EditorStyles.toolbarTextField, GUILayout.Width(52f));
                if (EditorGUI.EndChangeCheck()) { previewTime = Mathf.Clamp(previewTime, 0f, VDMotion.ClockPeriod); if (driveRenderer) DriveRenderer(); SceneView.RepaintAll(); }
                int sp = Array.IndexOf(new[] { 0.25f, 1f, 4f, 16f }, playSpeed);
                sp = EditorGUILayout.Popup(Mathf.Max(sp, 0), new[] { "x¼", "x1", "x4", "x16" }, EditorStyles.toolbarPopup, GUILayout.Width(42f));
                playSpeed = new[] { 0.25f, 1f, 4f, 16f }[sp];
                GUILayout.Label("Cars", EditorStyles.miniLabel, GUILayout.Width(28f));
                showCars = (CarPreview)EditorGUILayout.EnumPopup(showCars, EditorStyles.toolbarPopup, GUILayout.Width(70f));
                GUILayout.Label("Colour", EditorStyles.miniLabel, GUILayout.Width(38f));
                EditorGUI.BeginChangeCheck();
                colourMode = (ColourMode)EditorGUILayout.EnumPopup(colourMode, EditorStyles.toolbarPopup, GUILayout.Width(70f));
                if (EditorGUI.EndChangeCheck()) SceneView.RepaintAll();
            }
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("Density", EditorStyles.miniLabel, GUILayout.Width(44f));
                EditorGUI.BeginChangeCheck();
                previewDensity = GUILayout.HorizontalSlider(previewDensity, 0f, 1f, GUILayout.Width(90f));
                GUILayout.Label(previewDensity.ToString("F2", CI), EditorStyles.miniLabel, GUILayout.Width(30f));
                bool drive = GUILayout.Toggle(driveRenderer, new GUIContent("Drive renderer", "Freeze the rendered traffic at the preview time and density (a MaterialPropertyBlock on the network's renderer, never saved)."), EditorStyles.toolbarButton);
                if (EditorGUI.EndChangeCheck())
                {
                    if (drive != driveRenderer) { driveRenderer = drive; if (!drive) StopDriving(); }
                    if (driveRenderer) DriveRenderer();
                    SceneView.RepaintAll();
                }
                GUILayout.FlexibleSpace();
                GUILayout.Label("y", EditorStyles.miniLabel, GUILayout.Width(10f));
                EditorGUI.BeginChangeCheck();
                altitudeRange.x = EditorGUILayout.FloatField(altitudeRange.x, EditorStyles.toolbarTextField, GUILayout.Width(44f));
                GUILayout.Label("..", EditorStyles.miniLabel, GUILayout.Width(12f));
                altitudeRange.y = EditorGUILayout.FloatField(altitudeRange.y, EditorStyles.toolbarTextField, GUILayout.Width(44f));
                if (GUILayout.Button("All", EditorStyles.toolbarButton, GUILayout.Width(28f)))
                {
                    var r = AltitudeExtent(network);
                    altitudeRange = new Vector2(Mathf.Floor(r.x - 1f), Mathf.Ceil(r.y + 1f));
                }
                if (EditorGUI.EndChangeCheck()) SceneView.RepaintAll();
            }
        }

        // ------------------------------------------------------------------ lanes

        static readonly string[] TypeNames = { "Line", "Loop", "Street", "Hover", "Dock", "Rail" };

        List<VDLane> SelectedLanes()
        {
            var list = new List<VDLane>();
            foreach (int id in selected) { var l = network.LaneById(id); if (l != null) list.Add(l); }
            return list;
        }

        void LanesTab()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Add", EditorStyles.boldLabel, GUILayout.Width(30f));
                if (typeMaskVersion < 1) { typeMask |= 32; typeMaskVersion = 1; }
                for (int t = 0; t < TypeNames.Length; t++)
                {
                    bool on = addType == t;
                    bool now = GUILayout.Toggle(on, TypeNames[t], EditorStyles.miniButton);
                    if (now != on) { addType = now ? t : -1; addFirst = null; SceneView.RepaintAll(); if (now) SceneView.lastActiveSceneView?.Focus(); }
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                workingAltitude = EditorGUILayout.FloatField(new GUIContent("Working altitude", "New lanes are placed on this height; click points on it in the Scene view."), workingAltitude);
                snapXZ = EditorGUILayout.FloatField(new GUIContent("Snap", "Snap new and moved points to this grid (m, 0 = off)."), snapXZ, GUILayout.Width(150f));
            }
            keepFlat = EditorGUILayout.ToggleLeft(new GUIContent("Keep lines flat while moving their ends", "Moving a line's start moves its end to the same height."), keepFlat);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
                typeMask = EditorGUILayout.MaskField(typeMask, TypeNames, GUILayout.Width(90f));
                showDisabled = GUILayout.Toggle(showDisabled, "disabled", EditorStyles.miniButton, GUILayout.Width(60f));
                if (EditorGUI.EndChangeCheck()) SceneView.RepaintAll();
            }
            // list
            var vis = network.lanes.Where(Visible).ToList();
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("", GUILayout.Width(18f));
                GUILayout.Label("Name", EditorStyles.miniBoldLabel, GUILayout.MinWidth(120f));
                GUILayout.Label("Type", EditorStyles.miniBoldLabel, GUILayout.Width(44f));
                GUILayout.Label("y", EditorStyles.miniBoldLabel, GUILayout.Width(40f));
                GUILayout.Label("m/s", EditorStyles.miniBoldLabel, GUILayout.Width(40f));
                GUILayout.Label("cars", EditorStyles.miniBoldLabel, GUILayout.Width(34f));
                GUILayout.Label("lap", EditorStyles.miniBoldLabel, GUILayout.Width(34f));
            }
            listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.Height(Mathf.Clamp(vis.Count * 18f + 6f, 60f, 260f)));
            foreach (var l in vis)
            {
                bool sel = IsSelected(l.id);
                var r = EditorGUILayout.BeginHorizontal(rowStyle);
                if (sel && Event.current.type == EventType.Repaint)
                    EditorGUI.DrawRect(r, l.id == primaryLane ? new Color(0.24f, 0.48f, 0.9f, 0.55f) : new Color(0.24f, 0.48f, 0.9f, 0.3f));
                EditorGUI.BeginChangeCheck();
                bool en = EditorGUILayout.Toggle(l.enabled, GUILayout.Width(16f));
                if (EditorGUI.EndChangeCheck()) { Record("Enable lane"); l.enabled = en; Changed(); }
                var c = VDSceneTool.LaneColour(this, l);
                EditorGUI.DrawRect(new Rect(r.x + 20f, r.y + 4f, 3f, 11f), c);
                GUILayout.Label("  " + l.name + (l.locked ? "  [locked]" : ""), rowStyle, GUILayout.MinWidth(120f));
                GUILayout.Label(TypeNames[(int)l.type], rowStyle, GUILayout.Width(44f));
                GUILayout.Label(l.Altitude.ToString("F0", CI), rowStyle, GUILayout.Width(40f));
                GUILayout.Label(l.type == VDLaneType.Dock ? "-" : l.speed.ToString("F1", CI), rowStyle, GUILayout.Width(40f));
                GUILayout.Label(l.cars.Count.ToString(CI), rowStyle, GUILayout.Width(34f));
                GUILayout.Label(l.lapPeriod > 0f ? l.lapPeriod.ToString("F0", CI) : "", rowStyle, GUILayout.Width(34f));
                EditorGUILayout.EndHorizontal();
                var e = Event.current;
                if (e.type == EventType.MouseDown && r.Contains(e.mousePosition) && e.mousePosition.x > r.x + 20f)
                {
                    if (e.shift && primaryLane >= 0)
                    {
                        int a = vis.FindIndex(x => x.id == primaryLane), b = vis.IndexOf(l);
                        if (a >= 0) for (int i = Mathf.Min(a, b); i <= Mathf.Max(a, b); i++) if (!selected.Contains(vis[i].id)) selected.Add(vis[i].id);
                        primaryLane = l.id;
                    }
                    else SelectLane(l.id, e.control || e.command);
                    if (e.clickCount == 2) Frame(SelectedLanes());
                    e.Use();
                    Repaint();
                    SceneView.RepaintAll();
                }
            }
            EditorGUILayout.EndScrollView();
            var sl = SelectedLanes();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUI.enabled = sl.Count > 0;
                if (GUILayout.Button("Frame")) Frame(sl);
                if (GUILayout.Button("Duplicate")) Duplicate(sl);
                if (GUILayout.Button(new GUIContent("Reverse", "Lines and streets drive the other way (start and end swap); loops turn round."))) Reverse(sl);
                if (GUILayout.Button("Delete")) Delete(sl);
                GUI.enabled = true;
                if (GUILayout.Button("Select all shown")) { selected = vis.Select(x => x.id).ToList(); primaryLane = selected.Count > 0 ? selected[0] : -1; SceneView.RepaintAll(); }
            }
            EditorGUILayout.Space(4f);
            if (sl.Count == 1) LaneDetails(sl[0]);
            else if (sl.Count > 1) BatchDetails(sl);
            else EditorGUILayout.HelpBox("Select a lane in the list or click one in the Scene view. Add lanes with the buttons above: click their points on the working altitude in the Scene view.", MessageType.None);
        }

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

        // field helpers: record, set, mark changed
        void F(string label, float v, Action<float> set, string tip = null)
        {
            EditorGUI.BeginChangeCheck();
            float n = EditorGUILayout.FloatField(new GUIContent(label, tip), v);
            if (EditorGUI.EndChangeCheck()) { Record(label); set(n); Changed(); }
        }
        void I(string label, int v, Action<int> set, string tip = null)
        {
            EditorGUI.BeginChangeCheck();
            int n = EditorGUILayout.IntField(new GUIContent(label, tip), v);
            if (EditorGUI.EndChangeCheck()) { Record(label); set(n); Changed(); }
        }
        void V3(string label, Vector3 v, Action<Vector3> set, string tip = null)
        {
            EditorGUI.BeginChangeCheck();
            var n = EditorGUILayout.Vector3Field(new GUIContent(label, tip), v);
            if (EditorGUI.EndChangeCheck()) { Record(label); set(n); Changed(); }
        }
        void V2(string label, Vector2 v, Action<Vector2> set, string tip = null)
        {
            EditorGUI.BeginChangeCheck();
            var n = EditorGUILayout.Vector2Field(new GUIContent(label, tip), v);
            if (EditorGUI.EndChangeCheck()) { Record(label); set(n); Changed(); }
        }
        void T(string label, string v, Action<string> set, string tip = null)
        {
            EditorGUI.BeginChangeCheck();
            string n = EditorGUILayout.DelayedTextField(new GUIContent(label, tip), v ?? "");
            if (EditorGUI.EndChangeCheck()) { Record(label); set(n); Changed(); }
        }
        void B(string label, bool v, Action<bool> set, string tip = null)
        {
            EditorGUI.BeginChangeCheck();
            bool n = EditorGUILayout.Toggle(new GUIContent(label, tip), v);
            if (EditorGUI.EndChangeCheck()) { Record(label); set(n); Changed(); }
        }
        void C(string label, Color v, Action<Color> set, bool hdr = false)
        {
            EditorGUI.BeginChangeCheck();
            var n = EditorGUILayout.ColorField(new GUIContent(label), v, true, false, hdr);
            if (EditorGUI.EndChangeCheck()) { Record(label); set(n); Changed(); }
        }

        void LaneDetails(VDLane l)
        {
            EditorGUILayout.LabelField(l.name, EditorStyles.boldLabel);
            T("Name", l.name, v => l.name = v);
            T("Corridor", l.corridor, v => l.corridor = v, "Lanes of one corridor (both directions of a road) share a signal phase. Empty = the lane's name.");
            using (new EditorGUILayout.HorizontalScope())
            {
                B("Enabled", l.enabled, v => l.enabled = v);
            }
            B("Locked", l.locked, v => l.locked = v, "Kept when the network is imported again (planner or parking JSON).");
            F("Density rank scale", l.RankScale, v => l.rankScale = Mathf.Clamp(v, 0.05f, 1f), "The lane's density ranks are multiplied by this: at 0.7 all its cars show from a traffic density of 0.7 on. 1 = the whole range.");
            EditorGUILayout.LabelField("Type", l.type.ToString());
            switch (l.type)
            {
                case VDLaneType.Line:
                case VDLaneType.Street:
                    V3("Start", l.Start, v => { var e = l.End; l.Start = v; l.End = e; });
                    V3("End", l.End, v => l.End = v);
                    F("Length", l.Length, v => l.Length = v, "Metres; the end moves.");
                    F("Heading (deg)", Mathf.Atan2(l.b.x, l.b.z) * Mathf.Rad2Deg, v =>
                    {
                        var d = l.Direction; float hor = new Vector2(d.x, d.z).magnitude;
                        float a = v * Mathf.Deg2Rad;
                        l.Direction = new Vector3(Mathf.Sin(a) * hor, d.y, Mathf.Cos(a) * hor);
                    }, "0 = +z, 90 = +x.");
                    if (l.type == VDLaneType.Line) F("Weave", l.Weave, v => l.Weave = v, "Lateral drift amplitude (m).");
                    else F("Hidden start", l.Weave, v => l.Weave = Mathf.Max(0f, v), "Cars stay collapsed until this far along (m): the stretch inside a solid.");
                    B("Signals", l.signals, v => l.signals = v, "Takes part in signalled intersections (straight flat lanes).");
                    break;
                case VDLaneType.Loop:
                    V3("Centre", l.LoopCentre, v => l.LoopCentre = v);
                    V2("Size", new Vector2(l.HalfA * 2f, l.HalfB * 2f), v => { l.HalfA = v.x * 0.5f; l.HalfB = v.y * 0.5f; l.Corner = l.Corner; });
                    F("Corner radius", l.Corner, v => l.Corner = v);
                    F("Rotation (deg)", l.Angle * Mathf.Rad2Deg, v => l.Angle = v * Mathf.Deg2Rad);
                    F("Height wobble", l.Wobble, v => l.Wobble = v, "Slow vertical wobble (m).");
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.PrefixLabel("Direction");
                        int dir = l.speed < 0f ? 1 : 0;
                        int nd = GUILayout.Toolbar(dir, new[] { "Counter-clockwise", "Clockwise" });
                        if (nd != dir) { Record("Direction"); l.speed = -l.speed; Changed(); }
                    }
                    break;
                case VDLaneType.Hover:
                    V3("Centre", l.HoverCentre, v => l.HoverCentre = v);
                    V3("Drift", l.Amplitude, v => l.Amplitude = v, "Half sizes of the drift box (m); zero = parked.");
                    F("Frequency", l.Frequency, v => l.Frequency = v, "Drift cycles per second (the three axes run at x1, x1.37, x0.83).");
                    F("Yaw (deg)", l.Yaw * Mathf.Rad2Deg, v => l.Yaw = v * Mathf.Deg2Rad, "Heading while there is no drift.");
                    B("Parked lights", l.parkedLights, v => l.parkedLights = v, "Head lights, beams and thrusters off, tail lights dim.");
                    break;
                case VDLaneType.Dock:
                    V3("Bay", l.Bay, v => l.Bay = v, "Where the car stands parked.");
                    F("Bay yaw (deg)", l.BayYaw * Mathf.Rad2Deg, v => l.BayYaw = v * Mathf.Deg2Rad);
                    V3("Far end", l.Far, v => l.Far = v, "Where the car comes from and leaves to (collapsed there between visits).");
                    F("Hover height", l.HoverHeight, v => l.HoverHeight = Mathf.Max(0.5f, v));
                    F("Period", l.lapPeriod, v => l.lapPeriod = Mathf.Max(1f, Mathf.Round(v)), "One visit per period (s).");
                    F("Parked (s)", l.speed, v => l.speed = Mathf.Max(0f, v));
                    if (GUILayout.Button(new GUIContent("Plan approach", "Find a clear straight path from above the bay to a far end (Build tab: dock planning, clearance obstacles); sets the far end, the approach and away times and, if needed, the period.")))
                        PlanDocks(new List<VDLane> { l });
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.PrefixLabel(new GUIContent("Approach / settle / lift / away", "Seconds of each phase of the visit."));
                        var d = l.dockTimes;
                        EditorGUI.BeginChangeCheck();
                        d.x = EditorGUILayout.FloatField(d.x); d.y = EditorGUILayout.FloatField(d.y); d.z = EditorGUILayout.FloatField(d.z); d.w = EditorGUILayout.FloatField(d.w);
                        if (EditorGUI.EndChangeCheck()) { Record("Dock times"); l.dockTimes = d; Changed(); }
                    }
                    break;
                case VDLaneType.Rail:
                    RailDetails(l);
                    break;
            }
            if (l.type != VDLaneType.Hover && l.type != VDLaneType.Dock)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginDisabledGroup(l.Signalled);
                    F("Speed (m/s)", Mathf.Abs(l.speed), v => { float sgn = l.speed < 0f ? -1f : 1f; l.speed = sgn * Mathf.Max(0.1f, v); l.baseSpeed = Mathf.Abs(l.speed); },
                      l.Signalled ? "Signalled lanes keep the speed their queues were simulated with: change it, then simulate again." : "Also becomes the base speed of the speed rules.");
                    EditorGUI.EndDisabledGroup();
                    GUILayout.Label((Mathf.Abs(l.speed) * 3.6f).ToString("F0", CI) + " km/h", GUILayout.Width(64f));
                }
                if (l.baseSpeed > 0f && Mathf.Abs(Mathf.Abs(l.speed) - l.baseSpeed) > 0.01f)
                    EditorGUILayout.LabelField("Base speed", l.baseSpeed.ToString("F2", CI) + " m/s (speed rules x" + (Mathf.Abs(l.speed) / l.baseSpeed).ToString("F2", CI) + ")");
            }
            float lap = l.LapLength;
            if (l.type == VDLaneType.Rail) { }
            else if (lap > 0f && Mathf.Abs(l.speed) > 0.01f)
                EditorGUILayout.LabelField("Lap", string.Format(CI, "{0:F0} m, {1:F0} s per lap{2}", lap, lap / Mathf.Abs(l.speed), l.Signalled ? string.Format(CI, "; signalled: period {0:F0} s, {1} stop line(s)", l.lapPeriod, l.sig.Length / 3) : ""));
            if (l.parkedLights && l.type != VDLaneType.Hover) B("Parked lights", l.parkedLights, v => l.parkedLights = v);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Cars...")) tab = 1;
                if (GUILayout.Button(new GUIContent("Snap to working altitude", "Move the lane to the working altitude."))) { Record("Snap altitude"); SetAltitude(l, workingAltitude); Changed(); }
            }
        }

        // A rail lane: the control points (with their corner radii), how trains fade at the ends, the stops and the lap.
        void RailDetails(VDLane l)
        {
            var rp = VDRail.Path(l);
            B("Closed circuit", l.closed, v => l.closed = v, "The path returns to its first point. Open rails hide their trains before the start and past the end.");
            F("Corner radius", l.cornerRadius, v => l.cornerRadius = Mathf.Max(0f, v), "Every corner is rounded by an arc of this radius in the plane of its two legs: turns and changes of grade alike. A point can have its own.");
            F("Wheelbase", l.wheelbase, v => l.wheelbase = Mathf.Max(0.2f, v), "Distance between the two points a carriage keeps on the path: its bogies (m).");
            if (!l.closed)
            {
                F("Fade in (m)", l.RailFadeIn, v => l.RailFadeIn = v, "Trains grow from nothing over this stretch at the start: put it where nobody sees it.");
                F("Fade out (m)", l.RailFadeOut, v => l.RailFadeOut = v, "And shrink away over this stretch at the end.");
            }
            F("Stop ramp (s)", l.RailStopRamp, v => l.RailStopRamp = v, "Braking into a stop and pulling away from it each take this long.");
            F("Swing", l.RailSwing, v => l.RailSwing = v, "How far a carriage swings out in a curve: 1 = as a pendulum would at the lane's speed (at most 17 degrees), 0 = never.");
            EditorGUILayout.LabelField("Control points", EditorStyles.miniBoldLabel);
            for (int i = 0; i < l.points.Count; i++)
            {
                int k = i;
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(i.ToString(), GUILayout.Width(20f));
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
                    if (GUILayout.Button("x", EditorStyles.miniButton, GUILayout.Width(20f)) && l.points.Count > 2)
                    {
                        Record("Remove rail point");
                        l.points.RemoveAt(k);
                        if (l.radii.Count > k) l.radii.RemoveAt(k);
                        Changed();
                        break;
                    }
                }
            }
            EditorGUILayout.LabelField("Stops", EditorStyles.miniBoldLabel);
            for (int i = 0; i < l.stops.Count; i++)
            {
                var st = l.stops[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    string nm = EditorGUILayout.DelayedTextField(st.name, GUILayout.Width(90f));
                    float at = EditorGUILayout.FloatField(new GUIContent("", "Where the train's front stands (metres along the path)."), rp.Project(st.at), GUILayout.Width(60f));
                    float dw = EditorGUILayout.FloatField(new GUIContent("", "Seconds the train stands."), st.dwell, GUILayout.Width(44f));
                    GUILayout.Label("m / s standing");
                    if (EditorGUI.EndChangeCheck()) { Record("Stop"); st.name = nm; st.at = rp.Point(at); st.dwell = Mathf.Max(0f, dw); Changed(); }
                    if (GUILayout.Button("x", EditorStyles.miniButton, GUILayout.Width(20f))) { Record("Remove stop"); l.stops.RemoveAt(i); Changed(); break; }
                }
            }
            if (GUILayout.Button(new GUIContent("+ stop", "A stop in the middle of the path: drag it along the rail in the Scene view."), EditorStyles.miniButton, GUILayout.Width(60f)))
            {
                Record("Add stop");
                l.stops.Add(new VDRailStop { name = "stop " + (l.stops.Count + 1), at = rp.Point(rp.length * 0.5f), dwell = 12f });
                Changed();
            }
            F("Lap period (s)", l.lapPeriod, v => l.lapPeriod = Mathf.Max(0f, Mathf.Round(v)), "Seconds until a train starts its next run. Open rails: the rest of it the train waits hidden at the end. 0 = free running (no stops).");
            if (GUILayout.Button(new GUIContent("Fit lap", "Open rails: the shortest lap that holds the run, the stops and a few hidden seconds. Circuits: the lap, and the speed that makes run plus stops exactly one lap.")))
            {
                Record("Fit lap");
                report = VDRail.FitLap(l);
                Changed();
            }
            float run = rp.length / Mathf.Max(Mathf.Abs(l.speed), 0.01f) + rp.TotalDelay;
            EditorGUILayout.LabelField("Path", string.Format(CI, "{0:F0} m, {1} points, {2} stops, run {3:F0} s{4}", rp.length, rp.pts.Length, rp.stopS.Length, run,
                rp.warning.Length > 0 ? " - " + rp.warning : ""));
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

        void BatchDetails(List<VDLane> lanes)
        {
            EditorGUILayout.LabelField(lanes.Count + " lanes selected", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                batchSpeed = EditorGUILayout.FloatField("Speed (m/s)", batchSpeed);
                if (GUILayout.Button("Set", GUILayout.Width(50f)))
                {
                    Record("Batch speed");
                    foreach (var l in lanes) if (!l.Signalled && l.type != VDLaneType.Dock && l.type != VDLaneType.Hover) { l.speed = Mathf.Sign(l.speed == 0f ? 1f : l.speed) * batchSpeed; l.baseSpeed = batchSpeed; }
                    Changed();
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                batchFactor = EditorGUILayout.FloatField("Speed factor", batchFactor);
                if (GUILayout.Button("Apply", GUILayout.Width(50f)))
                {
                    Record("Batch speed factor");
                    foreach (var l in lanes) if (!l.Signalled && l.type != VDLaneType.Dock && l.type != VDLaneType.Hover) l.speed *= batchFactor;
                    Changed();
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                batchLift = EditorGUILayout.FloatField("Move up (m)", batchLift);
                if (GUILayout.Button("Move", GUILayout.Width(50f)))
                {
                    Record("Batch altitude");
                    foreach (var l in lanes) SetAltitude(l, l.Altitude + batchLift);
                    Changed();
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                batchWeave = EditorGUILayout.FloatField("Weave (m)", batchWeave);
                if (GUILayout.Button("Set", GUILayout.Width(50f)))
                {
                    Record("Batch weave");
                    foreach (var l in lanes) if (l.type == VDLaneType.Line) l.Weave = batchWeave;
                    Changed();
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Enable")) { Record("Enable"); foreach (var l in lanes) l.enabled = true; Changed(); }
                if (GUILayout.Button("Disable")) { Record("Disable"); foreach (var l in lanes) l.enabled = false; Changed(); }
                if (GUILayout.Button("Corridor = first lane's name")) { Record("Corridor"); foreach (var l in lanes) l.corridor = lanes[0].name; Changed(); }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Lock")) { Record("Lock"); foreach (var l in lanes) l.locked = true; Changed(); }
                if (GUILayout.Button("Unlock")) { Record("Unlock"); foreach (var l in lanes) l.locked = false; Changed(); }
                int docks = lanes.FindAll(x => x.type == VDLaneType.Dock).Count;
                GUI.enabled = docks > 0;
                if (GUILayout.Button("Plan approaches (" + docks + " docks)")) PlanDocks(lanes);
                GUI.enabled = true;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                int bays = lanes.FindAll(x => x.type == VDLaneType.Dock || (x.type == VDLaneType.Hover && x.Amplitude.sqrMagnitude < 1e-6f)).Count;
                GUI.enabled = bays > 0;
                backOffMax = EditorGUILayout.FloatField(new GUIContent("Back off up to (m)", "Largest shift along the parked heading."), backOffMax);
                if (GUILayout.Button(new GUIContent("Back off bays (" + bays + ")", "Move docks and parked cars along their heading until the car's body clears the pad's fixtures (Build tab: clearance obstacles); moved lanes are locked.")))
                {
                    Record("Back off bays");
                    try { report = VDDocks.BackOffBays(network, lanes, backOffMax, p => EditorUtility.DisplayProgressBar("Vertex Drive", "Backing off bays", p)); }
                    finally { EditorUtility.ClearProgressBar(); }
                    Changed();
                }
                GUI.enabled = true;
            }
        }
        float batchSpeed = 15f, batchFactor = 1.2f, batchLift = 10f, batchWeave = 0.4f, backOffMax = 1.5f;

        // ------------------------------------------------------------------ cars

        string[] KindNames()
        {
            var set = network.vehicles;
            if (set == null) return new[] { "(no vehicle set)" };
            return set.kinds.Select((k, i) => i + " " + k.name).ToArray();
        }

        void CarsTab()
        {
            var sl = SelectedLanes();
            if (network.vehicles == null) { EditorGUILayout.HelpBox("The network has no vehicle set (Vehicles tab).", MessageType.Warning); return; }
            if (sl.Count == 0) { EditorGUILayout.HelpBox("Select one or more lanes (Lanes tab or the Scene view).", MessageType.None); Census(); return; }
            var l = network.LaneById(primaryLane) ?? sl[0];
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(l.name, EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (sl.Count > 1) GUILayout.Label(sl.Count + " lanes selected", EditorStyles.miniLabel);
            }
            Fleet(l);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Populate", "Replace the lane's unlocked cars with a new fleet from these settings.")))
                {
                    Record("Populate"); report = VDFleets.Populate(network, l);
                    if (l.Signalled) report += " - the lane is signalled: simulate the signals again";
                    Changed();
                }
                GUI.enabled = sl.Count > 1;
                if (GUILayout.Button(new GUIContent("Copy fleet to selected", "Give every selected lane this lane's fleet settings (each keeps its own seed).")))
                {
                    Record("Copy fleet");
                    string json = JsonUtility.ToJson(l.fleet);
                    foreach (var o in sl) { if (o == l) continue; int seed = o.fleet.seed; o.fleet = JsonUtility.FromJson<VDFleet>(json); o.fleet.seed = seed; }
                    Changed();
                }
                if (GUILayout.Button("Populate selected"))
                {
                    Record("Populate selected");
                    var lines = new List<string>();
                    foreach (var o in sl) lines.Add(VDFleets.Populate(network, o));
                    report = string.Join("\n", lines);
                    Changed();
                }
                GUI.enabled = true;
                if (GUILayout.Button("Spread evenly")) { Record("Spread"); VDFleets.SpreadEvenly(l); Changed(); }
            }
            EditorGUILayout.Space(4f);
            CarTable(l);
            Census();
        }

        void Fleet(VDLane l)
        {
            var f = l.fleet;
            EditorGUILayout.LabelField("Fleet", EditorStyles.miniBoldLabel);
            if (l.type == VDLaneType.Rail)
            {
                I("Trains", f.trains, v => f.trains = Mathf.Max(1, v), "Spread evenly over the lap.");
                I("Carriages", f.carriages, v => f.carriages = Mathf.Clamp(v, 1, 12), "Per train.");
                F("Pitch (m)", f.pitch, v => f.pitch = Mathf.Max(1f, v), "From one carriage's middle to the next.");
                I("Front variant", f.headVariant, v => f.headVariant = Mathf.Max(-1, v), "Body variant of the first carriage (index in the kind's list; -1 = from the seed).");
                I("Middle variant", f.midVariant, v => f.midVariant = Mathf.Max(-1, v));
                I("Rear variant", f.tailVariant, v => f.tailVariant = Mathf.Max(-1, v));
            }
            EditorGUI.BeginChangeCheck();
            var mode = l.type == VDLaneType.Rail ? f.mode : (VDFleetMode)EditorGUILayout.EnumPopup(new GUIContent("Mode", "Platoons along lines and streets; an even spread around loops."), f.mode);
            if (EditorGUI.EndChangeCheck()) { Record("Fleet mode"); f.mode = mode; Changed(); }
            if (l.type == VDLaneType.Rail) { }
            else if (f.mode == VDFleetMode.Platoons && l.Straight)
            {
                F("Spacing (m per car)", f.spacing, v => f.spacing = Mathf.Max(5f, v), "Mean metres per car between platoons: lower = denser.");
                V2("Gap in platoon (m)", f.platoonGap, v => f.platoonGap = v, "Bumper-to-bumper distance inside a platoon, min / max.");
                V2("Gap spread", f.platoonSpread, v => f.platoonSpread = v, "The gap after a platoon is spacing x size x a random factor in this range.");
                T("Platoon sizes", string.Join(",", f.platoonSizes ?? new int[0]), v =>
                {
                    var sizes = new List<int>();
                    foreach (var p in v.Split(',')) if (int.TryParse(p.Trim(), out int n) && n > 0) sizes.Add(Mathf.Min(n, 12));
                    if (sizes.Count > 0) f.platoonSizes = sizes.ToArray();
                }, "Sizes drawn from this list; repeat a size to make it more likely.");
                if (l.LapLength > 0f) EditorGUILayout.LabelField("Expected", string.Format(CI, "about {0:F0} cars", l.LapLength / Mathf.Max(f.spacing + 4f, 1f)));
            }
            else
            {
                I("Cars", f.count, v => f.count = Mathf.Max(0, v), "0 = lap length / spacing.");
                if (f.count == 0) F("Spacing (m per car)", f.spacing, v => f.spacing = Mathf.Max(1f, v));
                F("Phase jitter", f.jitter, v => f.jitter = Mathf.Clamp(v, 0f, 0.5f), "Random shift of each car (fraction of the lap).");
            }
            I("Seed", f.seed, v => f.seed = v);
            EditorGUILayout.LabelField("Mix", EditorStyles.miniBoldLabel);
            var names = KindNames();
            float total = f.mix.Sum(m => Mathf.Max(m.weight, 0f));
            for (int i = 0; i < f.mix.Count; i++)
            {
                var m = f.mix[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    int k = EditorGUILayout.Popup(m.kind, names, GUILayout.MinWidth(110f));
                    float w = EditorGUILayout.Slider(m.weight, 0f, Mathf.Max(5f, m.weight));
                    if (EditorGUI.EndChangeCheck()) { Record("Mix"); m.kind = k; m.weight = w; Changed(); }
                    GUILayout.Label(total > 0f ? (100f * Mathf.Max(m.weight, 0f) / total).ToString("F0", CI) + " %" : "", GUILayout.Width(38f));
                    if (GUILayout.Button("x", EditorStyles.miniButton, GUILayout.Width(20f))) { Record("Mix"); f.mix.RemoveAt(i); Changed(); break; }
                }
            }
            if (GUILayout.Button("+ kind", EditorStyles.miniButton, GUILayout.Width(60f))) { Record("Mix"); f.mix.Add(new VDKindWeight(0, 1f)); Changed(); }
        }

        void CarTable(VDLane l)
        {
            var set = network.vehicles;
            var names = KindNames();
            EditorGUILayout.LabelField(string.Format(CI, "Cars ({0})", l.cars.Count), EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("lock", EditorStyles.miniLabel, GUILayout.Width(28f));
                GUILayout.Label("phase", EditorStyles.miniLabel, GUILayout.Width(46f));
                GUILayout.Label("kind", EditorStyles.miniLabel, GUILayout.Width(90f));
                GUILayout.Label("variant", EditorStyles.miniLabel, GUILayout.Width(100f));
                GUILayout.Label("paint", EditorStyles.miniLabel, GUILayout.Width(40f));
                GUILayout.Label("glow", EditorStyles.miniLabel, GUILayout.Width(40f));
                GUILayout.Label("U  B", EditorStyles.miniLabel, GUILayout.Width(36f));
                GUILayout.Label("stops", EditorStyles.miniLabel, GUILayout.MinWidth(60f));
            }
            bool allowLong = VDBuild.AllowLong(l);
            carScroll = EditorGUILayout.BeginScrollView(carScroll, GUILayout.Height(Mathf.Clamp(l.cars.Count * 20f + 4f, 40f, 300f)));
            for (int i = 0; i < l.cars.Count; i++)
            {
                var c = l.cars[i];
                var k = set.Kind(c.kind);
                using (new EditorGUILayout.HorizontalScope(i == selectedCar ? EditorStyles.helpBox : GUIStyle.none))
                {
                    EditorGUI.BeginChangeCheck();
                    bool lk = EditorGUILayout.Toggle(c.locked, GUILayout.Width(28f));
                    float ph = EditorGUILayout.FloatField(c.phase, GUILayout.Width(46f));
                    int kind = EditorGUILayout.Popup(Mathf.Clamp(c.kind, 0, names.Length - 1), names, GUILayout.Width(90f));
                    int autoV = VDBuild.VariantOf(k, c.seed, allowLong);
                    var vnames = new List<string> { "auto: " + k.variants[autoV].name };
                    vnames.AddRange(k.variants.Select(v => v.name));
                    int vi = EditorGUILayout.Popup(c.variant + 1, vnames.ToArray(), GUILayout.Width(100f));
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
                    string st = c.stops.y > 0f || c.stops.w > 0f ? string.Format(CI, "{0:F0}m {1:F0}s{2}", c.stops.x, c.stops.y, c.stops.w > 0f ? string.Format(CI, " / {0:F0}m {1:F0}s", c.stops.z, c.stops.w) : "") : "";
                    GUILayout.Label(st, EditorStyles.miniLabel, GUILayout.MinWidth(60f));
                    if (GUILayout.Button("·", EditorStyles.miniButton, GUILayout.Width(18f))) { selectedCar = i; JumpTo(l, c); }
                }
            }
            EditorGUILayout.EndScrollView();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("+ Add car"))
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
                if (GUILayout.Button("Remove selected car")) { Record("Remove car"); l.cars.RemoveAt(selectedCar); selectedCar = -1; Changed(); }
                if (GUILayout.Button(new GUIContent("New seed", "A new random seed for the selected car: another paint variety, roof and variant."))) { Record("Seed"); l.cars[selectedCar].seed = (float)Math.Round(UnityEngine.Random.value, 5); Changed(); }
                GUI.enabled = true;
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
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("Network census", EditorStyles.miniBoldLabel);
            var counts = VDBuild.Census(network);
            var lines = new List<string>();
            for (int k = 0; k < set.kinds.Count; k++)
            {
                int total = 0;
                var parts = new List<string>();
                for (int v = 0; v < set.kinds[k].variants.Count; v++)
                    if (counts.TryGetValue((k, v), out int n)) { total += n; parts.Add(set.kinds[k].variants[v].name + " " + n); }
                if (total > 0) lines.Add("<b>" + set.kinds[k].name + "</b> " + total + (parts.Count > 1 ? "  (" + string.Join(", ", parts) + ")" : ""));
            }
            GUILayout.Label(string.Join("\n", lines), wrapStyle);
            if (previewDensity < 1f) EditorGUILayout.LabelField("At density " + previewDensity.ToString("F2", CI), "the Scene view preview thins the cars like the shader");
        }

        // ------------------------------------------------------------------ signals

        void SignalsTab()
        {
            var s = network.signals;
            EditorGUILayout.LabelField("Timing", EditorStyles.miniBoldLabel);
            F("Cycle (s)", s.cycle, v => s.cycle = Mathf.Max(10f, v), "Shared by every intersection; keep it a divisor of the 2400 s clock period.");
            F("Amber (s)", s.amber, v => s.amber = Mathf.Max(0f, v));
            F("All red (s)", s.allRed, v => s.allRed = Mathf.Max(0f, v));
            F("Reaction (s)", s.react, v => s.react = Mathf.Max(0f, v), "The first car pulls away this long after the light turns green.");
            EditorGUILayout.LabelField("Queues", EditorStyles.miniBoldLabel);
            F("Following shift tau (s)", s.tau, v => s.tau = Mathf.Max(0.1f, v));
            F("Jam gap (m)", s.gap, v => s.gap = Mathf.Max(0.5f, v));
            F("Stop line clearance (m)", s.clear, v => s.clear = Mathf.Max(0f, v));
            F("Load", s.load, v => s.load = Mathf.Clamp(v, 0.05f, 0.95f), "Lane flow capped at this share of the intersection capacity.");
            F("Minimum load", s.loadMin, v => s.loadMin = Mathf.Clamp(v, 0.05f, s.load));
            I("Seed", s.seed, v => s.seed = v);
            EditorGUILayout.LabelField("Crossing rule", EditorStyles.miniBoldLabel);
            F("Level tolerance (m)", s.levelTolerance, v => s.levelTolerance = Mathf.Max(1f, v), "Straight flat lanes crossing closer than this vertically must be signalled together.");
            F("Cluster radius (m)", s.clusterRadius, v => s.clusterRadius = Mathf.Max(5f, v));
            I("Max lanes", s.maxLanes, v => s.maxLanes = Mathf.Max(2, v));
            I("Max corridors", s.maxCorridors, v => s.maxCorridors = Mathf.Max(2, v));
            F("Gap on one lane (m)", s.shareGap, v => s.shareGap = Mathf.Max(0f, v));
            F("Gap on one level (m)", s.levelGap, v => s.levelGap = Mathf.Max(0f, v));
            F("Line end margin (m)", s.endMargin, v => s.endMargin = Mathf.Max(0f, v), "Crossings at least this far inside a line (the 150 m fade plus queue room).");
            EditorGUILayout.Space(4f);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Detect", "Find crossings, intersections and crossing-rule problems.")))
                {
                    detection = VDSignals.Detect(network);
                    report = VDSignals.Report(detection);
                    SceneView.RepaintAll();
                }
                if (GUILayout.Button(new GUIContent("Simulate signals", "Re-time every signalled lane: lap period, stop lines, a periodic schedule of cars and their stops.")))
                {
                    Record("Simulate signals");
                    report = VDSignals.Simulate(network);
                    detection = VDSignals.Detect(network);
                    Changed();
                }
                if (GUILayout.Button(new GUIContent("Verify gaps", "Replay the signalled lanes like the shader and report the smallest bumper gaps.")))
                    report = VDSignals.VerifyGaps(network);
            }
            if (detection != null)
            {
                EditorGUILayout.LabelField(string.Format(CI, "{0} crossings, {1} intersections, {2} problems", detection.crossings.Count, detection.clusters.Count, detection.problems.Count), EditorStyles.miniBoldLabel);
                foreach (var p in detection.problems) EditorGUILayout.HelpBox(p, MessageType.Warning);
                if (detection.problemLanes.Count > 0 && GUILayout.Button("Select the lanes with problems"))
                {
                    selected = detection.problemLanes.Select(x => x.id).ToList();
                    primaryLane = selected.Count > 0 ? selected[0] : -1;
                    Frame(SelectedLanes());
                }
            }
            EditorGUILayout.LabelField("Intersections", EditorStyles.miniBoldLabel);
            foreach (var it in network.intersections)
            {
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    GUILayout.Label(string.Format(CI, "#{0}  ({1:F0}, {2:F0}, {3:F0})  {4} phases", it.id, it.centre.x, it.centre.y, it.centre.z, it.phases), GUILayout.MinWidth(200f));
                    GUILayout.Label(string.Join(", ", it.approaches.Select(a => { var ln = network.LaneById(a.lane); return (ln != null ? ln.name : "?") + " q" + a.queue.ToString("F0", CI); })), EditorStyles.wordWrappedMiniLabel);
                    if (GUILayout.Button("Show", EditorStyles.miniButton, GUILayout.Width(42f)))
                    {
                        selected = it.approaches.Select(a => a.lane).Where(id => network.LaneById(id) != null).ToList();
                        primaryLane = selected.Count > 0 ? selected[0] : -1;
                        if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Frame(new Bounds(VDSceneTool.LaneMatrix(network).MultiplyPoint3x4(it.centre), Vector3.one * 90f), false);
                        SceneView.RepaintAll();
                    }
                }
            }
            if (!string.IsNullOrEmpty(report)) EditorGUILayout.HelpBox(report, MessageType.None);
        }

        // ------------------------------------------------------------------ vehicles

        void VehiclesTab()
        {
            EditorGUI.BeginChangeCheck();
            var set = (VertexDriveVehicleSet)EditorGUILayout.ObjectField("Vehicle set", network.vehicles, typeof(VertexDriveVehicleSet), false);
            if (EditorGUI.EndChangeCheck()) { Record("Vehicle set"); network.vehicles = set; VDSceneTool.ClearSizeCache(); Changed(); }
            if (set == null)
            {
                if (GUILayout.Button("New vehicle set with the classic kinds"))
                {
                    string path = EditorUtility.SaveFilePanelInProject("New vehicle set", "Vehicle Set", "asset", "");
                    if (!string.IsNullOrEmpty(path))
                    {
                        var ns = CreateInstance<VertexDriveVehicleSet>();
                        VDClassic.Fill(ns);
                        AssetDatabase.CreateAsset(ns, path);
                        Record("Vehicle set"); network.vehicles = ns; Changed();
                    }
                }
                return;
            }
            void RecordSet(string what) => Undo.RecordObject(set, what);
            void SetChanged() { EditorUtility.SetDirty(set); VDSceneTool.ClearSizeCache(); SceneView.RepaintAll(); }
            for (int k = 0; k < set.kinds.Count; k++)
            {
                var kd = set.kinds[k];
                bool open = kindFold.Contains(k);
                bool now = EditorGUILayout.Foldout(open, k + "  " + kd.name + "  (" + string.Join(", ", kd.variants.Select(v => v.name)) + ")", true);
                if (now != open) { if (now) kindFold.Add(k); else kindFold.Remove(k); }
                if (!now) continue;
                EditorGUI.indentLevel++;
                EditorGUI.BeginChangeCheck();
                string nm = EditorGUILayout.TextField("Name", kd.name);
                bool keep = EditorGUILayout.Toggle(new GUIContent("Keep livery", "No paint variety (taxis, police, the blimp)."), kd.keepLivery);
                bool roof = EditorGUILayout.Toggle(new GUIContent("Roof is paint", "The roof is painted like the body."), kd.roofIsPaint);
                bool always = EditorGUILayout.Toggle(new GUIContent("Always shown", "Shown at every traffic density (rank 0)."), kd.alwaysShown);
                bool audible = EditorGUILayout.Toggle(new GUIContent("Audible", "Has an engine sound (for ambience tools)."), kd.audible);
                var liv = EditorGUILayout.ColorField(new GUIContent("Livery", "Fixed paint when populating (alpha 0 = from the palette)."), kd.livery);
                float bank = EditorGUILayout.Slider(new GUIContent("Bank in loops", "1 full, 0.35 a bus, -1 none."), kd.bankScale, -1f, 1f);
                float ug = EditorGUILayout.Slider("Underglow chance", kd.underglowChance, 0f, 1f);
                float bc = EditorGUILayout.Slider("Beam chance", kd.beamChance, 0f, 1f);
                var ext = EditorGUILayout.Vector2Field(new GUIContent("Extent (front, rear)", "Body extent along the lane (m): queue spacing in the signal simulation."), kd.extent);
                if (EditorGUI.EndChangeCheck())
                {
                    RecordSet("Edit kind");
                    kd.name = nm; kd.keepLivery = keep; kd.roofIsPaint = roof; kd.alwaysShown = always; kd.audible = audible; kd.livery = liv; kd.bankScale = bank;
                    kd.underglowChance = ug; kd.beamChance = bc; kd.extent = ext;
                    SetChanged();
                }
                if (GUILayout.Button("Measure extent from the bodies", EditorStyles.miniButton))
                {
                    RecordSet("Measure");
                    var m = VDBuild.MeasureKind(set, k);
                    kd.extent = new Vector2(Mathf.Ceil((m.x + 0.09f) * 100f) / 100f, Mathf.Floor(m.y * 100f) / 100f);
                    SetChanged();
                }
                EditorGUILayout.LabelField("Variants", EditorStyles.miniBoldLabel);
                for (int v = 0; v < kd.variants.Count; v++)
                {
                    var vr = kd.variants[v];
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUI.BeginChangeCheck();
                        string vn = EditorGUILayout.TextField(vr.name, GUILayout.Width(110f));
                        float prev = v <= 1 ? 0f : kd.variants[v - 1].upTo;
                        float share = v == 0 ? 0f : vr.upTo - prev;
                        float nshare = share;
                        if (v == 0) GUILayout.Label("the rest", EditorStyles.miniLabel, GUILayout.Width(60f));
                        else nshare = EditorGUILayout.FloatField(share * 100f, GUILayout.Width(60f)) / 100f;
                        bool lg = GUILayout.Toggle(vr.longBody, new GUIContent("long", "Longer than the kind's extent: free-running moving lanes only."), EditorStyles.miniButton, GUILayout.Width(36f));
                        int bi = Array.IndexOf(VDBodies.Ids, vr.body);
                        int nb = EditorGUILayout.Popup(Mathf.Max(bi, 0), VDBodies.Ids, GUILayout.Width(100f));
                        var model = (VertexDriveVehicleModel)EditorGUILayout.ObjectField(vr.model, typeof(VertexDriveVehicleModel), false);
                        if (EditorGUI.EndChangeCheck())
                        {
                            RecordSet("Edit variant");
                            vr.name = vn; vr.longBody = lg; vr.body = VDBodies.Ids[nb]; vr.model = model;
                            if (v > 0 && Mathf.Abs(nshare - share) > 1e-6f)
                            {
                                float delta = Mathf.Clamp(nshare, 0f, 1f) - share;
                                for (int q = v; q < kd.variants.Count; q++) kd.variants[q].upTo = Mathf.Clamp01(kd.variants[q].upTo + delta);
                            }
                            SetChanged();
                        }
                    }
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(14f);
                        EditorGUI.BeginChangeCheck();
                        var sc = EditorGUILayout.Vector3Field(new GUIContent("scale", "Body scale (width, height, length) about the car's origin; measure the kind's extent again afterwards."), vr.Scale);
                        if (EditorGUI.EndChangeCheck())
                        {
                            RecordSet("Edit variant");
                            vr.scale = new Vector3(Mathf.Max(sc.x, 0.05f), Mathf.Max(sc.y, 0.05f), Mathf.Max(sc.z, 0.05f));
                            SetChanged();
                        }
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    float last = kd.variants.Count > 1 ? kd.variants[kd.variants.Count - 1].upTo : 0f;
                    GUILayout.Label(string.Format(CI, "{0} keeps {1:F0} %", kd.variants.Count > 0 ? kd.variants[0].name : "-", (1f - last) * 100f), EditorStyles.miniLabel);
                    if (GUILayout.Button("+ variant", EditorStyles.miniButton, GUILayout.Width(70f)))
                    {
                        RecordSet("Add variant");
                        kd.variants.Add(new VDVariant { name = "variant", body = kd.variants.Count > 0 ? kd.variants[0].body : "sedan", upTo = Mathf.Min(1f, last + 0.1f) });
                        SetChanged();
                    }
                    if (kd.variants.Count > 1 && GUILayout.Button("- last", EditorStyles.miniButton, GUILayout.Width(50f))) { RecordSet("Remove variant"); kd.variants.RemoveAt(kd.variants.Count - 1); SetChanged(); }
                }
                EditorGUI.indentLevel--;
            }
            if (GUILayout.Button("+ kind", EditorStyles.miniButton, GUILayout.Width(60f)))
            {
                RecordSet("Add kind");
                set.kinds.Add(new VDKind { name = "kind " + set.kinds.Count, variants = new List<VDVariant> { new VDVariant { name = "body", body = "sedan" } } });
                kindFold.Add(set.kinds.Count - 1);
                SetChanged();
            }
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("Palettes and paint variety", EditorStyles.miniBoldLabel);
            var so = new SerializedObject(set);
            so.Update();
            EditorGUILayout.PropertyField(so.FindProperty("paints"), true);
            EditorGUILayout.PropertyField(so.FindProperty("glows"), true);
            EditorGUILayout.PropertyField(so.FindProperty("extraPaints"), true);
            EditorGUILayout.PropertyField(so.FindProperty("extraShare"));
            EditorGUILayout.PropertyField(so.FindProperty("brightnessMin"));
            EditorGUILayout.PropertyField(so.FindProperty("brightnessRange"));
            EditorGUILayout.PropertyField(so.FindProperty("blackRoofUpTo"));
            EditorGUILayout.PropertyField(so.FindProperty("silverRoofUpTo"));
            if (so.ApplyModifiedProperties()) SceneView.RepaintAll();
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("Showroom and Blender", EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                showroomAt = EditorGUILayout.Vector3Field("Showroom at", showroomAt);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Build showroom", "One of every kind and variant parked in a grid (a row per kind), every emergency bar on.")))
                {
                    report = VDBuild.Showroom(network, showroomAt.x, showroomAt.y, showroomAt.z, 7f, "").Split('|')[0];
                    if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Frame(new Bounds(showroomAt + new Vector3(20f, 0f, -55f), new Vector3(60f, 20f, 130f)), false);
                }
                if (GUILayout.Button("Clear showroom")) report = VDBuild.ShowroomClear(network);
                if (GUILayout.Button("Extents report")) report = VDBuild.Extents(set);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Export bodies for Blender...", "Every kind and variant as its own procedural body (JSON for Tools~/blender_vehicles.py).")))
                {
                    string p = EditorUtility.SaveFilePanel("Export bodies", "", "vertex_drive_bodies.json", "json");
                    if (!string.IsNullOrEmpty(p)) report = VDBuild.ExportBodies(set, p);
                }
                if (GUILayout.Button(new GUIContent("Import pulled bodies...", "Bodies edited in Blender (Tools~/blender_vehicles_pull.py) become model assets that replace their variants' procedural bodies.")))
                {
                    string p = EditorUtility.OpenFilePanel("Pulled bodies", "", "json");
                    if (!string.IsNullOrEmpty(p))
                    {
                        string folder = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(set)).Replace('\\', '/') + "/Bodies";
                        report = VDBuild.ImportPulledBodies(set, p, folder);
                    }
                }
            }
            if (!string.IsNullOrEmpty(report)) EditorGUILayout.HelpBox(report, MessageType.None);
        }
        Vector3 showroomAt = new Vector3(0f, 30f, -60f);

        // ------------------------------------------------------------------ build

        void BuildTab()
        {
            var b = network.build;
            EditorGUILayout.LabelField("Output", EditorStyles.miniBoldLabel);
            T("Mesh asset", b.meshPath, v => b.meshPath = v, "The mesh the build (re)fills in place.");
            T("Mesh name", b.meshName, v => b.meshName = v, "'' = the network's name.");
            using (new EditorGUILayout.HorizontalScope())
            {
                T("Renderer (scene path)", b.rendererPath, v => b.rendererPath = v, "Scene path of the renderer that shows the mesh; created by the build when missing. Lanes live in its space.");
                if (GUILayout.Button(new GUIContent("Selected", "Use the selected scene object."), EditorStyles.miniButton, GUILayout.Width(60f)) && Selection.activeGameObject != null)
                {
                    Record("Renderer"); b.rendererPath = ScenePath(Selection.activeGameObject.transform); Changed();
                }
            }
            var so = new SerializedObject(network);
            so.Update();
            EditorGUILayout.PropertyField(so.FindProperty("build.materials"), new GUIContent("Materials (new renderer)"), true);
            EditorGUILayout.PropertyField(so.FindProperty("build.previewRenderers"), new GUIContent("Also driven by the preview"), true);
            EditorGUILayout.PropertyField(so.FindProperty("build.boundsCentre"));
            EditorGUILayout.PropertyField(so.FindProperty("build.boundsSize"));
            EditorGUILayout.PropertyField(so.FindProperty("build.densityRanks"));
            EditorGUILayout.PropertyField(so.FindProperty("build.signalledRankScale"));
            EditorGUILayout.PropertyField(so.FindProperty("build.exportJsonPath"), new GUIContent("Export JSON on build"));
            EditorGUILayout.PropertyField(so.FindProperty("build.exportFormat"), new GUIContent("Export format"));
            EditorGUILayout.PropertyField(so.FindProperty("companions"), new GUIContent("Companion networks"), true);
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Speed rules", EditorStyles.miniBoldLabel);
            EditorGUILayout.PropertyField(so.FindProperty("speedRules"), true);
            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Clearance", EditorStyles.miniBoldLabel);
            EditorGUILayout.PropertyField(so.FindProperty("clearance"), true);
            EditorGUILayout.LabelField("Dock planning", EditorStyles.miniBoldLabel);
            EditorGUILayout.PropertyField(so.FindProperty("docks"), new GUIContent("Approach planner"), true);
            so.ApplyModifiedProperties();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Apply speed rules", "Lane speed = base speed x the matching rules (signalled lanes keep theirs).")))
                {
                    Record("Speed rules"); report = VDFleets.ApplySpeedRules(network); Changed();
                }
                if (GUILayout.Button(new GUIContent("Add selected object as obstacle", "Its meshes (children included) are checked by Check clearance.")) && Selection.activeGameObject != null)
                {
                    Record("Obstacle");
                    var list = new List<string>(network.clearance.obstacleRoots ?? new string[0]) { ScenePath(Selection.activeGameObject.transform) };
                    network.clearance.obstacleRoots = list.Distinct().ToArray();
                    Changed();
                }
            }
            EditorGUILayout.Space(6f);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Validate", GUILayout.Height(24f))) { issues = VDValidation.Run(network); report = VDValidation.Report(issues); }
                if (GUILayout.Button(new GUIContent("Check clearance", "Sweep every lane's car envelope against the obstacle meshes (slow on big cities)."), GUILayout.Height(24f)))
                {
                    try
                    {
                        issues = VDValidation.Clearance(network, network.clearance, p => EditorUtility.DisplayProgressBar("Vertex Drive", "Clearance", p));
                        report = VDValidation.Report(issues);
                    }
                    finally { EditorUtility.ClearProgressBar(); }
                }
                GUI.backgroundColor = new Color(0.55f, 0.9f, 0.6f);
                if (GUILayout.Button("Build mesh", GUILayout.Height(24f)))
                {
                    report = VDBuild.Build(network);
                    if (driveRenderer) DriveRenderer();
                }
                GUI.backgroundColor = Color.white;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Export JSON..."))
                {
                    string p = EditorUtility.SaveFilePanel("Export lanes", "", network.name + ".json", "json");
                    if (!string.IsNullOrEmpty(p)) report = VDJson.Export(network, p);
                }
                if (GUILayout.Button(new GUIContent("Import planner JSON...", "Replace the lanes, cars and intersections (traffic_lanes.json format).")))
                {
                    string p = EditorUtility.OpenFilePanel("Planner JSON", "", "json");
                    if (!string.IsNullOrEmpty(p) && EditorUtility.DisplayDialog("Import", "Replace every lane and car of " + network.name + "?", "Replace", "Cancel"))
                    { report = VDJson.ImportLanes(network, p); selected.Clear(); primaryLane = -1; Changed(); }
                }
                if (GUILayout.Button(new GUIContent("Import parking JSON...", "Parked cars become motionless hover lanes, landing cars dock lanes.")))
                {
                    string p = EditorUtility.OpenFilePanel("Parking JSON", "", "json");
                    if (!string.IsNullOrEmpty(p) && EditorUtility.DisplayDialog("Import", "Replace every lane and car of " + network.name + "?", "Replace", "Cancel"))
                    { report = VDJson.ImportParking(network, p); selected.Clear(); primaryLane = -1; Changed(); }
                }
            }
            foreach (var i in issues.Take(60))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var icon = i.severity == VDSeverity.Error ? "console.erroricon.sml" : (i.severity == VDSeverity.Warning ? "console.warnicon.sml" : "console.infoicon.sml");
                    GUILayout.Label(EditorGUIUtility.IconContent(icon), GUILayout.Width(18f));
                    GUILayout.Label((i.lane != null ? i.lane.name + ": " : "") + i.message, EditorStyles.wordWrappedMiniLabel);
                    if ((i.lane != null || i.hasWhere) && GUILayout.Button("Show", EditorStyles.miniButton, GUILayout.Width(42f)))
                    {
                        if (i.lane != null) SelectLane(i.lane.id, false);
                        if (i.hasWhere && SceneView.lastActiveSceneView != null)
                            SceneView.lastActiveSceneView.Frame(new Bounds(VDSceneTool.LaneMatrix(network).MultiplyPoint3x4(i.where), Vector3.one * 60f), false);
                        else Frame(SelectedLanes());
                    }
                }
            }
            if (!string.IsNullOrEmpty(report)) EditorGUILayout.HelpBox(report, MessageType.None);
        }

        static string ScenePath(Transform t)
        {
            string p = t.name;
            while (t.parent != null) { t = t.parent; p = t.name + "/" + p; }
            return p;
        }
    }
}
