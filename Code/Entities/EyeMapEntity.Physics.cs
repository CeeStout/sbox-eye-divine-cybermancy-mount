using System;

namespace EyeMount.Entities;

public sealed partial class EyeMapEntity
{
	Joint joint;
	EyeMapEntity destination;
	float forceUntil;
	bool thrusting;
	int sequenceToken;

	/// <summary>
	/// The Black Crow ammo crate fills every reserve the toucher's guns draw on. False, and the crate stays, when
	/// they are all full already.
	/// </summary>
	static bool RefillAmmo( GameObject who )
	{
		var inventory = who.GetComponentInChildren<BaseInventoryComponent>();
		if ( !inventory.IsValid() ) return true;
		bool gave = false;
		foreach ( var type in inventory.GetComponentsInChildren<BaseCombatWeapon>( true ).Select( w => w.PrimaryAmmoType ).Where( t => t is not null ).Distinct() )
		{
			if ( inventory.GetAmmo( type ) >= type.MaxReserve ) continue;
			inventory.SetAmmo( type, type.MaxReserve );
			gave = true;
		}
		return gave;
	}

	void EnterVolume( GameObject obj )
	{
		var player = obj.GetComponent<PlayerController>();
		if ( !player.IsValid() && Kind != "trigger_push" ) return;
		switch ( Kind )
		{
			case "trigger_push":
				var dir = Keys.GetVector( "pushdir" );
				var delta = new Angles( dir.x, dir.y, dir.z ).ToRotation().Forward * Keys.GetFloat( "speed", 100 );
				if ( obj.GetComponent<Rigidbody>() is { } body ) body.Velocity += delta;
				if ( (flags & 1) != 0 ) disabled = true;
				break;
			case "trigger_noshoot":
				obj.Components.GetOrCreate<EyeFireBlock>().Zones.Add( this );
				break;
			case "trigger_danger": case "trigger_energykilla": logic.Track( this ); break;
			case "trigger_artefacteater":
				if ( logic.artefacts.Remove( obj ) ) { Emit( "OnCapture", obj ); logic.Notify( this, "capture", "", obj ); }
				break;
			case "info_artefact":
				if ( !logic.artefacts.Add( obj ) ) return;
				goto case "recovery_object";
			case "item_ammo_balckcrow":
				if ( !RefillAmmo( obj ) ) return;
				goto case "recovery_object";
			case "recovery_object":
				Emit( "OnPlayerTouch", obj );
				logic.Notify( this, "pickup", Kind, obj );
				disabled = true;
				SetVisible( false );
				ChangedState();
				break;
			case "color_correction_volume": logic.Notify( this, "enter", Keys.Get( "filename" ), obj ); break;
			case "func_useableladder": Emit( "OnPlayerGotOnLadder", obj ); break;
		}
	}

	void ExitVolume( GameObject obj )
	{
		if ( Kind == "trigger_noshoot" ) obj.GetComponent<EyeFireBlock>()?.Zones.Remove( this );
		if ( Kind == "func_useableladder" && !disabled && obj.GetComponent<PlayerController>() is not null )
		{
			Dismount( obj );
			Emit( "OnPlayerGotOffLadder", obj );
		}
		if ( Kind == "color_correction_volume" ) logic.Notify( this, "exit", Keys.Get( "filename" ), obj );
	}

	void LinkLadder()
	{
		if ( Kind != "info_ladder_dismount" ) return;
		var ladder = logic.Find( Keys.Get( "target" ) ).FirstOrDefault();
		if ( ladder.IsValid() ) ladder.dismounts.Add( WorldPosition );
	}

	/// <summary>
	/// A player leaving a ladder at its top or bottom end steps onto the nearest linked info_ladder_dismount
	/// with room to stand, as Source's ladder movement does. Leaving partway (jumping off) moves no one.
	/// </summary>
	void Dismount( GameObject obj )
	{
		if ( dismounts.Count == 0 || obj.GetComponent<PlayerController>() is not { } player ) return;
		var a = Keys.GetVector( "point0" );
		var b = Keys.GetVector( "point1" );
		var pos = player.WorldPosition;
		float top = Math.Max( a.z, b.z ), bottom = Math.Min( a.z, b.z );
		if ( pos.z < top - 24 && pos.z > bottom + 24 ) return;
		var hull = new BBox( new Vector3( -16, -16, 0 ), new Vector3( 16, 16, 72 ) );
		foreach ( var exit in dismounts.OrderBy( d => d.DistanceSquared( pos ) ) )
		{
			if ( exit.Distance( pos ) > 128 ) break;
			var start = exit + Vector3.Up * 2;
			var room = Scene.Trace.Box( hull, start, start ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger", "ladder" ).Run();
			if ( room.StartedSolid || room.Hit ) continue;
			player.WorldPosition = start;
			if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
			return;
		}
	}

	readonly List<Vector3> dismounts = [];
	public IReadOnlyList<Vector3> LadderExits => dismounts;

	void AttachJoint()
	{
		var a = logic.Find( Keys.Get( "attach1" ) ).FirstOrDefault()?.Subject;
		var b = logic.Find( Keys.Get( "attach2" ) ).FirstOrDefault()?.Subject;
		if ( !a.IsValid() && !b.IsValid() ) return;
		// Without a second entity the joint holds to the world, for which its own object needs a body to anchor to.
		// The joint is made once its bodies are set, so it's enabled last.
		if ( !a.IsValid() || !b.IsValid() )
		{
			var anchor = GameObject.Components.GetOrCreate<Rigidbody>();
			anchor.MotionEnabled = false;
			anchor.Gravity = false;
		}
		if ( Kind == "phys_hinge" )
		{
			// hingeaxis is a second point on the axis; the engine's hinges turn about their up.
			var axis = Keys.GetVector( "hingeaxis" ) - WorldPosition;
			if ( axis.Length > 0.001f ) WorldRotation = Rotation.FromToRotation( Vector3.Up, axis.Normal );
			var hinge = GameObject.Components.Create<HingeJoint>( false );
			hinge.Friction = Keys.GetFloat( "hingefriction" );
			joint = hinge;
		}
		else joint = GameObject.Components.Create<BallJoint>( false );
		joint.Body = a ?? b;
		if ( a.IsValid() && b.IsValid() ) joint.AnchorBody = b;
		// Left to itself the joint pulls the body's origin onto it, so both frames are given from where the map puts them.
		var anchored = a.IsValid() && b.IsValid() ? b : GameObject;
		joint.Attachment = Joint.AttachmentMode.LocalFrames;
		joint.LocalFrame1 = anchored.WorldTransform.ToLocal( WorldTransform );
		joint.LocalFrame2 = joint.Body.WorldTransform.ToLocal( WorldTransform );
		joint.BreakForce = Keys.GetFloat( "forcelimit" );
		joint.BreakTorque = Keys.GetFloat( "torquelimit" );
		joint.OnBreak = () => Emit( "OnBreak" );
		joint.Enabled = true;
	}

	void Blast( Vector3 center, float magnitude, float radius, bool damage, GameObject who )
	{
		radius = Math.Clamp( radius, 1, 4096 );
		var hit = new HashSet<IDamageable>();
		var pushed = new HashSet<Rigidbody>();
		foreach ( var obj in Scene.FindInPhysics( new Sphere( center, radius ) ).ToArray() )
		{
			if ( !obj.IsValid() || obj == GameObject ) continue;
			var delta = obj.WorldPosition - center;
			float power = magnitude * Math.Clamp( 1 - delta.Length / radius, 0, 1 );
			if ( power <= 0 ) continue;
			if ( obj.GetComponentInParent<Rigidbody>() is { } rb && pushed.Add( rb ) )
				rb.ApplyImpulse( (delta.Normal + Vector3.Up * 0.2f) * power * 100 );
			if ( damage && obj.GetComponentInParent<IDamageable>() is { } target && hit.Add( target ) )
				target.OnDamage( new DamageInfo( power, who.IsValid() ? who : GameObject, GameObject ) );
		}
	}

	bool PhysicalInput( string op, string arg, GameObject who )
	{
		switch ( op )
		{
			case "startshake": GetComponent<Sandbox.Mapping.EnvShake>()?.StartShake(); return true;
			case "stopshake": GetComponent<Sandbox.Mapping.EnvShake>()?.StopShake(); return true;
			case "explode" when Kind is "env_explosion" or "env_physexplosion" or "env_ar2explosion":
				float strength = Keys.GetFloat( "iMagnitude", Keys.GetFloat( "magnitude", 100 ) );
				float radius = Keys.GetFloat( "iRadiusOverride", Keys.GetFloat( "radius" ) );
				Blast( WorldPosition, strength, radius > 0 ? radius : strength * 2.5f, Kind != "env_physexplosion" && (flags & 1) == 0, who );
				Flash( WorldPosition, 0.25f );
				Emit( "OnExplode", who );
				return true;
			case "trigger" when Kind == "eye_mortar_field":
				for ( int i = 0; i < Math.Clamp( Keys.GetInt( "Count", 1 ), 1, 32 ); i++ )
					logic.After( i * Math.Max( 0.1f, Keys.GetFloat( "Timer", 1 ) ), () =>
					{
						if ( !this.IsValid() ) return;
						var pos = WorldPosition + new Vector3( Game.Random.Float( -0.5f, 0.5f ) * Size.x, Game.Random.Float( -0.5f, 0.5f ) * Size.y, 0 );
						Flash( pos, 0.3f );
						Blast( pos, Keys.GetFloat( "Damage", 100 ), 250, true, who );
					} );
				return true;
			case "converttarget" when Kind == "phys_convert":
				foreach ( var node in logic.Find( Keys.Get( "target" ) ) )
				{
					if ( node.GetComponent<ModelCollider>() is not { } collider ) continue;
					collider.Static = false;
					node.Components.GetOrCreate<Rigidbody>().MotionEnabled = true;
				}
				return true;
			case "activate" when Kind == "phys_thruster":
				thrusting = true;
				float time = Keys.GetFloat( "forcetime" );
				forceUntil = time <= 0 ? float.PositiveInfinity : Time.Now + time;
				logic.Track( this );
				return true;
			case "deactivate" when Kind == "phys_thruster": thrusting = false; return true;
			case "startfire":
			case "extinguish":
			case "startspark":
			case "stopspark":
				disabled = op is "extinguish" or "stopspark"; ChangedState(); return true;
			case "start" or "stop" when Kind is "info_particle_system" or "env_steam" or "env_spark":
				disabled = op == "stop"; ChangedState(); return true;
			case "sparkonce": Flash( WorldPosition, 0.12f ); return true;
			case "gotoinvis": SetVisible( false ); return true;
			case "flytospecifictrackviapath" when Kind == "npc_interceptor":
				destination = logic.Find( arg ).FirstOrDefault(); logic.Track( this ); return true;
			case "beginsequence":
			case "movetoposition":
			case "cancelsequence":
				if ( Kind != "scripted_sequence" ) return false;
				int token = ++sequenceToken;
				foreach ( var subject in logic.Find( Keys.Get( "m_iszEntity" ) ) )
				{
					if ( op == "movetoposition" ) { subject.Subject.WorldTransform = WorldTransform; continue; }
					if ( subject.Subject.GetComponentInChildren<SkinnedModelRenderer>() is not { } skinned ) continue;
					string anim = Keys.Get( op == "cancelsequence" ? "m_iszIdle" : "m_iszPlay" );
					if ( string.IsNullOrEmpty( anim ) ) continue;
					skinned.Sequence.Name = anim;
					if ( op == "cancelsequence" ) continue;
					Emit( "OnBeginSequence", who );
					logic.After( Math.Max( 0.05f, skinned.Sequence.Duration ), () =>
					{
						if ( this.IsValid() && token == sequenceToken ) Emit( "OnEndSequence", who );
					} );
				}
				return true;
		}
		return false;
	}

	bool PhysicalTick()
	{
		if ( follow.IsValid() ) { WorldPosition = follow.Location + offset; return true; }
		if ( Kind == "phys_thruster" )
		{
			if ( !thrusting || Time.Now >= forceUntil ) return false;
			foreach ( var n in logic.Find( Keys.Get( "attach1" ) ) )
				n.GetComponent<Rigidbody>()?.ApplyForceAt( WorldPosition, WorldRotation.Forward * Keys.GetFloat( "force" ) );
			return true;
		}
		if ( Kind == "npc_interceptor" && destination.IsValid() )
		{
			var d = destination.WorldPosition - WorldPosition;
			float step = Time.Delta * Math.Max( 1, Keys.GetFloat( "speed", 300 ) );
			WorldPosition += d.Normal * Math.Min( step, d.Length );
			// Bank round to face along the path, as the game's interceptors do.
			if ( d.WithZ( 0 ).Length > 1 )
				WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( d.WithZ( 0 ).Normal, Vector3.Up ), Math.Min( 1, Time.Delta * 2 ) );
			if ( d.Length <= step ) destination = logic.Find( destination.Keys.Get( "target" ) ).FirstOrDefault();
			return destination.IsValid();
		}
		if ( Kind is "trigger_danger" or "trigger_energykilla" )
		{
			touching.RemoveWhere( o => !o.IsValid() );
			if ( Time.Now >= next )
			{
				next = Time.Now + 0.5f;
				foreach ( var obj in touching )
				{
					if ( Kind == "trigger_energykilla" ) logic.Notify( this, "drain", "0.5", obj );
					else if ( Scene.GetAllComponents<EyeNpc>().Any( n => n.Senses.IsValid() && n.Senses.FindBestTarget() == obj ) )
						Emit( "OnDangerPlayer", obj );
				}
			}
			return touching.Count > 0;
		}
		return false;
	}
}

public sealed class EyeFireBlock : Component
{
	internal readonly HashSet<EyeMapEntity> Zones = [];
	public bool Blocked => Zones.Any( n => n.IsValid() && n.IsActiveOnMap );
}
