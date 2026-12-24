using System;

namespace EyeMount.Entities;

/// <summary>
/// E.Y.E.'s Medikit as a pickup: a player walking into it is healed by <see cref="Amount"/>, up to their maximum
/// health, through the engine's damageable interface, and the kit is used up. It stays while they're at full health.
/// </summary>
[Hide]
public sealed class EyeHealthPickup : Component, Component.ITriggerListener
{
	[Property] public float Amount { get; set; } = 25;
	[Property] public SoundEvent Sound { get; set; }

	void ITriggerListener.OnTriggerEnter( GameObject other )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() ) return;
		// The damageable with a maximum is the one whose health can be restored: others may only forward damage.
		var body = player.GameObject.Root.GetComponentsInChildren<IDamageable>().FirstOrDefault( d => d.MaxHealth > 0 );
		if ( body is null || body.Health <= 0 || body.Health >= body.MaxHealth ) return;
		body.Health = Math.Min( body.MaxHealth, body.Health + Amount );
		PickedUp( WorldPosition );
		GameObject.Destroy();
	}

	/// <summary>Played on every client at the spot, so it outlives the kit.</summary>
	[Rpc.Broadcast]
	void PickedUp( Vector3 position )
	{
		if ( !Application.IsDedicatedServer && Sound is not null ) Sandbox.Sound.Play( Sound, position );
	}
}
