---
id: vertex-drive/landings-and-clearance
title: "Keep docks and parked cars clear of real geometry: Clearance, PlanDocks, BackOffBays, LockLanes"
kind: recipe
summary: "List the scene objects as the network's clearance obstacles, run Clearance (every lane's car envelope swept in a preview scene with the real bodies), fix docks with PlanDocks (approach line) and BackOffBays (slide clear of fixtures), then lock the fixed lanes so re-imports keep them."
tags: [vertex-drive, docks, landing, parking, clearance, obstacles, locks]
symptoms:
  - a landing car passes through a lamp head or a railing in front of its bay
  - parked cars sink into a pad or stand inside a fixture
  - a re-import of the parking JSON undoes manual dock fixes
packages: [de.ott-labs.ott-vertex-drive 0.1.2]
verified: 2026-10-20
source: OTT Vertex Drive (17 bays and 3 vans backed off 0.10 m, 19 approaches out of sight)
---

## Goal
Dock lanes (approach, settle, park, lift and turn, leave) and parked hovers that never cut through the geometry
around their bays, checked against the real triangles and the real bodies, without touching the open scene.

## Method
1. On the network, list the obstacle objects (pads, lamps, railings, facades) under clearance. They are taken in the
   network's lane space, so a renderer that is moved or turned is checked where its cars really fly.
2. `project/call {"name": "VertexDriveAPI.Clearance", "args": ["<network asset>"]}`: lines, streets and loops are swept
   as their flying envelope; a parked hover as its body at its heading from the pad clearance up; a dock as the
   approach to where the nose turns, the turn with the body, the descent onto the bay and the lift-and-turn as the
   shader moves it. Each hit names the phase, the meshes and where in the box the geometry is (across, up, along, in
   metres): "up 0.9..2.7, along 1.8..2.4 m" is a lamp head in front of the bay.
3. Approach blocked: `VertexDriveAPI.PlanDocks {networkPath, namePrefix}` ('' = all docks) tries every heading and
   climb from above the bay, box-casts against the obstacles, keeps the lane margin to every lane of the network and
   its companions, and prefers a far end out of sight (beyond the watch radius or below the hide height). A dock
   whose descent is itself blocked says so; no heading fixes that.
4. Bay fixtures in the way: `VertexDriveAPI.BackOffBays {networkPath, namePrefix, maxShift}` slides docks and parked
   cars along their heading until the body clears, at most `maxShift` m, and locks them.
5. Lock anything fixed by hand: `VertexDriveAPI.LockLanes {networkPath, namePrefix, locked: true}`. `ImportLanes` and
   `ImportParking` merge around locked lanes.
6. Run `Clearance` again, then `Build`. Confirm with a render at the preview time (`OpenPlannerDriving`, drive true).

## Pitfalls
- The clearance preview scene is separate; still, do not run it during play mode.
- Bodies are measured per real variant plus a 0.05 m margin: long variants that docks never get are not what is swept.
- The last 15 m before a bay are left out of the lane-margin test on purpose (a pad holds several bays).
- Exported parking JSON keeps the `pads` block but rewrites the cars and landings from the network.

## Related
- [[vertex-drive/plan-and-build]]
- [[vertex-drive/api]]
