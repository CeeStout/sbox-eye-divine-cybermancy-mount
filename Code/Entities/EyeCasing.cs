using System;

namespace EyeMount.Entities;

/// <summary>A casing a view model sequence throws out when it reaches a point (Source's EJECTBRASS1 animation event).</summary>
public sealed class EyeCasingCue
{
	[Property] public string Sequence { get; set; }
	/// <summary>How far through the sequence, 0 to 1.</summary>
	[Property] public float Cycle { get; set; }
	/// <summary>The ejection port, thrown along its forward.</summary>
	[Property] public string Attachment { get; set; }
	[Property] public Model Model { get; set; }
	[Property] public SoundEvent Bounce { get; set; }
}

/// <summary>A spent casing: it tumbles out of the gun, sounds once where it lands and goes after a few seconds. Only its shooter sees it.</summary>
[Hide]
public sealed class EyeCasing : Component, Component.ICollisionListener
{
	// Mount defaults, about Source's own.
	const float SpeedMin = 130f, SpeedMax = 180f, Spin = 12f, Seconds = 6f;

	[Property] public SoundEvent Bounce { get; set; }

	bool landed;

	/// <summary>Throw a casing from a port, on top of the shooter's own velocity.</summary>
	public static void Throw( Scene scene, EyeCasingCue cue, Transform port, Vector3 carried )
	{
		if ( cue.Model is null ) return;
		var go = new GameObject( scene, true, "casing" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		// The tags Sandbox's own casings carry: they don't push or block players.
		go.Tags.Add( "particles" );
		go.Tags.Add( "effect" );
		go.WorldTransform = port.WithScale( 1 );
		go.AddComponent<ModelRenderer>().Model = cue.Model;
		var bounds = cue.Model.RenderBounds;
		var collider = go.AddComponent<BoxCollider>();
		collider.Center = bounds.Center;
		collider.Scale = Vector3.Max( bounds.Size, 0.5f );
		collider.ColliderFlags = ColliderFlags.IgnoreTraces; // bullets and sight lines pass
		var body = go.AddComponent<Rigidbody>();
		body.Velocity = carried + (port.Rotation.Forward + Vector3.Random * 0.15f) * Random.Shared.Float( SpeedMin, SpeedMax );
		body.AngularVelocity = Vector3.Random * Spin;
		go.AddComponent<EyeCasing>().Bounce = cue.Bounce;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = Seconds;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( landed ) return;
		landed = true;
		if ( Bounce is not null ) Sound.Play( Bounce, WorldPosition );
	}
}
