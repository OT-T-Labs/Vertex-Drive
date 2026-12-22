// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// Model bodies for the vehicle set (see VertexDriveVehicleSet.cs). The vehicles a network can field: kinds (what the planner assigns to lanes), each with body variants picked per car
// from its seed, plus the palettes and the paint variety rules. A variant's body is either one of the package's
// procedural bodies (VDBodies, by id) or a model asset (a body pulled back from Blender, or any mesh converted to one).

using System;
using System.Collections.Generic;
using UnityEngine;

namespace OTTLabs.VertexDrive
{
    [Serializable]
    public class VDModelLight
    {
        public Vector3 position;
        [Tooltip("Glow kind: 0 head, 1 tail, 2 steady, 3 nav blink, 4 strobe, 5 police, 8 thruster.")]
        public int kind;
        public float size = 0.4f;
        public Color color = Color.white;
        [Tooltip("+1 front (head lights), -1 rear (tail lights), 0 all round.")]
        public float facing;
        [Tooltip("Blink phase (0..1).")]
        public float phase;
        [Tooltip("The halo of the underglow: only on cars with the underglow flag.")]
        public bool underglow;
    }

    [Serializable]
    public class VDSlot
    {
        public string name;
        public Color color;
        public VDSlot() { }
        public VDSlot(string name, Color color) { this.name = name; this.color = color; }
    }

    /// <summary>A vehicle body as plain geometry: vertices in vehicle space (+z forward, +y up, metres), smooth normals
    /// (zero = flat shaded by the shader), part ids and colours (rgb + emission), optional texture coordinates, triangles,
    /// light sprites.</summary>
    [CreateAssetMenu(menuName = "OTT Labs/Vertex Drive/Vehicle Model", fileName = "Vehicle Model", order = 2)]
    public class VertexDriveVehicleModel : ScriptableObject
    {
        [Tooltip("Procedural body whose colour slots (paint, roof, cargo, hull, tank, glow) recolour this model per car ('' = paint, roof and glow only).")]
        public string slotBody = "";
        public Vector3[] vertices = new Vector3[0];
        public Vector3[] normals = new Vector3[0];
        public Color[] colors = new Color[0];
        public int[] parts = new int[0];
        [Tooltip("Optional texture coordinates per vertex: u, v and a layer value, written to uv0.yzw of the body vertices for a body shader that samples a texture (array). Empty = none.")]
        public Vector3[] uvs = new Vector3[0];
        [Tooltip("Colours changed in Blender: kept as modelled, never re-mapped per car.")]
        public bool[] fixedColors = new bool[0];
        public int[] triangles = new int[0];
        public VDModelLight[] lights = new VDModelLight[0];
        [Tooltip("The slot colours of the look the body was exported with: matching colours are re-mapped per car.")]
        public List<VDSlot> referenceSlots = new List<VDSlot>();
        [TextArea] public string source = "";
    }
}
