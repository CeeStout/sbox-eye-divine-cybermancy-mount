using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace EyeMount.Entities;

/// <summary>
/// Plays an E.Y.E. NPC's own sequences by activity, as Source picks them: idle, walk and run sets for the
/// weapon in hand (ACT_RUN_AIM_RIFLE, ACT_IDLE_ANGRY_REVOLVER...), falling back to the plain activity, and
/// one-shot attack, reload and flinch sequences. Locomotion speeds up or slows down with the NPC.
/// Source layers gestures over locomotion; a renderer plays one sequence, so attacks while moving keep the
/// moving sequence (the aiming run cycles hold the weapon up).
/// </summary>
[Title( "E.Y.E. NPC Animator" ), Category( "E.Y.E." ), Icon( "directions_run" )]
public sealed class EyeNpcAnimator : Component, BaseCombatWeapon.IEvents
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>"ACTIVITY=sequence,sequence" entries from the model and its animation includes.</summary>
	[Property] public List<string> Activities { get; set; } = [];

	/// <summary>The speed the walk cycle is authored for, so it plays at 1x.</summary>
	[Property] public float WalkCycleSpeed { get; set; } = 85f;

	/// <summary>The speed the run cycle is authored for.</summary>
	[Property] public float RunCycleSpeed { get; set; } = 190f;

	/// <summary>The stance used when the weapon has none, or the NPC has none of the weapon's.</summary>
	[Property] public string DefaultStance { get; set; }

	Dictionary<string, string[]> map;
	string current;
	string baseActivity;
	bool oneShot;
	bool oneShotWhileMoving;
	TimeSince sinceOneShot;

	BaseNpc Npc => GetComponent<BaseNpc>();
	AnimationLayer Layer => GetComponent<AnimationLayer>();

	Dictionary<string, string[]> Map
	{
		get
		{
			if ( map is not null ) return map;
			map = new Dictionary<string, string[]>( StringComparer.OrdinalIgnoreCase );
			foreach ( var entry in Activities ?? [] )
			{
				int eq = entry.IndexOf( '=' );
				if ( eq <= 0 ) continue;
				var names = entry[(eq + 1)..].Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries );
				if ( names.Length > 0 ) map[entry[..eq].Trim()] = names;
			}
			return map;
		}
	}

	internal TimeUntil ScriptTime;

	protected override void OnUpdate()
	{
		if ( ScriptTime > 0 ) return;
		if ( !Renderer.IsValid() || Npc is not { } npc || npc.Health <= 0 ) return;

		float speed = Layer.IsValid() ? Layer.MoveVelocity.WithZ( 0 ).Length : 0f;
		bool moving = speed > 8f;
		if ( oneShot )
		{
			var sequence = Renderer.Sequence;
			bool done = sinceOneShot > 0.1f && (sequence.Name != current || sequence.IsFinished || sequence.TimeNormalized >= 0.999f);
			if ( !done && (!moving || oneShotWhileMoving) ) return;
			oneShot = false;
			baseActivity = null;
		}

		bool alert = Layer.IsValid() && Layer.WeaponStance == AnimationLayer.WeaponStances.Ready;
		bool running = speed > (WalkCycleSpeed + RunCycleSpeed) * 0.5f;
		string kind = !moving ? "IDLE" : running ? "RUN" : "WALK";
		var stances = Stances();

		string[] candidates = kind == "IDLE"
			? alert ? Variants( "ACT_IDLE_ANGRY_{0}", "ACT_IDLE_{0}", "ACT_IDLE_ANGRY", "ACT_IDLE" )( stances ) : Variants( "ACT_IDLE_{0}_RELAXED", "ACT_IDLE_{0}", "ACT_IDLE", "ACT_IDLE_ANGRY" )( stances )
			: alert ? Variants( $"ACT_{kind}_AIM_{{0}}", $"ACT_{kind}_{{0}}", $"ACT_{kind}" )( stances ) : Variants( $"ACT_{kind}_{{0}}_RELAXED", $"ACT_{kind}_{{0}}", $"ACT_{kind}" )( stances );

		var activity = candidates.FirstOrDefault( a => Map.ContainsKey( a ) );
		// Creatures without a run cycle walk faster, and the other way round.
		activity ??= kind switch
		{
			"RUN" => Map.ContainsKey( "ACT_WALK" ) ? "ACT_WALK" : null,
			"WALK" => Map.ContainsKey( "ACT_RUN" ) ? "ACT_RUN" : null,
			_ => null,
		};
		if ( activity is null ) return;

		if ( activity != baseActivity )
		{
			baseActivity = activity;
			Play( Pick( Map[activity] ), loop: true );
		}

		float cycle = kind == "RUN" || activity.StartsWith( "ACT_RUN", StringComparison.OrdinalIgnoreCase ) ? RunCycleSpeed : WalkCycleSpeed;
		Renderer.PlaybackRate = moving ? Math.Clamp( speed / Math.Max( 1f, cycle ), 0.5f, 2f ) : 1f;
	}

	/// <summary>The part of the body a hit's hitbox tags name (HEAD, LEFTARM...), as Source's flinches are named; null for none.</summary>
	public static string HitPart( TagSet hit )
	{
		if ( hit is null ) return null;
		string side = hit.Has( "left" ) ? "LEFT" : "RIGHT";
		return hit.Has( "head" ) ? "HEAD" : hit.Has( "chest" ) ? "CHEST" : hit.Has( "stomach" ) ? "STOMACH"
			: hit.Has( "arm" ) ? side + "ARM" : hit.Has( "leg" ) ? side + "LEG" : null;
	}

	/// <summary>
	/// Play a one-shot hit reaction: for the part of the body hit (<see cref="HitPart"/>), else a small flinch.
	/// With <paramref name="hold"/> it plays through movement (the host stands the NPC still for it); without,
	/// moving cuts it off. Returns the flinch's length in seconds, 0 when none played.
	/// </summary>
	public float Flinch( string part = null, bool hold = false )
	{
		if ( oneShot ) return 0;
		bool played = !string.IsNullOrEmpty( part )
			? PlayActivity( hold, $"ACT_FLINCH_{part}", "ACT_SMALL_FLINCH", "ACT_GESTURE_SMALL_FLINCH" )
			: PlayActivity( hold, "ACT_SMALL_FLINCH", "ACT_GESTURE_SMALL_FLINCH" );
		if ( !played ) return 0;
		float duration = Renderer.Sequence.Duration;
		return duration > 0 ? Math.Min( duration, 1.5f ) : 0.5f;
	}

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( weapon is null || weapon.Holder is not BaseNpc holder || holder.GameObject != GameObject ) return;
		var stances = Stances();
		bool melee = weapon is EyeWeapon { LastAttackWasMelee: true };
		if ( string.Equals( name, "attack", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( melee ) PlayActivity( true, "ACT_MELEE_ATTACK1" );
			else if ( (Layer?.MoveVelocity.WithZ( 0 ).Length ?? 0) < 8f )
				PlayActivity( false, Variants( "ACT_RANGE_ATTACK_{0}", "ACT_RANGE_ATTACK1" )( stances ) );
		}
		else if ( string.Equals( name, "reload", StringComparison.OrdinalIgnoreCase ) )
		{
			PlayActivity( false, Variants( "ACT_RELOAD_{0}", "ACT_RELOAD" )( stances ) );
		}
	}

	string[] Stances()
	{
		var list = new List<string>();
		if ( Npc is BaseCombatNpc { Weapon: { } weapon } && (weapon is EyeWeapon own ? own.NpcStance : StanceFor( weapon.HoldType )) is { Length: > 0 } stance )
			list.AddRange( stance.Split( ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries ) );
		if ( !string.IsNullOrEmpty( DefaultStance ) ) list.Add( DefaultStance );
		return list.ToArray();
	}

	/// <summary>The animation set for a weapon from another game, by how a citizen would hold it.</summary>
	static string StanceFor( string hold )
	{
		hold = (hold ?? "").ToLowerInvariant();
		if ( hold.Contains( "pistol" ) || hold.Contains( "revolver" ) ) return "REVOLVER,GUN";
		if ( hold.Contains( "shotgun" ) ) return "DEPEZADOR,RIFLE,RIFFLE";
		if ( hold.Contains( "sniper" ) ) return "SNIPER,RIFLE,RIFFLE";
		if ( hold.Contains( "smg" ) ) return "HS010,RIFLE,RIFFLE";
		return hold is "" or "none" ? "" : IsOneHanded( hold ) ? "UNARMED,REVOLVER,GUN" : "RIFLE,RIFFLE";
	}

	static bool IsOneHanded( string hold ) => hold.Contains( "melee" ) || hold.Contains( "swing" ) || hold.Contains( "punch" ) || hold.Contains( "item" ) || hold.Contains( "grenade" );

	/// <summary>Expand patterns with "{0}" for each stance in order; patterns without it are kept once.</summary>
	static Func<string[], string[]> Variants( params string[] patterns ) => stances =>
	{
		var result = new List<string>();
		foreach ( var pattern in patterns )
		{
			if ( pattern.Contains( "{0}" ) )
				foreach ( var stance in stances ) result.Add( string.Format( pattern, stance ) );
			else result.Add( pattern );
		}
		return result.ToArray();
	};

	bool PlayActivity( bool whileMoving, params string[] candidates )
	{
		var activity = candidates.FirstOrDefault( a => Map.ContainsKey( a ) );
		if ( activity is null || !Renderer.IsValid() ) return false;
		Play( Pick( Map[activity] ), loop: false );
		oneShot = true;
		oneShotWhileMoving = whileMoving;
		sinceOneShot = 0;
		Renderer.PlaybackRate = 1f;
		return true;
	}

	static string Pick( string[] names ) => names[Random.Shared.Next( names.Length )];

	void Play( string name, bool loop )
	{
		if ( !Renderer.IsValid() ) return;
		var sequence = Renderer.Sequence;
		sequence.Blending = true;
		sequence.Looping = loop;
		sequence.Name = name;
		sequence.Time = 0;
		current = name;
	}
}
