using System;
using EyeMount.Entities;

namespace EyeMount.Loaders;

/// <summary>What a weapon's second fire mode does, switched with Use (E).</summary>
public enum EyeFireMode
{
	/// <summary>No second mode.</summary>
	None,
	/// <summary>Single shots instead of automatic fire, at <see cref="WeaponStats.AltInterval"/> when the game has one.</summary>
	Single,
	/// <summary>Both barrels (or both pistols) at once: twice the pellets for twice the ammo.</summary>
	Double,
	/// <summary>The same trigger at another rate, <see cref="WeaponStats.AltInterval"/>, with the second mode's fire sounds.</summary>
	Rate,
	/// <summary>Automatic fire instead of single shots, at <see cref="WeaponStats.AltInterval"/>.</summary>
	Auto,
}

/// <summary>
/// A weapon's handling as E.Y.E. codes it. The game's weapon scripts leave clip size, rate, damage and spread
/// out; these values were read from the weapon classes in bin/server.dll (their clip, fire rate, bullet cone,
/// damage range, view kick and NPC burst functions). Damage is in E.Y.E.'s own scale, about ten times
/// s&amp;box's, and is divided by <see cref="DamageScale"/> when the prefab is built.
/// </summary>
/// <param name="Clip">Magazine size.</param>
/// <param name="Interval">Seconds between shots.</param>
/// <param name="Cone">An NPC's bullet cone as Source writes it: the sine of half its angle (VECTOR_CONE_5DEGREES is 0.04362). 0 is dead on. Players have their own spread, <see cref="Spread"/>.</param>
/// <param name="DamageMin">Least damage per bullet or pellet, in E.Y.E.'s scale.</param>
/// <param name="DamageMax">Most damage per bullet or pellet, in E.Y.E.'s scale.</param>
/// <param name="Pellets">Bullets per shot.</param>
/// <param name="Kick">View kick per shot as E.Y.E. rolls it: pitch from x to z, yaw from y to w, in degrees.</param>
/// <param name="BurstMin">Fewest shots an NPC fires in a burst.</param>
/// <param name="BurstMax">Most shots an NPC fires in a burst.</param>
/// <param name="Automatic">Fires while the trigger is held.</param>
/// <param name="Mode">The second fire mode.</param>
/// <param name="AltInterval">Seconds between shots in the second mode, when it has its own rate.</param>
internal sealed record WeaponStats( int Clip, float Interval, float Cone, float DamageMin, float DamageMax, int Pellets, Vector4 Kick,
	int BurstMin, int BurstMax, bool Automatic, EyeFireMode Mode = EyeFireMode.None, float AltInterval = 0 )
{
	/// <summary>Seconds between an NPC's shots, when they differ from a player's.</summary>
	public float NpcInterval { get; init; }

	/// <summary>Rounds fired, and used, by each pull of the trigger, and in the second mode.</summary>
	public int Volley { get; init; } = 1;
	public int AltVolley { get; init; } = 1;

	/// <summary>What the gun fires instead of bullets.</summary>
	public ProjectileStats Projectile { get; init; }

	/// <summary>E.Y.E.'s damage over s&amp;box's: its NPCs and players take hits of 100 and more (mount scale).</summary>
	public const float DamageScale = 10f;

	/// <summary>The cone as s&amp;box's spread: the full angle in degrees.</summary>
	public float SpreadDegrees => Cone <= 0 ? 0 : 2f * MathF.Asin( Math.Clamp( Cone, 0, 1 ) ) * 180f / MathF.PI;

	public float Damage => (DamageMin + DamageMax) * 0.5f / DamageScale;

	static Vector4 K( float a, float b, float c, float d ) => new( a, b, c, d );

	/// <summary>By weapon script class name. Classes E.Y.E. derives without changes share their parent's values.</summary>
	static readonly Dictionary<string, WeaponStats> Table = new( StringComparer.OrdinalIgnoreCase )
	{
		["weapon_rotten"] = new( 30, 0.1f, 0.04362f, 115, 135, 1, K( -1.8f, -1.5f, -1.3f, 1.3f ), 3, 8, true ) { NpcInterval = 0.3f },
		["weapon_depezador"] = new( 32, 0.7f, 0.05234f, 32, 45, 10, K( -8f, -5.5f, -1.9f, -1.9f ), 1, 3, false ) { NpcInterval = 0.8f },
		// Each shot of the Sulfatum fires, and uses, two rounds.
		["weapon_sulfatum"] = new( 500, 0.08f, 0.05234f, 90, 120, 1, K( -2.6f, -2.0f, -1.9f, 1.9f ), 50, 400, true ) { Volley = 2 },
		["weapon_BK444"] = new( 4, 0.5f, 0.01745f, 212, 255, 1, K( -13f, -12f, -4f, 4f ), 1, 2, false, EyeFireMode.Rate, 0.33f ) { NpcInterval = 0.7f },
		["weapon_BK444_KATANA"] = new( 4, 0.5f, 0.01745f, 212, 255, 1, K( -13f, -12f, -4f, 4f ), 1, 2, false, EyeFireMode.Rate, 0.33f ) { NpcInterval = 0.7f },
		// CWeaponDual_BK13's first mode fires the right gun on primary and the left on secondary; its second
		// fires both on primary, at 0.09 s.
		["weapon_dual_BK13"] = new( 40, 0.1f, 0, 70, 103, 1, K( -1.5f, -1.2f, -1.1f, 1.1f ), 2, 6, true, EyeFireMode.Double, 0.09f ),
		// The single BK13 (clip 20 in its script) and the pistol-and-blade pairs have no fire code of their own in
		// server.dll; the mount gives them the dual BK13's (and the BK444's) values, firing one gun. The single one
		// keeps the pair's automatic fire, as players of the game describe it (Steam guide 1367643283).
		["weapon_BK13"] = new( 20, 0.1f, 0, 70, 103, 1, K( -1.5f, -1.2f, -1.1f, 1.1f ), 2, 6, true, EyeFireMode.Single ),
		["weapon_BK13_KATANA"] = new( 20, 0.1f, 0, 70, 103, 1, K( -1.5f, -1.2f, -1.1f, 1.1f ), 2, 6, true, EyeFireMode.Single ),
		["weapon_BK13_damocles"] = new( 20, 0.1f, 0, 70, 103, 1, K( -1.5f, -1.2f, -1.1f, 1.1f ), 2, 6, true, EyeFireMode.Single ),
		// Mode 4 of CWeaponCROON_HS fires at 0.04 s with its high-speed loop (Special2/Special4) instead of 0.05 s,
		// two rounds at a time: the guide empties its 100 rounds in "just under 2 seconds".
		["weapon_CROON_HS"] = new( 100, 0.05f, 0.06976f, 45, 85, 1, K( -1.1f, -0.9f, -2.3f, 2.3f ), 10, 20, true, EyeFireMode.Rate, 0.04f ) { AltVolley = 2 },
		["weapon_FKO_KA93"] = new( 30, 0.08f, 0.04362f, 120, 145, 1, K( -2.5f, -2.0f, -1.5f, 1.5f ), 4, 20, true, EyeFireMode.Single, 0.1f ),
		["weapon_S6000"] = new( 100, 0.06f, 0.0349f, 62, 90, 1, K( -1.7f, -1.2f, -1.1f, 1.1f ), 5, 30, true, EyeFireMode.Single, 0.12f ),
		// A bullet, not an explosive: its fire code traces, and nothing in it explodes.
		["weapon_TRK"] = new( 5, 0.8f, 0.01745f, 222, 260, 1, K( -19.5f, -16.8f, -9.2f, 9.2f ), 1, 1, false ) { NpcInterval = 1.2f },
		// The Spiculum fires grenades that stick to what they hit and go off when somebody comes near.
		["weapon_spiculum"] = new( 6, 0.5f, 0, 290, 290, 1, K( -6f, -4.5f, -3.8f, 3.8f ), 1, 2, false, EyeFireMode.Auto, 0.33f )
			{ Projectile = new( 3000, 0, 0.375f, 512, 256, 120, "models/weapons/ar2_grenade.mdl" ) },
		["weapon_motra"] = new( 30, 0.082f, 0.04362f, 93, 113, 1, K( -2f, -1.7f, -1.7f, 1.7f ), 3, 10, true, EyeFireMode.Single, 0.1f ),
		// The Excidium's explosive bolt has no model of its own. Its damage is the game's listed 300 to 370.
		["weapon_excidium"] = new( 5, 0.75f, 0, 300, 370, 1, K( -2f, 0, -2f, 0 ), 1, 1, false )
			{ Projectile = new( 3500, 1500, 0.05f, 1024, 0, 0, null ) },
		["weapon_hunting"] = new( 8, 0.4f, 0.01745f, 233, 270, 1, K( -15.5f, -13.5f, -5.2f, 5.2f ), 1, 1, false ) { NpcInterval = 0.8f },
		// CWeaponCawHammer's default mode fires every 0.2 s without waiting for the pump, playing its fire loop
		// (Special2, tail Special3); mode 4 waits for the pump, 0.4 s, with the single shot sound.
		["weapon_caw_hammer"] = new( 10, 0.2f, 0.06105f, 38, 54, 8, K( -4.5f, -3.2f, -3.2f, 3.2f ), 3, 5, true, EyeFireMode.Rate, 0.4f ) { NpcInterval = 0.5f },
		["weapon_bosco"] = new( 25, 0.2f, 0.02618f, 125, 165, 1, K( -1.4f, -0.9f, -0.9f, 0.9f ), 2, 5, false ) { NpcInterval = 0.5f },
		["weapon_GCTG222"] = new( 6, 0.25f, 0.02618f, 177, 210, 1, K( -7f, -6f, -2f, 1f ), 1, 3, false, EyeFireMode.Rate, 0.33f ) { NpcInterval = 0.5f },
		["weapon_FKO_Black"] = new( 13, 0.18f, 0.0349f, 105, 124, 1, K( -3.2f, -3f, -1.8f, 1.8f ), 1, 3, false ) { NpcInterval = 0.35f },
		// The game lists 25 to 38 per pellet but its code deals these, which is why players find it hits harder than listed.
		["weapon_Betty_Boom"] = new( 2, 0.25f, 0.06976f, 44, 66, 6, K( -18f, -15f, -7f, 7f ), 1, 2, false, EyeFireMode.Double ),
	};

	/// <summary>
	/// How far a player's shots stray, from each weapon class's spread code: the sines of half angles, in the order
	/// walking, running, sprinting, crouch-walking, standing, crouched still, leaning (unused here), added per shot,
	/// multiplier while aiming, recovered every 0.05 s standing and crouched, in the air.
	/// </summary>
	static readonly Dictionary<string, float[]> Spreads = new( StringComparer.OrdinalIgnoreCase )
	{
		["weapon_Betty_Boom"] = [0.10476f, 0.10476f, 0.12223f, 0.10476f, 0.10476f, 0.10476f, 0.04362f, 0.02618f, 0.8f, 0.00218f, 0.00218f, 0.10476f],
		["weapon_BK13"] = [0.04362f, 0.05234f, 0.10476f, 0.0349f, 0.02618f, 0.01745f, 0.0349f, 0.00873f, 0.8f, 0.00436f, 0.00436f, 0.05234f],
		["weapon_BK13_KATANA"] = [0.04362f, 0.05234f, 0.10476f, 0.0349f, 0.02618f, 0.01745f, 0.0349f, 0.00873f, 0.8f, 0.00436f, 0.00436f, 0.05234f],
		["weapon_BK13_damocles"] = [0.04362f, 0.05234f, 0.10476f, 0.0349f, 0.02618f, 0.01745f, 0.0349f, 0.00873f, 0.8f, 0.00436f, 0.00436f, 0.05234f],
		["weapon_BK444"] = [0.01745f, 0.0349f, 0.06976f, 0.01745f, 0.00001f, 0.00001f, 0.02618f, 0.0349f, 0.5f, 0.00436f, 0.00436f, 0.06976f],
		["weapon_BK444_KATANA"] = [0.01745f, 0.0349f, 0.06976f, 0.01745f, 0.00001f, 0.00001f, 0.02618f, 0.0349f, 0.5f, 0.00436f, 0.00436f, 0.0349f],
		["weapon_bosco"] = [0.02618f, 0.05234f, 0.07846f, 0.01745f, 0.00436f, 0.00174f, 0.0349f, 0.01745f, 0.5f, 0.00218f, 0.00436f, 0.10476f],
		["weapon_caw_hammer"] = [0.04362f, 0.05234f, 0.10476f, 0.04362f, 0.02618f, 0.02618f, 0.02618f, 0.00873f, 0.8f, 0.00218f, 0.00218f, 0.06105f],
		["weapon_CROON_HS"] = [0.06976f, 0.10476f, 0.10476f, 0.06105f, 0.02618f, 0.01745f, 0.04362f, 0.00436f, 0.85f, 0.00436f, 0.00436f, 0.10476f],
		["weapon_depezador"] = [0.04362f, 0.05234f, 0.10476f, 0.0349f, 0.0349f, 0.0349f, 0.06976f, 0.01745f, 0.7f, 0.00436f, 0.00436f, 0.06105f],
		["weapon_dual_BK13"] = [0.04362f, 0.05234f, 0.10476f, 0.0349f, 0.02618f, 0.01745f, 0.0349f, 0.00873f, 0.8f, 0.00436f, 0.00436f, 0.09603f],
		["weapon_excidium"] = [0.02618f, 0.0349f, 0.04362f, 0.01745f, 0.00873f, 0.01745f, 0.0349f, 0.00873f, 0.8f, 0.00218f, 0.00436f, 0.08716f],
		["weapon_FKO_Black"] = [0.02618f, 0.04362f, 0.08716f, 0.02618f, 0.01745f, 0.00873f, 0.0349f, 0.00873f, 0.7f, 0.00218f, 0.00218f, 0.08716f],
		["weapon_FKO_KA93"] = [0.0349f, 0.06105f, 0.07846f, 0.02618f, 0.00436f, 0.00291f, 0.05234f, 0.00873f, 0.5f, 0.00436f, 0.00436f, 0.07846f],
		["weapon_GCTG222"] = [0.02618f, 0.04362f, 0.08716f, 0.01745f, 0.00873f, 0.00218f, 0.04362f, 0.00873f, 0.6f, 0.00291f, 0.00291f, 0.07846f],
		["weapon_hunting"] = [0.02618f, 0.0349f, 0.06976f, 0.01745f, 0.00001f, 0.00001f, 0.05234f, 0.05234f, 0.4f, 0.00218f, 0.00436f, 0.09603f],
		["weapon_motra"] = [0.0349f, 0.07846f, 0.08716f, 0.02618f, 0.00436f, 0.00218f, 0.02618f, 0.00873f, 0.62f, 0.00291f, 0.00291f, 0.08716f],
		["weapon_rotten"] = [0.04362f, 0.06976f, 0.08716f, 0.02618f, 0.00873f, 0.00436f, 0.0349f, 0.0349f, 0.6f, 0.00873f, 0.00873f, 0.08716f],
		["weapon_S6000"] = [0.01745f, 0.0349f, 0.05234f, 0.01745f, 0.00218f, 0.00174f, 0.0349f, 0.00873f, 0.5f, 0.00436f, 0.00436f, 0.06976f],
		["weapon_sulfatum"] = [0.07846f, 0.08716f, 0.12223f, 0.06976f, 0.06105f, 0.04362f, 0.04362f, 0.00218f, 0.8f, 0.00436f, 0.00436f, 0.10476f],
		["weapon_TRK"] = [0.0349f, 0.05234f, 0.08716f, 0.02618f, 0.00087f, 0.00001f, 0.06976f, 0.06105f, 0.3f, 0.00174f, 0.00436f, 0.08716f],
	};

	/// <summary>A player's spread with a weapon, or null when its code sets none.</summary>
	public static EyeSpread Spread( string className ) => className is not null && Spreads.TryGetValue( className, out var s ) ? new EyeSpread
	{
		Walk = s[0], Run = s[1], Sprint = s[2], CrouchWalk = s[3], Stand = s[4], Crouch = s[5],
		PerShot = s[7], AimScale = s[8], Recover = s[9], RecoverCrouched = s[10], Air = s[11],
	} : null;

	/// <summary>
	/// A blade's strike, in E.Y.E.'s scale, seconds between swings, blast radius, and seconds to charge a swing. The
	/// damage is the middle of the range its class rolls, the times are its code's too; a charged swing deals twice
	/// the damage. The Arrancadora's blast radius and the pistol pairs' time between swings are mount defaults.
	/// </summary>
	public static (float Damage, float Delay, float Blast, float Charge) Blade( string className )
	{
		var name = (className ?? "").ToLowerInvariant();
		if ( name.Contains( "bk13_damocles" ) ) return (197.5f, 0.6f, 0, 0);
		if ( name.Contains( "bk13_katana" ) || name.Contains( "bk444_katana" ) ) return (174.5f, 0.6f, 0, 0);
		if ( name.Contains( "arrancadora" ) ) return (265, 1.3f, 200, 0.9f);
		if ( name.Contains( "damocles" ) ) return (227.5f, 0.7f, 0, 0.9f);
		if ( name.Contains( "dual" ) ) return (150, 0.4f, 0, 0.66f);
		return (143.8f, 0.66f, 0, 0.66f);
	}

	/// <summary>Weapons with a gun in each hand, fired with Attack1 and Attack2.</summary>
	public static bool HasOffhandGun( string className ) => string.Equals( className, "weapon_dual_BK13", StringComparison.OrdinalIgnoreCase );

	public static WeaponStats Find( string className ) => className is not null && Table.TryGetValue( className, out var stats ) ? stats : null;

	/// <summary>
	/// Weapon script sound slots the game's code loops while firing, per mode: the slot it calls WeaponSound with
	/// on each shot, and the tail that ends it. Null means that mode plays the single shot sound.
	/// </summary>
	static readonly Dictionary<string, (string Loop, string Tail, string AltLoop, string AltTail)> Loops = new( StringComparer.OrdinalIgnoreCase )
	{
		["weapon_caw_hammer"] = ("special2", "special3", null, null),
		["weapon_CROON_HS"] = ("special1", "special3", "special2", "special4"),
	};

	public static (string Loop, string Tail, string AltLoop, string AltTail) FireLoops( string className ) =>
		className is not null && Loops.TryGetValue( className, out var loops ) ? loops : default;
}

/// <summary>A round that flies. Speeds and distances are in units; gravity is a fraction of the world's.</summary>
/// <param name="Speed">Launch speed.</param>
/// <param name="WaterSpeed">Launch speed under water, when it differs.</param>
/// <param name="Gravity">The part of the world's gravity that pulls it down.</param>
/// <param name="Radius">Blast radius.</param>
/// <param name="Proximity">When above 0 it sticks to what it hits, and goes off once somebody comes this near.</param>
/// <param name="Lifetime">Seconds until a stuck one goes off by itself.</param>
/// <param name="Model">Its model, if it has one.</param>
internal sealed record ProjectileStats( float Speed, float WaterSpeed, float Gravity, float Radius, float Proximity, float Lifetime, string Model );
