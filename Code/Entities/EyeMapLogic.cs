using System;
using System.Globalization;
using EyeMount.Formats.Bsp;

namespace EyeMount.Entities;

/// <summary>One dispatcher per imported world. Never execute console or script text from a BSP.</summary>
public sealed partial class EyeMapLogic : Component
{
	// Imported lights can be disabled during the transition from an editor scene to play mode.
	[Property] public List<Light> InitialLights { get; set; } = [];
	[Property] public bool RestoreLights { get; set; } = true;
	TimeUntil checkLights;
	TimeUntil nextCheck;

	protected override void OnUpdate()
	{
		// The host may turn all local lights off several frames after the scene starts.
		// Only recover a complete blackout, during startup. Respect later switches and individual edits.
		DrawMapHud();
		if ( !RestoreLights || checkLights <= 0 || nextCheck > 0 ) return;
		nextCheck = 1;
		if ( InitialLights.Count < 2 || InitialLights.Any( l => l.IsValid() && l.Enabled ) ) return;
		if ( checkLights < 15 ) checkLights = 0;
		foreach ( var light in InitialLights )
			if ( light.IsValid() && light.GetComponent<EyeMapEntity>() is null ) light.Enabled = true;
	}

	readonly Dictionary<string, List<EyeMapEntity>> targets = new( StringComparer.OrdinalIgnoreCase );
	readonly List<EyeMapEntity> active = [];
	readonly PriorityQueue<Action, (float, long)> pending = new();
	long order;

	protected override void OnStart()
	{
		checkLights = 30;
		if ( IsProxy ) return;
		EnsureNavMesh();
		SettleSpawnPoints();
		var nodes = GetComponentsInChildren<EyeMapEntity>().ToArray();
		foreach ( var node in nodes ) Register( node );
		foreach ( var node in nodes ) if ( node.Kind == "point_template" ) node.PrepareTemplate();
		foreach ( var node in nodes ) node.Begin();
		foreach ( var node in nodes ) node.Connect();
	}

	/// <summary>
	/// A few of the game's spawn points sit inside the floor (cm_sheep's by 31 units) or deep in a wall, where
	/// Source's movement code nudges a stuck player free, and a few hang over a long drop (br_risingsun's at the
	/// edge of its island, nearly 2,000 units up). A spawn whose standing room is blocked moves up onto the floor
	/// within 64 units above it. One with no room there, or with no floor within 1,024 units below, is removed, as
	/// long as the map keeps other spawns.
	/// </summary>
	void SettleSpawnPoints()
	{
		// The player's standing box, two units narrower than Source's 32 so that grazing a wall isn't a block.
		var hull = BBox.FromPositionAndSize( Vector3.Up * 36, new Vector3( 30, 30, 72 ) );
		SceneTraceResult Stand( Vector3 from, Vector3 to ) =>
			Scene.Trace.Box( hull, from, to ).WithoutTags( "trigger", "player", "playerclip", "npc" ).Run();
		bool Settle( SpawnPoint spawn )
		{
			var origin = spawn.WorldPosition;
			if ( Stand( origin + Vector3.Up, origin + Vector3.Up ).StartedSolid )
			{
				var drop = Stand( origin + Vector3.Up * 64, origin + Vector3.Up );
				if ( drop.StartedSolid || Stand( drop.EndPosition + Vector3.Up, drop.EndPosition + Vector3.Up ).StartedSolid ) return false;
				origin = drop.EndPosition;
			}
			var floor = Scene.Trace.Ray( origin + Vector3.Up * 8, origin + Vector3.Down * 1024 ).WithoutTags( "trigger", "player", "npc" ).Run();
			if ( !floor.Hit ) return false;
			spawn.WorldPosition = origin;
			return true;
		}

		var spawns = GetComponentsInChildren<SpawnPoint>( true ).ToList();
		var unusable = spawns.Where( s => !Settle( s ) ).ToList();
		if ( unusable.Count < spawns.Count )
			foreach ( var spawn in unusable ) spawn.Destroy();
	}

	/// <summary>
	/// The mount's map scenes ask for a navigation mesh, but a game may load the map into a scene of its own
	/// that has none, leaving NPCs unable to move. Generate one from the map's collision in that case.
	/// </summary>
	void EnsureNavMesh()
	{
		var nav = Scene.NavMesh;
		if ( nav is null || Scene.IsEditor || nav.IsEnabled || nav.IsGenerating ) return;
		nav.GenerateLinks = true;
		_ = nav.Generate( Scene.PhysicsWorld );
	}

	internal void Register( EyeMapEntity node )
	{
		node.Init( this );
		var name = node.Keys.Get( "targetname" );
		if ( string.IsNullOrEmpty( name ) ) return;
		if ( !targets.TryGetValue( name, out var group ) ) targets[name] = group = [];
		group.RemoveAll( n => !n.IsValid() );
		group.Add( node );
	}

	internal void Track( EyeMapEntity node )
	{
		if ( !active.Contains( node ) ) active.Add( node );
	}

	internal IEnumerable<EyeMapEntity> Find( string name ) =>
		name is not null && targets.TryGetValue( name, out var group ) ? group.Where( n => n.IsValid() && !n.TemplateOnly ).ToArray() : [];

	internal EyeMapEntity Previous( string name ) => string.IsNullOrEmpty( name ) ? null :
		targets.Values.SelectMany( group => group ).FirstOrDefault( n => n.IsValid() && n.Kind == "path_track" &&
			string.Equals( n.Keys.Get( "target" ), name, StringComparison.OrdinalIgnoreCase ) );

	internal void After( float delay, Action action )
	{
		if ( pending.Count < 8192 && float.IsFinite( delay ) )
			pending.Enqueue( action, (Time.Now + Math.Max( 0, delay ), order++) );
	}

	/// <summary>Doors that open when a player walks into them (spawnflag 1024, "Touch Opens").</summary>
	internal readonly List<EyeMapEntity> touchDoors = [];
	TimeUntil nextTouch;

	void OpenTouchedDoors()
	{
		if ( touchDoors.Count == 0 || !nextTouch ) return;
		nextTouch = 0.1f;
		touchDoors.RemoveAll( door => !door.IsValid() );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var feet = player.WorldPosition;
			var body = new BBox( feet + new Vector3( -16, -16, 0 ), feet + new Vector3( 16, 16, 72 ) );
			foreach ( var door in touchDoors ) door.TouchedBy( player.GameObject, body );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		// Bound cyclic zero-delay relays and preserve file order for simultaneous events.
		long cutoff = order;
		for ( int i = 0; i < 512 && pending.TryPeek( out _, out var due ) && due.Item1 <= Time.Now && due.Item2 < cutoff; i++ )
			pending.Dequeue()();
		OpenTouchedDoors();
		for ( int i = active.Count - 1; i >= 0; i-- )
			if ( !active[i].IsValid() || !active[i].Tick() ) active.RemoveAt( i );
	}
}

public sealed partial class EyeMapEntity : Component, Component.ITriggerListener
{
	[Property] public string Kind { get; set; }
	[Property] public List<string> Data { get; set; } = [];
	[Property] public Vector3 Size { get; set; }
	[Property] public string SpawnPath { get; set; }
	internal BspEntity Keys { get; } = new();
	readonly Dictionary<int, int> counts = [];
	readonly HashSet<GameObject> touching = [];
	EyeMapLogic logic;
	Vector3 origin, travel, axis;
	Rotation rotation;
	float progress, goal, speed, angle, wait, next, value;
	bool disabled, locked, spinning, fired;
	int flags, generation;
	GameObject user, actor;

	internal static bool Moves( string kind ) => kind is "func_door" or "func_door_rotating" or "prop_door_rotating"
		or "func_tracktrain" or "func_movelinear" or "func_button" or "func_rot_button" or "func_rotating";
	internal static bool Supports( string kind ) => Extended( kind ) || Moves( kind ) || kind is "logic_auto" or "logic_relay" or "logic_timer"
		or "npc_template_maker" or "npc_randomise_maker" or "point_template" or "env_entity_maker" or "math_counter" or "logic_case" or "trigger_once" or "trigger_multiple" or "trigger_hurt" or "trigger_suicide"
		or "trigger_teleport" or "info_teleport_destination" or "func_breakable" or "func_breakable_surf" or "func_physbox"
		or "func_brush" or "filter_activator_name" or "path_track" or "path_corner";

	internal void Init( EyeMapLogic owner )
	{
		logic = owner;
		for ( int i = 0; i + 1 < Data.Count; i += 2 ) Keys.Pairs.Add( (Data[i], Data[i + 1]) );
		flags = Keys.GetInt( "spawnflags" );
		disabled = Keys.GetInt( "StartDisabled" ) != 0 || Kind == "ambient_generic" && (flags & 16) != 0;
		if ( Kind is "env_sprite" or "env_glow" or "point_spotlight" && (flags & 1) == 0 ) disabled = true;
		locked = (flags & 2048) != 0 || Keys.GetInt( "locked" ) != 0;
		value = Keys.GetFloat( "startvalue" );
		origin = WorldPosition;
		rotation = WorldRotation;
		Configure();
		if ( !Moves( Kind ) || Kind == "func_tracktrain" ) return;
		wait = Keys.GetFloat( "wait", Kind == "func_movelinear" ? -1 : 3 );
		var dir = Keys.GetVector( "movedir" );
		var forward = new Angles( dir.x, dir.y, dir.z ).ToRotation().Forward;
		float distance = Keys.GetFloat( "movedistance" );
		if ( distance == 0 ) distance = Math.Max( 0, Vector3.Dot( forward.Abs(), Size - 2 ) - Keys.GetFloat( "lip" ) );
		if ( Kind == "func_door" && distance < 8 && Math.Abs( forward.z ) < 0.1f && Math.Max( Size.x, Size.y ) > 32 && Size.z > 64 )
		{
			// One of New Eden's entrances slides by its own thickness, along its thin side, and would stay in the way:
			// it slides aside, as the map's other entrances do (mount default).
			forward = Size.x > Size.y ? Vector3.Forward : Vector3.Left;
			distance = Math.Max( Size.x, Size.y ) - 2;
		}
		if ( Kind == "func_button" && (flags & 1) != 0 ) distance = 0;
		travel = forward * distance;
		if ( Kind.Contains( "rot" ) )
		{
			axis = (flags & 64) != 0 ? Vector3.Forward : (flags & 128) != 0 ? Vector3.Left : Vector3.Up;
			angle = Keys.GetFloat( "distance", 90 ) * ((flags & 2) != 0 ? -1 : 1);
			travel = Vector3.Zero;
			distance = Math.Abs( angle );
		}
		speed = Math.Max( 1, Keys.GetFloat( "speed", 100 ) ) / Math.Max( 1, distance );
		progress = goal = Math.Clamp( Keys.GetFloat( "startposition" ), 0, 1 );
		if ( Kind.StartsWith( "func_door" ) && (flags & 1) != 0 ) progress = goal = 1;
		if ( Kind.StartsWith( "func_door" ) && (flags & 1024) != 0 ) logic.touchDoors.Add( this );
		ApplyPose();
	}

	/// <summary>A closed door that opens to the touch opens for a player against it. Physics keeps them a little apart.</summary>
	internal void TouchedBy( GameObject player, BBox body )
	{
		if ( disabled || locked || TemplateOnly || goal != 0 || progress != 0 || GetComponent<ModelCollider>() is not { } door ) return;
		if ( door.GetWorldBounds().Grow( 6 ).Overlaps( body ) ) Input( "Open", "", player );
	}

	internal void Begin()
	{
		if ( TemplateOnly ) return;
		if ( !string.IsNullOrEmpty( SpawnPath ) && (flags & 2048) == 0 )
		{
			var prefab = GameObject.GetPrefab( SpawnPath );
			if ( prefab.IsValid() )
			{
				actor = prefab.Clone( WorldTransform );
				if ( actor.GetComponent<EyeNpc>() is { } npc )
				{
					npc.MapSource = this;
					SetUpNpc( npc, this );
				}
			}
		}
		if ( disabled ) { SetVisible( false ); return; }
		if ( Kind == "func_tracktrain" ) InitTrain();
		if ( IsMaker ) StartMaker();
		if ( Kind == "logic_auto" ) { Emit( "OnMapSpawn" ); Emit( "OnNewGame" ); }
		if ( Kind == "logic_timer" ) Timer( ++generation );
		if ( Kind == "func_rotating" && (flags & 1) != 0 ) Input( "Start" );
	}

	void Timer( int token )
	{
		logic.After( Math.Max( 0.05f, Keys.GetFloat( "RefireTime", 1 ) ), () =>
		{
			if ( !this.IsValid() || token != generation || disabled ) return;
			Emit( "OnTimer" );
			Timer( token );
		} );
	}

	internal void Emit( string output, GameObject activator = null, string parameter = "" )
	{
		if ( !logic.IsValid() ) return;
		for ( int i = 0; i < Keys.Pairs.Count; i++ )
		{
			var pair = Keys.Pairs[i];
			if ( !pair.Key.Equals( output, StringComparison.OrdinalIgnoreCase ) ) continue;
			var parts = pair.Value.Split( pair.Value.Contains( (char)27 ) ? (char)27 : ',' );
			if ( parts.Length < 2 ) continue;
			int used = counts.GetValueOrDefault( i );
			if ( parts.Length > 4 && int.TryParse( parts[4], out int limit ) && limit > 0 && used >= limit ) continue;
			counts[i] = used + 1;
			string arg = parts.Length > 2 && parts[2] != "" ? parts[2] : parameter;
			logic.After( parts.Length > 3 ? Number( parts[3] ) : 0, () =>
			{
				if ( parts[0] is "!self" or "!caller" )
				{
					if ( this.IsValid() ) Input( parts[1], arg, activator );
				}
				else if ( parts[0] == "!activator" )
				{
					if ( activator.IsValid() ) activator.GetComponent<EyeMapEntity>()?.Input( parts[1], arg, activator );
				}
				else foreach ( var target in logic.Find( parts[0] ) ) target.Input( parts[1], arg, activator );
			} );
		}
	}

	static float Number( string s ) => float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n ) && float.IsFinite( n ) ? n : 0;

	void SetVisible( bool visible )
	{
		if ( actor.IsValid() ) actor.Enabled = visible;
		if ( IsVolume( Kind ) ) return;
		foreach ( var renderer in GetComponents<ModelRenderer>() ) renderer.Enabled = visible;
		foreach ( var sprite in GetComponents<SpriteRenderer>() ) sprite.Enabled = visible;
		foreach ( var light in GetComponents<SpotLight>() ) light.Enabled = visible;
		foreach ( var collider in GetComponents<Collider>() ) collider.Enabled = visible;
	}

	public void Input( string input, string arg = "", GameObject activator = null )
	{
		if ( !logic.IsValid() || IsProxy || string.IsNullOrWhiteSpace( input ) ) return;
		string op = input.Trim().ToLowerInvariant();
		if ( HandleInput( op, arg, activator ) ) return;
		if ( op == "toggle" && Kind == "ambient_generic" ) op = disabled ? "playsound" : "stopsound";
		if ( op == "toggle" && !Moves( Kind ) ) op = disabled ? "enable" : "disable";
		// func_occluder takes Activate and Deactivate (eye.fgd).
		if ( Kind == "func_occluder" ) op = op switch { "activate" => "enable", "deactivate" => "disable", _ => op };
		switch ( op )
		{
			case "kill":
				if ( actor.IsValid() ) actor.Destroy();
				GameObject.Destroy();
				return;
			case "lighton": case "showsprite": case "turnon": op = "enable"; goto case "enable";
			case "lightoff": case "hidesprite": case "turnoff": op = "disable"; goto case "disable";
			case "enable":
			case "disable":
				disabled = op == "disable";
				ChangedState();
				SetVisible( !disabled );
				if ( IsMaker && !disabled ) StartMaker();
				if ( !disabled && (spinning || goal != progress || Kind == "trigger_hurt" && touching.Count > 0) ) logic.Track( this );
				if ( Kind == "logic_timer" && !disabled ) Timer( ++generation );
				return;
			case "playsound": logic.ReportSound( WorldPosition, GameObject ); disabled = false; GetComponent<SoundPointComponent>()?.StartSound(); return;
			case "stopsound": disabled = true; GetComponent<SoundPointComponent>()?.StopSound(); return;
			case "skin":
				var model = actor.IsValid() ? actor.GetComponentInChildren<ModelRenderer>() : GetComponent<ModelRenderer>();
				if ( model.IsValid() ) model.MaterialGroup = "skin" + (int)Number( arg );
				return;
			case "forcespawn":
			case "spawnentity":
				if ( Kind == "point_template" ) SpawnGroup( WorldTransform );
				if ( Kind == "env_entity_maker" )
				{
					var template = logic.Find( Keys.Get( "EntityTemplate" ) ).FirstOrDefault( n => n.Kind == "point_template" );
					Emit( template?.SpawnGroup( WorldTransform ) == true ? "OnEntitySpawned" : "OnEntityFailedSpawn", activator );
				}
				return;
			case "spawn": if ( IsMaker ) SpawnOne(); return;
			case "lock": locked = true; return;
			case "unlock": locked = false; return;
			case "break": Emit( "OnBreak", activator ); GameObject.Destroy(); return;
			case "setanimation":
				if ( GetComponent<SkinnedModelRenderer>() is { } renderer ) renderer.Sequence.Name = arg;
				return;
		}
		if ( disabled ) return;
		if ( Kind == "logic_relay" && op == "trigger" )
		{
			if ( fired && (flags & 1) != 0 ) return;
			fired = true;
			Emit( "OnTrigger", activator );
		}
		if ( Kind == "logic_timer" && op == "firetimer" ) Emit( "OnTimer", activator );
		if ( Kind == "math_counter" && op is "add" or "subtract" or "setvalue" or "setvaluenofire" )
		{
			float old = value;
			value = op == "add" ? value + Number( arg ) : op == "subtract" ? value - Number( arg ) : Number( arg );
			float min = Keys.GetFloat( "min" ), max = Keys.GetFloat( "max" );
			if ( max > min ) value = Math.Clamp( value, min, max );
			if ( op == "setvaluenofire" ) return;
			if ( value == min && old != min ) Emit( "OnHitMin", activator );
			if ( value == max && old != max ) Emit( "OnHitMax", activator );
			Emit( "OutValue", activator, value.ToString( CultureInfo.InvariantCulture ) );
		}
		if ( Kind == "logic_case" && op == "invalue" )
		{
			for ( int i = 1; i <= 16; i++ )
				if ( Keys.Get( $"Case{i:00}" ) == arg ) { Emit( $"OnCase{i:00}", activator ); return; }
			Emit( "OnDefault", activator, arg );
		}
		if ( !Moves( Kind ) || locked ) return;
		if ( Kind == "func_tracktrain" ) { TrainInput( op, arg ); return; }
		if ( Kind == "func_rotating" )
		{
			spinning = op switch { "start" => true, "stop" => false, "toggle" or "use" => !spinning, _ => spinning };
			if ( spinning ) logic.Track( this );
			return;
		}
		if ( op is not ("use" or "press" or "toggle" or "open" or "close" or "setposition") ) return;
		if ( op is "use" or "press" && Kind.Contains( "button" ) )
		{
			if ( goal == 1 && (flags & 32) == 0 ) return;
			Emit( "OnPressed", activator );
		}
		user = activator;
		goal = op switch { "open" => 1, "close" => 0, "setposition" => Math.Clamp( Number( arg ), 0, 1 ), _ => goal == 0 ? 1 : 0 };
		generation++;
		Emit( goal > progress ? "OnOpen" : "OnClose", user );
		logic.Track( this );
	}

	void ApplyPose()
	{
		var pose = Pose( progress );
		WorldPosition = pose.Position;
		WorldRotation = pose.Rotation;
	}

	internal bool Tick()
	{
		if ( disabled ) return false;
		if ( follow.IsValid() || Kind is "trigger_danger" or "trigger_energykilla" or "phys_thruster" or "npc_interceptor" ) return PhysicalTick();
		if ( Kind == "trigger_hurt" )
		{
			touching.RemoveWhere( obj => !obj.IsValid() );
			if ( Time.Now >= next )
			{
				next = Time.Now + 0.5f;
				foreach ( var obj in touching.ToArray() )
					obj.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo( Keys.GetFloat( "damage", 10 ) * 0.5f, GameObject, GameObject ) );
			}
			return touching.Count > 0;
		}
		if ( Kind == "func_tracktrain" ) return MoveTrain();
		if ( spinning ) { progress += speed * Time.Delta; ApplyPose(); return true; }
		if ( Kind == "func_rotating" ) return false;
		float step = Math.Clamp( goal - progress, -speed * Time.Delta, speed * Time.Delta );
		if ( step != 0 && Obstructed( Pose( progress + step ), step > 0 ) ) return true;
		progress += step;
		ApplyPose();
		if ( Math.Abs( progress - goal ) > 0.0001f ) return true;
		Emit( goal == 1 ? "OnFullyOpen" : "OnFullyClosed", user );
		if ( goal == 1 && wait >= 0 && (flags & 32) == 0 )
		{
			int token = generation;
			logic.After( wait, () => { if ( this.IsValid() && token == generation ) Input( "Close", "", user ); } );
		}
		return false;
	}

	void ITriggerListener.OnTriggerEnter( GameObject other )
	{
		if ( fired || disabled || !logic.IsValid() || !IsVolume( Kind ) || IsProxy ) return;
		var player = other.GetComponentInParent<PlayerController>();
		var npc = other.GetComponentInParent<Sandbox.Npcs.BaseNpc>();
		if ( !player.IsValid() && !npc.IsValid() ) return;
		if ( Kind.StartsWith( "trigger_" ) && flags != 0 && (flags & (player.IsValid() ? 1 : 2)) == 0 ) return;
		var obj = player.IsValid() ? player.GameObject : npc.GameObject;
		var filter = logic.Find( Keys.Get( "filtername" ) ).FirstOrDefault();
		if ( filter is not null && (filter.Kind != "filter_activator_name" ||
			(obj.Name == filter.Keys.Get( "filtername" )) == (filter.Keys.GetInt( "Negated" ) != 0)) ) return;
		if ( !touching.Add( obj ) ) return;
		EnterVolume( obj );
		Emit( "OnStartTouch", obj );
		if ( touching.Count == 1 ) Emit( "OnStartTouchAll", obj );
		if ( Kind == "trigger_hurt" ) logic.Track( this );
		if ( Kind == "trigger_suicide" ) obj.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo( 100000, GameObject, GameObject ) );
		if ( Kind == "trigger_teleport" && logic.Find( Keys.Get( "target" ) ).FirstOrDefault() is { } dest )
			obj.WorldTransform = dest.WorldTransform;
		if ( Time.Now < next ) return;
		Emit( "OnTrigger", obj );
		if ( Kind == "trigger_once" ) { fired = true; disabled = true; }
		if ( Kind == "trigger_multiple" ) next = Time.Now + Math.Max( 0.01f, Keys.GetFloat( "wait", 0.2f ) );
	}

	void ITriggerListener.OnTriggerExit( GameObject other )
	{
		if ( !other.IsValid() ) return;
		var obj = other.GetComponentInParent<PlayerController>()?.GameObject ?? other.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject;
		if ( obj is null || !touching.Remove( obj ) ) return;
		ExitVolume( obj );
		if ( disabled ) return;
		Emit( "OnEndTouch", obj );
		if ( touching.Count == 0 ) Emit( "OnEndTouchAll", obj );
	}
}

public sealed class EyeUse : Component, Component.IPressable
{
	bool IPressable.Press( IPressable.Event e )
	{
		GetComponent<EyeMapEntity>().Input( "Use", "", e.Source?.GameObject );
		return true;
	}
}

public sealed class EyeBreakable : Component, Component.IDamageable
{
	[Property] public float Health { get; set; }
	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy || Health <= 0 || !GetComponent<EyeMapEntity>().AllowsDamage( damage ) ) return;
		Health -= Math.Max( 0, damage.Damage );
		if ( Health <= 0 ) GetComponent<EyeMapEntity>().Input( "Break", "", damage.Attacker );
	}
}





