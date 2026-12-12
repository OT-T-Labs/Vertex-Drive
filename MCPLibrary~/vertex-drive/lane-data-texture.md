---
id: vertex-drive/lane-data-texture
title: "A Vertex Drive material serves one build: a second renderer on the same material gets a copy bound to its own lane data texture"
kind: gotcha
summary: "The lane data (4 texels per car) is a texture sub-asset of the built mesh, bound to the materials' _VDData. A material holds one build's texture, so a second renderer on the same material gets a copy '<material> (<mesh name>)'. Tune the source and rebuild, or call VDLaneData.RefreshCopies()."
tags: [vertex-drive, lane-data, texture, materials, material-copies, _VDData, build-order]
symptoms:
  - a second traffic renderer shows cars on the first network's lanes
  - the renderer's material is named after a mesh, in parentheses
  - material changes do not show on the parked cars or the showroom
  - custom traffic shader draws every car at the origin
packages: [de.ott-labs.ott-vertex-drive 0.1.7]
verified: 2026-10-20
source: OTT Vertex Drive (a traffic network and a parked-cars network sharing the materials)
---

## Symptom
Two renderers built from two networks share a material. After a build the second renderer draws with a material named
`<material> (<mesh name>)`, or, before that mechanism existed, its cars moved along the other network's lanes. Edits to
the source material do not reach the copy until the next build.

## Cause
Each vertex keeps only the index of its car's record in `uv1.x`; the record (lane parameters A, B, path type, period,
speed, phase, seed, stops) is a `<mesh name> Lanes` Texture2D stored inside the mesh asset and bound to the renderer's
materials as `_VDData`. A rail lane's dense path lies once per lane behind the records (its stops, then its points).
A texture belongs to one mesh, so a material can serve one build. When a material already holds
another build's texture, the build gives this renderer a copy next to the material and binds that.

## Fix
- Build order on a fresh project: traffic first, then parked cars or the showroom. The first build owns the original.
- Tune the source material, then rebuild the dependent networks, or `editor/invoke_static {"type":
  "OTTLabs.VertexDrive.VDLaneData", "method": "RefreshCopies"}`: copies take shader, values, keywords and queue from
  their source and keep their own `_VDData`.
- `VertexDriveAPI.ShowroomClear` deletes the showroom's copies with its renderer.
- Own shaders: declare `[NoScaleOffset] _VDData ("Lane Data", 2D) = "black" {}` and call `vdLane(vid, A, B, C, S)` before
  `carFrame`; without the property nothing is bound and every car collapses at the origin.

## Check
`scene/renderer_info` on the traffic renderer: each material's `_VDData` names the renderer's own mesh (`<mesh name>
Lanes`). `VertexDriveAPI.CompareMeshes` proves a rebuild is bit for bit the same.

## Related
- [[vertex-drive/plan-and-build]]
- [[perf/vertex-format-packing]]
