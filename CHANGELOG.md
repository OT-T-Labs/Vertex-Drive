# Changelog

## 0.1.7 - 2026-12-12

- Comments, the shader notes and the MCP library entries describe the code only: no change dates, no history of how it
  got there, no references to the project the package grew out of. Stale shader names in comments now name the
  package's own shaders. No change in behaviour.

## 0.1.6 - 2026-12-12

- **Calmer rail swing.** A carriage measures the curve over a stretch of track that ends at its front bogie and grows
  with the speed (half the wheelbase plus 0.7 s of travel to each side), so it swings out gradually once its front
  bogie is in a curve and settles after it, where it snapped over within one wheelbase of travel before. The angle eases
  into at most 15 degrees (a hard clamp at 17 before). The shader, the planner preview and Check clearance use the same
  formula. Rails with a high **Swing** sway less in tight curves; 0.3 to 0.5 looks calm.
- **Planner redesign.** Tabs with icons over cards: each with a title, a line of help (the **?** button hides them all),
  chips for counts and results, folding where it holds settings. The preview is a card of its own; the last result and
  a footer with the network's counts sit at the bottom; a network-less window explains the idea.
  - Lanes: an add button per type in its colour, a striped lane list with type pills, heights, speeds, cars, laps and a
    lock for locked lanes; a lane's details in sections; a rail's largest swing in degrees and where it happens.
  - Cars: the kind mix and the census as bars of shares, the cars as a table with their position along the lap.
  - Signals: the three steps first and numbered, a picture of one cycle per phase, plain names for the queue model.
  - Vehicles: a folding card per kind with its bodies and their shares.
  - Build: Validate, Check clearance and Build mesh first, the issues as a list with **Show**; the settings in folding
    cards.

## 0.1.5 - 2026-12-02

- **Rail lanes** (lane type 5) and trains. A rail is a path through control points: straight legs, every corner an arc
  of the lane's or the point's own radius in the plane of its two legs, so a path can turn, climb and dive. Trains are
  rows of carriages that share one phase and differ in their offset behind the train's front; they stand at the lane's
  stops (up to 6, each a point on the rail and a dwell time) and keep their length while they brake and pull away. A
  carriage keeps two points on the path, half the wheelbase before and behind its middle: it follows every curve and
  grade and swings out in a turn by the speed it really has. Open rails hide their trains before the start and past
  the end, circuits close without a seam; `Fit lap` finds the lap period (and a circuit's speed).
- The lane data texture holds a rail's dense path once per lane behind the vehicle records (stops, then points); the
  vertex shader finds a point by a binary search. Networks without rails build bit for bit as before.
- Planner: the rail add tool (click its two ends, then insert points), handles for control points and stops, the Lanes tab's rail
  details, train fleets in the Cars tab (trains, carriages, pitch, front / middle / rear variant). A train shares one
  density rank.
- `VertexDriveAPI.AddRail`, `SetRailStops`, `PopulateRail`, `RailPath`; the planner JSON carries rails (`pts`, `radius`,
  `radii`, `closed`, `wheelbase`, `stops`, `stopNames`, cars `off` and `variant`).
- Validate checks a rail's path, the room before and between its stops and its lap period; Check clearance sweeps
  every carriage's real body along the path, between its bogies and swung out in the curves.
- No procedural train body yet: a rail's fleet needs a kind whose variants are model bodies.

## 0.1.4 - 2026-11-14

- Model bodies: optional texture coordinates per vertex (`VertexDriveVehicleModel.uvs`: u, v and a layer value).
  The build writes them to uv0.yzw of the body vertices (uv0.w was unused there), so a project's body shader can
  sample a texture or a texture array per body without a larger vertex. The package's own body shader ignores them;
  the Blender pull does not carry them yet.

## 0.1.3 - 2026-11-13

- Signals: a crossing that was signalled before keeps its phase offset when `Simulate` runs again (`redrawOffsets` in
  the signal settings draws new ones). The offsets came from the crossings' distance order, which can change with the
  bounds or the lanes, so a re-run re-phased every existing crossing, and lane lights built from an earlier export then
  ran 7-9 s off the cars. The Simulate report lists every intersection with its offset (kept / new).
- `VDBuild.Built`: an event raised after every build with the network that was built, for the assets derived from the
  export (lane markings and signals, sound). A handler that throws is logged and does not fail the build.
- Lanes: `rankScale` (Lanes tab, "Density rank scale") multiplies a lane's density ranks, so a far lane can show all
  its cars from a lower traffic density on and carry no reserve for busy traffic. Written to the planner JSON as
  `rank` when below 1.
- Model bodies: the underglow follows the car's flag (the `Under` part and the lights marked `underglow` are left out
  on cars without it), and light sprites are recoloured per car like the body, so a halo in the glow colour takes the
  car's glow colour.

## 0.1.2 - 2026-10-26

- Body scale per variant (`VDVariant.scale`, width / height / length about the car's origin, a field under each variant
  in the Vehicles tab): applied at the build, the showroom, the extents and the clearance check; light sprites and
  beams move with their lamps, beams keep their length. The Blender export stays unscaled, so a pulled model is scaled
  once. Measure the kind's extent again after scaling a variant (queue spacing in the signal simulation).
- MCP library: `vertex-drive/plan-and-build` covers resizing bodies (extents, signals, docks, clearance).

## 0.1.1 - 2026-10-20

- OTT Labs MCP: every API method carries a `McpTool` description, so `project/list` and `project/call` find them;
  `MCPLibrary~/` ships six library entries (plan and build, lane data texture, bounds and static flags, clock,
  landings and clearance, API).

## 0.1.0 - 2026-10-20

First version, grown out of the Cyrus Apartment's flying traffic.

- Network, vehicle set and vehicle model assets.
- Planner window with Lanes, Cars, Signals, Vehicles and Build tabs; Scene view drawing, picking, handles for every
  lane type, an add tool on a working altitude, and a car preview that matches the shader (VDMotion).
- Lane types line, loop, street, hover and dock; fleets with platoons or an even spread and kind mixes.
- Signal planning: crossing detection, the crossing rule, a car-following simulation that writes periodic stops, and a
  gap verifier that replays the stops like the shader.
- Speed rules by altitude and by stack (express lanes on top).
- Classic vehicle set with 22 procedural bodies in 9 kinds, per-car paint variety, model bodies, showroom, extents, and
  a Blender round trip (Tools~).
- Validation and a clearance check against scene meshes in a preview scene, in the network's lane space. Parked cars
  and docks are checked with the bodies their cars really get, as the shader moves them: the turn at the end of the
  approach, the descent onto the bay and the lift-and-turn. Hits say where in the box the geometry is.
- Landings: an approach planner for dock lanes (headings and climbs from above the bay, box casts against the
  obstacles, a lane margin to every lane of the network and its companions, far ends out of sight preferred, visit
  times from the cruise speed), and Back off bays, which moves docks and parked cars clear of a pad's fixtures.
- Lane locks: locked lanes survive a re-import of planner or parking JSON.
- Companion networks drawn faint in the Scene view and kept clear of by the approach planner.
- The dock add tool snaps the bay onto the surface under the cursor.
- The Scene view's Gizmos button hides the planner's lanes, car preview, handles and status box.
- Generic body and glow shaders, the motion core and clock includes, and the UdonSharp clock behaviour.
- JSON import and export in the planner format, parking import and export (the pad layout kept), scripting API.
- The lane data lives in a lane data texture: one record of four RGBAFloat texels per car (A, B, C, S), stored as a
  sub-asset of the mesh; the vertices keep the record's index in uv1.x. 48 bytes per vertex (normals half precision),
  16-bit indices when the vertex count allows it; the shaders read the texture with point loads.
- The build binds the texture to the renderer's materials (`_VDData`). A material another build already uses gets a
  copy per build, `<material> (<mesh name>)`, refreshed from its source on every build; `VDLaneData.RefreshCopies()`
  refreshes them without a build. ShowroomClear deletes the showroom's copies.
- Custom shaders: `vdLane(vid, A, B, C, S)` before `carFrame`; see README "Your own shaders".
