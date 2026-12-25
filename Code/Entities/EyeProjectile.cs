using System;

namespace EyeMount.Entities;

/// <summary>
/// A round that flies and explodes, launched by an <see cref="EyeWeapon"/>: the Excidium's bolt, which goes off on
/// whatever it hits, and the Spiculum's grenade, which goes off on people and sticks to everything else until
/// somebody, friend or foe, comes near. A stuck grenade can be shot. Its owner flies it; everyone sees the blast.
/// </summary>
[Hide]
public sealed class EyeProjectile : Component, Component.IDamageable
{
	[Property] public Vector3 Velocity { get; set; }
	[Property] public float Gravity { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float Radius { get; set; }
	/// <summary>Above 0, it sticks to what it hits and goes off once somebody comes this near.</summary>
	[Property] public float Proximity { get; set; }
	[Property] public float Lifetime { get; set; }
	[Property] public SoundEvent BlastSound { get; set; }
	[Property] public GameObject Attacker { get; set; }
	[Property] public GameObject Weapon { get; set; }

	/// <summary>Grenades one player or NPC can have out; one more sets the oldest off.</summary>
	const int MostOut = 18;
	/// <summary>Seconds a round flies at most before going off (mount default).</summary>
	const float FlightTime = 10;

	TimeSince sinceLaunch, sinceStuck;
	TimeUntil nextLook;
	bool stuck, spent;
	GameObject stuckTo;
	Transform stuckAt;

	internal static void Launch( EyeWeapon weapon, Vector3 from, Rotation direction )
	{
		var holder = weapon.Holder?.GameObject;
		var scene = weapon.Scene;
		bool water = weapon.ProjectileWaterSpeed > 0 && scene.Trace.Ray( from, from + Vector3.Up ).WithAnyTags( "water" ).HitTriggers().Run().Hit;
		var go = new GameObject( scene, true, weapon.GameObject.Name + " projectile" );
		go.Tags.Add( "projectile" );
		go.WorldPosition = from;
		go.WorldRotation = direction;
		var round = go.AddComponent<EyeProjectile>();
		round.Velocity = direction.Forward * (water ? weapon.ProjectileWaterSpeed : weapon.ProjectileSpeed);
		round.Gravity = weapon.ProjectileGravity;
		round.Damage = weapon.Ballistics.Damage;
		round.Radius = weapon.BlastRadius;
		round.Proximity = weapon.ProjectileProximity;
		round.Lifetime = weapon.ProjectileLifetime;
		round.BlastSound = weapon.BlastSound;
		round.Attacker = holder;
		round.Weapon = weapon.GameObject;
		if ( weapon.ProjectileModel is { } model ) go.AddComponent<ModelRenderer>().Model = model;
		else
		{
			// The game gives the Excidium's bolt no model: a short glowing streak shows where it goes (mount default).
			var trail = go.AddComponent<TrailRenderer>();
			trail.LifeTime = 0.08f;
			trail.Width = 2.5f;
			trail.Color = new Color( 1, 0.75f, 0.4f );
		}
		go.NetworkSpawn();

		if ( round.Proximity <= 0 ) return;
		var mine = scene.GetAllComponents<EyeProjectile>().Where( p => p.Proximity > 0 && p.Attacker == holder && !p.IsProxy && !p.spent ).ToList();
		if ( mine.Count > MostOut ) mine.MaxBy( p => (float)p.sinceLaunch ).Explode( Vector3.Up );
	}

	protected override void OnStart()
	{
		sinceLaunch = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || spent ) return;
		if ( stuck ) Wait();
		else Fly();
	}

	void Fly()
	{
		if ( sinceLaunch > FlightTime )
		{
			Explode( Vector3.Up );
			return;
		}
		Velocity += Scene.PhysicsWorld.Gravity * Gravity * Time.Delta;
		var from = WorldPosition;
		var to = from + Velocity * Time.Delta;
		var trace = Scene.Trace.Ray( from, to ).Radius( 1.5f ).UseHitboxes().IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "projectile", "playerclip", "particles" );
		if ( Attacker.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( Attacker.Root );
		var tr = trace.Run();
		WorldPosition = tr.EndPosition;
		if ( Velocity.LengthSquared > 1 ) WorldRotation = Rotation.LookAt( Velocity );
		if ( !tr.Hit ) return;
		if ( Proximity <= 0 || Someone( tr.GameObject ) is not null )
		{
			Explode( tr.Normal );
			return;
		}
		stuck = true;
		sinceStuck = 0;
		stuckTo = tr.GameObject;
		if ( stuckTo.IsValid() ) stuckAt = stuckTo.WorldTransform.ToLocal( WorldTransform );
		Stick();
	}

	/// <summary>Everyone gets something to shoot once it's stuck.</summary>
	[Rpc.Broadcast]
	void Stick()
	{
		var collider = GameObject.Components.GetOrCreate<SphereCollider>();
		collider.Radius = 4;
		collider.IsTrigger = false;
	}

	void Wait()
	{
		// Ride what it's stuck to; when that's gone, so is the grenade's hold.
		if ( stuckTo is not null )
		{
			if ( !stuckTo.IsValid() )
			{
				Explode( Vector3.Up );
				return;
			}
			WorldTransform = stuckTo.WorldTransform.ToWorld( stuckAt );
		}
		if ( Lifetime > 0 && sinceStuck > Lifetime )
		{
			Explode( Vector3.Up );
			return;
		}
		if ( !nextLook ) return;
		nextLook = 0.1f;
		if ( Scene.FindInPhysics( new Sphere( WorldPosition, Proximity ) ).Any( o => Someone( o ) is not null ) ) Explode( Vector3.Up );
	}

	/// <summary>The living player or NPC an object belongs to.</summary>
	static GameObject Someone( GameObject go )
	{
		if ( !go.IsValid() ) return null;
		if ( go.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is { } npc ) return npc.Health > 0 ? npc.GameObject : null;
		return go.GetComponentInParent<PlayerController>()?.GameObject;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( damage.Damage > 0 ) SetOff();
	}

	[Rpc.Owner]
	void SetOff()
	{
		if ( !IsProxy ) Explode( Vector3.Up );
	}

	void Explode( Vector3 normal )
	{
		if ( spent ) return;
		spent = true;
		var at = WorldPosition + normal * 4;
		Show( at, normal );
		Blast( Scene, at, Radius, Damage, Attacker, Weapon, GameObject );
		GameObject.Destroy();
	}

	[Rpc.Broadcast]
	void Show( Vector3 at, Vector3 normal ) => Effects( Scene, at, normal, BlastSound );

	/// <summary>The engine's own explosion, without its damage, with the game's sound.</summary>
	internal static void Effects( Scene scene, Vector3 at, Vector3 normal, SoundEvent sound )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( GameObject.GetPrefab( "prefabs/engine/explosion_med.prefab" ) is { } prefab )
		{
			var rotation = Rotation.LookAt( normal.IsNearZeroLength ? Vector3.Up : normal ) * Rotation.FromPitch( 90 );
			var boom = prefab.Clone( new CloneConfig { Transform = new Transform( at, rotation ), StartEnabled = false } );
			boom.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			foreach ( var damage in boom.GetComponentsInChildren<Sandbox.RadiusDamage>( true ).ToList() ) damage.Destroy();
			if ( sound is not null )
				foreach ( var box in boom.GetComponentsInChildren<SoundBoxComponent>( true ).ToList() ) box.Destroy();
			boom.Enabled = true;
		}
		if ( sound is not null ) Sound.Play( sound, at );
	}

	/// <summary>
	/// Source's radius damage: full at the centre, falling evenly to nothing at the edge, on everyone the blast can
	/// see; loose props are pushed.
	/// </summary>
	internal static void Blast( Scene scene, Vector3 at, float radius, float damage, GameObject attacker, GameObject weapon, params GameObject[] spared )
	{
		if ( radius <= 0 ) return;
		var hurt = new HashSet<IDamageable>();
		var pushed = new HashSet<Rigidbody>();
		foreach ( var obj in scene.FindInPhysics( new Sphere( at, radius ) ).ToArray() )
		{
			if ( !obj.IsValid() || spared.Any( s => s.IsValid() && (s == obj || s.IsAncestor( obj )) ) ) continue;
			var victim = obj.GetComponentInParent<IDamageable>();
			var body = obj.GetComponentInParent<Rigidbody>();
			if ( victim is null && body is null ) continue;
			var centre = obj.GetBounds().Center;
			var near = obj.GetBounds().ClosestPoint( at );
			float share = Math.Clamp( 1 - near.Distance( at ) / radius, 0, 1 );
			if ( share <= 0 || !Reaches( scene, at, centre, obj ) && !Reaches( scene, at, near, obj ) ) continue;
			var away = (centre - at).Normal;
			if ( victim is not null && hurt.Add( victim ) )
				victim.OnDamage( new DamageInfo( damage * share, attacker.IsValid() ? attacker : weapon, weapon )
				{
					Position = near,
					Origin = at,
					Tags = new TagSet { "explosion" },
				} );
			if ( body.IsValid() && body.MotionEnabled && pushed.Add( body ) )
				body.ApplyImpulseAt( near, (away + Vector3.Up * 0.3f) * share * 350 * MathF.Min( body.Mass, 200 ) );
		}
	}

	static bool Reaches( Scene scene, Vector3 from, Vector3 to, GameObject target )
	{
		var tr = scene.Trace.Ray( from, to ).WithoutTags( "trigger", "projectile", "player", "npc", "ragdoll", "particles", "playercontroller", "playerclip" ).Run();
		return !tr.Hit || tr.GameObject is { } hit && (hit == target || hit.Root == target.Root && target.GetComponentInParent<Rigidbody>() is not null);
	}
}
