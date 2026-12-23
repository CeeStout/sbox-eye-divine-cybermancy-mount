using System;
using Sandbox.Npcs;

namespace EyeMount.Entities;

/// <summary>
/// An E.Y.E. character or creature on the engine's combat NPC: it searches for hostiles, closes to its
/// weapon's range, fires in bursts, takes cover and ragdolls on death. E.Y.E.'s factions ("crews" in its
/// FGD: Federal, Jian, Culter, Bandits, Streum) are kept apart, each hostile to the others and to players.
/// It voices the game's pain, death, alert and idle sound scripts.
/// </summary>
[Title( "E.Y.E. NPC" ), Category( "E.Y.E." ), Icon( "smart_toy" )]
public sealed class EyeNpc : BaseCombatNpc
{
	/// <summary>Every E.Y.E. crew this mount gives a faction.</summary>
	public static readonly string[] Crews = ["eye_federal", "eye_jian", "eye_culter", "eye_bandit", "eye_streum"];

	/// <summary>Attack players. Off makes the NPC friendly to them and hostile to whoever they fight.</summary>
	[Property] public bool HostileToPlayers { get; set; } = true;

	[Property, Feature( "Sounds" )] public SoundEvent PainSound { get; set; }
	[Property, Feature( "Sounds" )] public SoundEvent DeathSound { get; set; }
	[Property, Feature( "Sounds" )] public SoundEvent AlertSound { get; set; }
	[Property, Feature( "Sounds" )] public SoundEvent IdleSound { get; set; }

	internal EyeMapEntity MapSource { get; set; }

	TimeSince sincePain = 10;
	TimeSince sinceAlert = 30;
	TimeUntil untilIdleSound = 5;
	bool hadTarget;

	internal void RestoreStance() => SetupRelationships();

	internal void MapStance( string faction, int code )
	{
		if ( code is >= 1 and <= 4 ) SetRelationship( faction, code switch
		{
			1 => Disposition.Hostile, 2 => Disposition.Fearful, 3 => Disposition.Friendly, _ => Disposition.Neutral
		} );
	}

	protected override void SetupRelationships()
	{
		var stance = HostileToPlayers ? Disposition.Hostile : Disposition.Friendly;
		SetRelationship( Factions.Player, stance );
		SetRelationship( Factions.Ally, stance );
		SetRelationship( Factions.Citizen, Disposition.Hostile );
		SetRelationship( Factions.Enemy, Disposition.Hostile );
		SetRelationship( Factions.Monster, Disposition.Hostile );
		foreach ( var crew in Crews )
			if ( !crew.Equals( Faction, StringComparison.OrdinalIgnoreCase ) ) SetRelationship( crew, Disposition.Hostile );
	}

	protected override void Think()
	{
		base.Think();
		if ( IsProxy ) return;

		var target = Senses.IsValid() ? Senses.FindBestTarget() : null;
		bool hasTarget = target.IsValid();
		if ( hasTarget && !hadTarget && sinceAlert > 4f )
		{
			Say( AlertSound );
			sinceAlert = 0;
		}
		hadTarget = hasTarget;

		if ( !hasTarget && untilIdleSound )
		{
			Say( IdleSound );
			untilIdleSound = Random.Shared.Float( 8f, 20f );
		}
	}

	protected override void OnDamaged( IDamageable.DamageEvent damage )
	{
		base.OnDamaged( damage );
		if ( Health > 0 && sincePain > 0.8f )
		{
			Say( PainSound );
			sincePain = 0;
		}
		GetComponent<EyeNpcAnimator>()?.Flinch();
	}

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		foreach ( var world in Scene.GetAllComponents<EyeMapLogic>() ) world.CountDeath( this );
		if ( MapSource.IsValid() ) MapSource.Emit( "OnDeath", GameObject );
		Say( DeathSound );
		base.OnDeath( death );
	}

	void Say( SoundEvent sound )
	{
		if ( sound is null ) return;
		var position = Renderer.IsValid() ? Renderer.WorldPosition + Vector3.Up * EyeHeight : WorldPosition;
		Sound.Play( sound, position );
	}
}

