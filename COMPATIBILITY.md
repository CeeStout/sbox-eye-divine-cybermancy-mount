# Compatibility

How well each kind of E.Y.E.: Divine Cybermancy content works through this mount, measured against a real
install. Ratings:

- **Fully supported**: loads and behaves like the original, as far as we tested.
- **Partially supported**: loads and is usable, but parts are approximated or missing (listed).
- **Unsupported**: not converted.
- **Untested**: implemented but not verified against the game.

Numbers come from the mount's own diagnostics tool (`eye_diagnostics`, see [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)).
A "pass" means the engine returned a valid resource and the tool's checks succeeded: textures have a size,
materials don't use the error shader, models have meshes or animations, sounds decode and have a length,
sound events have at least one sound, and maps build a scene. A pass doesn't prove the result *looks* right.
Visual checks were done separately and are listed where they were made.

## Test environment

| | |
|---|---|
| Date | 2026-12-23 |
| Game | E.Y.E.: Divine Cybermancy, Steam app 91700, installed in a **secondary** Steam library on another drive |
| Content | 19,829 files indexed under `EYE/` (one search path from `gameinfo.txt`, no VPKs) |
| Engine | s&box editor (current public build on the test date), Windows 11 |
| Mount | indexing and registration: 82–142 ms warm, about 0.9 s on the first mount after the editor starts |

## Summary

| Category | Rating | Registered | Tested | Passed | Success |
|---|---|---:|---:|---:|---:|
| Install detection and mounting | Fully supported | – | – | – | – |
| Textures (VTF) | Fully supported | 5,329 | 1,500 | 1,500 | 100% |
| Materials (VMT) | Partially supported | 4,845 | 1,500 | 1,500 | 100% |
| Models (MDL/VVD/VTX/PHY) | Partially supported | 1,618 | 600 | 600 | 100% |
| Animations | Partially supported | (in models) | 600 models | 26,746 animations | – |
| Sounds (WAV/MP3) | Fully supported | 1,223 | 1,223 | 1,223 | 100% |
| Sound scripts → sound events | Fully supported | 936 | 936 | 936 | 100% |
| Soundscapes | Partially supported | 93 | 93 | 93 | 100% |
| Maps (BSP) | Partially supported | 60 | 60 | 60 | 100% |
| Particles, HUD, fonts, surface properties | Unsupported | – | – | – | – |

Samples are an even spread over the alphabetically sorted list, so repeated runs test the same files.

## Detection and mounting: Fully supported

- Found through Steam (`IsAppInstalled` / `GetFileSystem`), which knows every library folder: verified with
  the game in a secondary library.
- Search paths come from `EYE/gameinfo.txt` in Source's order, with `_english` localized folders and
  `*_dir.vpk` archives when they exist. E.Y.E. ships neither, so VPK reading was checked with a synthetic
  archive instead: preload data, data inside the `_dir` file, data in `_000`, and mixed-case paths all read
  back byte for byte through the mount's content index. It hasn't been tried with a real VPK of this game.
- Lookups are case-insensitive with forward slashes. Original paths are kept:
  `models/eye/culterm.mdl` is `mount://eye/models/eye/culterm.mdl.vmdl`.
- Nothing is converted at mount time; every resource is built on first use and cached until unmount.
- Unmounting releases the content index, material caches and animation caches. Remounting was exercised
  many times during testing.

## Textures: Fully supported

1,500 / 1,500 sampled VTFs loaded (591.7 million texels), 15.7 ms average, 226 ms worst (a large normal map).

- VTF 7.0–7.5 in DXT1/3/5, every 8-bit RGB/RGBA/BGRX ordering, 565/5551/4444, I8, IA88, A8, P8, UV88/UVWQ/UVLX
  and RGBA16161616(F). E.Y.E.'s HDR textures are kept as half floats.
- Cubemaps become cube textures. Animated textures upload their first frame only.
- Single-mip cube textures only: cube uploads with a mip chain render black in this engine version (every
  data layout was tried, and the engine has no per-face or per-mip upload to work around it). The sky
  therefore doesn't light the scene; reflections come from the maps' envmap probes instead (see Maps).

## Materials: Partially supported

1,500 / 1,500 sampled VMTs built a material (29.2 ms average). Every material maps onto the engine's
standard shader with features, so nothing fails, but the look is approximated:

- **Matching**: base texture, normal map, alpha test, translucency, additive, `$nocull`, self-illumination
  (base alpha or mask), Mod2X detail textures, `$color`/`$color2` tint, `$basetexturetransform`,
  `TextureScroll`, unlit shaders, and `patch` materials with `insert`/`replace`.
- **Approximated**: phong becomes roughness, and `$envmap` becomes a glossier surface that reflects the
  map's envmap probes (Source's per-material cubemaps aren't used). Detail blend modes other than Mod2X use overlay. Water and refract become tinted
  translucency. `DecalModulate` becomes translucent darkening.
- **Missing**: `$ssbump` (ignored), material proxies other than texture scrolling, and `$envmapmask`.
- 16 shader types used only by engine post-processing and screen effects (`screenspace_general`, `engine_post`,
  `motionblur`, `subrect`…) fall back to unlit and are flagged in the diagnostics (46 of the 1,500 sampled
  materials). They aren't meant to be placed on surfaces.

## Models: Partially supported

600 / 600 sampled models loaded: 1,337 meshes, 3,791 bones, 26,746 animations (22,751 sequences plus
3,995 individual blend cells), 281 attachments, 361 material groups, and 542 with physics. 134.4 ms average. The slowest were the playable characters,
which pull in the shared 899-sequence animation library: about 1.4 s cold, then cached.

- MDL 44–48, VVD 4, VTX 6–7, PHY. **Supported**: skeleton, LOD 0 geometry, skins (`skin1`, `skin2`… material
  groups), body groups, attachments, collision hulls, ragdoll bodies with ball joints and limits, surface
  properties, and `$includemodel` animation libraries.
- **Visually checked**: characters (Culter, Jian, Mentor, Rimanah, player models), a weapon, props, and a
  first-person view model playing its idle with the hands holding the weapon correctly.
- **Not converted**: LODs past 0, hitboxes, eyeballs. Flexes (facial morphs): none of the game's 1,627 models
  has any (`numflexdesc` is 0 in every file), so there is nothing to convert.
- Animation-only `.mdl` files (10, no `.vvd`) aren't registered as models. They're used through the models
  that include them. `models/npc_female_anim.mdl` ships a `.vvd` that doesn't match its `.mdl` and loads as
  animations only.

## Animations: Partially supported

- Sequences are decoded from the MDL's animation blocks, including sectioned animations and delta
  animations, and baked to clips at their original frame rate. Characters idle and run correctly in the
  tested cases (checked visually frame by frame).
- Blend sequences (grids picked by pose parameters, such as aim and move yaw) play their centre cell, the
  neutral one: aiming ahead, moving forward. Every cell is also its own animation, named
  `sequence@column_row` (for example `body_trans_y@0_0`), so any direction can be played.
- **Not converted**: blending between cells at runtime, IK rules, events, activities and pose parameters.
  There is no animation graph, so animations play by name (`SkinnedModelRenderer` `Sequence.Name`).

## Sounds: Fully supported

1,223 / 1,223 sound files decoded (3 h 8 min of audio). Cold: 19.6 s total, 16 ms average.

- WAV (8, 16 and 24-bit PCM, Microsoft ADPCM, MP3 in WAV) and MP3. Decoded durations matched the source files in the checks
  made (for example `222_mono_fire.wav` 1.2698 s, `alarm_loop_01.wav` 2.351 s).
- Source loop cue points become looping sounds with the same loop start.
- Sounds load lazily: `SoundFile.IsLoaded` stays false until `LoadAsync()` or `Preload()`, which is normal.

## Sound scripts: Fully supported

936 / 936 sound events loaded. Entries come from `scripts/game_sounds_manifest.txt`. Each becomes
`mount://eye/soundscripts/<name>.sound` with its waves, random selection, volume and pitch ranges.
Sound level becomes distance (Source's linear falloff) and `SNDLVL_NONE` becomes a UI (2D) sound.

- 277 entries are left over from Half-Life 2 (airboat, ATV and so on). Their waves don't ship with E.Y.E., so
  they aren't registered.
- Channels, `CHAN_*` priorities and sound operators have no equivalent and are ignored.

## Soundscapes: Partially supported

93 / 93 soundscapes loaded (134 looping and 68 random sounds), at `mount://eye/soundscapes/<name>.sndscape`.

- `playlooping` becomes a looped sound and `playrandom` a random ("sting") sound with its repeat time.
  `playsoundscape` is flattened into the parent with its volume.
- **Missing**: `dsp` effects, sound positions (`position`/`origin`), and random sound attenuation beyond the engine
  defaults. Maps place their `env_soundscape` entities (see Maps).
- 4 soundscapes whose sounds don't ship aren't registered.

## Maps: Partially supported

All 60 maps built (`mount://eye/maps/<name>.bsp.scene`): 716,898 faces, 15,776 displacements,
3.31 million triangles, 40,875 static props, 2,515 brush entities, 10,140 lights and 1,368 spawn points.
None was missing a prop model. The latest full run (all 60 in one editor session, after the additions below)
took 193 s: median 2.1 s, worst 10.5 s (`cc_new_eden`), with no warnings in the log. A warm rebuild of a
large map takes about 1 s. Building every map one after another raised the editor's working set by about
10.6 GB, because every converted model and texture stays cached until unmount.

The counts below are what all 60 maps placed, against what the map files contain:

| Feature | Status |
|---|---|
| World brushes and displacements | Supported. Chunked into 2048-unit render models; displacements smoothed and textured |
| Collision | Supported. World brushes as convex hulls, displacements as a mesh, solid brush entities, static prop collision |
| Lightmaps | Supported. HDR lightmaps packed into 2048² RGBA16F atlases and applied with the standard shader's Mod2X detail layer (world becomes unlit + baked light) |
| Exposure | Partially supported. E.Y.E.'s lightmaps are physically dim (median 0.04 linear) and relied on Source's auto-exposure. The mount does that once per map: the median lit texel is brought to 0.5, within the exposure range the map sets on its `env_tonemap_controller` at spawn (Source's 0.5–2 when it sets none). Resulting exposure: 0.8 to 2.0, median 2.0 (37 maps at the 2.0 limit). It doesn't adapt as the camera moves, as Source's does |
| Static props | Supported. Position, angles, skin, collision; props in the 3D skybox are scaled |
| Detail models (`detail.vbsp` rocks and rubble) | Supported. 29,959 in 4 maps, merged into one model per 2048-unit cell, no collision (as in Source). They don't fade with distance. No map uses detail sprites |
| Pakfile (embedded) content | Supported. Materials, textures and models in the BSP's pakfile take priority for that map |
| 2D sky | Supported. All 60 maps get their sky; face orientation verified on all six faces. HDR-only skies with an alpha scale are expanded. The sky doesn't light the scene (see Textures) |
| 3D skybox | Supported. Built from the `sky_camera` area at its scale (45 maps), checked visually on `br_marsarena` |
| Fog | Supported. `env_fog_controller` becomes distance fog with the map's colour and range (56 maps) |
| Lights | Partially supported. Point and spot world lights (first 256, no shadows), `light_environment` sun and ambient. Baked lightmaps carry the real lighting |
| Reflections (`env_cubemap`) | Partially supported. 1,529 envmap probes: each cubemap position vbsp kept becomes a probe that renders the map once when enabled (at most 64 per map, spread evenly). Source stores no influence box, so each reaches about halfway to its neighbours |
| Spawn points | Supported. `info_player_*` and `info_spawn_streum` become spawn points |
| Brush entities | Partially supported. Visible ones render (doors, `func_brush`, `func_illusionary`…); basic door, button, rotating, train and linear motion |
| Physics props | Supported. 4,020 `prop_physics*` and `func_physbox` get a rigidbody and dynamic collision, except those flagged motion-disabled; "start asleep" is kept |
| Dynamic props | Partially supported. Placed with model, skin, colour and default animation |
| Water | Partially supported. Water surfaces render as tinted translucency (mount default opacity 0.6); no refraction, reflection or volume. On the 45 maps with `water_lod_control`, water fades to opaque between its cheap-water start and end distances, standing in for Source's switch to cheap water |
| Decals (`infodecal`) | Supported. 6,276 of 6,501 projected onto the nearest brush surface at the texture's size × `$decalscale`, tinted by the lightmap under them; the other 225 have no brush surface within 12 units or a missing texture. Visually checked (text reads the right way) |
| Overlays (`info_overlay`) | Supported. 1,327 of 1,327 projected at their quad's size and orientation, lightmap-tinted. Overlays bigger than one face aren't clipped to their face list, so a decal can also land on a prop in its box |
| Sprites (`env_sprite`, `env_glow`, `env_lightglow`) | Partially supported. 2,504 of 2,504 as camera-facing sprites with their colour and additive mode. Light glows have no occlusion fade and are sized approximately (Source sizes them on screen) |
| Ropes (`move_rope`, `keyframe_rope`) | Partially supported. 199 spans drawn as textured cylinders hanging as parabolas with the rope's slack. They don't simulate or sway |
| Sounds (`ambient_generic`) | Partially supported. 1,591 of 1,610 placed with volume, pitch, radius, "play everywhere" and "start silent"; loops come from the wave's cue point. The other 19 name sounds the game doesn't ship |
| Soundscapes (`env_soundscape`) | Partially supported. 625 placed as soundscape triggers with their radius; the nearest one in range plays and stays on after you leave, as in Source. Source also requires line of sight; this doesn't. `env_soundscape_triggerable` is placed disabled |
| Particles (`info_particle_system`) | Partial. Named effects use native particle approximations. Original PCF graphs are unsupported |
| Visibility (PVS, areaportals, occluders) | Partial. Area portals gate static prop renderers. Active `func_occluder` polygons from the BSP occluder lump hide static props whose whole bounds lie behind one polygon from the camera; adjacent polygons aren't merged, so a prop straddling two isn't hidden. World chunks, dynamic props and NPCs still use engine culling. No Source PVS |
| Entity logic | Partially supported. See the entity tests below |

Sprites, decal definitions, sound events and soundscapes built for a map are embedded in its scene, so they
survive the scene being serialized (checked on `cc_ancient`: every sprite, decal, sound and soundscape
component still had its resource in the scene the editor opened).

## Weapon, NPC and entity tests

The [class inventory](docs/ENTITIES.md) lists all 161 classes. The inventory distinguishes partial behavior, data for host games, blocked commands and deferred hacking. The following tests were run separately from the earlier map conversion benchmark.

| Category | Support | Evidence |
|---|---|---|
| Weapon scripts and weapons | Partial | 24 player weapons and one NPC-only weapon built. Three scripts skipped. Sandbox accepted and equipped the Rotten. PrimaryAttack reduced its clip from 30 to 29 and Reload restored 30. Reserve ammo was unlimited. Handling uses mount defaults where scripts omit values. |
| NPCs | Partial | 13 prefab classes built. The editor combat test observed hostile targeting, damage and death. Movement needs navigation. Crew relationships, loadouts and health are approximations. |
| Prefab parts | Partial | 49 view and world model prefabs had renderers. On a citizen's hold_R bone all 25 world models had the hand bone on hold_R (0.00 units). All 22 guns pointed the muzzle along +X (dot ≥ 0.999) with the model's top along +Z (≥ 0.997). The three melee weapons use the same hand-to-hold turn, so their blades point up. A lit screenshot showed the Rotten in a two-handed rifle pose and the dual katana resting blade-up. The NPC grip is the original hand bone and is unchanged. |
| Map entity metadata | Supported on this installation | 76,201 records in 161 classes from all 60 BSPs, including 9,497 comma-delimited output entries. |
| Map behavior | Partial | On cc_sheep, 20 trigger colliders loaded and a template maker spawned a Looter at the maker origin. A player entered a real one-shot trigger and it fired. ForceSpawn created one prop at the expected template offset. A synthetic relay with two outputs advanced a counter and opened a linear mover by 80 units. |

The editor checked 87/87 prefab resources in 11.85 seconds. This measures construction and component presence.
The map inventory reads entity lumps only. The 60-map geometry benchmark above predates these runtime changes.
After them, all 60 scenes were rebuilt again, one map per call with a free-memory check between maps:
60/60 returned a scene. Total time was 330 s, median 4.1 s and worst 19.8 s (`cc_tuto2`). These times
come from several editor sessions with different cache states, so they don't compare with the
benchmark above. A separate parser check read all 60 BSPs without building scenes. All 3,869 brush
model references and 92 area-portal links were in range.
One cc_sheep scene rebuild took about 11 seconds and logged existing PHY checksum mismatches on sign props.

The editor initially disabled all 317 imported local lights during play startup on cc_sheep.
After startup recovery, 317 were active. This checks component state, not visual parity.
Sandbox's own `PlayerViewmodelHands` component sometimes logs "Cannot access a member on null" from its Update. One fresh play start on cc_sheep logged it before a player existed, before any E.Y.E. weapon was given. Repeated switching between E.Y.E. and sandbox weapons, with firing, logged nothing in two later runs, and weapons kept working. The component is part of the sandbox package, not this mount.

Doors, linear movers and trains now check for obstruction. Each step traces the mover's oriented collision bounds to its next pose. A player or NPC in the way blocks the move unless they're standing on the mover. Following Source's door logic, the blocker takes `dmg` damage every 0.5 s. A door with a non-negative wait reverses, together with same-named moving doors, and fires OnBlockedOpening or OnBlockedClosing. `forceclosed` doors keep going. Movers that don't reverse (linear movers, trains and doors with wait -1) pause until the way clears rather than crushing. Physics props aren't treated as blockers: the engine pushes them. Trains still lack complete path behavior. Breakables disappear
without fragments. Trigger filters, timing, NPC makers and targeting implement a subset of Source behavior.
Point spotlights use a cone light without a volumetric beam. Multiplayer replication and dedicated servers are untested.

### Mover, ladder, occluder and water tests

[MoverLogic.cs](docs/tests/MoverLogic.cs) runs in play mode on cc_sheep with a spawned player. [WorldLogic.cs](docs/tests/WorldLogic.cs)
checks the occlusion math and the loaded data. [WeaponGrips.cs](docs/tests/WeaponGrips.cs) measures every weapon on a citizen hand.

| Check | Result |
|---|---|
| Door opening into the player | Blocked, fired OnBlockedOpening and returned to its closed position |
| `forceclosed` door into the player | Kept moving past 140 units |
| Leaving a ladder at its bottom end | Player placed on the linked `info_ladder_dismount` (+2 units) |
| Occlusion math | A box behind a square occluder is hidden from both sides; a box partly outside it or in front of it isn't |
| cc_sheep occluders | 14 `func_occluder`, 69 polygons, 306 vertices; up to 826 of 1,690 static props hidden from one of 400 ground nodes |
| cc_sheep water | 21 water surfaces split out, fade distances 1000 to 2000; observed opacity 0.60 to 1.00 |

### Extended entity tests

| Check | Observed result |
|---|---|
| cc_sheep | 926 ground nodes, 28 objective entities, two grading tables and four point dialogue entities with resolved English text and voice resources. Confirmed a marker toggle, invoked dialogue, selected an NPC reply and started a 16-cue scene. |
| cc_new_eden | 56 combat NPCs observed during play, one joint and 30 active particle effects. Some dialogue keys were missing or commented out in the installed language files. |
| cc_purge | Loaded 12 portals and 24 directed area links for 433 static prop renderers. Disabling area culling restored all 354 props it had hidden in one camera position. |
| Synthetic entity test | Passed on all three scenes. Checked a mission output, objective activation, teleport, sound notification, command isolation and overlapping fire blockers. |
| Choreography | All 47 loose VCD files parsed with at least one cue. This checks parsing only. Sequence playback, gesture fallback, look-at and timed loops do not reproduce actor schedules or blending. |

The ground and air node lists support nearest-position queries. They do not generate navigation links.
Ladders depend on a host movement controller that recognizes the ladder tag. Turrets and the interceptor
use simplified range and visibility tests. They do not share the combat NPC's squad AI. Physics forces,
damage masks, counter filters and particle motion are approximate. Color grading selects one table at
a time, uses a 16-slice conversion and tests volumes by their bounds. Screen-space elements have not
been visually compared with the original game.

Mission state is per imported world and lasts for the session. Host events expose requests for rewards,
shops, level changes and other game-specific behavior. They do not grant currency, load saves or
switch scenes. Hacking remains deferred. The mount never executes client or server commands.

## Unsupported content

| Content | Notes |
|---|---|
| Particles (`.pcf`) | No converter. Files stay in the game folder |
| HUD, VGUI layouts (`resource/*.res`), fonts | Game UI. No s&box equivalent |
| Surface properties (`scripts/surfaceproperties*.txt`) | Models use the engine's surfaces with the same name when one exists; E.Y.E.'s own definitions aren't loaded |
| Compiled scene archives, expressions and VCD flex animation | Unsupported. Loose VCD playback is partial |

## Known limitations

- Converted resources are cached per mount and only released on unmount. Loading many maps or thousands of
  models in one session uses a lot of memory.
- Map builds run while the scene is opened. The first build of a large map converts its props and can pause
  the editor for several seconds (up to about 10 s); later builds of any map that shares them are faster.
- Envmap probes render when the map opens: up to 64 cubemap renders at 128² each.
- Ratings were measured on one install, on Windows, in the editor. Running games and dedicated servers use
  the same loaders but were **untested**.

