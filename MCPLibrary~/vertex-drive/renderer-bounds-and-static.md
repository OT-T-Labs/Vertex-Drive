---
id: vertex-drive/renderer-bounds-and-static
title: "Give the traffic renderer bounds that cover the whole traffic volume, and never mark it static"
kind: rule
summary: "Vertex Drive moves every vehicle in the vertex shader; Unity culls by the mesh bounds the build wrote (Build tab centre and size), so bounds smaller than the lanes make cars vanish at the view edge. Static batching would bake the vertices into world space and the motion with it."
tags: [vertex-drive, bounds, culling, static-flags, batching]
symptoms:
  - cars vanish when the camera turns away from the renderer's pivot
  - the whole traffic pops out at the edge of the view
  - traffic stands still or sits at the origin in a build
checks: [audit/vertex_shader_bounds]
packages: [de.ott-labs.ott-vertex-drive 0.1.2]
verified: 2026-10-20
source: OTT Vertex Drive (city traffic, lanes up to 1500 m out and -620 m down)
---

## Rule
1. Set the network's build bounds (Build tab, `build.boundsCentre` and `build.boundsSize`) to the whole volume the
   lanes sweep, including dock approaches and the far ends of lines, before building. The mesh is written with
   explicit bounds (`DontRecalculateBounds`); nothing recomputes them later.
2. The renderer carries no static flags: no static batching, no occludee ([[shaders/vertex-animation]]). Moving the
   renderer's transform is fine; the lanes follow it (clearance and the planner work in that lane space).
3. Custom shaders keep the position channel full precision; the packed channels are read back by the build's shaders
   only ([[editor/batchers-and-packed-vertex-formats]]).

## Why
Culling, probe selection and the occlusion system use CPU-side bounds; the GPU moves the vertices after that decision.
A renderer whose bounds end where the mesh's rest vertices end is culled while its cars are still in view.

## Check
`scene/renderer_info {"path": "<traffic renderer>"}`: bounds against the lane extents (`VertexDriveAPI.Validate`
reports the lanes; `CarPosition` samples a far car), static flags all off. Planned: `audit/vertex_shader_bounds`.

## Fix
Set the bounds on the network and `VertexDriveAPI.Build` again; clear the static flags with `scene/set_static_flags`.

## Related
- [[vertex-drive/plan-and-build]]
- [[perf/occlusion-culling]]
