using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace EyeMount.Entities;

/// <summary>
/// An E.Y.E. character or creature on the engine's combat NPC: it searches for hostiles, closes to its
/// weapon's range, fires in bursts, takes cover and ragdolls on death. E.Y.E.'s factions ("crews" in its
/// FGD: Federal, Jian, Culter, Bandits, Streum) are kept apart: each crew sticks together and is hostile to the
/// others. The players' crew (Culter unless the map's point_EYEFaction says Jian) is on their side; the rest
/// attack them. Maps change this per NPC (its "My Crew" and relationship keys) and with relationship entities.
/// It voices the game's pain, death, alert and idle sound scripts.
/// </summary>
[Title( "E.Y.E. NPC" ), Category( "E.Y.E." ), Icon( "smart_toy" )]
public sealed class EyeNpc : BaseCombatNpc
{
	/// <summary>Every E.Y.E. crew this mount gives a faction.</summary>
	public static readonly string[] Crews = ["eye_federal", "eye_jian", "eye_culter", "eye_bandit", "eye_streum"];

	/// <summary>
	/// Attack players. Off makes the NPC friendly to them and hostile to whoever they fight. NPCs of the players'
	/// crew are friendly to them either way.
	/// </summary>
	[Property] public bool HostileToPlayers { get; set; } = true;

	/// <summary>The entity class this NPC was made from, such as "npc_culter_s", for relationship entities that name a class.</summary>
	[Property] public string ClassName { get; set; }

	/// <summary>Stances from the NPC's own map keys, applied over the crew defaults: faction to disposition code (1 hate, 2 fear, 3 like, 4 neutral).</summary>
	[Property] public Dictionary<string, int> MapStances { get; set; } = [];

	[Property, Feature( "Sounds" )] public SoundEvent PainSound { get; set; }
	[Property, Feature( "Sounds" )] public SoundEvent DeathSound { get; set; }
	[Property, Feature( "Sounds" )] public SoundEvent AlertSound { get; set; }
	[Property, Feature( "Sounds" )] public SoundEvent IdleSound { get; set; }

	internal EyeMapEntity MapSource { get; set; }

	TimeSince sincePain = 10;
	TimeSince sinceAlert = 30;
	TimeUntil untilIdleSound = 5;
	bool hadTarget;

	/// <summary>Back to the crew defaults and the NPC's own keys, dropping what relationship entities set.</summary>
	internal void RestoreStance() => ResetRelationships();

	static Disposition? FromCode( int code ) => code switch
	{
		1 => Disposition.Hostile,
		2 => Disposition.Fearful,
		3 => Disposition.Friendly,
		4 => Disposition.Neutral,
		_ => null
	};

	internal void MapStance( string faction, int code )
	{
		if ( FromCode( code ) is { } disposition ) SetRelationship( faction, disposition );
	}

	/// <summary>The crew a map's "My Crew" (classave) value names; null for the class default.</summary>
	internal static string CrewFromCode( int code ) => code switch
	{
		1 => Factions.Citizen,
		2 => "eye_federal",
		3 => Factions.Ally,
		4 => "eye_jian",
		5 => "eye_culter",
		6 => "eye_bandit",
		7 => "eye_streum",
		_ => null
	};

	/// <summary>
	/// Apply an NPC entity's (or its spawner's) keys: "classave" picks the crew, and "culter", "jian", "federal",
	/// "streum", "bandit" and "player" set its own stance toward each (10 keeps the default).
	/// </summary>
	internal void ApplyMapKeys( Func<string, int, int> key )
	{
		if ( CrewFromCode( key( "classave", 0 ) ) is { } crew ) Faction = crew;
		MapStances.Clear();
		foreach ( var other in Crews )
			if ( FromCode( key( other[4..], 10 ) ) is not null ) MapStances[other] = key( other[4..], 10 );
		if ( FromCode( key( "player", 10 ) ) is not null ) MapStances[Factions.Player] = key( "player", 10 );
		ResetRelationships();
	}

	/// <summary>The crew players belong to: point_EYEFaction's choice, Culter by default as in the campaign.</summary>
	string PlayersCrew => Scene?.GetAllComponents<EyeMapLogic>().FirstOrDefault()?.PlayerFaction == 2 ? "eye_jian" : "eye_culter";

	protected override void SetupRelationships()
	{
		bool friendly = !HostileToPlayers || Faction == Factions.Ally || string.Equals( Faction, PlayersCrew, StringComparison.OrdinalIgnoreCase );
		var stance = friendly ? Disposition.Friendly : Disposition.Hostile;
		SetRelationship( Factions.Player, stance );
		SetRelationship( Factions.Ally, stance );
		SetRelationship( Factions.Citizen, Disposition.Hostile );
		SetRelationship( Factions.Enemy, Disposition.Hostile );
		SetRelationship( Factions.Monster, Disposition.Hostile );
		foreach ( var crew in Crews )
			if ( !crew.Equals( Faction, StringComparison.OrdinalIgnoreCase ) ) SetRelationship( crew, Disposition.Hostile );
		// The players' crew fights alongside them: whoever is hostile to players is hostile to it.
		if ( !friendly ) SetRelationship( PlayersCrew, Disposition.Hostile );
		else if ( !string.Equals( Faction, PlayersCrew, StringComparison.OrdinalIgnoreCase ) ) SetRelationship( PlayersCrew, Disposition.Friendly );
		// A crew sticks together.
		if ( !string.IsNullOrEmpty( Faction ) ) SetRelationship( Faction, Disposition.Friendly );
		foreach ( var (faction, code) in MapStances ) MapStance( faction, code );
	}

	/// <summary>
	/// Source drops NPCs to the floor as they spawn (UTIL_DropToFloor, up to 256 units), so maps place them above
	/// it, some a good way up; the engine's NPC would stand where it was put, in the air. It snaps onto what's
	/// below within the same drop (from just above its origin, which also lifts one set slightly into the floor).
	/// The game's flier, the interceptor, isn't an EyeNpc.
	/// </summary>
	const float MaxSpawnDrop = 256;

	protected override void OnStart()
	{
		if ( !IsProxy )
		{
			var from = WorldPosition + Vector3.Up * 24;
			var tr = Scene.Trace.Ray( from, from + Vector3.Down * (24 + MaxSpawnDrop) )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "npc", "player", "trigger", "ragdoll" )
				.Run();
			if ( tr.Hit && !tr.StartedSolid ) WorldPosition = tr.EndPosition;
		}
		base.OnStart();
	}

	protected override void Think()
	{
		base.Think();
		if ( IsProxy ) return;

		var target = Senses.IsValid() ? Senses.FindBestTarget() : null;
		bool hasTarget = target.IsValid();
		if ( hasTarget && !hadTarget && sinceAlert > 4f )
		{
			Say( Voice.Alert );
			sinceAlert = 0;
		}
		hadTarget = hasTarget;

		if ( !hasTarget && untilIdleSound )
		{
			Say( Voice.Idle );
			untilIdleSound = Random.Shared.Float( 8f, 20f );
		}
	}

	protected override void OnDamaged( IDamageable.DamageEvent damage )
	{
		base.OnDamaged( damage );
		// The engine's NPCs turn on whoever hurts them. A stray shot from a friend (crossfire, a grenade) shouldn't
		// start a feud inside a crew: keep the faction's stance toward them.
		var instigator = damage.Instigator;
		if ( instigator.IsValid() && instigator.Root != GameObject.Root )
		{
			ClearRelationship( instigator );
			if ( GetDisposition( instigator ) != Disposition.Friendly ) SetRelationship( instigator, Disposition.Hostile, 10 );
		}
		if ( Health > 0 && sincePain > 0.8f )
		{
			Say( Voice.Pain );
			sincePain = 0;
		}
		if ( !IsProxy )
		{
			// Standing still for every hit would pin an NPC under sustained fire: hold for one flinch in a while.
			bool hold = Health > 0 && sinceFlinchHold > 2.5f;
			HitReaction( EyeNpcAnimator.HitPart( damage.DamageInfo?.Tags ) ?? "", hold );
		}
	}

	TimeSince sinceFlinchHold = 10;

	/// <summary>
	/// Every client plays the flinch: each animates the NPC's renderer itself. A held flinch plays through
	/// movement, and the host stands the NPC still for its length, as a Source NPC stops for a flinch.
	/// </summary>
	[Rpc.Broadcast]
	void HitReaction( string part, bool hold )
	{
		float duration = GetComponent<EyeNpcAnimator>()?.Flinch( part, hold ) ?? 0;
		if ( IsProxy || !hold || duration <= 0 ) return;
		GetComponent<NavigationLayer>()?.HoldMovement( duration );
		sinceFlinchHold = 0;
	}

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		foreach ( var world in Scene.GetAllComponents<EyeMapLogic>() ) world.CountDeath( this );
		if ( MapSource.IsValid() ) MapSource.Emit( "OnDeath", GameObject );
		Say( Voice.Death );
		base.OnDeath( death );
	}

	enum Voice { Pain, Death, Alert, Idle }

	SoundEvent VoiceSound( Voice voice ) => voice switch
	{
		Voice.Pain => PainSound,
		Voice.Death => DeathSound,
		Voice.Alert => AlertSound,
		_ => IdleSound
	};

	/// <summary>The NPC's owner decides when it speaks; every client hears it.</summary>
	void Say( Voice voice )
	{
		if ( !IsProxy && VoiceSound( voice ) is not null ) Speak( (int)voice );
	}

	// The voice goes over the network as its number.
	[Rpc.Broadcast]
	void Speak( int voice )
	{
		if ( Application.IsDedicatedServer || VoiceSound( (Voice)voice ) is not { } sound ) return;
		var position = Renderer.IsValid() ? Renderer.WorldPosition + Vector3.Up * EyeHeight : WorldPosition;
		Sound.Play( sound, position );
	}
}

