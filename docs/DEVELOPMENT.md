# Developer guide

How the mount is built, how each format is converted, and how to test changes against a real install.

## Layout

```
.sbproj                      s&box project: Type "mount", ident "eye"
Code/
  Assembly.cs                global usings
  EyeGameMount.cs            BaseGameMount: detection (Initialize), indexing and registration (Mount), Shutdown
  Content/
    GameContent.cs           gameinfo.txt search paths → case-insensitive index of loose files and VPKs
    PakContent.cs            a BSP's embedded pakfile layered over the game content
    IContentSource.cs        what loaders read from (game content, or pakfile + game content)
  Formats/                   pure parsers, no engine resources: safe to unit test or reuse
    BinarySpan.cs            little-endian reader
    KeyValues/               KeyValues text (VMT, scripts, gameinfo) and VMT parameters/patch
    Vtf/                     VTF header, mips, frames, faces; pixel decoding to RGBA8888 / half floats
    Mdl/                     MDL (bones, sequences, attachments, skins, body parts), VVD/VTX, PHY, animation decoding
    Bsp/                     BSP lumps, static props, detail models, overlays, cubemaps, world lights, entity lump
    Audio/                   WAV (PCM, MS ADPCM, MP3-in-WAV, cue loops)
    Scripts/                 sound scripts and soundscapes
  Loaders/                   ResourceLoader<EyeGameMount> per resource type
    ResourceRegistry.cs      which files become which resources, at which path
    TextureLoader.cs         VTF → Texture
    MaterialLoader.cs        VMT → Material (MaterialFactory: shared caches, shader mapping)
    ModelLoader.cs           MDL → Model (ModelBuilder), ModelAnimations.cs bakes sequences
    SoundLoader.cs           WAV/MP3 → SoundFile
    ScriptResources.cs       sound scripts → SoundEvent, soundscapes → Soundscape
    MapLoader*.cs            BSP → scene (SceneLoader): MapLoader.cs world, Entities.cs props/lights/sky,
                             Effects.cs probes/sounds/sprites/decals/ropes, Details.cs detail models/overlays
  Maps/                      map-only helpers: world geometry and chunks, lightmap atlas, brush hulls
  Diagnostics/
    ConversionReport.cs      per-category successes, failures (logged once), fallbacks, timings
    MountDiagnostics.cs      the eye_diagnostics test tool
```

## Lifecycle

1. **`Initialize`** runs for every mount at startup. It only asks Steam whether app 91700 is installed and
   gets its filesystem (`InitializeContext.GetFileSystem`), which resolves secondary library folders. It
   doesn't scan anything.
2. **`Mount`** builds the content index and registers resources: about 0.1 s warm for 19,829 files. Each
   registration is a path plus a loader object; no file is opened except the small sound-script and
   soundscape files, which are parsed so their entry names can be registered.
3. **Loading.** The engine calls a loader's `Load()` the first time a resource is used and caches the result
   until unmount. Loaders never throw for bad content. They log one warning through `ConversionReport` and
   return null, and the engine shows its error resource.
4. **`Shutdown`** (unmount) drops the index, material and animation caches. Map loaders release the models,
   materials and textures they keep alive in `OnSceneUnloaded`.

Paths keep the original file name and add the engine extension (`ResourceLoader` does this per type):
`materials/foo/bar.vmt` → `mount://eye/materials/foo/bar.vmt.vmat`. GameResources have no automatic
extension, so sound events and soundscapes are registered with theirs (`.sound`, `.sndscape`).

## Conversion notes

### Textures
VTF images are decoded on the CPU. Block-compressed images that the GPU understands are uploaded as they
are through `WithMipSource`, and the rest are converted to RGBA8888 with mips. HDR float formats stay
RGBA16161616F.

### Materials
Every VMT maps onto `shaders/standard.shader` with features (`F_ALPHA_TEST`, `F_TRANSLUCENT`,
`F_ADDITIVE_BLEND`, `F_SELF_ILLUM`, `F_DETAIL_TEXTURE`, `F_UNLIT`…). The Source shader name only picks a
class (lit, unlit, sky, water, refract, decal, unsupported). Normal maps are repacked with a roughness
derived from phong/envmap settings in the layout the standard shader reads. Unsupported shaders are recorded
as fallbacks.

- **Ambient light**: the engine lights a material from `LightProbeVolume`s only when it has the `NeedsLightProbe`
  attribute, which compiled materials carry and `Material.Create` doesn't set. `MaterialLoader` sets it.
- **Dark metal** (`DarkAlbedo`): where a phong or envmap mask is black Source adds no reflection, but the standard
  shader always reflects 4%, which turns a nearly black gun flat grey. Those texels are made metallic: through the
  colour's alpha, or through `MetalnessMap` on alpha-tested materials, whose alpha is the cutout.
- **Screens and holograms** (`UnlitTwoTexture`) emit the product of their two textures, each with its own scroll.

### Models
- **Broken normals**: `ModelLoader.RepairNormals` points normals the way their surface faces on meshes where more
  than a tenth contradict it. Over half of the Depezador's do.
- **Bones are added to `ModelBuilder` in model space** whenever the model has meshes: those transforms are
  the skinning bind pose. A mesh-less skeleton (animation library) takes parent-local transforms.
- **The bind pose is the default sequence's first frame** (`MdlFile.DrawnPose`), with the vertices skinned
  into it. Source always draws a model playing a sequence; s&box draws the bind pose when nothing plays.
  studiomdl turns models compiled without `$staticprop` a quarter round in their animations instead of in
  their vertices (a car's idle holds the root at yaw 90 over a bind of yaw 0), so in their file bind pose
  props, pickups and crates faced 90° away from the game and from their own collision; parked cars stood
  nose-in to the curb. Animated models look the same either way. The weapon grip reads the same pose.
  Animation frames (`AnimationBuilder.AddFrame`) are **parent-local**. Mixing these up gives a correct
  reference pose with exploding animations.
- **Each bone gets render bounds**: the box, in the bone's space, around the vertices it moves. An animated
  model's bounds are the union of its bones' boxes, and a bone added without one is a point, so a gun's bounds
  were the few inches between its bones (w_bosco: 8 of its 51 units). Its spawn menu icon was framed by its
  collision instead, and the renderer could cull it with its barrel still in view.
- Animations: RLE-compressed rotations/positions, sectioned animations (Source's rule that the last frame
  is stored as its own section) and delta animations. Quaternions are kept in the same hemisphere as the
  previous frame because the engine blends component-wise. One-frame sequences get a second identical frame.
- `$includemodel` libraries are read once per file and matched by bone name (`AnimationCache`).
- PHY solids become physics bodies, one convex shape per IVP ledge. Ledges with children (the
  `has_children_flag` bits of a compact ledge) are the ledge tree's broad-phase hulls around the pieces below;
  adding them filled concave props in (821 of E.Y.E.'s 1,497 collision models have them: arches, corridors,
  door frames), so they're skipped.
- A single solid is in model space as the game draws the model, except for a few in their bone's space;
  `ModelLoader.PlaceSolid` keeps whichever reading fits the mesh. A solid naming no bone used to take the root
  bone's bind pose, which turned the collision of 133 models (every weapon lying in the world among them).
  A single solid with a hull past 128 edges goes in as one body whose big hulls are simplified with IVR; as
  plain collision hulls they were dropped, leaving about 200 models (gibs, haker, limacue_egg) without collision.
- A `.phy` whose checksum isn't the MDL's (the model was recompiled after its collision) is still used when its
  shape fits the mesh: the 24 `models/pubs/pancarte_*` signs fit as they are, and `crushed_wall_01_decal`'s
  collision is a uniform 4/3 of the model and is scaled down. A stale shape that fits neither way is refused.
  Across the game's 1,498 collision models, 1,444 now fit their mesh; the rest are authored larger or smaller
  than the prop (lamp sockets, cave roots, industrial_platforme02a), checked against the MDL's own hull.
- Ragdoll constraints become ball joints with limits. Bodies no
  constraint joins get a collision exclusion: posed hulls overlap (arms at the hips) and otherwise wedge
  the ragdoll upright. Hulls over 44 points are simplified with IVR, as the engine's own importer does;
  unsimplified they were dropped (character heads had no shape).
- Blend sequences: the sequence name plays the grid's centre cell; every cell is added as
  `name@column_row`. All sequences are added before any cell, so cells can't use up the per-model frame
  budget (`MaxFramesPerModel`) before a later sequence.

### Maps
`MapLoader` is a `SceneLoader`: it builds GameObjects and the engine serializes them into a `SceneFile`.

- **World**: faces are triangulated, and displacements are built from their power grid with Source's
  alternating diagonals. Everything is batched per material and lightmap page into 2048-unit chunks (one
  `ModelRenderer` each).
- **Lightmaps**: HDR samples (`ColorRGBExp32`) are packed into 2048² RGBA16F atlas pages. Each surface
  material is a copy of its base material that emits its colour times the page, on the secondary UV
  (`UseSecondaryUvForSelfIllum`). Its occlusion is black, which removes ambient light the lightmap already has but
  lets flashlights and other lights that aren't baked reach it. Self-illuminated and water surfaces, whose
  emission is taken, are unlit with the page as a Mod2X detail texture instead.
- **Baked lights** only add highlights to models on maps with ambient probes, which hold their light already.
- **Leaf ambient samples** are stored 255 times darker than the lightmaps; `BspFile.AmbientSamples` scales them.
- **Tonemapping**: an infinite `PostProcessVolume` with linear tonemapping and no auto exposure replaces the host
  game's, because the map is exposed already (mount default).
- **Exposure**: `LightmapAtlas.AutoExposure` scales the samples so the median lit texel is 0.5, clamped to the
  range the map gives its `env_tonemap_controller` through `OnMapSpawn` outputs (Source's 0.5–2 otherwise).
  Outputs aimed at anything but a tonemap controller, or with a non-positive value, are ignored: `cc_sheep`
  sends `SetAutoExposureMax 0` to an entity that doesn't exist.
- **Embedded resources**: sprites, decal definitions, sound events and soundscapes made for a map have no
  file. `MapLoader.Embed` sets `EmbeddedResource { ResourceCompiler = "embed" }` on them, so the scene
  serializer writes their properties inline instead of an unresolvable path.
- **Decals and overlays** use the `Decal` component (it projects along its forward axis; texture u runs along
  its right, v along its down). Because the world is unlit with the lightmap baked into its colour, a decal
  replaces that colour, so each one is tinted with the lightmap texel under it (`LightAt`).
- **Detail models** are merged per 2048-unit cell into one model (`StaticVertex`), since maps have up to
  14,466 of them.
- **Envmap probes** come from the cubemap lump (vbsp removes `env_cubemap` entities), as realtime probes that
  render once when enabled, the way s&box's own legacy map loader sets them up.
- **Collision**: solid brushes become convex hulls (planes intersected three at a time, bevels skipped), plus
  a mesh for displacements. A brush's contents decide what it stops (`BrushCollision.BarrierOf`), and each kind
  gets its own collider, since tags belong to the object:
  - *solid, window*: everything.
  - *grate* (railings, trusses, wire mesh; also models whose own contents say so): tagged `grate`, which the
    mount's guns ignore, as Source's do. Blades, players and props stop at it. Other games' guns stop too.
  - *player clip*: tagged `playerclip`, s&box's name for it, which guns shoot past. One that NPCs don't mind is
    also tagged `nonav`, so the navigation mesh ignores it.
  - *NPC clip*: no collider, only a `NavMeshArea` that blocks the navigation mesh.
  - `func_clip_vphysics`: tagged `effect`, which meets props but not players or shots.
  Displacements flagged as not colliding, and movers flagged "Not Solid" or "Passable", get no collider.
- **Runtime resource names** start with `eye_runtime/`, not `mount://`. Scene deserialization resolves a
  `mount://` name through the mount's file table first and warns for every resource it doesn't list.
- **Sky**: the six faces become one RGBA16F cube, exposed as the map is. The face order and the pixel remap for each face come from
  Source's sky table and a measurement of the engine's cube axes (see `MapLoader.Entities.cs`). The sky
  material is created with `anonymous: false` so the serialized scene finds it by name. Its
  `SkyIndirectLighting` is off (see below).

## Engine behaviour found while building this

These cost time to discover. Check them again when the engine updates.

| Finding | Consequence |
|---|---|
| `ModelBuilder.AddBone` takes model-space transforms when the model has meshes | See Models above |
| Cube textures uploaded with more than one mip render black (`TextureCubeBuilder.WithMips(n).WithData`), in every data layout tried (face-major, mip-major, smallest mip first); `Texture.Update` has no face or mip argument | Cubes are single-mip. The sky's indirect-lighting probe, which samples lower mips, showed garbage, so it's off; reflections come from envmap probes |
| Runtime `GameResource`s (sprites, decal definitions…) referenced by components serialize as a path | Give them `EmbeddedResource { ResourceCompiler = "embed" }` so the scene carries them inline |
| `LineRenderer` draws `VectorPoints` in world space; `TrailTextureConfig.Texture` is obsolete | Ropes use a `shaders/line.shader` material with `g_tColor` set |
| Anonymous runtime materials can't be found by name after a scene is serialized | Materials referenced by components (the sky) are created with `anonymous: false` |
| Scene deserialization looks up `mount://` names in the mount's file table first and warns for each miss | Runtime map resources use the `eye_runtime/` prefix |
| `SoundFile.IsLoaded` is false until `LoadAsync()`/`Preload()` | Normal lazy loading, not a failure |
| `GC.*` APIs are not allowed in mount code | Memory is measured from outside (the diagnostics harness) |
| `LightProbeVolume.Texture` is an RGBA16F volume, grid x × y × (z·6): one run of z slices per face, faces +X +Y +Z −X −Y −Z, in the volume's local space (verified with colour tests) | `AmbientProbes` resamples the BSP's leaf ambient cubes into it; the texture is named so the serialized scene finds it |
| `SoundEvent.Decibels` is obsolete | Source sound levels become `Distance` |
| A weapon with no `PrimaryAmmoType` has a bottomless reserve (`int.MaxValue`, the HUD's 999+) | Guns get real ammo types |
| `BaseCombatWeapon.AutoReload` reloads only from `DryFire`, on a trigger pull with an empty magazine | `EyeWeapon.ReloadWhenEmpty` |
| A `UseHitboxes` trace returns whichever is closer, a collider or a hitbox; the NPC hull box is closer | `EyeWeapon.BulletTrace` looks past hulls |
| A bone added to `ModelBuilder` without bounds is a zero-size box, and an animated model's bounds are its bones' boxes | `ModelLoader.BoneBounds` (see Models above) |
| Particle sizes don't follow their GameObject's world scale; view models render through the camera's near plane (1 unit) like anything else | Scaled view models parent effects to unscaled stand-ins, and their scale keeps the nearest geometry clear of the near plane |
| A prefab's icon is fitted to `GameObject.GetBounds()`, which takes in colliders and triggers; mount prefab icons are cached by path, so a better framing never reaches a cached icon | Spawnable prefabs carry a `ThumbnailCamera` framed on the drawn model (see Spawnable content); adding it also changes the cache key |

## Diagnostics

`Code/Diagnostics/MountDiagnostics.cs` loads resources through the engine's normal paths
(`Texture.Load`, `Material.Load`, `Model.Load`, `SoundFile.Load` + `LoadAsync`,
`ResourceLibrary.LoadAsync<SoundEvent|Soundscape|SceneFile>`), checks each result and writes a markdown
report: counts per category, success rate, average and worst times, totals (meshes, bones, sequences,
texels, audio length), failures grouped by reason, and shader fallbacks.

In the editor console:

```
eye_diagnostics              // 100 of each category, 1 map
eye_diagnostics 500 3        // 500 of each category, 3 maps
eye_diagnostics 0 -1         // everything, every map (slow, and uses a lot of memory)
```

The report is logged and written to `eye-diagnostics.md` in the project's data folder. From editor scripts
or tests:

```csharp
var report = await EyeMount.Diagnostics.MountDiagnostics.RunAsync( sample: 300, maps: 0,
	categories: ["textures", "materials"] );
```

Samples are an even spread over the sorted list, so runs are repeatable. Everything loaded stays cached,
so large runs should be split by category with a remount in between.

## Building

`Build.bat` runs `tools/mount.ps1 -Action Build`. It finds s&box through Steam's registry keys and library
folders and runs the engine's `bin/managed/ProjectBuild.exe --project .sbproj --out build/EYE`, which writes
`package.local.eye.dll`. s&box loads every DLL in `<s&box>/mounts/<folder>/` at startup, so `Install.bat`
copies `build/EYE` (or the `EYE` folder of a release zip) there and `Uninstall.bat` removes it. Both refuse
while s&box is running, since the DLL is locked; `-IgnoreRunning` skips that check. Pass `-SboxPath` (or a
folder argument to the batch files) if detection fails.

`tools/mount.ps1 -Action Package -Version v0.1.0` (after a build) writes `dist/sbox-eye-divine-cybermancy-mount-v0.1.0.zip`.
It contains `EYE/package.local.eye.dll`, `Install.bat`, `Uninstall.bat`, `tools/mount.ps1`,
`README.md` and `LICENSE`.

## Testing changes

1. Open the project in the editor with the game installed. The `eye` compiler must build with no errors.
2. Disable and enable the mount to pick up loader changes. Resources that are already loaded stay cached
   until then, including failures.
3. Run `eye_diagnostics` for the categories you touched and compare against a run from before your change.
4. For visual changes, open the content: drop models into a scene, and open maps such as
   `mount://eye/maps/tm_xeno.bsp.scene` (small, outdoor, displacements) and
   `mount://eye/maps/br_marsarena.bsp.scene` (3D skybox, brush entities).
5. Map builds log one line per map with counts and phase timings (`[eye] map maps/…`).

## Rules for contributions

- Never commit game files, extracted or converted content, or caches. `.gitignore` covers the usual
  locations. Don't add test assets taken from the game.
- Only original code and properly licensed dependencies.
- Keep loaders lazy: nothing may read or convert game content during `Initialize` or `Mount` beyond the
  index and the small script files.
- Report problems through `ConversionReport` (one warning per file), never by throwing out of a loader.
- Format with the `.editorconfig` (the one Facepunch's mount projects use): `dotnet format whitespace
  Code/eye.csproj --verify-no-changes` must pass. `Code/eye.csproj` is written by the editor.

## Spawnable content and map logic

The mount registers prefabs from the local weapon manifest, scripts and modding FGD.
`EntityResources` selects classes, `EntityPrefabs` builds their components lazily, and
`EyeWeapon` and `EyeNpc` extend the engine combat classes. Both view and world parts use
`EyeViewModel`. Only the view part belongs on the camera. The view part is scaled toward the camera
(`WeaponPartLoader.ViewScale`), which leaves the picture unchanged but puts the muzzle behind the Sandbox
flashlight, 16 units in front of the eyes; muzzle flashes and tracers come from full-size stand-ins. Past 100 degrees of field of view the view model is
drawn larger, up to `WideViewScale` at 120, so the hands nearest the camera stay clear of its near plane. Casings (`EyeCasing`) follow the view model's own
events (6001, and 5091 for a left gun) instead of the engine's `EjectBrass`, which throws one with every shot. Each spawnable prefab has a `ThumbnailCamera` child
(`EntityPrefabLoader.AddThumbnailCamera`) at the angle the Sandbox spawn menu draws mounted prefabs from, fitted
to the model's drawn vertices in the pose its icon shows (`ModelLoader.DrawnPoints`: an NPC's idle, otherwise
the default sequence), so every icon fills its frame the same way whatever its hull or trigger. Clip, rate, cone, pellets, damage
and view kick come from `WeaponStats`, a table read from E.Y.E.'s weapon classes in `bin/server.dll`
(damage ÷ 10, a mount scale). Sights, sprint poses, recoil sequences and animation-event sounds
(`AE_CL_PLAYSOUND`, event 5004) come from the view model's sequences; zoom amounts are mount defaults.
Every E.Y.E. gun toggles a fire mode field between 1 (default) and 4; `WeaponStats` records what each class's
fire code does with mode 4, and `WeaponStats.FireLoops` the sound slots it loops through `WeaponSound`.
Autoplay delta sequences (`STUDIO_AUTOPLAY | STUDIO_DELTA`, the sights' `viseur_autoplay`) become
`EyeBoneTrack`s that `EyeViewModel` adds to the animated bones each frame. `SetBoneTransform` takes a
transform relative to the renderer, although the engine documents it as world space.
Blades charge while Attack1 is held (`EyeWeapon.StartCharging`): the charge times and the doubled damage are the
game's code's, and `EyeViewModel` holds `ACT_VM_CHARGE_MELEE`, then plays the power hit for the way the player moves.
Controls follow the game's: Attack2 aims, Use switches the fire mode (`EyeWeapon.LookingAtUsable` leaves Use
to pressables under the crosshair), the dual BK13 (`EyeWeapon.OffhandGun`; its view model's second muzzle,
`muzzledual`, marks it) fires its left gun on Attack2 and both guns through `ACT_VM_AUTO`, and blades block on
Attack2 with `ACT_VM_PARADECENTER1`. Blocking scales hits in an `IDamageable.IEvents.OnDamaging` listener on the
weapon; that only reaches damageables that publish the event, as the Sandbox player does.

Reserve ammo: `AmmoTypes` registers one `BaseAmmoResource` per family at `scripts/ammo/<id>.ammo` (the BK13
pistols share `bk13`, the 444 Bear Killer and its katana pair `bk444`), and an `entities/items/ammo_<id>.prefab`
box of two magazines (`EyeAmmoPickup`, the engine's `BaseAmmoPickup` handed to the toucher's inventory on touch,
since the Sandbox game's inventory only picks weapons up itself). The inventory keys reserves by resource path, so the
types must be real mount resources, not embedded ones. Starting reserves and caps are mount defaults sized after
the Sandbox game's guns. NPCs hold `BaseNpcInventory`, whose reserve never runs out. `EyeWeapon.ReloadWhenEmpty`
reloads an empty magazine on its own (Source's `ItemPostFrame`); the engine's `AutoReload` waits for a dry fire.

Hitboxes: `MdlFile.Hitboxes` is the first hitbox set (`mstudiobbox_t`, 68 bytes). `ModelLoader.AddHitboxes`
adds them with their hit group as tags (`head`, `chest`, `stomach`, `arm`/`leg` plus `left`/`right`, `gear`),
and NPC prefabs get `ModelHitboxes`. The NPC hull box is then tagged `playercontroller`, as the Sandbox game's
NPCs' is, and the Sandbox game's guns trace without that tag. A plain `UseHitboxes` trace meets the hull before
the hitboxes inside, so `EyeWeapon.BulletTrace` looks past a hull whose character has hitboxes. A model without
hitboxes keeps an untagged hull, which is what gets shot.

NPC crews are factions (`eye_federal`, `eye_jian`, `eye_culter`, `eye_bandit`, `eye_streum`), each friendly to
itself. The players' crew (point_EYEFaction: Culter unless Jian) sides with players. `EyeNpc.OnDamaged` drops the
engine's grudge against an attacker its faction likes, so crossfire doesn't split a crew. Map NPCs and spawners
apply `classave` (My Crew) and their stance keys through `EyeNpc.ApplyMapKeys`. Relationship entities stay on
once applied (`EyeMapLogic.relations`) so later spawns get them, and EYE_relationship's `class` targets a whole
crew. Makers with `PlayerArea` spawn at `info_spawn_streum` points.

Placement: NPCs snap to the floor within 256 units as they start (`EyeNpc.OnStart`, Source's `UTIL_DropToFloor`).
In play, `EyeMapLogic.SettleSpawnPoints` moves a spawn point whose standing room is blocked onto the floor up to
64 units above it, and removes one with no room there or no floor within 1,024 units below (the map keeps the
rest): a few of the game's spawns are buried in floors or walls, where Source's stuck check frees the player,
and a few hang over long drops.

Map selector pictures: `MapLoader.GetThumbnail` returns the game's `materials/vgui/maps/menu_thumb_<map>`
(borrowing the br_ or cc_ map's for tm_, cm_cu_ and cm_ variants). Maps without one use
`Mounts/eye/thumbs/maps/<map>.bsp.scene.png`, made with s&box's `mount_generatethumb` command, the layout
Facepunch's mounts use. `Build` copies them into the build's `Assets/eye_thumbs`, which s&box mounts for an
installed mount; mount code can't reach the engine's internal thumbs file system.
A map with a sky_camera also registers `maps/<map>_skybox.bsp.scene` (developer only): the 3D skybox area's
faces, props, sprites, overlays, decals, ropes and lights at native size, plus the 2D sky, because the engine
draws the skybox scene's sky behind a `Skybox3D` rather than the map's. The map holds a `Skybox3D` scaled by the
sky_camera's scale about its origin, with the sky_camera's fog as its `FogOverride`, and an `EyeSkybox` that
loads the skybox scene by path when the map loads. Fog colours are converted from Source's gamma space to the
linear colour s&box's `Fog` blends in and exposed as the map is; Source squares the fog amount, so the falloff
exponent is 2 and the opacity `fogmaxdensity` squared. Fog uses view depth, has no sun glare and doesn't fog the 2D sky.

`EyeMapLogic` belongs to one imported world. It indexes names before firing initial outputs.
Pending outputs use simulation time, file order, a maximum of 8,192 outstanding callbacks
and 512 deliveries per fixed step. Cascades continue on the next step. Unsupported inputs
are ignored. No console, map change or external script execution is exposed. For custom
integration call `EyeMapEntity.Input( "Open" )` on a bound door. For unbound classes use
`EyeGameMount.ReadMapEntities( "maps/cc_sheep.bsp" )`. This reads a BSP into memory on
demand without constructing a scene. The returned records preserve duplicate keys.

The dispatcher handles common movement, use, damage, touch, sound, visibility, relay,
timer, case, counter and NPC spawn inputs. Makers use mapped classes and a subset of
the FGD weights. Template makers use the referenced NPC class at the maker position.
They do not reproduce custom squad rules or the original game's spawn search.
Joints set `LocalFrames` attachment from where the map puts them, since automatic attachment moves the body's
origin onto the joint, and anchor to a motionless `Rigidbody` of their own when the map names only one entity.
`func_door`s with "Touch Opens" open for players who walk into them. One that would only slide by its own
thickness (New Eden's `door_entree_03`) slides aside instead (mount default).
Set `RestoreLights` to false on the imported world if the host game deliberately
disables local lights during startup.

### Host integration

Use the `EyeMapLogic` component on the imported world. Subscribe to its `MapInput` event while the host
component is enabled and unsubscribe on disable. The event supplies the node, lowercase input, argument
and optional activator. Inputs come from map data. Validate them against host permissions and allowlists.
The hook is a notification, including for inputs the mount itself handles. It is not a console or scripting API.
For a game-specific condition, call `node.FireOutput( "OutSaintDoor", player )` only when the host
has established that the condition is met.

* Read `node.Key( "targetname" )` and `node.IsActiveOnMap` after world initialization. Named roots
  resolve within their own world. The scene includes defaults as well as references to generated content.
* Set `UseDialogueKeys` to false when the host owns input. The built-in bindings share Sandbox's
  inventory slots. Use `world.Conversation?.Respond( index )` with 0 for continue or 1–3 for replies.
  Dialogues read the local map-specific table and English localization. Missing text may display a token.
* `world.ReportSound( position, source )` feeds range-based microphone triggers. The mount reports its own
  gunfire and explicit sound starts. It does not monitor all system audio.
* `world.NearestNode( position, airborne )` returns a nullable world position. `LadderExits` gives a ladder's
  linked dismount positions. `CheapWaterBlend( distance )` exposes the Source water LOD interval for a host shader.
* The `EyeVisibility` component is present on maps with compiled area portals. Disable it to diagnose
  missing props. It restores only renderers it hid. It never disables simulation or collision.
* Dialogue, color grading and mission state are local. Network synchronization and game-specific reward
  validation are the host's responsibility. No server or client command text is forwarded.

### Editor checks

Run these files through the editor CLI from the project root in PowerShell 7.
The inventory check needs the mount enabled. For the motion and extended checks enter play mode first
and wait until the player joins. It creates and destroys a temporary test hierarchy.

```powershell
foreach ($name in 'EntityInventory', 'MapLogic', 'ExtendedLogic', 'CueLogic', 'WorldLogic', 'MoverLogic', 'WeaponGrips', 'Combat') {
    $path = (Resolve-Path "docs/tests/$name.cs").Path
    sbox-cli --call run_csharp (ConvertTo-Json -Compress @{path=$path})
}
```

`WorldLogic` checks the occlusion test and reports the occluder and LOD water data of the open map.
`MoverLogic` needs a player on a map with occluders and `water_lod_control` (cc_sheep). It covers door blocking
and reversal, `forceclosed`, ladder dismounts, occluder culling from the ground nodes and water opacity.
`WeaponGrips` holds every mounted world model on a citizen's `hold_R` and checks the muzzle and hand alignment.
`Combat` needs a player: it checks a gun's ammo type and reserve, the reload after an emptied magazine, an ammo
box, the Medikit, and a bullet reaching an NPC's hitboxes. `MapScan` runs on a map scene open in the editor (not play mode)
and reports missing models and textures, spawn points that play mode will lift or remove, and NPCs placed with
no floor below; open each map with `open_scene` to sweep all 60.
`CueLogic` covers dialogue selection, choreography cancellation, nearest positions and the portal plane
boundary. `ExtendedLogic` needs a player and temporarily adds the mounted weapon fire blocker. Use an
isolated test session. `MapData.cs` is an optional heavier editor check. It reads BSPs through the mounted
content index and validates brush and portal references without creating scenes. It uses editor reflection
and requests garbage collection between groups. It is outside the shipped mount assembly.

For a full scene conversion run, avoid loading all 60 scenes into an editor with limited free memory.
Check working set and system commit between scene loads. Remounting alone can leave resource references
in the editor. For routine checks, keep the default map sample or open a representative map individually.

To check only prefabs, run this snippet through the same editor tool.

```csharp
return await EyeMount.Diagnostics.MountDiagnostics.RunAsync(
    sample: 0, maps: 0, categories: ["entity prefabs"] );
```

For a combat smoke test, spawn two different hostile crews on walkable navigation
with clear sight lines. Check targeting, damage, death and held models. In Sandbox,
equip a Rotten, fire once and reload. Check clip counts, view animation and muzzle
direction. Leave play mode to discard the test actors.
