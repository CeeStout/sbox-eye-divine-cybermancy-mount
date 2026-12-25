using System;
using Sandbox.Npcs;

namespace EyeMount.Entities;

public sealed partial class EyeMapLogic
{
	// Integration points for host-specific systems. A listener can respond using FireOutput.
	public event Action<EyeMapEntity, string, string, GameObject> MapInput;
	internal void Notify( EyeMapEntity node, string input, string arg, GameObject who ) =>
		MapInput?.Invoke( node, input, arg, who );

	internal readonly List<EyeMapEntity> objectives = [];
	internal readonly Dictionary<int, string> missions = [];
	internal int coop;
	internal readonly HashSet<GameObject> artefacts = [];
	internal readonly List<EyeMapEntity> counters = [];
	/// <summary>Relationship entities applied and not reverted.</summary>
	internal readonly List<EyeMapEntity> relations = [];
	/// <summary>info_spawn_streum points, where makers with "Player Area" set spawn their NPCs.</summary>
	internal readonly List<EyeMapEntity> areaSpawns = [];
	readonly Dictionary<int, (string Text, float Until, Vector2 At, Color Color)> captions = [];
	float fadeBegin, fadeDuration, fadeHold;
	bool fadeOut;
	Color fadeColor;

	internal void Caption( int channel, string text, float duration, Vector2 at, Color color )
	{
		if ( string.IsNullOrWhiteSpace( text ) ) return;
		captions[channel] = (text, Time.Now + Math.Clamp( duration, 0.1f, 120 ), at, color);
	}

	internal void Fade( Color color, float duration, float hold, bool reverse )
	{
		fadeBegin = Time.Now;
		fadeDuration = Math.Clamp( duration, 0.01f, 60 );
		fadeHold = Math.Clamp( hold, 0, 120 );
		fadeColor = color;
		fadeOut = reverse;
	}

	void DrawMapHud()
	{
		UpdateGrades();
		ReadDialogueInput();
		if ( Application.IsDedicatedServer || Scene.Camera is not { } camera ) return;
		using var hud = camera.BeginHud();
		if ( sun.IsValid() && sun.IsActiveOnMap )
		{
			var dir = new Angles( sun.Keys.GetFloat( "pitch" ), sun.Keys.Angles.yaw, 0 ).ToRotation().Forward;
			var pos = camera.PointToScreenPixels( camera.WorldPosition - dir * 4096, out var behindSun );
			if ( !behindSun && !Scene.Trace.Ray( camera.WorldPosition, camera.WorldPosition - dir * 16384 ).WithoutTags( "trigger", "player", "playerclip" ).Run().Hit )
			{
				float size = Math.Clamp( sun.Keys.GetFloat( "size", 16 ), 2, 128 );
				hud.Fill = sun.Tint( "rendercolor" );
				hud.Rect( new Rect( pos - Vector2.One * size * 0.5f, Vector2.One * size ), size * 0.5f );
			}
		}
		float elapsed = Time.Now - fadeBegin;
		if ( fadeDuration > 0 && elapsed < fadeDuration + fadeHold )
		{
			float t = Math.Clamp( (elapsed - (fadeOut ? 0 : fadeHold)) / fadeDuration, 0, 1 );
			hud.Fill = fadeColor.WithAlpha( fadeColor.a * (fadeOut ? t : 1 - t) );
			hud.Rect( new Rect( 0, 0, Screen.Width, Screen.Height ) );
		}
		foreach ( var item in captions.Values )
			if ( item.Until > Time.Now )
			{
				hud.TextStyle = TextStyle.Default with { FontSize = 20, Color = item.Color, Alignment = TextFlag.Center };
				hud.Text( item.Text, new Rect( item.At * Screen.Size - new Vector2( 400, 65 ), new Vector2( 800, 130 ) ) );
			}
		foreach ( var objective in objectives )
		{
			if ( !objective.IsValid() || !objective.IsActiveOnMap ) continue;
			var pos = camera.PointToScreenPixels( objective.Location, out var behind );
			if ( behind ) continue;
			hud.TextStyle = TextStyle.Default with { FontSize = 16, Color = Color.Yellow, Alignment = TextFlag.Center };
			hud.Text( objective.Keys.Get( "ObjectiveName" ) ?? "◆", new Rect( pos - new Vector2( 150, 20 ), new Vector2( 300, 40 ) ) );
		}
	}

	internal void CountDeath( EyeNpc victim )
	{
		foreach ( var counter in counters )
			if ( counter.IsValid() ) counter.CountNpc( victim );
	}
}

public sealed partial class EyeMapEntity
{
	[Property] public Dictionary<int, SoundEvent> Voices { get; set; } = [];
	public bool IsActiveOnMap => !disabled && !TemplateOnly;
	public string Key( string key ) => Keys.Get( key );
	public void FireOutput( string name, GameObject who = null, string parameter = "" ) => Emit( name, who, parameter );
	internal Vector3 Location => actor.IsValid() ? actor.WorldPosition : WorldPosition;
	GameObject Subject => actor.IsValid() ? actor : GameObject;
	EyeMapEntity follow;
	Vector3 offset;
	int actionToken, pageNumber;

	internal static bool IsVolume( string kind ) => kind is "trigger_once" or "trigger_multiple" or "trigger_hurt"
		or "trigger_suicide" or "trigger_teleport" or "trigger_push" or "trigger_danger" or "trigger_artefacteater"
		or "trigger_energykilla" or "trigger_noshoot" or "recovery_object" or "info_artefact" or "item_ammo_balckcrow"
		or "color_correction_volume" or "func_useableladder";

	static bool Extended( string kind ) => IsVolume( kind ) || kind is "func_areaportal" or "func_areaportalwindow" or "func_occluder" or "shadow_control" or "water_lod_control" or "game_weapon_manager" or "color_correction" or "env_microphone" or "env_sun" or "filter_damage_type" or
		"info_objective" or "game_text" or "point_dialogue" or "dial_npc" or "env_fade" or "env_shake"
		or "eye_relationship" or "ai_relationship" or "point_teleport" or "point_camera" or "npc_guardian_s"
		or "npc_bullseye" or "npc_interceptor" or "npc_turret_floor" or "npc_turretdown" or "scripted_sequence"
		or "env_explosion" or "env_physexplosion" or "env_ar2explosion" or "env_fire" or "eye_mortar_field"
		or "phys_hinge" or "phys_ballsocket" or "phys_thruster" or "phys_convert" or "phys_ragdollmagnet"
		or "env_beam" or "env_spark" or "env_dustpuff" or "env_steam" or "env_bubbles" or "env_wind"
		or "func_smokevolume" or "func_dustmotes" or "func_clip_vphysics" or "info_particle_system"
		or "point_eyemymission" or "point_eyemission" or "point_eyecoopmission" or "point_eyecoopmissionmanager"
		or "alive_counter" or "dead_counter" or "spawner_control" or "info_ladder_dismount"
		or "point_eyefaction" or "reward_giver" or "point_eyemychapter" or "point_eyeloadmap" or "eye_tuto"
		or "eye_shopping" or "point_eyesaintdoor" or "point_eyereinforcements" or "point_eyedestinymaster"
		or "point_eyesuppabonus" or "point_eyestealthmissionreward" or "eye_custmission" or "logic_choreographed_scene"
		or "info_spawn_streum" or "eyepoint_hack";

	void Configure()
	{
		if ( Kind == "func_areaportal" ) disabled = Keys.GetInt( "StartOpen", 1 ) == 0;
		if ( Kind == "func_occluder" ) disabled = Keys.GetInt( "StartActive", 1 ) == 0;
		if ( Kind == "info_objective" )
		{
			disabled = Keys.GetInt( "StartActive" ) == 0;
			logic.objectives.Add( this );
		}
		if ( Kind is "dead_counter" or "alive_counter" ) logic.counters.Add( this );
		if ( Kind == "info_spawn_streum" ) logic.areaSpawns.Add( this );
		if ( Kind == "info_particle_system" ) disabled = Keys.GetInt( "start_active" ) == 0;
		if ( Kind == "env_fire" ) disabled |= (flags & 1) == 0;
		if ( Kind is "env_spark" or "env_beam" ) disabled |= (flags & (Kind == "env_spark" ? 64 : 1)) == 0;
		if ( Kind == "recovery_object" ) disabled |= Keys.GetInt( "shouldspawn", 1 ) == 0;
	}

	internal void Connect()
	{
		if ( TemplateOnly ) return;
		if ( Kind is "color_correction" or "color_correction_volume" && Grade is not null ) logic.grades.Add( this );
		if ( Kind == "env_microphone" ) logic.microphones.Add( this );
		if ( Kind.StartsWith( "info_player_solo" ) ) logic.spawns.Add( this );
		if ( Kind == "game_weapon_manager" ) LimitDrops();
		if ( Kind == "shadow_control" && Keys.GetInt( "disableallshadows" ) != 0 )
			foreach ( var lamp in logic.GetComponentsInChildren<Light>() ) lamp.Shadows = false;
		if ( Kind == "water_lod_control" ) logic.WaterDistances = new Vector2( Keys.GetFloat( "cheapwaterstartdistance" ), Keys.GetFloat( "cheapwaterenddistance" ) );
		if ( Kind == "spawner_control" ) Emit( "OnSpawn" );
		if ( Kind == "point_eyefaction" ) logic.PlayerFaction = Keys.GetInt( "faction", 1 );
		if ( Kind == "point_eyereinforcements" ) logic.Reinforcements = Keys.GetInt( "pointstogo", 1 );
		if ( Kind == "env_sun" ) logic.sun = this;
		if ( Kind is "info_objective" or "point_camera" ) Follow( Keys.Get( "parentname" ) );
		if ( Kind is "ai_relationship" or "eye_relationship" && Keys.GetInt( "StartActive" ) != 0 ) Relationships( false );
		if ( Kind == "env_shake" )
		{
			var shake = Components.Create<Sandbox.Mapping.EnvShake>();
			shake.On = false;
			shake.Amplitude = Keys.GetFloat( "amplitude", 1 );
			shake.Frequency = Keys.GetFloat( "frequency", 10 );
			shake.Duration = Keys.GetFloat( "duration", 1 );
			shake.Radius = Keys.GetFloat( "radius", 500 );
			shake.GlobalShake = (flags & 1) != 0;
			shake.ShakeView = true;
		}
		if ( Kind == "npc_interceptor" && Keys.Get( "target" ) is { } track ) Input( "FlyToSpecificTrackViaPath", track );
		if ( Kind == "point_camera" )
		{
			var camera = GameObject.Components.Create<CameraComponent>();
			camera.Enabled = false;
			camera.FieldOfView = Math.Clamp( Keys.GetFloat( "FOV", 90 ), 1, 179 );
		}
		if ( Kind is "phys_hinge" or "phys_ballsocket" ) AttachJoint();
		if ( Kind is "npc_turret_floor" or "npc_turretdown" or "npc_interceptor" ) StartDefence();
		if ( Kind is "func_useableladder" or "info_ladder_dismount" ) LinkLadder();
		ChangedState();
	}

	void Follow( string name )
	{
		follow = logic.Find( name ).FirstOrDefault();
		if ( !follow.IsValid() || follow == this ) return;
		offset = WorldPosition - follow.Location;
		logic.Track( this );
	}

	void ChangedState()
	{
		if ( Kind == "env_fire" && GetComponent<PointLight>() is { } light ) light.Enabled = !disabled;
		if ( Kind == "func_useableladder" ) GameObject.Tags.Set( "ladder", !disabled );
		if ( IsVolume( Kind ) && GetComponent<Collider>() is { } collider ) collider.Enabled = !disabled;
		if ( Kind == "info_objective" && !disabled && follow.IsValid() ) logic.Track( this );
		if ( Kind == "alive_counter" && !disabled ) CountNpc( null );
		UpdateEffect();
	}

	bool HandleInput( string op, string arg, GameObject who )
	{
		if ( Kind is "point_servercommand" or "point_clientcommand" ) return true;
		if ( Extended( Kind ) || Kind.StartsWith( "prop_vgui_" ) ) logic.Notify( this, op, arg, who );
		int id = Math.Clamp( (int)Number( arg ), 1, 999 );
		switch ( op )
		{
			case "open" or "close" when Kind is "func_areaportal" or "func_areaportalwindow":
				disabled = op == "close"; return true;
			case "changespawnpoint":
				if ( logic.spawns.Any( n => n.IsValid() && n.Kind == $"info_player_solo{id}" ) )
					foreach ( var n in logic.spawns )
						if ( n.IsValid() && n.GetComponent<SpawnPoint>( true ) is { } spawn ) spawn.Enabled = n.Kind == $"info_player_solo{id}";
				return true;
			case "starttutorial": Emit( "OnTutorial", who ); return true;
			case "chapternumber": logic.Chapter = id; return true;
			case "finishcampaign": logic.CampaignFinished = true; return true;
			case "setmaster": logic.DestinyMaster = arg; return true;
			case "start" or "cancel" when Kind == "logic_choreographed_scene":
				Choreography( op, who ); return true;
			case "use" when Kind == "prop_vgui_interface":
				string page = Keys.Get( $"text{++pageNumber}" );
				if ( string.IsNullOrEmpty( page ) ) { pageNumber = 1; page = Keys.Get( "text1" ); }
				logic.Caption( -2, page, 6, new Vector2( 0.5f, 0.7f ), Color.White );
				Emit( "OnUsed", who ); return true;
			case "use" when Kind == "eyepoint_hack":
				// The game opens its hacking minigame on these; here using one hacks it (mount default).
				if ( disabled ) return true;
				disabled = true;
				if ( GetComponent<Collider>() is { } panel ) panel.Enabled = false;
				logic.Caption( -2, $"{Keys.Get( "hacktypename" ) ?? "System"} hacked", 4, new Vector2( 0.5f, 0.7f ), Color.White );
				Emit( "OnHack1", who ); return true;
			case "changehacklevel": return true;
			case "use" when Kind == "prop_vgui_equipment": Emit( "OnUsed", who ); return true;
			case "setparent": Follow( arg ); return true;
			case "clearparent": follow = null; return true;
			case "display" when Kind == "game_text":
				float x = Keys.GetFloat( "x", -1 ), y = Keys.GetFloat( "y", -1 );
				logic.Caption( Keys.GetInt( "channel" ), Keys.Get( "message" ), Keys.GetFloat( "holdtime", 3 ),
					new Vector2( x < 0 ? 0.5f : x, y < 0 ? 0.5f : y ), Tint( "color" ) );
				return true;
			case "startdialogue" when Kind == "dial_npc":
				ShowLine( id, who ); return true;
			case "startdialogue" when Kind == "point_dialogue":
				id = Math.Min( id, 5 );
				logic.Caption( -1, Keys.Get( $"message{id}" ), Keys.GetFloat( $"displaytime{id}", 2 ), new Vector2( 0.5f, 0.8f ), Color.White );
				if ( Voices.TryGetValue( id, out var sound ) && sound is not null ) GameObject.PlaySound( sound );
				Emit( $"OnDialogue{id}", who );
				return true;
			case "fade" when Kind == "env_fade":
				logic.Fade( Tint( "rendercolor" ).WithAlpha( Keys.GetFloat( "renderamt", 255 ) / 255f ),
					Keys.GetFloat( "duration", 2 ), Keys.GetFloat( "holdtime" ), (flags & 1) == 0 );
				return true;
			case "applyrelationship": case "revertrelationship": Relationships( op == "revertrelationship" ); return true;
			case "teleport" when Kind == "point_teleport":
				foreach ( var target in logic.Find( Keys.Get( "target" ) ) ) target.Subject.WorldTransform = WorldTransform;
				return true;
			case "missiondone":
			case "missionstart":
			case "missionstop":
				logic.missions[id] = op[7..]; return true;
			case "checkmission":
				foreach ( var (index, state) in logic.missions ) Emit( $"OutMission{state}{index}", who );
				return true;
			case "launchcoopmission":
				var options = Enumerable.Range( 1, Math.Clamp( Keys.GetInt( "NumberMapMission", 1 ), 1, 64 ) )
					.Where( n => Keys.GetInt( $"Mission{n}", 1 ) != 0 ).ToArray();
				if ( options.Length == 0 ) return true;
				logic.coop = options[Game.Random.Int( 0, options.Length - 1 )];
				Emit( $"OutLaunchMission{logic.coop}", who ); return true;
			case "checkcoopmission": if ( logic.coop > 0 ) Emit( $"OutCoopMission{logic.coop}", who ); return true;
			case "coopmissioncompleted":
			case "coopmissionfailed":
				Emit( op == "coopmissioncompleted" ? "OutCoopMissionEnded" : "OutCoopMissionFailed", who );
				logic.coop = 0; return true;
			case "activate" when Kind == "info_spawn_streum":
				disabled = false; return true;
			case "activate" when Kind is "dead_counter" or "alive_counter":
				disabled = false; value = 0; CountNpc( null ); return true;
			case "respawn" when Kind == "recovery_object":
				disabled = false; SetVisible( true ); ChangedState(); return true;
			case "break" when Kind.StartsWith( "npc_" ): Emit( "OnDeath", who ); break;
		}
		return PhysicalInput( op, arg, who );
	}

	internal Color Tint( string key )
	{
		var rgb = Keys.GetVector( key, Vector3.One * 255 );
		return new Color( rgb.x / 255, rgb.y / 255, rgb.z / 255 );
	}

	// A relationship entity stays on once applied, until reverted: NPCs spawned meanwhile that match it get it too.
	void Relationships( bool reset )
	{
		if ( reset )
		{
			logic.relations.Remove( this );
			foreach ( var npc in Scene.GetAllComponents<EyeNpc>().Where( Matches ).ToList() )
			{
				npc.RestoreStance();
				foreach ( var other in logic.relations ) other.ApplyRelationship( npc );
			}
			return;
		}
		if ( !logic.relations.Contains( this ) ) logic.relations.Add( this );
		foreach ( var npc in Scene.GetAllComponents<EyeNpc>().ToList() ) ApplyRelationship( npc );
	}

	/// <summary>The crew an EYE_relationship's "or Class Target" names.</summary>
	static string CrewFromClass( int code ) => code switch
	{
		20 => "eye_streum",
		21 => "eye_federal",
		22 => "eye_bandit",
		23 => "eye_jian",
		24 => "eye_culter",
		_ => null
	};

	/// <summary>Whether this relationship entity's subjects include the NPC: by entity name, class name or (EYE_relationship) crew.</summary>
	bool Matches( EyeNpc npc )
	{
		bool eye = Kind == "eye_relationship";
		var name = Keys.Get( eye ? "target" : "subject" );
		if ( eye && CrewFromClass( Keys.GetInt( "class", 55 ) ) is { } crew && string.Equals( npc.Faction, crew, StringComparison.OrdinalIgnoreCase ) ) return true;
		if ( string.IsNullOrWhiteSpace( name ) ) return false;
		if ( string.Equals( name, npc.ClassName, StringComparison.OrdinalIgnoreCase ) ) return true;
		return logic.Find( name ).Any( n => n.Subject == npc.GameObject || n.Subject.Root == npc.GameObject.Root );
	}

	internal void ApplyRelationship( EyeNpc npc )
	{
		if ( !npc.IsValid() || !Matches( npc ) ) return;
		if ( Kind == "eye_relationship" )
		{
			foreach ( var crew in EyeNpc.Crews ) npc.MapStance( crew, Keys.GetInt( crew[4..], 10 ) );
			npc.MapStance( Factions.Player, Keys.GetInt( "player", 10 ) );
			return;
		}
		string target = Keys.Get( "target" );
		if ( target is "player" or "!player" ) npc.MapStance( Factions.Player, Keys.GetInt( "disposition" ) );
		foreach ( var other in Scene.GetAllComponents<EyeNpc>() )
			if ( other != npc && (string.Equals( target, other.ClassName, StringComparison.OrdinalIgnoreCase )
				|| logic.Find( target ).Any( n => n.Subject == other.GameObject )) )
				npc.MapStance( other.Faction, Keys.GetInt( "disposition" ) );
	}

	/// <summary>An NPC a map entity or spawner made: its keys' crew and stances, then the relationship entities that are on.</summary>
	void SetUpNpc( EyeNpc npc, EyeMapEntity keys )
	{
		npc.ApplyMapKeys( ( key, fallback ) => keys.Keys.GetInt( key, fallback ) );
		foreach ( var relation in logic.relations ) relation.ApplyRelationship( npc );
	}

	internal void CountNpc( EyeNpc victim )
	{
		if ( disabled ) return;
		float range = Keys.GetFloat( Kind == "alive_counter" ? "AliveCountdist" : "deadcountdist" );
		bool Nearby( EyeNpc npc ) => range <= 0 || npc.WorldPosition.Distance( WorldPosition ) <= range;
		if ( Kind == "alive_counter" ) value = Scene.GetAllComponents<EyeNpc>().Count( n => n != victim && n.Health > 0 && Nearby( n ) );
		else if ( victim.IsValid() && Nearby( victim ) ) value++;
		else return;
		Emit( "OutValue", victim?.GameObject, value.ToString( System.Globalization.CultureInfo.InvariantCulture ) );
	}
}

