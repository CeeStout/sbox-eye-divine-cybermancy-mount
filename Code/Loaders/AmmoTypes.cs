using System;
using EyeMount.Formats.Scripts;

namespace EyeMount.Loaders;

/// <summary>
/// A reserve ammo type the mount registers as scripts/ammo/{id}.ammo. Weapons that load the same rounds share one: the
/// BK13 pistols (their script's "ACP"), and the BK444 with its katana pair. Every other gun has its own.
/// </summary>
internal sealed record AmmoDefinition( string Id, string Title, int MaxReserve, int BoxAmount )
{
	public string Path => $"scripts/ammo/{Id}.ammo";

	/// <summary>A spawnable box of these rounds, entities/items/ammo_{id}.prefab.</summary>
	public string PickupPath => $"entities/items/ammo_{Id}.prefab";
}

/// <summary>
/// How much reserve ammo E.Y.E.'s guns come with. The game sells ammo per weapon and caps it in code; these amounts
/// are mount defaults that follow the Sandbox game's own guns instead, as multiples of the magazine: pistols get
/// three magazines and at least 36 rounds (USP 17 + 60, revolver 6 + 36), automatics four and at most 300
/// (MP5 30 + 90, M4 30 + 150), shotguns three and at least 18 (shotgun 6 + 18) and precision rifles two and at
/// least 10 (sniper 5 + 10). A type holds at most twice its starting reserve, and always a full magazine.
/// </summary>
internal static class AmmoTypes
{
	public static string Family( string className ) => className.ToLowerInvariant() switch
	{
		"weapon_bk13" or "weapon_dual_bk13" or "weapon_bk13_katana" or "weapon_bk13_damocles" => "bk13",
		"weapon_bk444" or "weapon_bk444_katana" => "bk444",
		_ => ShortName( className ),
	};

	/// <summary>"weapon_CROON_HS" is "croon_hs".</summary>
	public static string ShortName( string className )
	{
		var name = className.ToLowerInvariant();
		return name.StartsWith( "weapon_", StringComparison.Ordinal ) ? name[7..] : name;
	}

	public static string PathFor( string className ) => $"scripts/ammo/{Family( className )}.ammo";

	/// <summary>The magazine a gun is built with: E.Y.E.'s code, then its script. 0 for blades.</summary>
	public static int Clip( WeaponScript script )
	{
		var stats = WeaponStats.Find( script.ClassName );
		if ( stats is not null ) return stats.Clip;
		return script.ClipSize > 0 ? script.ClipSize : 0;
	}

	/// <summary>Reserve rounds a gun comes with on first pickup.</summary>
	public static int StartingReserve( WeaponScript script )
	{
		int clip = Clip( script );
		if ( clip <= 0 ) return 0;
		var stats = WeaponStats.Find( script.ClassName );
		var prefix = script.AnimPrefix.ToLowerInvariant();
		if ( stats is { Pellets: > 1 } || prefix == "shotgun" ) return Math.Max( 3 * clip, 18 );
		if ( prefix is "pistol" or "melee" ) return Math.Max( 3 * clip, 36 );
		if ( stats is { Automatic: true } ) return Math.Max( clip, Math.Min( 4 * clip, 300 ) );
		return Math.Max( 2 * clip, 10 );
	}

	/// <summary>The ammo types the weapons use, with each holding enough for the hungriest weapon that shares it.</summary>
	public static Dictionary<string, AmmoDefinition> Build( IEnumerable<WeaponDefinition> weapons )
	{
		var types = new Dictionary<string, AmmoDefinition>( StringComparer.OrdinalIgnoreCase );
		foreach ( var weapon in weapons )
		{
			int reserve = StartingReserve( weapon.Script );
			if ( reserve <= 0 ) continue;
			var id = Family( weapon.Script.ClassName );
			int clip = Clip( weapon.Script );
			int max = Math.Max( 2 * reserve, reserve + clip );
			var title = id switch { "bk13" => "BK13", "bk444" => "444 Bear Killer", _ => weapon.Title };
			if ( types.TryGetValue( id, out var existing ) && existing.MaxReserve >= max ) continue;
			// A box holds two of the largest magazine that loads it.
			types[id] = new AmmoDefinition( id, $"{title} ammo", max, Math.Max( 2 * clip, existing?.BoxAmount ?? 0 ) );
		}
		return types;
	}
}

/// <summary>Builds an ammo type: a reserve pool shared by the weapons that load it.</summary>
internal sealed class AmmoLoader( AmmoDefinition ammo ) : ResourceLoader<EyeGameMount>
{
	protected override object Load()
	{
		Host.Report.Success( "ammo type" );
		return new BaseAmmoResource { Title = ammo.Title, MaxReserve = ammo.MaxReserve };
	}
}
