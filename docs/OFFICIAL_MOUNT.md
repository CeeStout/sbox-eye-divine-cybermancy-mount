# Proposing the mount to Facepunch

Notes for offering this mount to [Facepunch/sbox-mounts](https://github.com/Facepunch/sbox-mounts), the repository
of s&box's official mounts. No pull request has been opened.

## How the official repository is laid out

- One s&box project per engine family (`SourceEngine`, `GoldSrc`, `IdTech3`, `Quake`, `Doom` and others). Each
  has its own `.sbproj`, `Code/`, `Assets/shaders/` and `Mounts/<ident>/thumbs/`.
- A Source game there is a small class on the shared Source loaders (`Code/Mounts/<Name>/Mount.cs`, a
  `SourceGameMount` with its ident, title, app id and content folder).
- `BuildMounts.bat` builds every project with Facepunch's `SboxBuild build-mount`, which also compiles the
  thumbnails in `Mounts/<ident>/thumbs/maps/<map>.bsp.scene.png` (written by the `mount_generatethumbs` command).
- The README lists the supported games by lowercase ident. Contributions follow
  the CONTRIBUTING.md of [sbox-public](https://github.com/Facepunch/sbox-public), which
  asks contributors to review their own changes before opening a pull request.

## Where this mount already matches

- A self-contained s&box project of type `mount`: `.sbproj` (ident `eye`), `Code/`, `Assets/`, and
  `Mounts/eye/thumbs/maps/` in the official thumbnail layout.
- It ships no game files. It reads the user's install, converts in memory, and reports problems once per file
  through `ConversionReport` instead of throwing.
- Uses only the public mount API (`BaseGameMount`, `ResourceLoader<T>`, `SceneLoader<T>`, `PrefabBuilder`). It
  needs no engine changes.
- MIT licensed; contributing it means relicensing the code under the official repository's terms.

## Decisions for the maintainers

1. **Its own project or the shared Source loaders.** E.Y.E. is a Source game, but this mount has its own BSP,
   MDL, VTF, VMT, sound script and FGD readers, plus E.Y.E.-specific code: its weapon table from
   `bin/server.dll`, its crews and relationship entities, its map logic. Adding it as its own `EYE` project folder
   is the smallest change. Moving it onto `SourceGameMount` would mean porting the E.Y.E.-specific parts onto
   Facepunch's Source loaders and dropping the duplicated format code.
2. **Thumbnails.** Official mounts ship a generated picture for every map. This mount uses the game's own menu
   pictures at runtime and ships only cc_point's (the game has none). Running
   `mount_generatethumbs eye` would produce pictures for all 120 map scenes (60 maps and their scriptless versions).
3. **Gameplay scope.** Weapons, NPCs and map logic go beyond what the official Source mounts do. They could stay,
   or the official version could keep only content (models, materials, sounds, maps).

## Before opening the pull request

- Re-run the checks in [DEVELOPMENT.md](DEVELOPMENT.md) (`eye_diagnostics`, the `docs/tests` scripts) on the
  current s&box build.
- Remove `"AI": { "EnableMcpCommunication": true }` from `.sbproj` if it's present: it's an editor setting for
  local tooling.
- Drop the standalone install tooling (`Install.bat`, `Uninstall.bat`, `Build.bat`, `tools/mount.ps1`) from the
  copy that goes upstream; official mounts are built and shipped by Facepunch.
- Review the diff yourself, as CONTRIBUTING.md asks.

## Draft pull request description

> **Add E.Y.E.: Divine Cybermancy (`eye`, app 91700)**
>
> Adds a mount for E.Y.E.: Divine Cybermancy as its own project folder. It reads the user's installed copy and
> converts in memory: models with skins, body groups, physics and animations; materials and textures; sounds,
> sound scripts and soundscapes; the game's weapons and NPCs as prefabs; and its 60 maps as scenes, plus
> versions without their story scripting. It ships no game content.
>
> Verified on s&box 26.12.18 against the Steam release:
> - all 120 map scenes load, with no missing materials beyond one the game itself references and lacks;
> - the weapon grip test passes for all 25 weapons.
>
> Open questions: keep it as its own project or port it onto `SourceGameMount`, and whether to keep the gameplay
> parts (weapons, NPCs, map logic).
