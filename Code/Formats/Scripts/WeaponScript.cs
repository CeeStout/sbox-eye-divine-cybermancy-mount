using System;
using EyeMount.Formats.KeyValues;

namespace EyeMount.Formats.Scripts;

/// <summary>
/// A weapon script (scripts/weapon_*.txt, "WeaponData"): the view and world models, the animation prefix,
/// magazine size and the sound script entries for each weapon sound. E.Y.E. leaves "damage" at 0 in all of
/// them; its weapons' damage, fire rate and spread are set in the game's code, which isn't readable data.
/// </summary>
public sealed record WeaponScript(
	string ClassName,
	string PrintName,
	string ViewModel,
	string WorldModel,
	string AnimPrefix,
	int ClipSize,
	int DefaultClip,
	string PrimaryAmmo,
	int Bucket,
	int BucketPosition,
	IReadOnlyDictionary<string, string> Sounds )
{
	/// <summary>The sound script entry for a sound slot such as "single_shot" or "empty", or null.</summary>
	public string Sound( string slot ) => Sounds.TryGetValue( slot, out var s ) && !string.IsNullOrWhiteSpace( s ) ? s : null;

	public static WeaponScript Parse( string className, string text )
	{
		var root = KeyValue.Parse( text );
		if ( !root.Key.Equals( "WeaponData", StringComparison.OrdinalIgnoreCase ) )
			root = root.Find( "WeaponData" ) ?? root;

		var sounds = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		if ( root.Find( "SoundData" ) is { } soundData )
			foreach ( var entry in soundData.Children )
				if ( !entry.HasChildren && !string.IsNullOrWhiteSpace( entry.Value ) )
					sounds[entry.Key] = entry.Value.Trim();

		return new WeaponScript(
			className,
			root.Get( "printname" ),
			Path( root.Get( "viewmodel" ) ),
			Path( root.Get( "playermodel" ) ),
			root.Get( "anim_prefix" ) ?? "",
			Int( root.Get( "clip_size" ), -1 ),
			Int( root.Get( "default_clip" ), -1 ),
			root.Get( "primary_ammo" ),
			Int( root.Get( "bucket" ), 0 ),
			Int( root.Get( "bucket_position" ), 0 ),
			sounds );
	}

	static string Path( string value ) =>
		string.IsNullOrWhiteSpace( value ) ? null : value.Trim().Replace( '\\', '/' ).ToLowerInvariant();

	static int Int( string value, int fallback ) =>
		int.TryParse( value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var i ) ? i : fallback;
}
