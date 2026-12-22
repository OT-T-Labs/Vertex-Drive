// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// The planner's Vehicles tab: the vehicle set, its kinds and their bodies (procedural or model, how often each), palettes
// and paint variety, the showroom and the Blender round trip.

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public partial class VertexDrivePlanner
    {
        Vector3 showroomAt = new Vector3(0f, 30f, -60f);

        // the shares of a kind's bodies are cumulative (upTo, in list order); bodies with upTo < 0 are never picked by a seed
        static float PrevUpTo(VDKind kd, int v)
        {
            float prev = 0f;
            for (int i = 1; i < v; i++) if (kd.variants[i].upTo >= 0f) prev = kd.variants[i].upTo;
            return prev;
        }

        static float LastUpTo(VDKind kd) => PrevUpTo(kd, kd.variants.Count);

        void VehiclesTab()
        {
            VertexDriveVehicleSet set;
            using (new VDGui.Card("Vehicle set", "The asset that holds the kinds, their bodies and the palettes. Several networks can share one.", "Prefab Icon"))
            {
                EditorGUI.BeginChangeCheck();
                set = (VertexDriveVehicleSet)EditorGUILayout.ObjectField("Vehicle set", network.vehicles, typeof(VertexDriveVehicleSet), false);
                if (EditorGUI.EndChangeCheck()) { Record("Vehicle set"); network.vehicles = set; VDSceneTool.ClearSizeCache(); Changed(); }
                if (set == null)
                {
                    if (VDGui.Primary(new GUIContent("New vehicle set with the classic kinds...", "Spinners, sedans, taxis, vans, buses, police, drones, the blimp and far light cars.")))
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
                VDGui.Info("Kinds", set.kinds.Count + " kinds, " + set.kinds.Sum(k => k.variants.Count) + " bodies");
            }
            void RecordSet(string what) => Undo.RecordObject(set, what);
            void SetChanged() { EditorUtility.SetDirty(set); VDSceneTool.ClearSizeCache(); SceneView.RepaintAll(); }

            for (int k = 0; k < set.kinds.Count; k++)
            {
                var kd = set.kinds[k];
                int kk = k;
                void Right()
                {
                    VDGui.Chip(kd.variants.Count + (kd.variants.Count == 1 ? " body" : " bodies"));
                    if (kd.keepLivery) VDGui.Chip("own livery", VDGui.Muted);
                }
                using (var card = new VDGui.Card(k + "  " + kd.name, null, null, Right, "kind." + set.GetInstanceID() + "." + k, false))
                {
                    if (!card.Open) continue;
                    VDGui.Sub("Behaviour");
                    EditorGUI.BeginChangeCheck();
                    string nm = EditorGUILayout.TextField("Name", kd.name);
                    bool keep = EditorGUILayout.Toggle(new GUIContent("Keep its livery", "No paint variety: the car keeps its paint (taxis, police, the blimp)."), kd.keepLivery);
                    bool roof = EditorGUILayout.Toggle(new GUIContent("Roof is paint", "The roof is painted like the body."), kd.roofIsPaint);
                    bool always = EditorGUILayout.Toggle(new GUIContent("Always shown", "Shown at every traffic density (the blimp)."), kd.alwaysShown);
                    bool audible = EditorGUILayout.Toggle(new GUIContent("Has an engine sound", "For ambience tools (drones, the blimp and far light cars usually have none)."), kd.audible);
                    var liv = EditorGUILayout.ColorField(new GUIContent("Livery", "A fixed paint when populating (alpha 0 = drawn from the palette)."), kd.livery);
                    float bank = EditorGUILayout.Slider(new GUIContent("Bank in loops", "How much it leans in a loop's corners: 1 full, 0.35 a bus, -1 none."), kd.bankScale, -1f, 1f);
                    float ug = EditorGUILayout.Slider(new GUIContent("Underglow chance", "Share of cars with underglow when populating."), kd.underglowChance, 0f, 1f);
                    float bc = EditorGUILayout.Slider(new GUIContent("Beam chance", "Share of cars with head light beams when populating."), kd.beamChance, 0f, 1f);
                    var ext = EditorGUILayout.Vector2Field(new GUIContent("Length front / rear (m)", "Body extent along the lane from the car's origin: how close cars stand in a signal queue."), kd.extent);
                    if (EditorGUI.EndChangeCheck())
                    {
                        RecordSet("Edit kind");
                        kd.name = nm; kd.keepLivery = keep; kd.roofIsPaint = roof; kd.alwaysShown = always; kd.audible = audible; kd.livery = liv; kd.bankScale = bank;
                        kd.underglowChance = ug; kd.beamChance = bc; kd.extent = ext;
                        SetChanged();
                    }
                    if (GUILayout.Button(new GUIContent("Measure the length from the bodies", "Set front / rear from the kind's bodies (long bodies left out)."), EditorStyles.miniButton))
                    {
                        RecordSet("Measure");
                        var m = VDBuild.MeasureKind(set, kk);
                        kd.extent = new Vector2(Mathf.Ceil((m.x + 0.09f) * 100f) / 100f, Mathf.Floor(m.y * 100f) / 100f);
                        SetChanged();
                    }

                    VDGui.Sub("Bodies", "Each car of this kind gets one body, picked from its seed by these shares (the first body takes the rest). Long bodies only run on free lanes, never in a queue or a bay.");
                    var shares = new List<(float, Color, string)>();
                    float lastUpTo = LastUpTo(kd);
                    for (int v = 0; v < kd.variants.Count; v++)
                    {
                        if (v > 0 && kd.variants[v].upTo < 0f) continue;
                        float share = v == 0 ? 1f - lastUpTo : kd.variants[v].upTo - PrevUpTo(kd, v);
                        shares.Add((Mathf.Max(share, 0f), Color.HSVToRGB(Mathf.Repeat(0.08f + v * 0.17f, 1f), 0.45f, 0.8f), kd.variants[v].name));
                    }
                    if (shares.Count > 1) VDGui.SegmentBar(14f, shares);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label("Name", VDGui.MutedLabel, GUILayout.Width(110f));
                        GUILayout.Label(new GUIContent("Share %", "How many of the kind's cars get this body (-1 = never picked by a seed: a far body or one set per car)"), VDGui.MutedLabel, GUILayout.Width(60f));
                        GUILayout.Label(new GUIContent("Long", "Longer than the kind's length: free-running lanes only"), VDGui.MutedLabel, GUILayout.Width(36f));
                        GUILayout.Label(new GUIContent("Procedural", "The built-in body, used when no model is set"), VDGui.MutedLabel, GUILayout.Width(100f));
                        GUILayout.Label(new GUIContent("Model", "A model body replaces the procedural one"), VDGui.MutedLabel);
                    }
                    for (int v = 0; v < kd.variants.Count; v++)
                    {
                        var vr = kd.variants[v];
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            EditorGUI.BeginChangeCheck();
                            string vn = EditorGUILayout.TextField(vr.name, GUILayout.Width(110f));
                            float share = v == 0 || vr.upTo < 0f ? 0f : vr.upTo - PrevUpTo(kd, v);
                            float nshare = share;
                            if (v == 0) GUILayout.Label("the rest", VDGui.MutedLabel, GUILayout.Width(60f));
                            else if (vr.upTo < 0f) GUILayout.Label(new GUIContent("per lane", "Never picked by a seed: a lane or a car sets it (far bodies, train carriages)."), VDGui.MutedLabel, GUILayout.Width(60f));
                            else nshare = EditorGUILayout.FloatField(share * 100f, GUILayout.Width(60f)) / 100f;
                            bool lg = GUILayout.Toggle(vr.longBody, new GUIContent("long", "Longer than the kind's length: free-running moving lanes only."), EditorStyles.miniButton, GUILayout.Width(36f));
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
                                    for (int q = v; q < kd.variants.Count; q++) if (kd.variants[q].upTo >= 0f) kd.variants[q].upTo = Mathf.Clamp01(kd.variants[q].upTo + delta);
                                }
                                SetChanged();
                            }
                        }
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            GUILayout.Space(14f);
                            EditorGUI.BeginChangeCheck();
                            var sc = EditorGUILayout.Vector3Field(new GUIContent("Scale", "Body scale (width, height, length) about the car's origin; measure the kind's length again afterwards."), vr.Scale);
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
                        float last = LastUpTo(kd);
                        GUILayout.Label(string.Format(CI, "{0} keeps {1:F0} %", kd.variants.Count > 0 ? kd.variants[0].name : "-", (1f - last) * 100f), VDGui.MutedLabel);
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button(VDGui.Icon("Toolbar Plus", "Body", "Add a body to this kind."), EditorStyles.miniButton, GUILayout.Width(70f)))
                        {
                            RecordSet("Add variant");
                            kd.variants.Add(new VDVariant { name = "variant", body = kd.variants.Count > 0 ? kd.variants[0].body : "sedan", upTo = Mathf.Min(1f, last + 0.1f) });
                            SetChanged();
                        }
                        if (kd.variants.Count > 1 && GUILayout.Button(VDGui.Icon("Toolbar Minus", "Last", "Remove the last body."), EditorStyles.miniButton, GUILayout.Width(64f))) { RecordSet("Remove variant"); kd.variants.RemoveAt(kd.variants.Count - 1); SetChanged(); }
                    }
                }
            }
            if (GUILayout.Button(VDGui.Icon("Toolbar Plus", "Add a kind", "A new kind with one procedural body."), EditorStyles.miniButton, GUILayout.Width(100f)))
            {
                RecordSet("Add kind");
                set.kinds.Add(new VDKind { name = "kind " + set.kinds.Count, variants = new List<VDVariant> { new VDVariant { name = "body", body = "sedan" } } });
                EditorPrefs.SetBool("OTTLabs.VertexDrive.Planner.Fold.kind." + set.GetInstanceID() + "." + (set.kinds.Count - 1), true);
                SetChanged();
            }

            using (var card = new VDGui.Card("Paint", "The colours cars are painted in when a lane is populated, and how much each car's paint varies by its seed.", null, null, "veh.paint", false))
            {
                if (card.Open)
                {
                    var so = new SerializedObject(set);
                    so.Update();
                    EditorGUILayout.PropertyField(so.FindProperty("paints"), new GUIContent("Paints", "Body colours drawn when populating."), true);
                    EditorGUILayout.PropertyField(so.FindProperty("glows"), new GUIContent("Glows", "Underglow and company band colours."), true);
                    EditorGUILayout.PropertyField(so.FindProperty("extraPaints"), new GUIContent("Extra paints", "Some cars are repainted in one of these."), true);
                    EditorGUILayout.PropertyField(so.FindProperty("extraShare"), new GUIContent("Extra paint share", "Share of cars repainted in an extra paint."));
                    EditorGUILayout.PropertyField(so.FindProperty("brightnessMin"), new GUIContent("Brightness from"));
                    EditorGUILayout.PropertyField(so.FindProperty("brightnessRange"), new GUIContent("Brightness range"));
                    EditorGUILayout.PropertyField(so.FindProperty("blackRoofUpTo"), new GUIContent("Black roofs (share)"));
                    EditorGUILayout.PropertyField(so.FindProperty("silverRoofUpTo"), new GUIContent("Silver roofs (up to)"));
                    if (so.ApplyModifiedProperties()) SceneView.RepaintAll();
                }
            }

            using (var card = new VDGui.Card("Showroom and Blender", "The showroom parks one of every kind and body in a grid, to look at them. The Blender round trip exports the bodies and brings edited ones back as models.", null, null, "veh.showroom"))
            if (card.Open)
            {
                showroomAt = EditorGUILayout.Vector3Field("Showroom at", showroomAt);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(new GUIContent("Build showroom", "One of every kind and body parked in a grid (a row per kind), every emergency bar on."), EditorStyles.miniButton))
                    {
                        report = VDBuild.Showroom(network, showroomAt.x, showroomAt.y, showroomAt.z, 7f, "").Split('|')[0];
                        if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Frame(new Bounds(showroomAt + new Vector3(20f, 0f, -55f), new Vector3(60f, 20f, 130f)), false);
                    }
                    if (GUILayout.Button("Clear showroom", EditorStyles.miniButton)) report = VDBuild.ShowroomClear(network);
                    if (GUILayout.Button(new GUIContent("Lengths report", "Every kind's body lengths."), EditorStyles.miniButton)) report = VDBuild.Extents(set);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(new GUIContent("Export bodies for Blender...", "Every kind and body as its own procedural body (JSON for Tools~/blender_vehicles_import.py)."), EditorStyles.miniButton))
                    {
                        string p = EditorUtility.SaveFilePanel("Export bodies", "", "vertex_drive_bodies.json", "json");
                        if (!string.IsNullOrEmpty(p)) report = VDBuild.ExportBodies(set, p);
                    }
                    if (GUILayout.Button(new GUIContent("Import bodies from Blender...", "Bodies edited in Blender (Tools~/blender_vehicles_pull.py) become model assets that replace their bodies."), EditorStyles.miniButton))
                    {
                        string p = EditorUtility.OpenFilePanel("Pulled bodies", "", "json");
                        if (!string.IsNullOrEmpty(p))
                        {
                            string folder = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(set)).Replace('\\', '/') + "/Bodies";
                            report = VDBuild.ImportPulledBodies(set, p, folder);
                        }
                    }
                }
            }
        }
    }
}
