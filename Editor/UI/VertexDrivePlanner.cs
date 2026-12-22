// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// The Vertex Drive planner (menu OTT Labs > Vertex Drive > Planner, or double-click a network asset). Tabs:
//   Lanes    add lanes in the Scene view (line, loop, street, hover, dock, rail) on a working height, select them in the
//            list or by clicking them, edit shape, speed and corridor; batch edits for multiple lanes
//            (VertexDrivePlanner.Lanes.cs)
//   Cars     fleet settings per lane (platoons / evenly, spacing, kind mix), populate, edit every car (kind, body, phase,
//            paint, glow, lights, lock), census (VertexDrivePlanner.Cars.cs)
//   Signals  the timing, the queues and the crossing rule, then detect, simulate and verify (VertexDrivePlanner.Signals.cs)
//   Vehicles the vehicle set: kinds, body variants (procedural or model) and their shares, palettes, paint variety,
//            showroom, Blender export / import (VertexDrivePlanner.Vehicles.cs)
//   Build    validate, check clearance and build; output, rendering, export, speed rules, clearance, dock planning
//            (VertexDrivePlanner.Build.cs)
// The Preview card scrubs the traffic time: the Scene view shows every car where the shader puts it, and "Freeze the real
// traffic" holds the rendered traffic at that time (a MaterialPropertyBlock, never saved). Cards and styles: VDGui.cs.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public partial class VertexDrivePlanner : EditorWindow
    {
        public enum ColourMode { Type, Speed, Altitude, Signals }
        public enum CarPreview { None, Selected, All }
        static readonly string[] Tabs = { "Lanes", "Cars", "Signals", "Vehicles", "Build" };
        static readonly string[] TabIcons = { "LineRenderer Icon", "PreMatCube", "Light Icon", "Prefab Icon", "MeshRenderer Icon" };
        static readonly string[] TabHelp =
        {
            "Draw the paths the vehicles follow: pick a type, click its points in the Scene view. Select a lane to edit its shape and speed.",
            "Who drives where: each lane's fleet (how many, how far apart, which kinds), then every single car.",
            "Lanes that cross on one level need traffic lights. Set the timing, then detect the crossings, simulate the queues and verify the gaps.",
            "The kinds of vehicle, the bodies each kind comes in and how often, and the paint palettes the cars are coloured from.",
            "Check the network and bake it into one mesh that the vertex shader drives. Where the mesh goes and how it is drawn.",
        };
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

        [MenuItem("OTT Labs/Vertex Drive/Planner", priority = 10)]
        public static VertexDrivePlanner Open()
        {
            // a tab next to the Inspector (falls back to a floating window when there is none)
            var inspector = Type.GetType("UnityEditor.InspectorWindow,UnityEditor");
            var w = inspector != null ? GetWindow<VertexDrivePlanner>("Vertex Drive", true, inspector) : GetWindow<VertexDrivePlanner>("Vertex Drive");
            w.minSize = new Vector2(460f, 360f);
            w.titleContent = VDGui.Icon("LineRenderer Icon", "Vertex Drive", "OTT Vertex Drive planner");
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
            titleContent = VDGui.Icon("LineRenderer Icon", "Vertex Drive", "OTT Vertex Drive planner");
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

        void OnGUI()
        {
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Clamp(position.width * 0.38f, 150f, 240f);
            EditorGUIUtility.SetIconSize(new Vector2(16f, 16f));
            try { Draw(); }
            finally { EditorGUIUtility.labelWidth = labelWidth; EditorGUIUtility.SetIconSize(Vector2.zero); }
        }

        void Draw()
        {
            Header();
            if (network == null)
            {
                Welcome();
                return;
            }
            var contents = new GUIContent[Tabs.Length];
            for (int i = 0; i < Tabs.Length; i++) contents[i] = VDGui.Icon(TabIcons[i], Tabs[i], TabHelp[i]);
            int nt = VDGui.Tabs(tab, contents);
            if (nt != tab) { tab = nt; scroll = Vector2.zero; }
            if (VDGui.Help)
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(8f);
                    GUILayout.Label(TabHelp[tab], VDGui.MutedWrap);
                }
            PreviewCard();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            switch (tab)
            {
                case 0: LanesTab(); break;
                case 1: CarsTab(); break;
                case 2: SignalsTab(); break;
                case 3: VehiclesTab(); break;
                default: BuildTab(); break;
            }
            ResultCard();
            GUILayout.Space(6f);
            EditorGUILayout.EndScrollView();
            Footer();
        }

        void Header()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("Network", EditorStyles.miniLabel, GUILayout.Width(48f));
                EditorGUI.BeginChangeCheck();
                var net = (VertexDriveNetwork)EditorGUILayout.ObjectField(network, typeof(VertexDriveNetwork), false, GUILayout.MinWidth(150f));
                if (EditorGUI.EndChangeCheck()) SetNetwork(net);
                if (GUILayout.Button(new GUIContent("New...", "Create a new traffic network (and a vehicle set with the classic kinds beside it)."), EditorStyles.toolbarButton, GUILayout.Width(46f))) NewNetwork();
                GUILayout.FlexibleSpace();
                bool help = GUILayout.Toggle(VDGui.Help, VDGui.Icon("_Help", VDGui.IconTexture("_Help") != null ? "" : "?", "Show or hide the explanations under the titles."), EditorStyles.toolbarButton, GUILayout.Width(26f));
                if (help != VDGui.Help) VDGui.Help = help;
            }
        }

        void Welcome()
        {
            GUILayout.Space(10f);
            using (new VDGui.Card("OTT Vertex Drive", null, "LineRenderer Icon"))
            {
                GUILayout.Label("Vertex-shader traffic: every vehicle of a network is baked into one mesh, and its vertex shader moves them along their lanes, the same for every player. No Udon per car.", VDGui.Value);
                GUILayout.Space(6f);
                GUILayout.Label("<b>1</b>  Pick a network above, or create one.\n<b>2</b>  Lanes: draw the paths in the Scene view.\n<b>3</b>  Cars: fill the lanes with vehicles.\n<b>4</b>  Signals: lights where lanes cross.\n<b>5</b>  Build: bake the mesh.", VDGui.Value);
                GUILayout.Space(8f);
                if (VDGui.Primary(new GUIContent("Create a new network...", "A network asset, its vehicle set and where its mesh goes."))) NewNetwork();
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

        static readonly float[] Speeds = { 0.25f, 1f, 4f, 16f };
        static readonly string[] SpeedNames = { "x 1/4", "x 1", "x 4", "x 16" };
        static readonly string[] ColourNames = { "Type", "Speed", "Height", "Signals" };

        void PlayButton()
        {
            var c = VDGui.Icon(playing ? "PauseButton" : "PlayButton", "", playing ? "Pause the preview" : "Play the preview");
            if (c.image == null) c.text = playing ? "||" : ">";
            if (GUILayout.Button(c, EditorStyles.miniButton, GUILayout.Width(28f))) { playing = !playing; lastTick = EditorApplication.timeSinceStartup; }
        }

        void PreviewCard()
        {
            void Right()
            {
                PlayButton();
                GUILayout.Label(string.Format(CI, "t {0:F1} s", previewTime), VDGui.MutedLabel, GUILayout.Width(64f));
            }
            using (var card = new VDGui.Card("Preview", "Scrub the traffic clock: the Scene view shows every vehicle where the shader will draw it at that moment.", "SceneViewCamera", Right, "preview"))
            {
                if (!card.Open) return;
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(new GUIContent("Time", "Seconds on the traffic clock (it repeats every " + VDMotion.ClockPeriod.ToString("F0", CI) + " s)."), GUILayout.Width(52f));
                    EditorGUI.BeginChangeCheck();
                    previewTime = GUILayout.HorizontalSlider(previewTime, 0f, VDMotion.ClockPeriod, GUILayout.MinWidth(80f));
                    previewTime = EditorGUILayout.FloatField(previewTime, GUILayout.Width(52f));
                    if (EditorGUI.EndChangeCheck()) { previewTime = Mathf.Clamp(previewTime, 0f, VDMotion.ClockPeriod); if (driveRenderer) DriveRenderer(); SceneView.RepaintAll(); }
                    GUILayout.Label("s", GUILayout.Width(10f));
                    int sp = Array.IndexOf(Speeds, playSpeed);
                    sp = EditorGUILayout.Popup(Mathf.Max(sp, 0), SpeedNames, GUILayout.Width(52f));
                    playSpeed = Speeds[sp];
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(new GUIContent("Show cars", "Which lanes show their vehicles in the Scene view."), GUILayout.Width(66f));
                    showCars = (CarPreview)VDGui.Segments((int)showCars, new[] { "None", "Selected", "All" },
                        new[] { "Lanes only", "Only the cars of the selected lanes", "Every car of the shown lanes" }, GUILayout.MinWidth(150f));
                    GUILayout.Space(8f);
                    GUILayout.Label(new GUIContent("Colour", "How the lanes are coloured in the Scene view."), GUILayout.Width(44f));
                    EditorGUI.BeginChangeCheck();
                    colourMode = (ColourMode)EditorGUILayout.Popup((int)colourMode, ColourNames, GUILayout.MinWidth(70f));
                    if (EditorGUI.EndChangeCheck()) SceneView.RepaintAll();
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(new GUIContent("Density", "The share of the traffic shown, as the materials' Traffic Density does it (cars are thinned evenly per lane)."), GUILayout.Width(52f));
                    EditorGUI.BeginChangeCheck();
                    previewDensity = GUILayout.HorizontalSlider(previewDensity, 0f, 1f, GUILayout.MinWidth(60f));
                    GUILayout.Label(Mathf.RoundToInt(previewDensity * 100f) + " %", GUILayout.Width(40f));
                    bool drive = GUILayout.Toggle(driveRenderer, new GUIContent("Freeze the real traffic here",
                        "Hold the rendered traffic at this time and density, so the boxes of the preview and the real vehicles line up (a MaterialPropertyBlock on the network's renderer, never saved)."), EditorStyles.miniButton, GUILayout.Width(168f));
                    if (EditorGUI.EndChangeCheck())
                    {
                        if (drive != driveRenderer) { driveRenderer = drive; if (!drive) StopDriving(); }
                        if (driveRenderer) DriveRenderer();
                        SceneView.RepaintAll();
                    }
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(new GUIContent("Heights", "Only lanes between these heights are listed and drawn (m)."), GUILayout.Width(52f));
                    var ext = AltitudeExtent(network);
                    float lo = Mathf.Floor(ext.x - 10f), hi = Mathf.Ceil(ext.y + 10f);
                    EditorGUI.BeginChangeCheck();
                    float a = altitudeRange.x, b = altitudeRange.y;
                    a = EditorGUILayout.FloatField(a, GUILayout.Width(44f));
                    EditorGUILayout.MinMaxSlider(ref a, ref b, Mathf.Min(lo, a), Mathf.Max(hi, b), GUILayout.MinWidth(60f));
                    b = EditorGUILayout.FloatField(b, GUILayout.Width(44f));
                    if (EditorGUI.EndChangeCheck()) { altitudeRange = new Vector2(Mathf.Round(a), Mathf.Round(b)); SceneView.RepaintAll(); }
                    if (GUILayout.Button(new GUIContent("All", "Show every height."), EditorStyles.miniButton, GUILayout.Width(32f)))
                    {
                        altitudeRange = new Vector2(Mathf.Floor(ext.x - 1f), Mathf.Ceil(ext.y + 1f));
                        SceneView.RepaintAll();
                    }
                }
            }
        }

        void ResultCard()
        {
            if (string.IsNullOrEmpty(report)) return;
            void Right()
            {
                if (GUILayout.Button(new GUIContent("Copy", "Copy the whole result."), EditorStyles.miniButton, GUILayout.Width(44f))) EditorGUIUtility.systemCopyBuffer = report;
                if (GUILayout.Button(new GUIContent("Clear", "Hide this result."), EditorStyles.miniButton, GUILayout.Width(44f))) { report = ""; Repaint(); }
            }
            using (new VDGui.Card("Last result", null, "console.infoicon.sml", Right))
            {
                var lines = report.Split('\n');
                string text = lines.Length > 40 ? string.Join("\n", lines.Take(40)) + "\n... (" + (lines.Length - 40) + " more lines: Copy)" : report;
                GUILayout.Label(text, EditorStyles.wordWrappedMiniLabel);
            }
        }

        void Footer()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                VDGui.Chip(network.lanes.Count + (network.lanes.Count == 1 ? " lane" : " lanes"));
                VDGui.Chip(network.CarCount + (network.CarCount == 1 ? " vehicle" : " vehicles"));
                VDGui.Chip(network.intersections.Count + (network.intersections.Count == 1 ? " intersection" : " intersections"));
                if (selected.Count > 0) VDGui.Chip(selected.Count + " selected", VDGui.Accent);
                GUILayout.FlexibleSpace();
                var view = SceneView.lastActiveSceneView;
                if (view != null && !view.drawGizmos)
                    VDGui.Chip("lanes hidden: Scene view gizmos are off", VDGui.Warn, "The planner draws like a gizmo: turn on the Scene view's Gizmos button to see and pick lanes.");
            }
        }

        // ------------------------------------------------------------------ field helpers: record, set, mark changed

        void F(string label, float v, Action<float> set, string tip = null)
        {
            EditorGUI.BeginChangeCheck();
            float n = EditorGUILayout.FloatField(new GUIContent(label, tip), v);
            if (EditorGUI.EndChangeCheck()) { Record(label); set(n); Changed(); }
        }
        void S(string label, float v, float min, float max, Action<float> set, string tip = null)
        {
            EditorGUI.BeginChangeCheck();
            float n = EditorGUILayout.Slider(new GUIContent(label, tip), v, min, max);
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

        static string ScenePath(Transform t)
        {
            string p = t.name;
            while (t.parent != null) { t = t.parent; p = t.name + "/" + p; }
            return p;
        }
    }
}
