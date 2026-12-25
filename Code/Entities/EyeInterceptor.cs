using System;

namespace EyeMount.Entities;

/// <summary>
/// A spawned interceptor, E.Y.E.'s gunship: it climbs above the ground where it was placed, hunts the nearest
/// player in range, circling them and strafing them with its nose gun in bursts whenever it can see them, and
/// otherwise patrols round where it was placed. Shot down, it falls as a burning wreck. Map interceptors keep
/// flying their path_track routes (<see cref="EyeMapEntity"/>); this is the one for the spawn menu, which has no
/// route to fly.
/// Health, speed, range and gun damage are mount defaults: the game's maps set none of them.
/// </summary>
[Hide]
public sealed class EyeInterceptor : Component, Component.IDamageable
{
	[Property] public float Health { get; set; } = 600;
	[Property] public float Speed { get; set; } = 300;
	/// <summary>Height kept above the ground below.</summary>
	[Property] public float Altitude { get; set; } = 360;
	/// <summary>Radius of the circle flown round a target.</summary>
	[Property] public float OrbitRadius { get; set; } = 700;
	[Property] public float Range { get; set; } = 3000;
	[Property] public float Damage { get; set; } = 4;
	[Property] public SoundEvent FireSound { get; set; }
	[Property] public SoundEvent FireEndSound { get; set; }
	[Property] public SoundEvent CrashSound { get; set; }

	const float ShotInterval = 0.12f;
	const int BurstLength = 10;
	const float BurstPause = 1.8f;

	Vector3 home;
	float orbit;
	GameObject target;
	TimeUntil nextSearch;
	TimeUntil nextShot;
	int shotsLeft;
	bool dead;
	SoundHandle fireLoop;
	SkinnedModelRenderer renderer;

	protected override void OnStart()
	{
		home = WorldPosition;
		orbit = Game.Random.Float( 0, MathF.Tau );
		renderer = GetComponentInChildren<SkinnedModelRenderer>();
		shotsLeft = BurstLength;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || dead ) return;
		if ( nextSearch )
		{
			nextSearch = 0.5f;
			target = FindTarget();
		}
		Fly();
		Shoot();
	}

	Vector3 Muzzle => renderer?.GetAttachment( "Muzzle" )?.Position ?? WorldPosition + WorldRotation.Forward * 300;

	/// <summary>The nearest living player in range, seen or not: it flies round to get a shot.</summary>
	GameObject FindTarget() => Scene.GetAllComponents<PlayerController>()
		.Where( p => p.WorldPosition.Distance( WorldPosition ) < Range && Alive( p.GameObject ) )
		.OrderBy( p => p.WorldPosition.Distance( WorldPosition ) )
		.Select( p => p.GameObject ).FirstOrDefault();

	/// <summary>False once the health of the player's damageable with a maximum (the one that has health) runs out.</summary>
	static bool Alive( GameObject player ) =>
		player.Root.GetComponentsInChildren<IDamageable>().FirstOrDefault( d => d.MaxHealth > 0 ) is not { Health: <= 0 };

	bool CanSee( Vector3 from, Vector3 to, GameObject who )
	{
		var tr = Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playerclip", "grate" ).Run();
		return !tr.Hit || tr.GameObject?.Root == who.Root;
	}

	/// <summary>Radius of the sphere swept ahead of the ship to keep it out of walls.</summary>
	const float Clearance = 160;

	SceneTrace Sweep( Vector3 from, Vector3 to ) =>
		Scene.Trace.Sphere( Clearance, from, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "playerclip" );

	/// <summary>The height to fly at over a point: <see cref="Altitude"/> above the floor, kept under any ceiling.</summary>
	float FlightHeight( Vector3 at )
	{
		var floor = Scene.Trace.Ray( at.WithZ( at.z + 64 ), at.WithZ( at.z - 8192 ) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "playerclip" ).Run();
		float ground = floor.Hit ? floor.EndPosition.z : at.z - Altitude;
		var roof = Scene.Trace.Ray( new Vector3( at.x, at.y, ground + 8 ), new Vector3( at.x, at.y, ground + Altitude * 2 ) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc", "playerclip" ).Run();
		return roof.Hit ? Math.Min( ground + Altitude, (ground + roof.EndPosition.z) * 0.5f ) : ground + Altitude;
	}

	void Fly()
	{
		Vector3 center = target.IsValid() ? target.WorldPosition : home;
		float radius = target.IsValid() ? OrbitRadius : OrbitRadius * 0.6f;
		orbit = (orbit + Time.Delta * Speed / radius) % MathF.Tau;
		var goal = center + new Vector3( MathF.Cos( orbit ), MathF.Sin( orbit ), 0 ) * radius;
		goal.z = FlightHeight( goal );

		var delta = goal - WorldPosition;
		float step = Math.Min( delta.Length, Speed * Time.Delta );
		if ( step > 0.01f )
		{
			// Fly at the goal; blocked, slide along what's in the way, else rise if there's room, else hold.
			var move = delta.Normal * step;
			var tr = Sweep( WorldPosition, WorldPosition + move ).Run();
			if ( tr.Hit && !tr.StartedSolid )
			{
				var slide = move - tr.Normal * Vector3.Dot( move, tr.Normal );
				move = slide.Length > 0.01f && !Sweep( WorldPosition, WorldPosition + slide ).Run().Hit ? slide
					: !Sweep( WorldPosition, WorldPosition + Vector3.Up * step ).Run().Hit ? Vector3.Up * step
					: Vector3.Zero;
			}
			WorldPosition += move;
		}

		// Face the target to bring the nose gun round, else face along the flight.
		var look = target.IsValid() ? target.WorldPosition - WorldPosition : delta;
		if ( look.WithZ( 0 ).Length > 1 )
		{
			var heading = Rotation.LookAt( look.WithZ( 0 ).Normal, Vector3.Up );
			WorldRotation = Rotation.Slerp( WorldRotation, heading, Math.Min( 1, Time.Delta * 1.5f ) );
		}
	}

	void Shoot()
	{
		if ( !target.IsValid() )
		{
			if ( shotsLeft < BurstLength ) EndBurst();
			return;
		}
		if ( !nextShot ) return;
		var from = Muzzle;
		var aim = target.GetComponent<PlayerController>()?.EyeTransform.Position ?? target.WorldPosition;
		if ( from.Distance( aim ) > Range || !CanSee( from, aim, target ) )
		{
			if ( shotsLeft < BurstLength ) EndBurst();
			return;
		}
		var direction = (aim - from).Normal;
		// The gun is fixed in the nose: hold fire until it points near the target.
		if ( Vector3.Dot( WorldRotation.Forward.WithZ( 0 ).Normal, direction.WithZ( 0 ).Normal ) < 0.85f ) return;

		var spread = Rotation.FromAxis( Vector3.Up, Game.Random.Float( -2, 2 ) ) * Rotation.FromAxis( WorldRotation.Right, Game.Random.Float( -2, 2 ) );
		var ray = new Ray( from, spread * direction );
		var tr = Scene.Trace.Ray( ray, Range * 1.5f ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playerclip", "grate" ).Run();
		if ( tr.Hit && tr.GameObject.IsValid() && tr.GameObject.GetComponentInParent<IDamageable>() is { } victim )
			victim.OnDamage( new DamageInfo( Damage, GameObject, GameObject ) { Position = tr.HitPosition, Shape = tr.Shape } );
		ShotEffects( from, tr.Hit ? tr.HitPosition : ray.Project( Range ), shotsLeft == BurstLength );

		if ( --shotsLeft > 0 ) nextShot = ShotInterval;
		else EndBurst();
	}

	void EndBurst()
	{
		shotsLeft = BurstLength;
		nextShot = BurstPause;
		BurstEnded();
	}

	[Rpc.Broadcast]
	void ShotEffects( Vector3 from, Vector3 to, bool first )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( first && FireSound is not null )
		{
			fireLoop?.Stop();
			fireLoop = Sound.Play( FireSound, from );
			fireLoop.Parent = GameObject;
			fireLoop.FollowParent = true;
		}
		var tracer = new GameObject( true, "interceptor tracer" );
		var line = tracer.AddComponent<LineRenderer>();
		line.UseVectorPoints = true;
		line.VectorPoints = [from, to];
		line.Width = 3;
		line.Color = new Color( 1, 0.8f, 0.45f );
		var flash = tracer.AddComponent<PointLight>();
		flash.WorldPosition = from;
		flash.LightColor = new Color( 1, 0.6f, 0.25f );
		flash.Radius = 300;
		flash.Shadows = false;
		Expire( tracer, 0.05f );
	}

	[Rpc.Broadcast]
	void BurstEnded()
	{
		if ( !fireLoop.IsValid() || !fireLoop.IsPlaying ) return;
		fireLoop.Stop();
		if ( FireEndSound is not null ) Sound.Play( FireEndSound, Muzzle );
	}

	static void Expire( GameObject go, float seconds )
	{
		var effect = go.AddComponent<TemporaryEffect>();
		effect.DestroyAfterSeconds = seconds;
		effect.WaitForChildEffects = false;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy || dead ) return;
		Health -= Math.Max( 0, damage.Damage );
		if ( Health > 0 ) return;
		dead = true;
		BurstEnded();
		Crash();
	}

	[Rpc.Broadcast]
	void Crash()
	{
		if ( !Application.IsDedicatedServer )
		{
			if ( CrashSound is not null ) Sound.Play( CrashSound, WorldPosition );
			var boom = new GameObject( true, "interceptor explosion" );
			boom.WorldPosition = WorldPosition;
			var light = boom.AddComponent<PointLight>();
			light.LightColor = new Color( 1, 0.5f, 0.2f );
			light.Radius = 900;
			light.Shadows = false;
			Expire( boom, 0.4f );
			foreach ( var sound in GetComponentsInChildren<BaseSoundComponent>() ) sound.StopSound();
		}
		if ( IsProxy ) return;
		// The wreck drops out of the sky and clears away after a while.
		if ( GetComponent<Rigidbody>() is { } body )
		{
			body.MotionEnabled = true;
			body.Gravity = true;
			body.Velocity = WorldRotation.Forward * Speed * 0.5f;
			body.AngularVelocity = new Vector3( Game.Random.Float( -1, 1 ), Game.Random.Float( -1, 1 ), Game.Random.Float( -2, 2 ) );
		}
		Expire( GameObject, 12 );
	}
}
