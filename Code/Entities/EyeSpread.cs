using System;

namespace EyeMount.Entities;

/// <summary>
/// How E.Y.E. spreads a player's shots: a cone that depends on how they stand and move, grows with every shot and
/// narrows again over time, tighter while aiming. Values are the sine of half the cone's angle, as Source writes them.
/// </summary>
public sealed class EyeSpread
{
	[Property] public float Walk { get; set; }
	[Property] public float Run { get; set; }
	[Property] public float Sprint { get; set; }
	[Property] public float CrouchWalk { get; set; }
	[Property] public float Stand { get; set; }
	[Property] public float Crouch { get; set; }
	[Property] public float Air { get; set; }
	/// <summary>What each shot adds.</summary>
	[Property] public float PerShot { get; set; }
	/// <summary>What aiming multiplies the cone, and each shot's growth, by.</summary>
	[Property] public float AimScale { get; set; } = 1;
	/// <summary>What is recovered every 0.05 s, standing and crouched.</summary>
	[Property] public float Recover { get; set; }
	[Property] public float RecoverCrouched { get; set; }

	const float Least = 0.00001f;

	/// <summary>The widest the cone gets.</summary>
	float Most => MathF.Max( Sprint, Air );

	/// <summary>The cone after a shot.</summary>
	internal float Fired( float current, bool aiming, bool crouched ) =>
		Math.Clamp( current + PerShot * (aiming ? AimScale : 1f) * (crouched ? 0.8f : 1f), Least, Most );

	/// <summary>The cone after some time in the player's stance.</summary>
	internal float Settle( float current, PlayerController player, bool aiming, float seconds )
	{
		float speed = player.Velocity.WithZ( 0 ).Length;
		bool moving = speed > 10;
		// The Sandbox player's walking and running speeds stand in for the game's; its run is E.Y.E.'s sprint.
		float least = !player.IsOnGround ? Air
			: player.IsDucking ? moving ? CrouchWalk : Crouch
			: !moving ? Stand
			: speed > MathF.Max( player.WalkSpeed, player.RunSpeed * 0.8f ) ? Sprint
			: speed > player.WalkSpeed * 1.15f ? Run : Walk;
		float recover = (player.IsDucking ? RecoverCrouched : Recover) * seconds / 0.05f;
		if ( aiming )
		{
			least *= AimScale;
			recover /= MathF.Max( AimScale, 0.05f );
		}
		return Math.Clamp( MathF.Max( current - recover, least ), Least, Most );
	}
}
