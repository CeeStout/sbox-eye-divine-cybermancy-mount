using System;
using System.Globalization;

namespace EyeMount.Formats.Bsp;

/// <summary>One entity from the entity lump: its key/value pairs in order (keys can repeat, e.g. outputs).</summary>
public sealed class BspEntity
{
	public List<(string Key, string Value)> Pairs { get; } = [];

	public string ClassName => Get( "classname" ) ?? "";

	public string Get( string key )
	{
		foreach ( var (k, v) in Pairs )
			if ( k.Equals( key, StringComparison.OrdinalIgnoreCase ) ) return v;
		return null;
	}

	public float GetFloat( string key, float fallback = 0 ) =>
		float.TryParse( Get( key ), NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) ? v : fallback;

	public int GetInt( string key, int fallback = 0 ) =>
		int.TryParse( Get( key ), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v ) ? v
		: float.TryParse( Get( key ), NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? (int)f : fallback;

	/// <summary>Up to four numbers from a space-separated value ("1 2 3", "255 255 255 200").</summary>
	public float[] GetNumbers( string key )
	{
		var value = Get( key );
		if ( string.IsNullOrWhiteSpace( value ) ) return [];
		var parts = value.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		var result = new List<float>( parts.Length );
		foreach ( var p in parts )
			if ( float.TryParse( p, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ) result.Add( f );
		return [.. result];
	}

	public Vector3 GetVector( string key, Vector3 fallback = default )
	{
		var n = GetNumbers( key );
		return n.Length >= 3 ? new Vector3( n[0], n[1], n[2] ) : fallback;
	}

	public Vector3 Origin => GetVector( "origin" );

	/// <summary>Source "angles" is pitch yaw roll; lights also use "pitch" to override the pitch.</summary>
	public Angles Angles
	{
		get
		{
			var a = GetVector( "angles" );
			return new Angles( a.x, a.y, a.z );
		}
	}

	public static List<BspEntity> Parse( string text )
	{
		var entities = new List<BspEntity>();
		BspEntity current = null;
		int i = 0;
		while ( i < text.Length )
		{
			char c = text[i];
			if ( c == '{' ) { current = new BspEntity(); i++; continue; }
			if ( c == '}' ) { if ( current is not null ) entities.Add( current ); current = null; i++; continue; }
			if ( c == '"' && current is not null )
			{
				var key = ReadQuoted( text, ref i );
				SkipSpace( text, ref i );
				if ( i < text.Length && text[i] == '"' ) current.Pairs.Add( (key, ReadQuoted( text, ref i )) );
				continue;
			}
			i++;
		}
		return entities;
	}

	static void SkipSpace( string text, ref int i )
	{
		while ( i < text.Length && char.IsWhiteSpace( text[i] ) ) i++;
	}

	static string ReadQuoted( string text, ref int i )
	{
		int start = ++i;
		while ( i < text.Length && text[i] != '"' ) i++;
		var value = text[start..Math.Min( i, text.Length )];
		i++;
		return value;
	}
}
