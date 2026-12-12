# OTT Vertex Drive

Vertex-shader traffic for VRChat worlds. Every vehicle of a city is baked into one mesh, and the vertex shader moves
each one along its lane. Thousands of cars cost one renderer, a handful of draw calls and no Udon per car. Every
player sees the same cars at the same place, because the motion is a pure function of a clock that one small
behaviour syncs to the instance's server time.

The package is the planner around that idea: an editor window with Scene view tools to lay out lanes, assign cars to
them, time signalled intersections, tune speeds and vehicle looks, validate everything against your scene, and build
the mesh. Planning is editor-only. At runtime only the mesh, its materials and the clock behaviour remain.

## Installation

Distributed as a VPM package (`de.ott-labs.ott-vertex-drive`). Add the OT&T Labs listing to VCC or ALCOM, then add
**OTT Vertex Drive** to a world project:

- https://ott-labs.pages.ott-labs.de/vpm/index.json

The only dependency is the VRChat Worlds SDK (`com.vrchat.worlds` 3.7 or later), which brings UdonSharp.

---

## Contents

| Part | What it is |
|---|---|
| `VertexDriveNetwork` | ScriptableObject: the lanes, their cars, fleets, signal and speed settings, build output. **Assets > Create > OTT Labs > Vertex Drive > Traffic Network**. |
| `VertexDriveVehicleSet` | ScriptableObject: vehicle kinds, their body variants and shares, palettes and paint variety. The package ships `Vehicles/Classic Vehicles.asset` (22 bodies in 9 kinds). |
| `VertexDriveVehicleModel` | ScriptableObject: one vehicle body as geometry (for example pulled back from Blender) that replaces a procedural body. |
| Vertex Drive planner | EditorWindow, **OTT Labs > Vertex Drive > Planner** or double-click a network. Tabs Lanes, Cars, Signals, Vehicles, Build plus Scene view tools. |
| `OTT Labs/Vertex Drive/Body`, `/Glow` | Generic shaders for the bodies (submesh 0) and the lights (submesh 1), with default materials in `Materials/`. |
| `VertexDrive.cginc`, `VertexDriveClock.cginc` | The motion core and the clock, to include in your own traffic shaders. |
| `VertexDriveClock` | UdonSharp behaviour that syncs the traffic clock to the server time. One per scene. |
| `VertexDriveAPI` | Static entry points for scripts and automation. |
| `Tools~/` | Blender scripts for the vehicle round trip (outside the Unity import). |
| `MCPLibrary~/` | Library entries for the OTT Labs MCP (workflow, rule, gotcha, reference); the MCP serves them from any installed package. |

## Quick start

1. Open **OTT Labs > Vertex Drive > Planner** and press **New**. Pick where to save the network. A vehicle set with the
   classic kinds is created next to it, and the build output points at a new renderer named after the network.
2. In the **Lanes** tab set a working altitude, press **Line**, then click the start and the end of the lane in the
   Scene view. Hold shift to keep adding. Loops, hovers and docks work the same way.
3. In the **Cars** tab, check the fleet settings (spacing, kind mix) and press **Populate**. New lanes are populated
   right away with a default mix.
4. In the **Build** tab press **Validate**, then **Build mesh**. The first build creates the renderer with the package's
   materials.
5. Add the clock: an empty GameObject with an UdonBehaviour whose program source is `Runtime/Udon/VertexDriveClock`.
   Without it every player's traffic runs on their own time since joining.

Scrub the planner's Preview to see every car where the shader will put it. **Freeze the real traffic here** freezes
the rendered traffic at the preview time, so the boxes and the real cars line up.

## How the traffic moves

Each vertex carries its car's lane data. The vertex shader evaluates the lane at the current traffic time and places
the vehicle there, oriented along the path and banked in curves. Nothing moves on the CPU.

### Lane types

| Type | Shape | Parameters (`a`, `b` as the shader reads them) |
|---|---|---|
| Line | A straight lane, cars wrap from end to start and fade over the last 150 m at both ends. A slow weave drifts them sideways. | `a` = start xyz + length, `b` = direction xyz + weave |
| Loop | A rounded rectangle walked side by side; cars bank in the corners (heavy kinds less). Negative speed runs clockwise. | `a` = centre x, centre z, half sizes, `b` = corner radius, angle, y, wobble |
| Street | As Line without weave; both ends hide inside solids with a 10 m fade, and cars stay hidden for the first `b.w` metres. | as Line |
| Hover | A slow Lissajous drift around a point (drones). Without amplitude the car stands still facing its yaw: parked cars. | `a` = centre + frequency, `b` = amplitude xyz + yaw |
| Dock | One landing visit per lap period: approach, settle on the bay, stand parked, lift off and turn, fly away. | `a` = bay + yaw, `b` = far end + hover height; speed = seconds parked; dock times = the four phases |
| Rail | A path through control points: straight legs, every corner rounded by an arc (a turn, a change of grade or both), walked by arc length. Trains of carriages ride it and stand at its stops. Open, or a closed circuit. See [Rails and trains](#rails-and-trains). | `a` = where the lane's path lies in the lane data, its points, length and stops, `b` = fade in, fade out, stop ramp, swing |

Speeds are metres per second. Every rate is snapped to a whole number of cycles per clock period (2400 s), so when the
clock wraps nothing jumps. Free lanes move up to 2 % off their nominal speed because of that.

### Signalled intersections

Straight flat lanes that cross at nearly the same height must meet at a signalled intersection. Every signal runs the
same cycle. A signalled lane's lap period is a whole multiple of that cycle, so a car meets the same signal phase on
every lap, and its flow is capped below capacity, so the queue clears within each green. That makes one lap
independent of the next, so the planner simulates it once with a car-following model and writes each car's stops
into its vertices. The shader replays them: cars brake, wait in the queue and pull away.

The **Signals** tab detects crossings and intersections and lists rule problems, then **Simulate signals** re-times
every signalled lane: lap period, stop lines, a periodic schedule of cars drawn from the lane's cars, and their stops.
**Verify gaps** replays the result exactly like the shader and reports the smallest bumper gap (the jam gap is 2.5 m;
results stay above about 2 m).

A crossing that was signalled before keeps its phase offset on a re-run, so lane lights, countdowns and other things
built from an earlier export stay in step with the cars; *redraw offsets* in the signal settings draws new ones. Rebuild
whatever derives from the export after every simulation anyway: the stops and the queue lengths change with it.

Crossing rule, as the planner checks it:

- Crossings closer than *level tolerance* vertically are signalled together; crossings 1 m to *level tolerance* apart
  are reported as unsignallable.
- An intersection is the crossing points within *cluster radius*. Each corridor crossing it does so with both of its
  directions. Lanes of one corridor share a signal phase; the corridor defaults to the lane name, so give both
  directions of a road the same name or the same corridor.
- At most *max lanes* lanes and *max corridors* corridors per intersection, at most two intersections per lane (two
  stops per car), and minimum distances between intersections on one lane and on one level.
- Lines cross at least *line end margin* metres inside their length, clear of the fades.

### Density

Every car gets a density rank. Within a lane the ranks step by the golden ratio, so any density thins every lane
evenly along its length. The shaders draw a car while its rank is below `_TrafficDensity` (a material property; set it
per renderer with a MaterialPropertyBlock for a quality setting). Signalled lanes keep their ranks low, so a queue never
shows holes, and kinds marked *always shown* (a blimp) never disappear. Networks of parked cars turn density ranks off.
A lane's **Density rank scale** (Lanes tab) multiplies its ranks: at 0.7 every car of the lane shows from a density of
0.7 on and a higher density adds none, for far lanes that need no reserve for busy traffic.

### The clock

`VertexDriveClock` sets the global shader float `_Udon_TrafficClock` so that `_Time.y + _Udon_TrafficClock` equals the
server time modulo the period on every client. It checks every few seconds and only snaps when the drift exceeds a
threshold, so network jitter never makes cars twitch. No networking is involved; late joiners line up on their own.
Other behaviours (engine sounds riding the cars) can read its `offset`. In the editor the global stays 0.

## The planner

The window is a row of tabs over cards. Every tab starts with one line on what it is for, every card with a line on
what it does and every field has a tooltip; the **?** button at the top right hides those lines once they are known.
Cards with settings fold (the window remembers which are open), and the counts and results sit as chips on the right
of a card's title. The steps that change the network are numbered in the order they are run (Signals: 1 Detect,
2 Simulate signals, 3 Verify gaps; Build: 1 Validate, 2 Check clearance, Build mesh), and the main one is
highlighted. The last result stays in a card at the bottom (with **Copy**), the footer counts lanes, vehicles,
intersections and the selection. Without a network the window explains the idea and offers **New** or picking one.

### Preview

Play or scrub the traffic time, set the playback speed, choose which cars to preview (none, the selected lanes, all),
colour lanes by type, speed, altitude or signals, preview a density, and limit the Scene view to a band of heights.
**Freeze the real traffic here** puts the preview time and density on the network's renderer (and any extra preview
renderers, for example lane lights running on the same clock) through a MaterialPropertyBlock that is never saved, so
the preview boxes and the rendered cars line up.

### Scene view

- Lanes are drawn in their colour with chevrons pointing the way cars travel; signalled stop lines and intersections in red.
- Click a lane to select it; shift or ctrl adds to the selection.
- The selected lane has handles: line and street ends, loop centre, side sizes, corner radius and rotation, the hover
  drift box, dock bay, far end, yaw and hover height, a rail's control points and its stops (a stop slides along the
  rail). Points snap to the grid set in the Lanes tab; lines stay flat unless that option is off.
- A rail is drawn as the rounded path the trains really take, with a tick and the name at every stop, and its control
  polygon while it is selected.
- Every previewed car is a box of its kind's size with a nose marker, where the shader will put it.
- Companion networks (Build tab) are drawn faint with their bays and, with the car preview on All, their cars as faint
  boxes, so a parked-cars network and the traffic network can be planned against each other. They cannot be picked.
- The dock add tool puts the bay on whatever surface is under the cursor (any collider, a pad's deck), and the far end
  on the working altitude.
- The status box shows the network, the preview time, the selected lane and the add tool's next step.
- The Scene view's **Gizmos** button hides all of it, like any gizmo: lanes, intersections, the car preview, handles and
  the status box. Hidden lanes cannot be picked, so clicks select scene objects as usual. An add tool you started stays
  visible. The planner's status line says when lanes are hidden this way.

### Lanes tab

Add lanes with one button per type (in its colour), filter the list by name and type (the Preview's heights limit it
too), select, frame, duplicate, reverse or delete them. The list shows each lane's type, height, speed, cars and lap;
locked lanes carry a lock. A single selection shows its details in sections - General (name, corridor, enabled,
**Locked**), Shape, Motion (speed with km/h, lap length and time) and Advanced; a dock also offers **Plan approach**
and its visit timeline. A multiple selection offers batch edits: speed, speed factor, moving up or down, weave,
enable, corridor, **Lock** / **Unlock**, **Plan approaches** for its docks and **Back off bays** (see Landings). A rail
lane lists its control points (each with an optional corner radius of its own; **+** inserts one half way to the next)
and its stops (name, metres along the path, seconds standing), with the circuit flag, corner radius, wheelbase, fades,
stop ramp, swing (with the largest swing in degrees), the lap period and **Fit lap**.

### Cars tab

The fleet of the selected lane: platoons (spacing per car, gap inside a platoon, spread between platoons, platoon
sizes) or an even spread (count, jitter), a seed and the kind mix. **Populate** replaces the lane's unlocked cars.
With several lanes selected, **Copy this fleet to the selected lanes** and **Populate all** work on all of them. Every
car can be edited: kind, variant (automatic from its seed, or forced), position along the lap, paint, glow, underglow
and head-light beams, lock. The kind mix and the census are drawn as bars of the kinds' shares. The census counts
every kind and variant in the network. On a rail lane the fleet is trains: how many, carriages per train, the pitch
between carriage middles and the body variants of the front, middle and rear carriage.

### Signals tab

Detect, Simulate signals and Verify gaps first, then the timing (cycle, amber, all red, reaction) with a picture of
one cycle per phase, the queue model (driver lag, gap when stopped, stop line set-back, load), the crossing rule and the
list of intersections with their queues.

### Vehicles tab

The vehicle set's kinds, one folding card each with its body count: name, livery rules, bank in loops, light chances, extent along the lane (used by the queue
simulation; **Measure** takes it from the bodies). Each kind has body variants picked per car from its seed by share,
each a procedural body or a model asset, with a **scale** (width, height, length about the car's origin) for sizing a
body without editing it - lights move with it, beams keep their length, the Blender export stays unscaled. Measure the
extent again after scaling and run the signal simulation, since queues are spaced by it. Palettes and paint variety,
the showroom (one of every body in a grid, every emergency bar on), the extents report and the Blender round trip.

### Build tab

Validate, Check clearance and Build mesh first, with the issues found as a list (**Show** selects the lane and frames
the place). Then Output (mesh asset refilled in place, mesh name, renderer scene path), Rendering (materials for a new
renderer, preview renderers, bounds, density ranks), Export and import (the JSON export and its format, companion
networks, the JSON imports), speed rules, clearance settings and the approach planner's settings.

## Speed rules

Lane speed = base speed x the product of the matching rules. Signalled lanes keep their speed.

| Mode | Effect |
|---|---|
| Altitude | The factor ramps from `minFactor` at `minY` to `maxFactor` at `maxY` (clamped): faster lanes higher up. |
| TopOfStack | Parallel lanes over the same corridor at different heights form a stack. Its top level gets `topFactor`, the level below `secondFactor`: an express lane on top. |

Rules match lanes by name prefix. **Apply speed rules** recomputes every lane from its base speed.

## Landings

A dock lane's car flies in along a straight line from its far end to the spot above its bay, settles onto the bay,
stands parked, lifts off while it turns toward the way out, and leaves along the same line.

**Plan approach** finds that line. From above the bay it tries every heading (the heading step) at every climb angle
in the list, and keeps a candidate when:

- the lift-and-turn toward that heading is clear of the clearance obstacles, with the car's real body;
- the flying envelope can travel at least the minimum length before it meets geometry (a box cast, less the obstacle
  margin), up to the maximum length;
- the far end's height stays within the altitude band (relative to the bay);
- the path keeps the lane margin from every other lane of the network and of its companions (the last 15 m before a
  bay are left out, since a pad holds several bays);
- the end of the approach, where the nose turns to the parked heading, is clear with the real body.

Of those it prefers a far end out of sight: beyond the keep-away radius of the watch point (where the players are) or
below the hide height (a fog layer). Then the widest lane margin, then the longest path. The approach and away times
follow from the length and the cruise speed, and the period grows when the visit plus the minimum hidden time no longer
fits. A dock whose descent onto the bay is itself blocked says so: no heading fixes that.

**Back off bays** fixes that: every selected dock or parked car whose body touches geometry (a lamp head over the
bay's front, a parapet behind it) moves along its parked heading, back first, then forward, in 5 cm steps up to the
limit you set, until its descent, parked body and turns are clear. Moved lanes are locked.

**Locks**: a locked lane survives a re-import. When you import lanes or parking JSON again (after the city was
regenerated, say), locked lanes keep their place in the list and everything you planned or tuned on them; the import
fills in the rest.

## Rails and trains

A rail lane is a path through control points. The legs between the points are straight; every corner is rounded by a
circular arc of the lane's corner radius (or the point's own) in the plane of its two legs, so a turn, a change of
grade and both at once are the same thing. Where two corners are closer than their arcs need, an arc shrinks to half
the leg. The path is walked by arc length: the speed in a curve is the speed on a straight.

**Trains.** A train is a row of the lane's cars that share one phase and differ in their **offset**, the metres behind
the train's front. They share the schedule, so a train keeps its length while it brakes, stands and pulls away.
**Populate** on a rail lane makes trains: how many, carriages per train, the pitch from one carriage's middle to the
next, and the body variants of the fleet's kind for the first, the middle and the last carriage (a head, a car, a
tail; -1 lets the seed choose). Trains are spread evenly over the lap and share a density rank, so a train shows or
hides as one.

**How a carriage sits on the rail.** It keeps two points on the path, half the lane's **wheelbase** before and behind
its middle (its bogies), and stands between them: in a curve the body follows the chord, on a grade it pitches. In a
curve it swings out like a pendulum, by the speed it really has. The shader measures the curve over a stretch of track
that ends at the front bogie and grows with the speed (half the wheelbase plus 0.7 s of travel to each side of its
middle), so a carriage swings out gradually once its front bogie is in the curve and settles again after the curve,
instead of snapping over within one wheelbase of travel. **Swing** 1 = the full pendulum angle, eased into at most 15
degrees; 0 = never; 0.3 to 0.5 looks calm; a standing train hangs straight. The planner shows the largest swing of a
rail at its speed, and where on the track it happens. The lane path is where the vehicle's origin runs: a body modelled below its origin hangs under the rail, one modelled above it rides on top. No bob, no weave.

**Stops.** A stop is a point on the rail and a dwell time. The train's front stands where the path comes closest to
the point. Braking into a stop and pulling away each take the lane's **stop ramp**, and the tail lights brighten as
at a signal. A lane plays up to 6 stops. The first one needs speed x ramp / 2 metres of path before it and two stops
speed x ramp metres between them; Validate says so.

**Open rails and circuits.** An open rail hides its trains before the start and past the end (fade in, fade out, in
metres): put both ends where nobody sees them, in a fog layer, a tunnel mouth, behind a tower. A train waits there,
hidden, for the rest of its lap period. A closed rail returns to its first point, and its lap period is exactly the run
plus the stops, so a train comes round without a seam. **Fit lap** sets the period. An open rail gets the shortest
whole number of seconds that divides the clock period and holds the run, the stops, the train's own length and a few
hidden seconds. A circuit gets such a period close to its run, and the speed that makes run plus stops fill it.

**In the lane data.** A rail's dense path (arcs cut into chords that turn at most 3 degrees and are at most 4 m long;
512 points at most, a longer path cuts its arcs coarser and Validate warns) is stored once per lane behind the vehicle
records: the stops (lane metre, delay, delay of the stops before it), then the points (x, y, z, metres along the path).
The vertex shader finds a point by a binary search over the metres (9 steps), three points per vertex.
`VDRail.Path(lane)` is the same path on the CPU and `VertexDriveAPI.RailPath` prints it, so what is built from those
points lies under the trains to a tenth of a millimetre.

**The rail itself is not part of the package.** Build the beam, its supports and the platforms from the path.
**Check clearance** sweeps every carriage's real body along the path as the shader holds it, between its bogies and
swung out in the curves, so a platform edge or a canopy that is too close is reported with its place across, up and
along. A curve whose outside is a platform's side has to end a few metres before the platform.

## Vehicles

The classic set has nine kinds with these bodies:

| Kind | Variants (share of the kind) |
|---|---|
| spinner | spinner, hover bike 14 %, roadster 10 % |
| sedan | sedan, pickup 18 %, SUV 14 %, limo 8 % (long: free lanes only) |
| taxi | taxi (keeps its livery) |
| van | van, box truck 17 %, flatbed 10 %, tanker 8 %, ambulance 8 %, fire tender 5 %, tow truck 10 % |
| bus | bus, container semi 27 %, tanker semi 13 % |
| police | police spinner (keeps its livery) |
| drone | drone |
| blimp | blimp with LED screens (always shown, no bank) |
| light | far light car: a box with lights for distant lanes |

Paint variety per car: a share is repainted from the extra paints, brightness varies, roofs are black or silver by
chance. Emergency bars blink on half of the ambulances and fire tenders; the rest cruise dark.

### Blender round trip

1. Vehicles tab, **Export bodies for Blender...** writes every body (procedural) as JSON.
2. In Blender: run `Tools~/blender_vehicles_import.py` with `VD_BODIES` set to that file (in Blender's Text Editor after
   setting the variable at the top, or with `Tools~/blender_exec.py` over the Blender MCP socket:
   `python blender_exec.py blender_vehicles_import.py --set VD_BODIES=C:/work/bodies.json`).
3. Edit bodies: move vertices, add faces, recolour faces (materials are named `Traffic <Part> RRGGBB`), move or add
   light spheres.
4. Run `Tools~/blender_vehicles_pull.py` with `VD_BODIES` and `VD_OUT`: it writes only the bodies you changed.
5. Vehicles tab, **Import pulled bodies...**: each becomes a model asset next to the vehicle set and replaces its
   variant's procedural body. Paint, roof, cargo and glow colours keep varying per car; faces you recoloured stay as
   modelled.

A model follows its car's flags like a procedural body: faces of the `Under` part and lights marked *underglow* are
left out on cars without the underglow flag, a light in the glow colour takes the car's glow colour, head lights get
their beams.

Axes: Unity (x, y, z) = Blender (-x, z, -y).

## Validation

**Validate** checks lane shapes, speeds, dock timings, cars of unknown kinds or variants, long bodies where they could
overlap, lap periods that are not whole signal cycles, the cycle against the clock period, the crossing rule and
unsignalled intersections; on a rail its path (points, the 512 point limit), the room before and between its stops and
the lap period against the run (a circuit's has to match it, an open rail's has to hold it). **Check clearance** sweeps every lane's car envelope (half width plus weave, the space below
and above the lane height) along its path against the real triangles of the obstacle objects you list, in a preview
scene of its own, so nothing in your scene is touched. The obstacles are placed in the network's lane space, so a
traffic renderer that is moved or turned is checked where its cars really fly.

Where cars come close to geometry on purpose, the check uses their real bodies: the variant each car really gets
(measured from the geometry, plus the body margin), as the shader moves it.

| Lane | Swept |
|---|---|
| Line, street, loop | The flying envelope along the path |
| Hover | The drift box; a parked car (no amplitude): its body at its heading, from the pad clearance up |
| Rail | Every carriage's body along the path, between its bogies and swung out in the curves as at the lane's speed |
| Dock | The flying envelope from the far end to where the nose starts turning (91 % of the way), then the body through that turn; the descent onto the bay (from the pad clearance up to the hovering car's roof); the lift-and-turn, rising and turning as the shader does it |

Each hit names the phase, the meshes and where in the box the geometry is (across, up, along, in metres), so a lamp
head in front of a bay reads as "up 0.9..2.7, along 1.8..2.4 m".

## The built mesh

One mesh, two submeshes: bodies (0) and lights (1). Per vertex:

| Channel | Bodies | Lights |
|---|---|---|
| position | vehicle space (+z forward, +y up) | the light's position |
| normal | smooth normal, or zero for flat parts | the light's anchor (beams) |
| colour | part colour + emission | light colour + intensity |
| uv0 | part id, u, v | glow kind, corner, size |
| uv1.x | the vehicle's record in the lane data texture | same |
| uv4 | kind, flags, -, density rank | facing, blink phase, beam length, rank |

Per vehicle, one record of the **lane data texture** (4 RGBAFloat texels, stored in the mesh asset as
`<mesh name> Lanes`):

| Texel | Holds |
|---|---|
| A, B | lane parameters a, b |
| C | path type + 10 x lap period, speed, phase, seed |
| S | stops (signalled), bank scale (loops), visit timing (docks), offset behind the train's front + half wheelbase + circuit flag (rails) |

Behind the records the texture holds every rail lane's path once: its stops, then its points (see
[Rails and trains](#rails-and-trains)). A network without rails has no such texels.

The position and the record index are full precision, everything else per vertex half precision (48 bytes per vertex).
An earlier build carried the lane data on every vertex (112 bytes per vertex); the texture holds it once per car and
the shaders read it back bit for bit, so the motion is unchanged. A city of about 1500 vehicles is about 290,000
vertices, 14 MB instead of 32.5 MB. Indices are 16-bit when the vertex count allows it. The bounds cover the whole
traffic volume: set them in the Build tab so the renderer is never culled while cars are in view.

The build binds the texture to every material of the renderer that has a `_VDData` property. A texture belongs to one
mesh, so a material serves one build: when a material already holds another build's texture (the same materials on two
networks' renderers, the showroom), the renderer gets a copy for this build, `<material> (<mesh name>)`, next to the
material. Copies are refreshed from their source on every build (shader, values, keywords, queue). Tune the source
material, then rebuild, or call `VDLaneData.RefreshCopies()`.

### Your own shaders

Include `Packages/de.ott-labs.ott-vertex-drive/Shaders/VertexDrive.cginc`, declare the property
`[NoScaleOffset] _VDData ("Lane Data", 2D) = "black" {}`, take the record index as `float vid : TEXCOORD1` and use
`vdLane(vid, A, B, C, S)`, `carFrame(A, B, C, S, trafficTime(_TimeOverride, _TimeOffset))` and
`carPoint(frame, vertex.xyz)`, with `trafficOn(uv4.w)` for the density and `C.w` as the car's seed. The generic shaders are a starting point (parts, lights, haze, Unity fog). The
CPU twin of the motion is `VDMotion` (the planner preview); keep both in step if you change one.

## Scripting

`OTTLabs.VertexDrive.VertexDriveAPI` takes asset paths and returns a report string:

| Method | Does |
|---|---|
| `CreateClassicSet(path)`, `CreateNetwork(path, set, mesh, renderer)` | New assets |
| `AddLane(network, type, name, a..., b...)`, `AddLine(...)`, `RemoveLanes(network, name)` | Edit lanes |
| `AddRail(network, name, points, radii, cornerRadius, closed, speed, fadeIn, fadeOut, stopRamp, swing, wheelbase)`, `SetRailStops(network, lane, stops, names, hidden)`, `PopulateRail(network, lane, trains, carriages, pitch, kind, head, mid, tail, paint, glow)`, `RailPath(network, lane)` | Rails: the lane (x, y, z per control point), its stops (x, y, z, dwell per stop; fits the lap), its trains, and the dense path as text |
| `ImportLanes(network, json)`, `ImportParking(network, json)`, `ExportJson(network, json)`, `ExportParking(network, json)` | JSON in and out |
| `Detect`, `Simulate`, `VerifyGaps`, `Validate`, `Clearance`, `ApplySpeedRules` | Planning checks |
| `PlanDocks(network, namePrefix)`, `BackOffBays(network, namePrefix, maxShift)`, `LockLanes(network, namePrefix, locked)` | Landings and locks |
| `Build(network)`, `Showroom(...)`, `ShowroomClear`, `Extents(set)` | Building |
| `ExportBodies(set, json)`, `ImportPulledBodies(set, json, folder)` | Blender round trip |
| `CompareMeshes(a, b)`, `SetOutput(...)`, `OpenPlanner(...)` | Tools |

`VDBuild.Built` is raised after every build with the network that was built (mesh written, renderer bound, JSON
exported): subscribe from an `[InitializeOnLoadMethod]` to rebuild whatever derives from the export, such as lane
markings and signals or sound data, so they can never fall behind the cars. A handler that throws is logged and does not
fail the build.

With the OTT Labs MCP installed, the methods are marked for it: `project/list {"filter": "VertexDriveAPI"}` lists them
with their descriptions, `project/call {"name": "VertexDriveAPI.Validate", "kwargs": {"networkPath": "..."}}` runs
one, and the package's `MCPLibrary~/` entries (plan and build, lane data texture, bounds, clock, landings, API) answer
`library/search`.

### JSON

The planner JSON (lanes with `t, a, b, speed, speed0, name, P, sig`, cars with `lane, kind, phase, seed, paint, glow,
flags, st`, and a `signals` block with the intersections and their approaches) lets external planners and tools feed
or read a network. With an export path set, every build writes it, so tools that read it (lane markings, sounds,
audits) stay in step. Rail lanes (`t` 5) add `pts` (x, y, z per control point), `radius`, `radii`, `closed`,
`wheelbase`, `stops` (x, y, z, dwell per stop) and `stopNames`; their cars add `off` (metres behind the train's front)
and `variant`.

The parking format (`pads`, `cars` with `x, y, z, yaw, kind, seed, paint, glow, flags`, and `landing` with `bay, yaw,
far, hover, P, Tp, Ta, Td, Tl, To, phase, kind, seed, paint, glow, flags`) is read by **Import parking** and written
by builds whose export format is Parking: the parked cars (motionless hovers) and the landing cars (docks) go back into
the file, and its `pads` block (the pad layout of whatever generated it) is kept as it was.

## Limits

- Lanes are the six shapes above; there are no splines. A rail is straight legs and circular arcs, 512 path points and
  6 stops at most, and has no switches: one path per lane. A landing approach is one straight line.
- Rail vehicles cost more in the vertex shader than the other lanes (about 35 texture reads per vertex for the path):
  fine for trains, not meant for a thousand cars.
- Bodies cast no shadows and receive none: the vertices move in the shader.
- At most two signal stops per car per lap.
- The renderer must not be static (batching would bake the vertices into world space).

## Requirements

Unity 2022.3 and the VRChat Worlds SDK (`com.vrchat.worlds` 3.7 or later, which brings UdonSharp).

## License

MIT, see `LICENSE.md`.
