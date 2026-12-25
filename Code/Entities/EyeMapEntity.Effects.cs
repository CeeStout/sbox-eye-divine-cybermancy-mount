using System;

namespace EyeMount.Entities;

public sealed partial class EyeMapEntity
{
	void StartDefence()
	{
		void Search()
		{
			if ( !this.IsValid() ) return;
			logic.After( 0.6f, Search );
			if ( disabled || Keys.GetInt( "player", 1 ) is 3 or 4 ) return;
			var start = WorldPosition + Vector3.Up * (Kind == "npc_turret_floor" ? 32 : 4);
			var player = Scene.GetAllComponents<PlayerController>().Where( p => p.WorldPosition.Distance( start ) < 1200 )
				.OrderBy( p => p.WorldPosition.Distance( start ) ).FirstOrDefault();
			if ( !player.IsValid() ) return;
			var trace = Scene.Trace.Ray( start, player.EyeTransform.Position ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playerclip", "grate" ).Run();
			if ( !trace.Hit || trace.GameObject.GetComponentInParent<PlayerController>() != player ) return;
			player.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo( 6, GameObject, GameObject ) );
			Flash( start, 0.07f );
			Emit( "OnFire", player.GameObject );
		}
		logic.After( 1, Search );
	}

	void Flash( Vector3 pos, float duration )
	{
		if ( Application.IsDedicatedServer ) return;
		var go = new GameObject( logic.GameObject, true, "flash" );
		go.WorldPosition = pos;
		var light = go.Components.Create<PointLight>();
		light.LightColor = new Color( 1, 0.55f, 0.2f );
		light.Intensity = 4;
		light.Shadows = false;
		light.Radius = 240;
		logic.After( duration, () => { if ( go.IsValid() ) go.Destroy(); } );
	}

	void UpdateEffect()
	{
		if ( Kind == "env_beam" )
		{
			var from = logic.Find( Keys.Get( "LightningStart" ) ).FirstOrDefault();
			var to = logic.Find( Keys.Get( "LightningEnd" ) ).FirstOrDefault();
			if ( !to.IsValid() ) return;
			var line = Components.GetOrCreate<LineRenderer>();
			line.Points = [from?.Subject ?? GameObject, to.Subject];
			line.Width = Math.Clamp( Keys.GetFloat( "BoltWidth", 2 ), 0.1f, 128 );
			line.Color = Tint( "rendercolor" ).WithAlpha( 1 ) * Math.Clamp( Keys.GetFloat( "renderamt", 255 ) / 255f, 0, 1 );
			line.Enabled = !disabled;
		}
		if ( Kind is "env_fire" or "env_bubbles" or "env_steam" or "env_spark" or "func_dustmotes" or "func_smokevolume" or "info_particle_system" or "env_dustpuff" )
		{
			if ( GetComponent<ParticleEffect>() is { } effect ) effect.Enabled = !disabled;
			if ( GetComponent<ParticleEmitter>() is { } emitter ) emitter.Enabled = !disabled;
			if ( GetComponent<ParticleSpriteRenderer>() is { } renderer ) renderer.Enabled = !disabled;
		}
		if ( Kind is not ("env_fire" or "env_wind" or "phys_ragdollmagnet") ) return;
		int token = ++actionToken;
		if ( disabled ) return;
		void Pulse()
		{
			if ( !this.IsValid() || disabled || token != actionToken ) return;
			logic.After( 0.5f, Pulse );
			if ( Kind == "env_fire" )
			{
				float range = Math.Clamp( Keys.GetFloat( "firesize", 64 ), 8, 512 );
				var light = Components.GetOrCreate<PointLight>();
				light.Radius = range * 2;
				light.LightColor = new Color( 1, 0.36f, 0.08f );
				light.Shadows = false;
				light.Intensity = Game.Random.Float( 0.5f, 1.5f );
				foreach ( var target in Scene.FindInPhysics( new Sphere( WorldPosition, range * 0.5f ) )
					.Select( o => o.GetComponentInParent<IDamageable>() ).OfType<IDamageable>().Distinct().ToArray() )
					target.OnDamage( new DamageInfo( Keys.GetFloat( "damagescale", 1 ) * 5, GameObject, GameObject ) );
				return;
			}
			bool wind = Kind == "env_wind";
			float strength = wind ? Game.Random.Float( Keys.GetFloat( "minwind" ), Keys.GetFloat( "maxwind", 50 ) ) : Keys.GetFloat( "force", 100 );
			foreach ( var rb in Scene.FindInPhysics( new Sphere( WorldPosition, wind ? 4096 : Math.Clamp( Keys.GetFloat( "radius", 512 ), 1, 4096 ) ) )
				.Select( o => o.GetComponentInParent<Rigidbody>() ).OfType<Rigidbody>().Distinct() )
			{
				if ( !rb.MotionEnabled || rb.GetComponentInParent<PlayerController>().IsValid() ) continue;
				if ( !wind && rb.GetComponentInParent<ModelPhysics>() is null ) continue;
				rb.ApplyImpulse( (wind ? WorldRotation.Forward : (WorldPosition - rb.WorldPosition).Normal) * strength );
			}
		}
		logic.After( 0.5f, Pulse );
	}
}

