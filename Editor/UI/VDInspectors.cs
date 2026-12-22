// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// Inspectors of the Vertex Drive assets: a summary and the way into the planner; the raw fields stay one foldout away.

using System.Linq;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    public static class VDPackage
    {
        public const string Name = "de.ott-labs.ott-vertex-drive";
        public const string Root = "Packages/" + Name;
    }

    [CustomEditor(typeof(VertexDriveNetwork))]
    public class VertexDriveNetworkEditor : Editor
    {
        bool raw;

        public override void OnInspectorGUI()
        {
            var net = (VertexDriveNetwork)target;
            if (GUILayout.Button("Open in the Vertex Drive planner", GUILayout.Height(28f))) VertexDrivePlanner.Open(net);
            EditorGUILayout.Space(4f);
            int signalled = net.lanes.Count(l => l.enabled && l.Signalled);
            EditorGUILayout.LabelField("Lanes", net.lanes.Count + " (" + string.Join(", ", net.lanes.GroupBy(l => l.type).Select(g => g.Count() + " " + g.Key.ToString().ToLowerInvariant())) + ")");
            EditorGUILayout.LabelField("Cars", net.CarCount.ToString());
            EditorGUILayout.LabelField("Signals", net.intersections.Count + " intersections, " + signalled + " signalled lanes");
            EditorGUILayout.LabelField("Vehicle set", net.vehicles != null ? net.vehicles.name : "-");
            EditorGUILayout.LabelField("Mesh", net.build.meshPath);
            EditorGUILayout.LabelField("Renderer", string.IsNullOrEmpty(net.build.rendererPath) ? "-" : net.build.rendererPath);
            EditorGUILayout.Space(4f);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Validate")) Debug.Log(VDValidation.Report(VDValidation.Run(net)));
                if (GUILayout.Button("Build mesh")) Debug.Log(VDBuild.Build(net));
            }
            EditorGUILayout.Space(6f);
            raw = EditorGUILayout.Foldout(raw, "Raw data (prefer the planner)", true);
            if (raw) DrawDefaultInspector();
        }
    }

    [CustomEditor(typeof(VertexDriveVehicleSet))]
    public class VertexDriveVehicleSetEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var set = (VertexDriveVehicleSet)target;
            EditorGUILayout.HelpBox("Kinds, body variants and palettes are easiest to edit in the planner's Vehicles tab.", MessageType.None);
            EditorGUILayout.LabelField("Kinds", string.Join(", ", set.kinds.Select(k => k.name + " (" + k.variants.Count + ")")), EditorStyles.wordWrappedLabel);
            if (GUILayout.Button("Refill with the classic kinds") && EditorUtility.DisplayDialog("Classic kinds", "Replace every kind, variant and palette of " + set.name + " with the classic set?", "Replace", "Cancel"))
            {
                Undo.RecordObject(set, "Classic kinds");
                VDClassic.Fill(set);
                EditorUtility.SetDirty(set);
            }
            EditorGUILayout.Space(4f);
            DrawDefaultInspector();
        }
    }

    [CustomEditor(typeof(VertexDriveVehicleModel))]
    public class VertexDriveVehicleModelEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var m = (VertexDriveVehicleModel)target;
            EditorGUILayout.LabelField("Geometry", m.vertices.Length + " vertices, " + m.triangles.Length / 3 + " triangles, " + (m.lights?.Length ?? 0) + " lights");
            EditorGUILayout.LabelField("Recoloured per car", string.Join(", ", m.referenceSlots.Select(s => s.name)) + (string.IsNullOrEmpty(m.slotBody) ? "" : "  (slots of " + m.slotBody + ")"));
            int fixedCount = m.fixedColors != null ? m.fixedColors.Count(f => f) : 0;
            if (fixedCount > 0) EditorGUILayout.LabelField("Kept as modelled", fixedCount + " vertices");
            if (!string.IsNullOrEmpty(m.source)) EditorGUILayout.LabelField("Source", m.source, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("slotBody"));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
