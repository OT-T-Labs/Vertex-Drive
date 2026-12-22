// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// The planner's Build tab: check and build (with the issues found), then where the mesh goes and how it is drawn, export
// and import, speed rules, clearance and dock planning.

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public partial class VertexDrivePlanner
    {
        void BuildTab()
        {
            var b = network.build;
            BuildCard();

            using (var card = new VDGui.Card("Output", "Where the build writes the mesh and which scene object draws it. The lanes live in that object's space.", "MeshRenderer Icon", null, "build.output"))
            if (card.Open)
            {
                T("Mesh asset", b.meshPath, v => b.meshPath = v, "The mesh asset the build (re)fills in place.");
                T("Mesh name", b.meshName, v => b.meshName = v, "Empty = the network's name.");
                using (new EditorGUILayout.HorizontalScope())
                {
                    T("Renderer (scene path)", b.rendererPath, v => b.rendererPath = v, "Scene path of the object that draws the mesh; the build creates it when it is missing.");
                    if (GUILayout.Button(new GUIContent("Selected", "Use the selected scene object."), EditorStyles.miniButton, GUILayout.Width(60f)) && Selection.activeGameObject != null)
                    {
                        Record("Renderer"); b.rendererPath = ScenePath(Selection.activeGameObject.transform); Changed();
                    }
                }
                bool exists = !string.IsNullOrEmpty(b.rendererPath) && VDBuild.FindScenePath(b.rendererPath) != null;
                VDGui.Explain(exists ? "The renderer is in the open scene." : "The renderer is not in the open scene: the build creates it.");
            }

            var so = new SerializedObject(network);
            so.Update();
            using (var card = new VDGui.Card("Rendering", "The materials of a new renderer, the volume the traffic moves through, and how the traffic density thins it.", null, null, "build.rendering", false))
            {
                if (card.Open)
                {
                    EditorGUILayout.PropertyField(so.FindProperty("build.materials"), new GUIContent("Materials (new renderer)", "Body material, then glow material(s), for a renderer the build creates. An existing renderer keeps its materials."), true);
                    EditorGUILayout.PropertyField(so.FindProperty("build.previewRenderers"), new GUIContent("Also driven by the preview", "Other renderers that run on the same clock (lane lights) and follow the Preview's time when it freezes the traffic."), true);
                    EditorGUILayout.PropertyField(so.FindProperty("build.boundsCentre"), new GUIContent("Bounds centre"));
                    EditorGUILayout.PropertyField(so.FindProperty("build.boundsSize"), new GUIContent("Bounds size", "The whole volume the traffic moves through (the vertices sit around the origin, the shader moves them): too small and the traffic vanishes when its origin leaves the view."));
                    EditorGUILayout.PropertyField(so.FindProperty("build.densityRanks"), new GUIContent("Thin by traffic density", "Each car gets a rank, and the materials' Traffic Density shows the cars below it. Off: every car is always shown (parked cars, a showroom)."));
                    EditorGUILayout.PropertyField(so.FindProperty("build.signalledRankScale"), new GUIContent("Signalled lanes from", "Signalled lanes keep their cars below this rank, so their queues show at every density above it."));
                }
            }
            using (var card = new VDGui.Card("Export and import", "The planner JSON (lanes, cars, signals) and the parking JSON, for tools outside Unity and for round trips.", null, null, "build.export", false))
            {
                if (card.Open)
                {
                    EditorGUILayout.PropertyField(so.FindProperty("build.exportJsonPath"), new GUIContent("Export JSON on build", "Written on every build ('' = none): read by lane lights, sound and audit tools."));
                    EditorGUILayout.PropertyField(so.FindProperty("build.exportFormat"), new GUIContent("Export format"));
                    EditorGUILayout.PropertyField(so.FindProperty("companions"), new GUIContent("Companion networks", "Other networks drawn faintly in the Scene view and kept clear of by the dock planner."), true);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("Export JSON...", EditorStyles.miniButton))
                        {
                            string p = EditorUtility.SaveFilePanel("Export lanes", "", network.name + ".json", "json");
                            if (!string.IsNullOrEmpty(p)) report = VDJson.Export(network, p);
                        }
                        if (GUILayout.Button(new GUIContent("Import planner JSON...", "Replace the lanes, cars and intersections (locked lanes stay)."), EditorStyles.miniButton))
                        {
                            string p = EditorUtility.OpenFilePanel("Planner JSON", "", "json");
                            if (!string.IsNullOrEmpty(p) && EditorUtility.DisplayDialog("Import", "Replace every lane and car of " + network.name + "?", "Replace", "Cancel"))
                            { report = VDJson.ImportLanes(network, p); selected.Clear(); primaryLane = -1; Changed(); }
                        }
                        if (GUILayout.Button(new GUIContent("Import parking JSON...", "Parked cars become motionless hover lanes, landing cars dock lanes."), EditorStyles.miniButton))
                        {
                            string p = EditorUtility.OpenFilePanel("Parking JSON", "", "json");
                            if (!string.IsNullOrEmpty(p) && EditorUtility.DisplayDialog("Import", "Replace every lane and car of " + network.name + "?", "Replace", "Cancel"))
                            { report = VDJson.ImportParking(network, p); selected.Clear(); primaryLane = -1; Changed(); }
                        }
                    }
                }
            }
            using (var card = new VDGui.Card("Speed rules", "Lane speed = its base speed x every rule that matches (by height, top of a stack ...). Signalled lanes keep theirs.", null,
                () => VDGui.Chip(network.speedRules.Count.ToString(CI)), "build.speed", false))
            {
                if (card.Open)
                {
                    EditorGUILayout.PropertyField(so.FindProperty("speedRules"), new GUIContent("Rules"), true);
                    if (GUILayout.Button(new GUIContent("Apply speed rules", "Recompute every lane's speed from its base speed and the rules."), EditorStyles.miniButton))
                    {
                        so.ApplyModifiedProperties();
                        Record("Speed rules"); report = VDFleets.ApplySpeedRules(network); Changed();
                    }
                }
            }
            using (var card = new VDGui.Card("Clearance", "What the cars must not touch: scene objects whose meshes Check clearance tests every lane against, and the size of a car's envelope.", null,
                () => VDGui.Chip((network.clearance.obstacleRoots?.Length ?? 0) + " obstacles"), "build.clearance", false))
            {
                if (card.Open)
                {
                    EditorGUILayout.PropertyField(so.FindProperty("clearance"), new GUIContent("Clearance"), true);
                    if (GUILayout.Button(new GUIContent("Add the selected object as an obstacle", "Its meshes (children included) are tested by Check clearance."), EditorStyles.miniButton) && Selection.activeGameObject != null)
                    {
                        so.ApplyModifiedProperties();
                        Record("Obstacle");
                        var list = new List<string>(network.clearance.obstacleRoots ?? new string[0]) { ScenePath(Selection.activeGameObject.transform) };
                        network.clearance.obstacleRoots = list.Distinct().ToArray();
                        Changed();
                        so.Update();
                    }
                }
            }
            using (var card = new VDGui.Card("Dock planning", "How Plan approach looks for a clear way in for a landing car.", null, null, "build.docks", false))
            {
                if (card.Open) EditorGUILayout.PropertyField(so.FindProperty("docks"), new GUIContent("Approach planner"), true);
            }
            so.ApplyModifiedProperties();
        }

        void BuildCard()
        {
            int errors = issues.Count(i => i.severity == VDSeverity.Error), warnings = issues.Count(i => i.severity == VDSeverity.Warning), notes = issues.Count - errors - warnings;
            void Right()
            {
                if (issues.Count == 0) return;
                VDGui.Chip(errors + " errors", errors > 0 ? VDGui.Danger : VDGui.Ok);
                VDGui.Chip(warnings + " warnings", warnings > 0 ? VDGui.Warn : VDGui.Ok);
                if (notes > 0) VDGui.Chip(notes + " notes");
            }
            using (new VDGui.Card("Check and build", "Validate checks lanes, speeds, timings and the crossing rule; Check clearance sweeps every lane against the obstacles (slow on big cities). Build bakes the mesh the vertex shader drives.", "MeshRenderer Icon", Right))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (VDGui.Button(new GUIContent("1  Validate", "Lanes, speeds, dock timings, cars, lap periods against the clock, the crossing rule, unsignalled intersections.")))
                    { issues = VDValidation.Run(network); report = VDValidation.Report(issues); }
                    if (VDGui.Button(new GUIContent("2  Check clearance", "Sweep every lane's car envelope against the obstacle meshes (the Clearance card).")))
                    {
                        try
                        {
                            issues = VDValidation.Clearance(network, network.clearance, p => EditorUtility.DisplayProgressBar("Vertex Drive", "Clearance", p));
                            report = VDValidation.Report(issues);
                        }
                        finally { EditorUtility.ClearProgressBar(); }
                    }
                    if (VDGui.Primary(new GUIContent("Build mesh", "Bake every enabled lane's cars into the mesh and its lane data, bind the materials, create or update the renderer.")))
                    {
                        report = VDBuild.Build(network);
                        if (driveRenderer) DriveRenderer();
                    }
                }
                if (issues.Count > 0) GUILayout.Space(3f);
                int shown = 0;
                foreach (var i in issues.OrderBy(x => x.severity == VDSeverity.Error ? 0 : x.severity == VDSeverity.Warning ? 1 : 2))
                {
                    if (shown++ >= 60) { GUILayout.Label((issues.Count - 60) + " more in the result below.", VDGui.MutedWrap); break; }
                    var r = EditorGUILayout.BeginHorizontal(GUILayout.MinHeight(18f));
                    VDGui.RowBackground(r, shown, false, false);
                    var icon = i.severity == VDSeverity.Error ? "console.erroricon.sml" : (i.severity == VDSeverity.Warning ? "console.warnicon.sml" : "console.infoicon.sml");
                    GUILayout.Label(VDGui.IconTexture(icon), GUILayout.Width(18f), GUILayout.Height(16f));
                    GUILayout.Label((i.lane != null ? "<b>" + i.lane.name + "</b>  " : "") + i.message, VDGui.Value);
                    if ((i.lane != null || i.hasWhere) && GUILayout.Button(VDGui.Icon("ViewToolZoom", "Show", "Select the lane and frame the place in the Scene view."), EditorStyles.miniButton, GUILayout.Width(58f)))
                    {
                        if (i.lane != null) SelectLane(i.lane.id, false);
                        if (i.hasWhere && SceneView.lastActiveSceneView != null)
                            SceneView.lastActiveSceneView.Frame(new Bounds(VDSceneTool.LaneMatrix(network).MultiplyPoint3x4(i.where), Vector3.one * 60f), false);
                        else Frame(SelectedLanes());
                    }
                    EditorGUILayout.EndHorizontal();
                }
            }
        }
    }
}
