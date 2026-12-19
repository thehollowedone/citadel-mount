# NavMesh feasibility: building a trooper navmesh from the mounted world

Question: can `Nav.NavMesh.Build` (SboxPath/bin/managed/Sandbox.Navigation.xml) build a usable
navmesh from the mounted world's geometry, filtered to walkable surfaces, well enough for
NavMeshAgent-based troopers to replace `GroundMarchTask`?

Read-only memo; everything below is from reading engine XML, repo code and game data. Nothing
was run: no builds, no s&box sessions, no measured timings. Estimates are marked.

## API shape

Two layers, and the distinction matters:

**`Nav.NavMesh`** (namespace `Nav`, Sandbox.Navigation.xml) — the raw bake, no scene attached.

- Whole-level build:
  `Build(Nav.NavBuilder, ReadOnlySpan<System.Numerics.Vector3>, ReadOnlySpan<int>, List<(int tileX, int tileY, string reason)>) -> int`
  (failed-tile count; a second overload's failures name the agent type per tile). It sorts the
  triangles into tiles, builds every tile they reach on the calling thread and commits in batches.
  Nothing of the input is kept.
- Winding decides ground vs wall: a triangle is ground when `cross(v1-v0, v2-v0)` points up and
  within the slope limit; steeper triangles act as obstacles, not holes. Rejected (counted, not
  fatal): index out of range, non-finite vertex, vertex beyond 2^23 cells or 2^30 units from
  origin. An index count not divisible by three throws.
- Incremental alternative: `MarkDirty` → `TakeJobs(span<TileJob>)` → one `NavBuilder` per worker
  thread running `Build(TileJob)` → `Commit`. A `TileJob` carries its `BoundsMin` box and optional
  `MinZ`/`MaxZ` cull; `SetGeometry(ReadOnlyMemory<Vector3>, ReadOnlyMemory<int>)` hands over the
  triangles inside (outside triangles are harmless). The memory is read during the build, not kept.
- Settings (`NavSettings`, Z-up, caller's units): `CellSize`/`CellHeight`, `TileSize` (cells per
  tile edge, 32–1024, multiple of 16), `AgentHeight`, `AgentRadius`, `AgentClimb` (step-up),
  `AgentMaxSlope` (degrees). `NavSettings.Create` defaults `MaxEdgeCells` 64, `MinRegionCells` 64
  (smaller isolated regions are dropped), `MaxEdgeError` 2.
- Generated links (`NavLinkSettings`): drops and jumps found on each tile's height field
  (`MaxDrop`, `MaxJumpDistance`, `MaxJumpUp`), typed so a `NavFilter` can price or forbid them.
- Consumers: `NavQuery` (FindNearest/FindPath/surface Move) on any thread against immutable
  committed states; `NavCrowd` for stepped agents with separation.
- Bake: `Save(IBufferWriter<byte>)` / `Load(span, options)` in the "NAVB" varint format ("bytes
  are small numbers meant for a general codec such as LZ4"). A bake holds no volumes and no
  generated links.

**`Sandbox.Navigation.NavMesh`** (Sandbox.Engine.xml) — the scene component, `Scene.NavMesh`. Its
config mirrors the library: `Enabled`, `AgentHeight`, `AgentRadius`, `AgentStepSize`,
`AgentMaxSlope`, `AgentMaxDrop`, `AgentMaxJumpDistance`, `AgentMaxJumpHeight`, `GenerateLinks`,
`IncludeStaticBodies`, `IncludeKeyframedBodies`, `IncludedBodies`/`ExcludedBodies` (tag filters;
bodies tagged `nonav` are excluded by default), `DeferGeneration`, `CustomBounds`.
`Generate(PhysicsWorld)` "builds every tile in the bounds from the geometry of the world";
`GenerateTile`/`GenerateTiles` are incremental; `BakeDataToBytes(CancellationToken, PhysicsWorld)`
and `LoadFromBakedData(byte[])` round-trip a bake; scenes persist the block as
`SceneProperties.NavMesh` — `Assets/scenes/minimal.scene` has it (Enabled false, AgentHeight 64,
AgentRadius 16, AgentStepSize 18, AgentMaxSlope 40).

The scene component is the engine's integration of the `Nav` library (same bake bytes, the same
generated-links-reported-per-tile flow), and its generator consumes the **physics world** — the
mount's colliders, not render meshes.

## What geometry the mount could feed

Three candidate sources, best first:

1. **The physics world the mount already builds.** `maps/<map>/world_physics.vmdl_c` decodes into
   one static collider per collision attribute (`MapLoader.BuildCollision`), each tagged with what
   it interacts as: `solid`, `playerclip`, `npcclip`, `sky`, `window`, `citadel_blockcamera`
   (Editor/DeadlockMount/README.md). The scene generator rasterizes exactly these bodies, so
   excluding the `npcclip`, `playerclip`, `sky` and camera-blocker groups leaves the
   trooper-walkable world the content was authored for — the game's own NPC blocking arrives for
   free, which no triangle filter could reproduce. Placed props (scene objects, entity props) are
   static/keyframed physics bodies too, so crates and cover come along without extra work.
2. **The same file's triangles fed raw to `Nav.NavMesh.Build`.** `CompiledPhysics` parts carry
   mesh shapes with `Vertices` (System.Numerics.Vector3) and `Indices` (`AddShapes` →
   `AddPhysicsMesh`), plus spheres, capsules and hulls; hulls would need triangulating before a
   raw build, which the scene generator does itself. Collision-attribute tags select the shapes.
   Note the `Nav` library works in `System.Numerics.Vector3` while scene code uses
   `Sandbox.Vector3` — a marshal either way. This route is for a bake without a scene (editor
   import, offline tool), not for gameplay loads.
3. **Render aggregates.** `AggregateChunk` (ModelImporter.Aggregate.cs) holds
   `List<DeadlockPackedVertex>` + `List<int>` in world space per cell/material — the same data
   `CreateChunkMesh` uploads, so vertices/indices are indeed available per chunk, but only
   transiently during `UploadAggregates`. They are the wrong source: foliage, curtains, wires and
   the sky shell all become voxel obstacles, and the packed 48-byte vertex needs a gather-copy
   into `Vector3[]` first. Listed because it is the fallback if the physics meshes ever proved
   incomplete; the physics meshes are the curated set.

## The slope/step filtering problem

The builder has no per-triangle callback. Walkability is decided solely by: slope
(`AgentMaxSlope`), clearance (`AgentHeight`), erosion (`AgentRadius`), step-up (`AgentClimb`),
island size (`MinRegionCells`), and volumes. That is enough here:

- **Stairs.** Deadlock's lane stairs are discrete risers heroes walk without jumping. The mount's
  own swept-step march already climbs this content at a 16-unit step (24 for escorts and
  lane-planned units) and requires landing contacts with normal.z ≥ 0.7 (~45.6°) — those are the
  empirically tuned values for exactly these maps (`GroundMarchTask.TryLand`). Scene-agent settings
  inside them (`AgentStepSize` 24, `AgentMaxSlope` 45, against the template's defaults 18/40) put
  every riser the current march climbs on the mesh. A riser taller than the climb becomes a wall —
  a visible gap in the mesh, not silent drift.
- **Drops.** Generated drop links with `MaxDrop` ≈ 192 (TryLand's planned down-sweep) let troopers
  descend stair flights and ledges one-way, like the current march.
- **NPC-blocked space.** Handled by tag exclusion (source 1), not by geometry filtering.
- **Overhangs/ziplines.** `AgentHeight` clearance handles walk-under geometry; voxelization is
  2.5D per column, so bridges simply stack.

The real risk is not classification but **coverage and connectivity**: whatever the game lets
troopers cross via its own nav data rather than solid ground will be missing from a
physics-derived mesh, and tag data only covers what level design clipped. The game's shipped
navigation is the reference point (next section) and the right validation target.

## Cost

No measurements were run; file sizes are read from the map VPKs, the rest is reasoned:

- **Source geometry.** `world_physics.vmdl_c` is 12.4 MB for dl_hideout and 91.9 MB for
  dl_midtown (compressed). Compiled physics stores float3 positions plus indices, so midtown is
  plausibly several million triangles and order 100–400 MB of transient vertex/index data during a
  build, released after. Hideout's is roughly eight times smaller.
- **Build time.** TileSize 512 cells × CellSize 8 units gives 4096-unit tiles; a map midtown's
  size is a few dozen of them. Per-tile voxelization is single-digit to low-double-digit
  milliseconds on a modern core and parallelizes across workers (one `NavBuilder` each; the scene
  generator pools them). A whole-map build is plausibly seconds, not minutes. Per the project's
  own rule this needs a measured once-off on this machine before it is treated as fact.
- **Memory.** The built mesh is polygons plus cell-space vertices; `GetStats().RuntimeBytes`
  exposes it. The game's own `dl_midtown.nav` is 10.7 MB — a fair magnitude proxy for a baked
  trooper mesh of the same map; the runtime mesh is somewhat larger. Tens of MB, not hundreds.
- **Load-time cost is avoidable.** Bake once (editor import or first load) and load the bytes
  (`LoadFromBakedData`). The engine's own flow anticipates this: `BakeFilename`,
  `TakeMissingBake` ("a scene was loaded whose baked file was empty, damaged or made for an older
  version or other agent settings" → regenerate), so a stale bake fails safe into generation.

## Troopers on slopes and stairs

- **Today in the mount.** `TrooperMarch` already prefers the navmesh: when
  `Scene.NavMesh.IsEnabled` and the destination projects within 128 units
  (`MovementLayer.ProjectPoint`, "the nearest spot on the navmesh"), it adds `MoveToTask`; only
  otherwise does it add `GroundMarchTask` ("Mounted worlds can lack a navigation mesh"). The
  prefab builder already attaches `NavMeshAgent` + `NavigationLayer` (Kinematic) to every walker,
  with speeds from the game's VData (`MountedNpc.cs`: walk 248, heavy 320, run 512, acceleration
  200, turn 540). The cutover is enabling and generating the mesh, not new movement code.
- **GroundMarchTask** (MountedLaneTrooper.cs ~547–650) is a straight-line swept march: step up 16
  (24 planned), sweep across, sweep down 32 (192 planned), landing requires normal.z ≥ 0.7; one
  ±80-unit lateral detour per blocked goal, then fail; `BlockedSteps`/`BlockedPlans` counters
  exist for telemetry. It cannot route around buildings — a navmesh's core win.
- **The game's data.** `npc_units.vdata` sets `m_flStepHeight` only on special units (32 for the
  neutral bugs, 20000 for the familiar, 0 for a chess piece); lane troopers run engine defaults,
  and no slope-limit field exists per unit (the only slope values in the file are locomotion-curve
  samples). The game ships its own navigation per map —
  `maps/dl_midtown.nav` (10.7 MB) + `navflowmap` (2.8 MB) + `navspace` (55.9 MB);
  `maps/dl_hideout.nav` (303 KB) + `navflowmap` (29 KB). Troopers there walk stairs and lane ramps
  as ordinary ground; nothing in the data suggests slope behavior beyond engine defaults.

## Verdict

**Feasible, high confidence (~80%)** — but through the scene `NavMesh` generator, not by feeding
render geometry to the raw API. Point `Scene.NavMesh` at the mount's static collision with the
`npcclip`/`playerclip`/`sky`/camera groups excluded, `AgentStepSize` 24 / `AgentMaxSlope` 45 /
`AgentRadius` 16 / `AgentHeight` 64, drop links to ~192. On Hideout that should give
lane-complete NavMeshAgent trooper navigation outright; on Midtown the same settings should work
with the bake-first discipline its size demands. The 20% is concentrated in unverified plumbing
(below), not in the concept.

- `Nav.NavMesh.Build` remains the right tool only if the scene generator's body filtering proves
  too coarse: select triangles from `CompiledPhysics` by collision-attribute tag, bake offline,
  `Load`/`LoadFromBakedData` at runtime. Feeding render aggregates instead would import every
  visual-only surface as obstacle and buys nothing the physics meshes lack.
- Keep `GroundMarchTask` as the fallback: `TrooperMarch` already degrades to it per-move when the
  destination does not project, so partial coverage is safe while a bake is validated.
- Validate against the game's own answer: compare the built mesh's reachable set with the
  polygons in the shipped `dl_*.nav` per lane, rather than eyeballing trooper walks.

## Not verified here

Requires a run (builds and sessions are out of bounds for this memo):

- Triangle/vertex counts of the physics meshes and actual `Generate`/`BakeDataToBytes` time and
  `RuntimeBytes` on this machine — the cost section is reasoned, not measured.
- That `ExcludedBodies` tags propagate from the mount's collision GameObjects to the physics
  bodies the generator filters (the engine documents tag-based exclusion; the propagation is the
  plausible-but-unchecked link).
- That a `SceneLoader`-built scene accepts runtime `NavMesh.Enabled = true` + `Generate`, or a
  `LoadFromBakedData` blob, without a scene file (`minimal.scene` proves the serialization shape,
  not the runtime path).
- Real stair riser heights in dl_midtown/dl_hideout (inferred walkable from the current march's
  tuned 16/24-unit steps and hero movement, not measured from geometry).
