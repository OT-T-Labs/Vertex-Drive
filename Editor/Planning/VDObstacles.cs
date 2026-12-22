// MIT License - Copyright (c) 2026 Cyrus Otter - see LICENSE.md
//
// Scene geometry as obstacles: every enabled mesh under the given scene paths becomes a mesh collider in a preview scene of
// its own (nothing in the open scene is touched), queried with box overlaps, box casts and rays. Used by the clearance
// check and the dock approach planner. ForNetwork places the colliders in the network's lane space (the traffic renderer's
// local space), where the lanes are. Dispose closes the preview scene.

using System;
using System.Collections.Generic;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OTTLabs.VertexDrive
{
    public sealed class VDObstacles : IDisposable
    {
        Scene scene;
        PhysicsScene physics;
        readonly Collider[] buffer = new Collider[16];
        public int Meshes { get; private set; }
        public readonly List<string> Missing = new List<string>();

        /// <summary>The network's clearance obstacles in its lane space.</summary>
        public static VDObstacles ForNetwork(VertexDriveNetwork net) =>
            new VDObstacles(net.clearance.obstacleRoots, VDSceneTool.LaneMatrix(net).inverse);

        public VDObstacles(IEnumerable<string> roots) : this(roots, Matrix4x4.identity) { }

        /// <summary>Colliders of the meshes under `roots`, placed by toSpace (world to the query space).</summary>
        public VDObstacles(IEnumerable<string> roots, Matrix4x4 toSpace)
        {
            scene = EditorSceneManager.NewPreviewScene();
            if (roots != null)
                foreach (string root in roots)
                {
                    if (string.IsNullOrEmpty(root)) continue;
                    var go = VDBuild.FindScenePath(root);
                    if (go == null) { Missing.Add(root); continue; }
                    foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                    {
                        var mr = mf.GetComponent<MeshRenderer>();
                        if (mf.sharedMesh == null || mr == null || !mr.enabled || !mf.gameObject.activeInHierarchy) continue;
                        var c = new GameObject(mf.name);
                        SceneManager.MoveGameObjectToScene(c, scene);
                        var m = toSpace * mf.transform.localToWorldMatrix;
                        c.transform.SetPositionAndRotation(m.GetColumn(3), m.rotation);
                        c.transform.localScale = m.lossyScale;
                        c.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                        Meshes++;
                    }
                }
            physics = scene.GetPhysicsScene();
            Physics.SyncTransforms();
        }

        /// <summary>Colliders overlapping the box (their names into `names` when given); 0 = clear.</summary>
        public int Overlap(Vector3 centre, Vector3 half, Quaternion rotation, HashSet<string> names = null)
        {
            int n = physics.OverlapBox(centre, half, buffer, rotation, ~0, QueryTriggerInteraction.Ignore);
            if (names != null) for (int i = 0; i < n; i++) names.Add(buffer[i].name);
            return n;
        }

        /// <summary>Distance a box can travel along dir before it touches geometry (maxDistance when it never does). A box
        /// that already overlaps at the start returns 0.</summary>
        public float FreeDistance(Vector3 centre, Vector3 half, Vector3 dir, Quaternion rotation, float maxDistance)
        {
            if (Overlap(centre, half, rotation) > 0) return 0f;
            return physics.BoxCast(centre, half, dir.normalized, out RaycastHit hit, rotation, maxDistance, ~0, QueryTriggerInteraction.Ignore) ? hit.distance : maxDistance;
        }

        public bool Raycast(Vector3 origin, Vector3 dir, float maxDistance, out RaycastHit hit) =>
            physics.Raycast(origin, dir.normalized, out hit, maxDistance, ~0, QueryTriggerInteraction.Ignore);

        public void Dispose()
        {
            if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
        }
    }
}
