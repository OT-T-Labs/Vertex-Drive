// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// The planner's Signals tab: the timing (with a picture of one cycle), the queue model, the crossing rule, the three
// steps detect / simulate / verify, and the intersections.

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public partial class VertexDrivePlanner
    {
        static Color LampGreen => new Color(0.25f, 0.78f, 0.4f);
        static Color LampAmber => new Color(0.98f, 0.72f, 0.2f);
        static Color LampRed => new Color(0.86f, 0.27f, 0.25f);

        void SignalsTab()
        {
            var s = network.signals;
            StepsCard();

            using (var card = new VDGui.Card("Timing", "One cycle is shared by every intersection and split between its phases (the groups of lanes that may go together). Each phase gets green, then amber, then a moment of red for everyone.", "Light Icon", null, "sig.timing"))
            if (card.Open)
            {
                F("Cycle (s)", s.cycle, v => s.cycle = Mathf.Max(10f, v), "One full round of all phases. Keep it a divisor of the " + VDMotion.ClockPeriod.ToString("F0", CI) + " s traffic clock.");
                F("Amber (s)", s.amber, v => s.amber = Mathf.Max(0f, v));
                F("All red (s)", s.allRed, v => s.allRed = Mathf.Max(0f, v), "Every light red between two phases: the crossing clears.");
                F("Reaction (s)", s.react, v => s.react = Mathf.Max(0f, v), "The first car pulls away this long after its light turns green.");
                if (Mathf.Abs(VDMotion.ClockPeriod / s.cycle - Mathf.Round(VDMotion.ClockPeriod / s.cycle)) > 1e-3f)
                    EditorGUILayout.HelpBox(string.Format(CI, "{0:F0} s does not divide the {1:F0} s traffic clock: the signals would jump when the clock wraps.", s.cycle, VDMotion.ClockPeriod), MessageType.Warning);
                GUILayout.Space(4f);
                int phases = network.intersections.Count > 0 ? Mathf.Clamp(network.intersections.Max(x => x.phases), 2, 4) : 2;
                VDGui.Sub("One cycle with " + phases + " phases");
                float slot = s.cycle / phases;
                float green = Mathf.Max(slot - s.amber - s.allRed, 0f);
                for (int p = 0; p < phases; p++)
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Label("Phase " + (p + 1), VDGui.MutedLabel, GUILayout.Width(52f));
                        var parts = new List<(float, Color, string)>();
                        if (p > 0) parts.Add((slot * p, LampRed, ""));
                        parts.Add((green, LampGreen, green.ToString("F0", CI) + " s"));
                        parts.Add((s.amber, LampAmber, ""));
                        parts.Add((s.cycle - slot * p - green - s.amber, LampRed, ""));
                        VDGui.SegmentBar(12f, parts);
                    }
                VDGui.Explain(string.Format(CI, "Each phase is green for {0:F1} s of every {1:F0} s.", green, s.cycle));
            }

            using (var card = new VDGui.Card("Queues", "How the simulated cars stop and go at a red light. The defaults follow real traffic.", null, null, "sig.queues"))
            if (card.Open)
            {
                F("Driver lag (s)", s.tau, v => s.tau = Mathf.Max(0.1f, v), "How long each car waits after the car ahead starts to move (Newell's time shift, tau).");
                F("Gap when stopped (m)", s.gap, v => s.gap = Mathf.Max(0.5f, v), "Bumper-to-bumper distance of cars standing in a queue (jam gap).");
                F("Stop line set-back (m)", s.clear, v => s.clear = Mathf.Max(0f, v), "How far before the crossing the first car stops.");
                S("Traffic load", s.load, 0.05f, 0.95f, v => s.load = Mathf.Clamp(v, 0.05f, 0.95f), "A lane's flow is capped at this share of what its green can pass: 0.6 = queues clear within each green with room to spare.");
                S("Minimum load", s.loadMin, 0.05f, Mathf.Max(0.05f, s.load), v => s.loadMin = Mathf.Clamp(v, 0.05f, s.load), "The lightest a signalled lane gets.");
                I("Seed", s.seed, v => s.seed = v, "Another seed draws other signal offsets and car spacings.");
            }

            using (var card = new VDGui.Card("When lanes need signals", "The crossing rule: which crossings count, and which crossings form one intersection.", null, null, "sig.rule", false))
            if (card.Open)
            {
                F("Same level within (m)", s.levelTolerance, v => s.levelTolerance = Mathf.Max(1f, v), "Straight flat lanes that cross closer than this in height must be signalled together.");
                F("One intersection within (m)", s.clusterRadius, v => s.clusterRadius = Mathf.Max(5f, v), "Crossings closer together than this form one intersection.");
                I("Lanes per intersection (max)", s.maxLanes, v => s.maxLanes = Mathf.Max(2, v));
                I("Roads per intersection (max)", s.maxCorridors, v => s.maxCorridors = Mathf.Max(2, v), "Corridors: both directions of a road count as one.");
                F("Between intersections on a lane (m)", s.shareGap, v => s.shareGap = Mathf.Max(0f, v), "Two intersections on one lane must be at least this far apart.");
                F("Between intersections on a level (m)", s.levelGap, v => s.levelGap = Mathf.Max(0f, v));
                F("Away from line ends (m)", s.endMargin, v => s.endMargin = Mathf.Max(0f, v), "Crossings at least this far inside a line (its 150 m fade plus room for a queue).");
            }

            var inters = network.intersections;
            using (new VDGui.Card("Intersections", inters.Count == 0 ? "None yet: run Simulate signals." : "Show selects the lanes of an intersection and frames it.", null, () => VDGui.Chip(inters.Count.ToString(CI))))
            {
                for (int i = 0; i < inters.Count; i++)
                {
                    var it = inters[i];
                    var r = EditorGUILayout.BeginHorizontal(GUILayout.MinHeight(20f));
                    VDGui.RowBackground(r, i, false, false);
                    GUILayout.Label(string.Format(CI, "#{0}", it.id), EditorStyles.boldLabel, GUILayout.Width(28f));
                    GUILayout.Label(string.Format(CI, "({0:F0}, {1:F0}, {2:F0})", it.centre.x, it.centre.y, it.centre.z), GUILayout.Width(110f));
                    VDGui.Chip(it.phases + " phases");
                    GUILayout.Label(string.Join(", ", it.approaches.Select(a => { var ln = network.LaneById(a.lane); return (ln != null ? ln.name : "?") + " (queue " + a.queue.ToString("F0", CI) + " m)"; })), VDGui.MutedWrap);
                    if (GUILayout.Button(VDGui.Icon("ViewToolZoom", "Show", "Select its lanes and frame it in the Scene view."), EditorStyles.miniButton, GUILayout.Width(58f)))
                    {
                        selected = it.approaches.Select(a => a.lane).Where(id => network.LaneById(id) != null).ToList();
                        primaryLane = selected.Count > 0 ? selected[0] : -1;
                        if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.Frame(new Bounds(VDSceneTool.LaneMatrix(network).MultiplyPoint3x4(it.centre), Vector3.one * 90f), false);
                        SceneView.RepaintAll();
                    }
                    EditorGUILayout.EndHorizontal();
                }
            }
        }

        void StepsCard()
        {
            int signalled = network.lanes.Count(l => l.enabled && l.Signalled);
            using (new VDGui.Card("Run the signals", "After changing lanes, speeds or settings: find the crossings, simulate the queues (this re-times every signalled lane and its cars), then check that no cars touch.", null,
                () => VDGui.Chip(signalled + " signalled lanes")))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (VDGui.Button(new GUIContent("1  Detect", "Find the crossings, the intersections and anything that breaks the crossing rule.")))
                    {
                        detection = VDSignals.Detect(network);
                        report = VDSignals.Report(detection);
                        SceneView.RepaintAll();
                    }
                    if (VDGui.Primary(new GUIContent("2  Simulate signals", "Re-time every signalled lane: lap period, stop lines, a periodic schedule of cars and their stops.")))
                    {
                        Record("Simulate signals");
                        report = VDSignals.Simulate(network);
                        detection = VDSignals.Detect(network);
                        Changed();
                    }
                    if (VDGui.Button(new GUIContent("3  Verify gaps", "Replay the signalled lanes as the shader does and report the smallest bumper gaps.")))
                        report = VDSignals.VerifyGaps(network);
                }
                if (detection != null)
                {
                    GUILayout.Space(3f);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        VDGui.Chip(detection.crossings.Count + " crossings");
                        VDGui.Chip(detection.clusters.Count + " intersections");
                        VDGui.Chip(detection.problems.Count + " problems", detection.problems.Count > 0 ? VDGui.Warn : VDGui.Ok);
                        GUILayout.FlexibleSpace();
                    }
                    foreach (var p in detection.problems) EditorGUILayout.HelpBox(p, MessageType.Warning);
                    if (detection.problemLanes.Count > 0 && GUILayout.Button("Select the lanes with problems", EditorStyles.miniButton))
                    {
                        selected = detection.problemLanes.Select(x => x.id).ToList();
                        primaryLane = selected.Count > 0 ? selected[0] : -1;
                        Frame(SelectedLanes());
                    }
                }
            }
        }
    }
}
