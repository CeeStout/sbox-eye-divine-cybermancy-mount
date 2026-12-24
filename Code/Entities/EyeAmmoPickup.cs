namespace EyeMount.Entities;

/// <summary>
/// A box of E.Y.E. ammo. The engine's ammo pickup tops up a reserve when an inventory takes it, but games may only
/// take weapons through their pickup path (the Sandbox game's does), so a player walking into the box hands it to
/// their inventory directly. A full reserve refuses it and the box stays.
/// </summary>
[Hide]
public sealed class EyeAmmoPickup : BaseAmmoPickup, Component.ITriggerListener
{
	/// <summary>Played where the box was taken (the game's BaseCombatCharacter.AmmoPickup).</summary>
	[Property] public SoundEvent Sound { get; set; }

	void ITriggerListener.OnTriggerEnter( GameObject other )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		var player = other.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() ) return;
		var inventory = player.GameObject.GetComponentInChildren<BaseInventoryComponent>();
		if ( !inventory.IsValid() || !CanPickup( inventory ) ) return;
		PickedUp( WorldPosition );
		inventory.Add( this );
	}

	/// <summary>Played on every client at the spot, so it outlives the box.</summary>
	[Rpc.Broadcast]
	void PickedUp( Vector3 position )
	{
		if ( !Application.IsDedicatedServer && Sound is not null ) Sandbox.Sound.Play( Sound, position );
	}
}
