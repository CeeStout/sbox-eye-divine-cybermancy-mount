# BSP entity inventory

60 installed maps contain 76,201 records in 161 classes. Counts describe input records, including templates and disabled instances. They do not measure successful spawns.

Each listed behavior is partial. The label identifies the conversion or runtime code path. It does not certify every flag, input or instance. Host events forward map requests to the parent game. They have no built-in economy, save or level-transition behavior. State and host data entries do not imply a rendered or gameplay effect. All records remain available through `ReadMapEntities`.

Regenerate the counts with [EntityInventory.cs](tests/EntityInventory.cs).

| Class | Records | Mount behavior |
|---|---:|---|
| `info_node` | 29,387 | Ground or air position lookup, no Source node links |
| `light` | 8,038 | Map lighting or sky |
| `infodecal` | 6,501 | Visual effect |
| `light_spot` | 5,688 | Map lighting or sky |
| `prop_physics` | 4,582 | Breakable or physics body |
| `prop_dynamic` | 1,767 | Geometry or prop |
| `env_lightglow` | 1,648 | Visual effect |
| `ambient_generic` | 1,610 | Audio |
| `point_spotlight` | 1,004 | Map lighting or sky |
| `func_brush` | 923 | Geometry or prop |
| `env_sprite` | 856 | Visual effect |
| `func_illusionary` | 763 | Geometry or prop |
| `path_track` | 756 | Motion or use |
| `info_objective` | 677 | HUD marker, activation, parenting |
| `env_soundscape` | 633 | Audio |
| `logic_relay` | 628 | Map I/O |
| `EYE_relationship` | 598 | Named NPC and faction attitudes, approximate reversion |
| `info_particle_system` | 580 | Effect-name fallbacks for selected smoke, fire, spark, dust, water and firefly effects |
| `info_ladder_dismount` | 437 | Exit point: a player leaving its ladder's top or bottom end is moved to the nearest one with standing room |
| `info_player_solo1` | 433 | Player spawn location |
| `info_spawn_streum` | 432 | Player spawn location |
| `npc_randomise_maker` | 383 | Weighted or template NPC spawning |
| `trigger_once` | 345 | Touch volume |
| `npc_culter_s` | 313 | Combat NPC prefab |
| `trigger_suicide` | 299 | Touch volume |
| `dial_npc` | 285 | Dialogue tables, responses and outputs |
| `trigger_multiple` | 284 | Touch volume |
| `env_fire` | 272 | Fire particles, light and area damage |
| `func_breakable_surf` | 267 | Breakable or physics body |
| `func_breakable` | 259 | Breakable or physics body |
| `info_player_battle` | 247 | Player spawn location |
| `npc_punk_s` | 236 | Combat NPC prefab |
| `info_artefact` | 207 | Session pickup and capture events without team scoring |
| `keyframe_rope` | 203 | Visual effect |
| `game_text` | 153 | HUD captions |
| `EYEPoint_hack` | 144 | Use hacks it at once, without the game's minigame |
| `npc_jian_s` | 135 | Combat NPC prefab |
| `logic_auto` | 132 | Map I/O |
| `func_movelinear` | 131 | Motion or use, pauses when blocked by a player or NPC |
| `point_dialogue` | 131 | Timed captions and voice cues |
| `prop_vgui_equipment` | 120 | Model and equipment use event for the host |
| `npc_cop_s` | 119 | Combat NPC prefab |
| `func_useableladder` | 117 | Ladder-tagged trigger for compatible movement controllers, on/off outputs and dismount points |
| `move_rope` | 117 | Visual effect |
| `prop_vgui_interface` | 97 | Model and text pages on use |
| `point_template` | 91 | Prop and brush templates |
| `env_entity_maker` | 90 | Prop and brush templates |
| `func_physbox` | 89 | Breakable or physics body |
| `npc_turret_floor` | 82 | Stationary line-of-sight attack, damage and death |
| `info_player_jian` | 82 | Player spawn location |
| `info_player_culter` | 80 | Player spawn location |
| `npc_template_maker` | 76 | Weighted or template NPC spawning |
| `logic_timer` | 75 | Map I/O |
| `func_rotating` | 74 | Motion or use |
| `npc_turretdown` | 73 | Stationary line-of-sight attack, damage and death |
| `scripted_sequence` | 73 | Named animation, positioning and timing outputs |
| `light_environment` | 71 | Map lighting or sky |
| `logic_choreographed_scene` | 70 | Loose VCD sequence, gesture, look-at and loop timing |
| `func_smokevolume` | 66 | Box particle approximation |
| `func_button` | 62 | Motion or use |
| `math_counter` | 61 | Map I/O |
| `worldspawn` | 60 | Geometry or prop |
| `env_fog_controller` | 59 | Visual effect |
| `trigger_hurt` | 56 | Touch volume |
| `info_target` | 55 | Named location |
| `func_door` | 52 | Motion or use; blocking with dmg, reversal, linked doors and forceclosed |
| `ai_relationship` | 52 | Named NPC and faction attitudes, approximate reversion |
| `sky_camera` | 51 | Map lighting or sky |
| `func_occluder` | 50 | Polygon occlusion of static props from the BSP occluder lump, StartActive and Enable/Disable |
| `info_player_solo2` | 49 | Player spawn location |
| `trigger_teleport` | 48 | Touch volume |
| `info_teleport_destination` | 47 | Named location |
| `env_explosion` | 47 | Radial impulse, damage and flash |
| `npc_bullseye` | 47 | Damageable target and death output, no target priority |
| `water_lod_control` | 45 | Distance fade from translucent to opaque (cheap) water between its start and end distances |
| `color_correction` | 41 | Local RAW lookup table, distance or bounds weighting |
| `point_EYEFaction` | 41 | Session faction value for the host |
| `shadow_control` | 40 | Disable-all flag only, no Source shadow tint or projection distance |
| `logic_case` | 38 | Map I/O |
| `npc_military_s` | 36 | Combat NPC prefab |
| `info_player_solo3` | 35 | Player spawn location |
| `env_dustpuff` | 35 | Particle approximation and basic activation |
| `env_fade` | 35 | Timed HUD fade |
| `point_clientcommand` | 34 | Blocked - no command execution |
| `point_EYELoadMap` | 34 | Host event - level transition request |
| `env_spark` | 34 | Particle approximation and basic activation |
| `func_areaportalwindow` | 34 | Static prop culling by area connectivity and distance |
| `point_servercommand` | 33 | Blocked - no command execution |
| `point_EYEMyChapter` | 32 | Session chapter number and campaign completion state |
| `env_tonemap_controller` | 30 | Map lighting or sky |
| `env_shake` | 30 | Native view shake |
| `recovery_object` | 30 | Pickup model, touch output and respawn |
| `npc_kraak` | 29 | Combat NPC prefab |
| `game_weapon_manager` | 27 | Named loose weapon cap only, ignores empty class names |
| `npc_fs_s` | 27 | Combat NPC prefab |
| `info_node_air` | 26 | Ground or air position lookup, no Source node links |
| `point_EYEMyMission` | 25 | Session mission state and check outputs |
| `EYE_mortar_field` | 24 | Timed radial strikes in brush bounds |
| `phys_ballsocket` | 24 | Native joint, break limits and output |
| `point_EYEMission` | 23 | Session mission state and check outputs |
| `prop_ragdoll` | 23 | Geometry or prop |
| `env_sun` | 22 | Screen-space sun marker with ray visibility test |
| `filter_activator_name` | 22 | Map I/O |
| `eye_shopping` | 21 | Host event - shop request |
| `spawner_control` | 20 | Select numbered solo spawn group |
| `npc_interceptor` | 18 | Model, flight along its path_track route (turning to face it) and ranged attack. Also a spawn-menu prefab (`EyeInterceptor`) that hunts the nearest player, circling and strafing it |
| `func_door_rotating` | 18 | Motion or use; blocking with dmg, reversal, linked doors and forceclosed |
| `env_ar2explosion` | 18 | Radial impulse, damage and flash |
| `func_dustmotes` | 18 | Box particle approximation |
| `trigger_artefacteater` | 18 | Session pickup and capture events without team scoring |
| `func_lod` | 16 | Geometry or prop |
| `func_tracktrain` | 15 | Motion or use, pauses when blocked by a player or NPC |
| `point_EYECoopMissionManager` | 15 | Session co-op selection and completion signals |
| `env_physexplosion` | 14 | Radial impulse |
| `npc_manduco` | 14 | Combat NPC prefab |
| `eye_tuto` | 13 | Tutorial output and host event |
| `point_EYECoopMission` | 13 | Session co-op selection and completion signals |
| `dead_counter` | 12 | Local EyeNpc counts and value outputs, no class filters |
| `point_EYESuppaBonus` | 12 | Host event - bonus request |
| `npc_carno` | 12 | Combat NPC prefab |
| `npc_forma` | 12 | Combat NPC prefab |
| `func_areaportal` | 12 | Static prop culling by area connectivity and distance |
| `env_wind` | 11 | Local impulse approximation |
| `trigger_energykilla` | 11 | Host event - periodic energy drain request |
| `point_EYETeamHack` | 11 | Deferred - hacking excluded |
| `env_beam` | 10 | Line between named endpoints |
| `reward_giver` | 10 | Host event - XP and currency requests |
| `phys_thruster` | 10 | Timed force at attachment |
| `point_EYEReinforcements` | 8 | Session reinforcement setting for the host |
| `env_bubbles` | 8 | Box particle approximation |
| `npc_scrab` | 8 | Combat NPC prefab |
| `info_player_solo4` | 8 | Player spawn location |
| `eye_custmission` | 7 | Host event - custom mission display |
| `trigger_danger` | 6 | Target detection and danger output |
| `npc_deus_s` | 6 | Combat NPC prefab |
| `func_clip_vphysics` | 5 | Stops props, but not players or shots |
| `phys_hinge` | 5 | Native joint, break limits and output |
| `point_EYEDestinyMaster` | 5 | Session master argument, no character selection UI |
| `color_correction_volume` | 4 | Local RAW lookup table, distance or bounds weighting |
| `env_steam` | 4 | Particle approximation and basic activation |
| `filter_damage_type` | 4 | Basic damage mask filter for mounted breakables |
| `npc_synicle_s` | 4 | Combat NPC prefab |
| `point_EYEStealthMissionReward` | 4 | Host event - stealth reward request |
| `func_rot_button` | 3 | Motion or use |
| `env_microphone` | 2 | Range-limited mounted sound notifications |
| `info_player_start` | 2 | Player spawn location |
| `prop_physics_multiplayer` | 2 | Breakable or physics body |
| `phys_convert` | 2 | Enable rigid body motion for a named model |
| `func_monitor` | 2 | Geometry or prop |
| `point_camera` | 2 | Inactive host-selectable camera and parent following |
| `npc_guardian_s` | 2 | Manduco fallback when the Guardian model is absent |
| `light_dynamic` | 1 | Map lighting or sky |
| `trigger_push` | 1 | Entry velocity impulse |
| `func_water_analog` | 1 | Geometry or prop |
| `phys_ragdollmagnet` | 1 | Impulse for compatible ragdoll bodies |
| `trigger_noshoot` | 1 | Overlapping fire blockers for mounted weapons |
| `point_teleport` | 1 | Relocate named targets |
| `weapon_FKO_Black` | 1 | Weapon pickup prefab |
| `item_ammo_balckcrow` | 1 | Ammo box model; touching it refills every reserve the player's guns use, and fires the host pickup event |
| `point_EYESaintDoor` | 1 | Host event - host must supply the door condition |
| `alive_counter` | 1 | Local EyeNpc counts and value outputs, no class filters |
