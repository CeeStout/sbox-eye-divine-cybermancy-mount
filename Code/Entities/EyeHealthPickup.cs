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
		if ( !player.IsValid() || player.GameObject.GetComponentInParent<IDamageable>() is not { } body ) return;
		float max = body.MaxHealth > 0 ? body.MaxHealth : 100;
		if ( body.Health <= 0 || body.Health >= max ) return;
		body.Health = Math.Min( max, body.Health + Amount );
		// Played at the spot, so it outlives the kit.
		if ( Sound is not null ) Sandbox.Sound.Play( Sound, WorldPosition );
		GameObject.Destroy();
	}
}
