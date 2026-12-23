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
converts each asset in memory the first time it's used, and never writes to the game folder.

The 161 map entity classes and how far each is supported are listed in [docs/ENTITIES.md](docs/ENTITIES.md).

## Requirements

- s&box, from Steam.
- E.Y.E.: Divine Cybermancy installed through Steam on the same machine. Any Steam library folder works.
  Owning the game isn't enough: it has to be installed.

## Installing

s&box loads every mount in its `mounts` folder when it starts, so no editor is needed.

1. Download `sbox-eye-divine-cybermancy-mount-<version>.zip` from
   [Releases](https://github.com/cstout816/sbox-eye-divine-cybermancy-mount/releases) and extract it.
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
| Maps | `maps/<map>.bsp.scene` | A scene: open it in the editor or load it at runtime |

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
sounds and soundscapes, and spawn points. In Sandbox, look for the mounted weapon and NPC prefabs in the spawn menu.
Use a scene with a navigation mesh for NPC movement. Other games need compatible inventory, damage and AI systems.
NPCs default to hostile toward players. Set `HostileToPlayers` on an NPC to change that.

Imported scenes run a subset of Source entity logic in play mode. Map NPCs can spawn and fight immediately.
Doors, buttons, triggers and relays can interact. Objectives, local dialogue, turrets, physics effects and
some mission signals work in compatible scenes. For NPC dialogue use **Use** to continue or **Slot1** through
**Slot3** to choose a response. The host game can handle those controls through its own UI.

Check the [entity inventory](docs/ENTITIES.md) before relying on a particular class. The mount provides
partial Source behavior. It does not supply a campaign, save system, economy or hacking. Map console commands
are ignored. Effects are approximations and some English localization keys have no usable text.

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
redistribute or modify any game content, and it doesn't bypass Steam ownership or DRM. Don't publish game
content converted with it. Content stays in your game install and is converted in memory on your machine.

## Development

[docs/DEVELOPMENT.md](docs/DEVELOPMENT.md) covers the architecture, the file formats, the diagnostics tool
and how to test against a real install.
