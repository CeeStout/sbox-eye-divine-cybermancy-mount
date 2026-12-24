# Proposing the mount to Facepunch

Notes for offering this mount to [Facepunch/sbox-mounts](https://github.com/Facepunch/sbox-mounts), the repository
of s&box's official mounts. No pull request has been opened.

## How the official repository is laid out

- One s&box project per engine family (`SourceEngine`, `GoldSrc`, `IdTech3`, `Quake`, `Doom` and others). Each
  has its own `.sbproj`, `.editorconfig`, `Code/`, `Assets/shaders/` and `Mounts/<ident>/thumbs/`, and some a
  `.gitignore`. The `.sbproj` files keep `"AI": { "EnableMcpCommunication": true }`.
- A Source game there is a small class on the shared Source loaders (`Code/Mounts/<Name>/Mount.cs`, a
  `SourceGameMount` with its ident, title, app id and content folder).
- `BuildMounts.bat` builds every project with Facepunch's `SboxBuild build-mount`, which also compiles the
  thumbnails in `Mounts/<ident>/thumbs/maps/<map>.bsp.scene.png` (written by the `mount_generatethumbs` command).
- The README lists the supported games by engine in a table (Game, Ident, Maps, NPCs, Weapons, Models, Anims,
  Sounds, Materials), ordered within each engine by the share of features supported, under a running count of
  supported games.
- Contributions follow the CONTRIBUTING.md of [sbox-public](https://github.com/Facepunch/sbox-public): a new
  feature should first be discussed in a proposal issue; pull requests stay in scope; commits group related
  changes under a concise message (with a longer summary if needed) and are squashed where appropriate; code
  follows the `.editorconfig` (`dotnet format`). The mounts README also asks contributors to review their own
  changes before opening a pull request. Facepunch's commit messages are short imperative sentences ("Fix
  reversed swing direction on one-way Source 2 prop doors").

## Where this mount already matches

- A self-contained s&box project of type `mount`: `.sbproj` (ident `eye`, same fields as the official ones),
  `Code/`, `Assets/`, and `Mounts/eye/thumbs/maps/` in the official thumbnail layout.
- Its `.editorconfig` is the one the official projects use, and the code passes
  `dotnet format whitespace Code/eye.csproj --verify-no-changes` with it.
- Spawnable prefabs frame their icons with a `ThumbnailCamera`, as the official Doom mount's things do, so a
  collider or trigger doesn't shrink the icon.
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
3. **Gameplay scope.** The official Source mount also builds gameplay prefabs (Half-Life 2's items, NPCs with
   `ModelHitboxes`), and this mount follows the same engine conventions: finite reserves keyed by
   `BaseAmmoResource`, ammo pickups on `BaseAmmoPickup`, hitboxes tagged by hit group, and prefabs tagged `npc`,
   `weapon` and `item` for the Sandbox spawn menu. Its map logic (relationships, crews, scripted sequences) goes
   further than the official mounts. All of it could stay, or the official version could keep only content.

## Before opening the pull request

- Re-run the checks in [DEVELOPMENT.md](DEVELOPMENT.md) (`eye_diagnostics`, the `docs/tests` scripts) on the
  current s&box build.
- Open a proposal issue on [Facepunch/sbox-mounts](https://github.com/Facepunch/sbox-mounts/issues) first, as
  CONTRIBUTING.md asks for new features, and link it from the pull request.
- Copy the project into a folder of its own (`EYE/`): `.sbproj`, `.editorconfig`, `.gitignore`, `Assets/`,
  `Code/` and `Mounts/`.
- Drop the standalone install tooling (`Install.bat`, `Uninstall.bat`, `Build.bat`, `tools/mount.ps1`) from the
  copy that goes upstream; official mounts are built and shipped by Facepunch.
- Add E.Y.E. to the README's Source 1 table among the fully supported games, and raise the supported-game
  count by one:

  ```markdown
  | [E.Y.E.: Divine Cybermancy](https://store.steampowered.com/app/91700) | `eye` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
  ```

- Make it one commit with a short imperative message, such as "Add E.Y.E.: Divine Cybermancy mount".
- Review the diff yourself, as the mounts README asks.

## Draft pull request description

> **Add E.Y.E.: Divine Cybermancy (`eye`, app 91700)**
>
> Adds a mount for E.Y.E.: Divine Cybermancy as its own project folder. It reads the user's installed copy and
> converts in memory: models with skins, body groups, physics and animations; materials and textures; sounds,
> sound scripts and soundscapes; the game's weapons, NPCs (the interceptor gunship among them), ammo types, ammo
> boxes and Medikit as prefabs; and its 60 maps as scenes, plus versions without their story scripting. It ships
> no game content.
>
> Gameplay follows the engine's conventions: each gun has a finite reserve of its own ammo type sized like the
> Sandbox game's guns, reloads by itself when its magazine runs dry, and NPCs take damage through hitboxes read
> from their models (head, chest, stomach, limbs), with matching flinches.
>
> Verified on s&box 26.12.18 against the Steam release:
> - all 60 maps build with no bad materials and no missing models; player spawns are lifted out of geometry or
>   dropped when there's no floor below them, and NPCs settle onto the floor as Source places them;
> - props are drawn in the pose the game draws them in, and 1,444 of the game's 1,498 collision models fit their
>   meshes (the rest are authored larger or smaller than the prop);
> - every spawn menu icon is framed on its model in the pose it's drawn in;
> - the weapon grip test passes for all 25 weapons, and the combat test (`docs/tests/Combat.cs`) and the map logic
>   tests pass.
>
> Open questions: keep it as its own project or port it onto `SourceGameMount`, and whether to keep the gameplay
> parts (weapons, NPCs, map logic).
