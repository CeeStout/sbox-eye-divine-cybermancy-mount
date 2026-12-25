<img src="Assets/icon.svg" width="64" height="64" alt="">

# E.Y.E.: Divine Cybermancy mount for s&box

Use the models, materials, textures, sounds, sound scripts, soundscapes, weapons, NPCs and maps from **your own installed copy**
of [E.Y.E.: Divine Cybermancy](https://store.steampowered.com/app/91700/) in s&box, through s&box's native
[game mount](https://sbox.game/dev/doc/game-mounts/) system.

| | |
|---|---|
| Mount ident | `eye` |
| Steam app | 91700 |
| Paths | `mount://eye/<original path>`, e.g. `mount://eye/models/eye/culterm.mdl.vmdl` |

No game files are included in this repository. The mount reads your local installation when you enable it,
converts each asset in memory the first time it's used, and never writes to the game folder. The only image
here is one map thumbnail (see [Legal](#legal)).

The 161 map entity classes and how far each is supported are listed in [docs/ENTITIES.md](docs/ENTITIES.md).

## Requirements

- s&box, from Steam.
- E.Y.E.: Divine Cybermancy installed through Steam on the same machine. Any Steam library folder works.
  Owning the game isn't enough: it has to be installed.

## Installing

s&box loads every mount in its `mounts` folder when it starts, so no editor is needed.

1. Download `sbox-eye-divine-cybermancy-mount-<version>.zip` from
   [Releases](https://github.com/CeeStout/sbox-eye-divine-cybermancy-mount/releases) and extract it.
2. Close s&box, then run `Install.bat`. It finds your s&box install through Steam and copies the `EYE` folder
   into `<s&box>\mounts\`. If your s&box folder isn't found, pass it: `Install.bat "D:\SteamLibrary\steamapps\common\sbox"`.

   To install by hand instead, copy the `EYE` folder into
   `C:\Program Files (x86)\Steam\steamapps\common\sbox\mounts\` (or the `sbox\mounts` folder in whichever
   Steam library holds s&box).
3. Start s&box. The mount turns on by itself when the game is installed. It's listed as `eye` in the mount list,
   and its weapons and NPCs are in the Sandbox spawn menu.

To remove it, close s&box and run `Uninstall.bat`, or delete `<s&box>\mounts\EYE`.

s&box updates can change the mount API. If the mount stops loading after an update, check for a newer release
or build it yourself.

### Building from source

From a clone of this repository, with s&box installed, run `Build.bat`. It compiles the project with s&box's
own `ProjectBuild.exe` into `build\EYE`, and `Install.bat` then installs that build.

You can also open `.sbproj` in the s&box editor, which compiles `Code/` and registers the mount for that session.

## Using the content

Once mounted, the game's content shows up in the Asset Browser under the `eye` mount, in its original
folder layout:

Maps appear in the Sandbox map selector with the game's own menu pictures.

| Content | Where | Resource |
|---|---|---|
| Models | `models/…` | `Model` (`.mdl.vmdl`), with skins as material groups (`skin1`, `skin2`…), body groups, attachments, physics and animations |
| Materials | `materials/…` | `Material` (`.vmt.vmat`) |
| Textures | `materials/…` | `Texture` (`.vtf.vtex`) |
| Sounds | `sound/…` | `SoundFile` (`.wav.vsnd`, `.mp3.vsnd`) |
| Sound scripts | `soundscripts/<name>.sound` | `SoundEvent`, e.g. `soundscripts/weapon.pistol_empty.sound` |
| Soundscapes | `soundscapes/<name>.sndscape` | `Soundscape` |
| Weapons | `entities/weapons/weapon_rotten.prefab` | Equippable weapon in a compatible inventory |
| NPCs | `entities/npcs/npc_cop_s.prefab` | Armed combat NPC |
| Interceptor | `entities/npcs/npc_interceptor.prefab` | Flying gunship that hunts the nearest player |
| Ammo | `scripts/ammo/motra.ammo` | Reserve ammo type of a gun |
| Items | `entities/items/ammo_motra.prefab`, `entities/items/item_medikit.prefab` | Ammo box and Medikit, picked up by walking into them |
| Maps | `maps/<map>.bsp.scene` | A scene: open it in the editor or load it at runtime |
| 3D skyboxes | `maps/<map>_skybox.bsp.scene` | The map's 3D skybox, which its `Skybox3D` renders (hidden from in-game lists) |

Drag models into a scene, use materials on your own geometry, play sounds and sound events, or open a map as
a scene. In code, load them like any other resource:

```csharp
var model = Model.Load( "mount://eye/models/eye/culterm.mdl.vmdl" );
var sound = await ResourceLibrary.LoadAsync<SoundEvent>( "mount://eye/soundscripts/weapon.pistol_empty.sound" );
```

Animated models have no animation graph. Play a sequence by name with a `SkinnedModelRenderer`
(`UseAnimGraph = false`, `Sequence.Name = "Idle01"`). Blend sequences play their neutral (centre) blend;
each blend is also available on its own as `sequence@column_row`.

Maps are scenes of what the map shows and plays when it starts: world geometry with baked lightmaps
(exposed the way the game's auto-exposure would), collision, props (physics props simulate), lights, fog,
sky and 3D skybox, reflection probes, decals and overlays, detail models, sprites and glows, ropes, placed
sounds and soundscapes, spawn points, and ambient light probes built from the map's baked leaf lighting
so that characters and weapons are lit by their surroundings. In Sandbox, look for the mounted weapon and NPC prefabs in the spawn menu.
Map scenes ask for a navigation mesh, and generate one at play time if the game loading them has none. Other games need compatible inventory, damage and AI systems.
NPCs default to hostile toward players. Set `HostileToPlayers` on an NPC to change that.

Imported scenes run a subset of Source entity logic in play mode. Map NPCs can spawn and fight immediately.
Doors, buttons, triggers and relays can interact. Objectives, local dialogue, turrets, physics effects and
some mission signals work in compatible scenes. For NPC dialogue use **Use** to continue or **Slot1** through
**Slot3** to choose a response. The host game can handle those controls through its own UI.

### Weapons

Clip size, rate of fire, bullet cone, pellets, damage and view kick come from E.Y.E.'s weapon code. Its damage
is divided by 10 to fit s&box's 100-health scale (a mount choice). Shotguns fire one pellet volley per pull.

The controls follow E.Y.E.'s:

- **Attack2** aims guns, stepping through the weapon's sights: iron sight, then each scope zoom, then back to
  the hip. The zoom amounts (0.8, 0.5 and 0.25 of the normal field of view)
  are mount defaults.
- **Use (E)** switches fire mode on weapons that have two, as the game's mode key does. It still uses doors and
  buttons when one is under the crosshair.
  - The FKO KA93, S6000 and Motra switch to single shots.
  - The Betty Boom fires both barrels.
  - The CROON HS-10 switches to its high-speed mode: two rounds every 0.04 s instead of one every 0.05 s.
  - The Caw Hammer's default mode fires every 0.2 s on its fire loop; its second mode waits for the pump
    (0.4 s) and plays single-shot sounds.
  - The dual BK13 fires both pistols on Attack1, at 0.09 s.
  - The 444 Bear Killer switches modes, but in the game's code its second mode changes only a value it sends
    to its client (its fire mode type); damage, rate and bullets are the same, so its shots don't change here.
- **Spread** follows each gun's own values in the game: by stance (standing, crouched, walking, running, in the
  air), growing with each shot and settling again, and narrower down the sights.
- **Explosives:** the Excidium's bolts explode on what they hit. The Spiculum's grenades explode on people and
  stick to everything else, going off when somebody comes near (you included) or when shot. The Arrancadora's
  blow explodes too; its blast radius is a mount default. The TRK fires a bullet, in the game's code as here.
- **Inventory tabs** follow Half-Life 2's, as the Sandbox game's own weapons do:
  - **1, melee:** Katana (the pair), Damocles, Arrancadora
  - **2, pistols:** Black Crow, Dual BK13, GCTG 222, 444 Bear Killer and the three pistol and blade pairs
  - **3, automatics:** CROON HS-10, Motra, Rotten Mound, KA93, S6000, Sulfatum
  - **4, shotguns and precision rifles:** Depezador, Caw Hammer, Betty Boom, Bosco, Hunting Machine, TRK
  - **5, explosives:** Spiculum Ovum, Excidium
- **Dual BK13:** Attack1 fires the right pistol and Attack2 the left, from the same magazine.
- **Blades** (Katana, Damocles, Arrancadora): a tap of Attack1 swings. Holding **Attack1** draws
  the blade back and letting go strikes: once it is ready (0.66 s for the Katana, 0.9 s for the Damocles and
  Arrancadora, with a sound) the blow does double damage, as in the game's code. Attack2 calls a charge off.
  Holding **Attack2** raises the blade to block (the game's parade animation). A blocked hit from the front lands at a quarter of its damage, and one
  in the first 0.25 s of the block is parried outright. Blasts and falls aren't blocked. These amounts are
  mount defaults; they apply to players and other damageables that publish s&box's damage events, as the
  Sandbox player does.
- **Pistol and blade pairs:** Attack2 swings the blade.
- The Caw Hammer and CROON HS-10 play their looping fire sounds while the trigger is held, ending with a tail.
- Sights show their animated reticles (the models' autoplay layers).
- Sprinting lowers the gun, and reloads and other view-model animations play their own sounds.
- An empty magazine reloads by itself once the last shot is done, as in Source, and aiming or sprinting
  gives way to the reload animation.
- Guns throw the game's own pistol, rifle and shotgun casings where their animations do (a pump shotgun's on the
  pump). Only the shooter sees them.

**Ammo.** Each gun has a reserve of its own ammo type (`mount://eye/scripts/ammo/<gun>.ammo`), shown in the
HUD. The BK13 pistols share one type, and the 444 Bear Killer shares one with its katana pair. E.Y.E. buys
ammo per weapon in its shop, so the amounts are mount defaults sized like the Sandbox game's own guns: pistols
come with three magazines (at least 36 rounds), automatics four (at most 300), shotguns three (at least 18)
and the other rifles two (at least 10). A type holds twice that. Picking up a gun you already have adds its
magazine to the reserve, ammo boxes in the spawn menu (`entities/items/ammo_<gun>.prefab`, the game's crate
model wearing that gun's label) add two magazines, and the game's own ammo crate in maps refills every reserve. NPCs never run out.
The spawn menu also has the Medikit, the game's injector, which heals 25 health (a mount default; in the game
it's a weapon).

**Hit groups.** NPC models keep their hitboxes, so bullets land on a head, chest, arm or leg and pass the
hit group to the damage as a tag (`head`, `chest`, `stomach`, `arm`, `leg`, with `left` or `right`), which games
such as Sandbox use for headshots. NPCs flinch where they're hit, and a moving NPC stops for a flinch (at most one every 2.5 seconds, so
sustained fire doesn't pin it down). The game's `sk_npc_*` hit group scales are
all 1, so the mount adds no multiplier of its own.

Check the [entity inventory](docs/ENTITIES.md) before relying on a particular class. The mount provides
partial Source behavior. It does not supply a campaign, save system or economy, nor the hacking minigame:
using a hacking point hacks it at once. Map console commands
are ignored. Effects are approximations and some English localization keys have no usable text.

## Known issues

- **Fog, sky or lighting look different from the game in Sandbox.** The Sandbox game's own environment system
  (time of day and weather) runs on every map. Left alone it now keeps a map's fog, but changing the time or
  weather, or an addon that does, can replace the map's fog and switch its lights off in daytime. The mount's
  ambient probes still light a map when its lights are off.
- **Ragdolls or gore behave oddly.** Ragdoll and gore addons take over the mount's ragdolls. Try without them.

## Troubleshooting

- **The mount isn't listed at all.** Check that `<s&box>\mounts\EYE\package.local.eye.dll` exists, and that
  s&box was restarted after installing.
- **The mount isn't listed as installed.** The game has to be installed through Steam on this machine, and
  its `EYE` content folder must exist. s&box asks Steam where the game is installed, so Steam should be running.
- **A resource shows an error model or material.** The console has a `[eye]` warning naming the file and the
  reason. Each failure is reported once.
- **A map takes a while to open the first time.** Its props and textures are converted on first use. Opening
  it again, or opening another map that shares them, is much faster.
- **Dedicated servers.** `sbox-server` didn't mount it in testing, so mounted maps load on the client only.
- **Memory use grows over a long session.** Converted resources stay cached until the mount is disabled.
  Disable and re-enable the mount to free them.

## Legal

This is an unofficial, fan-made tool. It isn't affiliated with or endorsed by Streum On Studio or Facepunch.
*E.Y.E.: Divine Cybermancy* and its content belong to their owners.

The mount only works with a legitimately installed copy of the game. It doesn't include, download,
redistribute or modify any game files, and it doesn't bypass Steam ownership or DRM. Don't publish game
content converted with it. Content stays in your game install and is converted in memory on your machine.

The exception is `Mounts/eye/thumbs/maps/`: a map selector picture for cc_point, the one map the game ships
no menu picture for, taken with s&box's own `mount_generatethumb` tool in the layout official mounts use.
Every other map's picture is the game's own, read from your install.

## Credits

- Streum On Studio, for E.Y.E.: Divine Cybermancy.
- [Facepunch](https://sbox.game), for s&box and its game mount system.

## License

The mount's code is under the [MIT License](LICENSE). The license doesn't cover E.Y.E.: Divine Cybermancy or
its content.

## Development

[docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) covers the architecture, the file formats, the diagnostics tool
and how to test against a real install.
[docs/OFFICIAL_MOUNT.md](docs/OFFICIAL_MOUNT.md) has notes and a draft for offering it to Facepunch's official
mounts.
