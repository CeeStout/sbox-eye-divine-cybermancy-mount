using System;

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
	/// <summary>
	/// A mode the game switches without changing the shot: the BK444's second mode only changes the fire mode
	/// type it sends its client (m_nFireModeType 3 to 5); damage, rate and bullets stay the same.
	/// </summary>
	Toggle,
}

/// <summary>
/// A weapon's handling as E.Y.E. codes it. The game's weapon scripts leave clip size, rate, damage and spread
/// out; these values were read from the weapon classes in bin/server.dll (their clip, fire rate, bullet cone,
/// damage range, view kick and NPC burst functions). Damage is in E.Y.E.'s own scale, about ten times
/// s&amp;box's, and is divided by <see cref="DamageScale"/> when the prefab is built.
/// </summary>
/// <param name="Clip">Magazine size.</param>
/// <param name="Interval">Seconds between shots.</param>
/// <param name="Cone">The bullet cone as Source writes it: the sine of half its angle (VECTOR_CONE_5DEGREES is 0.04362). 0 is dead on.</param>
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
	/// <summary>E.Y.E.'s damage over s&amp;box's: its NPCs and players take hits of 100 and more (mount scale).</summary>
	public const float DamageScale = 10f;

	/// <summary>The cone as s&amp;box's spread: the full angle in degrees.</summary>
	public float SpreadDegrees => Cone <= 0 ? 0 : 2f * MathF.Asin( Math.Clamp( Cone, 0, 1 ) ) * 180f / MathF.PI;

	public float Damage => (DamageMin + DamageMax) * 0.5f / DamageScale;

	static Vector4 K( float a, float b, float c, float d ) => new( a, b, c, d );

	/// <summary>By weapon script class name. Classes E.Y.E. derives without changes share their parent's values.</summary>
	static readonly Dictionary<string, WeaponStats> Table = new( StringComparer.OrdinalIgnoreCase )
	{
		["weapon_rotten"] = new( 30, 0.1f, 0.04362f, 115, 135, 1, K( -1.8f, -1.5f, -1.3f, 1.3f ), 3, 8, true ),
		["weapon_depezador"] = new( 32, 0.7f, 0.05234f, 32, 45, 10, K( -8f, -5.5f, -1.9f, -1.9f ), 1, 3, false ),
		["weapon_sulfatum"] = new( 500, 0.08f, 0.05234f, 90, 120, 1, K( -2.6f, -2.0f, -1.9f, 1.9f ), 50, 400, true ),
		["weapon_BK444"] = new( 4, 0.7f, 0.01745f, 212, 255, 1, default, 1, 2, false, EyeFireMode.Toggle ),
		["weapon_BK444_KATANA"] = new( 4, 0.7f, 0.01745f, 212, 255, 1, default, 1, 2, false, EyeFireMode.Toggle ),
		// CWeaponDual_BK13's first mode fires the right gun on primary and the left on secondary; its second
		// fires both on primary, at 0.09 s.
		["weapon_dual_BK13"] = new( 40, 0.1f, 0, 70, 103, 1, K( -1.5f, -1.2f, -1.1f, 1.1f ), 2, 6, true, EyeFireMode.Double, 0.09f ),
		// The single BK13 (clip 20 in its script) and the pistol-and-blade pairs have no fire code of their own in
		// server.dll; the mount gives them the dual BK13's (and the BK444's) values, firing one gun.
		["weapon_BK13"] = new( 20, 0.1f, 0, 70, 103, 1, K( -1.5f, -1.2f, -1.1f, 1.1f ), 2, 6, false ),
		["weapon_BK13_KATANA"] = new( 20, 0.1f, 0, 70, 103, 1, K( -1.5f, -1.2f, -1.1f, 1.1f ), 2, 6, false ),
		["weapon_BK13_damocles"] = new( 20, 0.1f, 0, 70, 103, 1, K( -1.5f, -1.2f, -1.1f, 1.1f ), 2, 6, false ),
		// Mode 4 of CWeaponCROON_HS fires at 0.04 s with its high-speed loop (Special2/Special4) instead of 0.05 s.
		["weapon_CROON_HS"] = new( 100, 0.05f, 0.06976f, 45, 85, 1, K( -1.1f, -0.9f, -2.3f, 2.3f ), 10, 20, true, EyeFireMode.Rate, 0.04f ),
		["weapon_FKO_KA93"] = new( 30, 0.1f, 0.04362f, 120, 145, 1, K( -2.5f, -2.0f, -1.5f, 1.5f ), 4, 20, true, EyeFireMode.Single ),
		["weapon_S6000"] = new( 100, 0.06f, 0.0349f, 62, 90, 1, K( -1.7f, -1.2f, -1.1f, 1.1f ), 5, 30, true, EyeFireMode.Single, 0.12f ),
		["weapon_TRK"] = new( 5, 0.8f, 0.01745f, 222, 260, 1, K( -19.5f, -16.8f, -9.2f, 9.2f ), 1, 1, false ),
		// The Spiculum fires a projectile; 290 is the damage constant its code passes, taken as damage per hit.
		["weapon_spiculum"] = new( 6, 0.5f, 0, 290, 290, 1, K( -6f, -4.5f, -3.8f, 3.8f ), 1, 2, false ),
		["weapon_motra"] = new( 30, 0.1f, 0.04362f, 93, 113, 1, K( -2f, -1.7f, -1.7f, 1.7f ), 3, 10, true, EyeFireMode.Single ),
		// The Excidium's damage is applied outside its fire code: 0 leaves the mount's sniper default in place.
		["weapon_excidium"] = new( 5, 0.75f, 0, 0, 0, 1, default, 1, 1, false ),
		["weapon_hunting"] = new( 8, 0.4f, 0.01745f, 233, 270, 1, K( -15.5f, -13.5f, -5.2f, 5.2f ), 1, 1, false ),
		// CWeaponCawHammer's default mode fires every 0.2 s without waiting for the pump, playing its fire loop
		// (Special2, tail Special3); mode 4 waits for the pump, 0.4 s, with the single shot sound.
		["weapon_caw_hammer"] = new( 10, 0.2f, 0.06105f, 38, 54, 8, K( -4.5f, -3.2f, -3.2f, 3.2f ), 3, 5, true, EyeFireMode.Rate, 0.4f ),
		["weapon_bosco"] = new( 25, 0.5f, 0.02618f, 125, 165, 1, K( -1.4f, -0.9f, -0.9f, 0.9f ), 2, 5, false ),
		["weapon_GCTG222"] = new( 6, 0.25f, 0.02618f, 177, 210, 1, K( -7f, -6f, -2f, 1f ), 1, 3, false ),
		["weapon_FKO_Black"] = new( 13, 0.18f, 0.0349f, 105, 124, 1, K( -3.2f, -3f, -1.8f, 1.8f ), 1, 3, false ),
		["weapon_Betty_Boom"] = new( 2, 0.25f, 0.06976f, 44, 66, 6, K( -18f, -15f, -7f, 7f ), 1, 2, false, EyeFireMode.Double ),
	};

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
