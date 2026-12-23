using System;
using System.Globalization;

namespace EyeMount.Formats.KeyValues;

/// <summary>
/// A Source material: its shader name, its $parameters (lowercased keys) and its proxies.
/// "patch" materials are resolved against the material they include.
/// </summary>
public sealed class VmtFile
{
	public string Shader { get; private set; } = "";
	public Dictionary<string, string> Parameters { get; } = new( StringComparer.OrdinalIgnoreCase );
	public List<KeyValue> Proxies { get; } = [];

	/// <summary>Parse VMT text. <paramref name="include"/> reads another VMT for "patch" materials.</summary>
	public static VmtFile Parse( string text, Func<string, string> include, int depth = 0 )
	{
		var root = KeyValue.Parse( text ) ?? new KeyValue( "" );
		var vmt = new VmtFile();

		if ( root.Key.Equals( "patch", StringComparison.OrdinalIgnoreCase ) && depth < 8 )
		{
			var includePath = root.Get( "include" );
			var baseText = includePath is null ? null : include?.Invoke( includePath );
			if ( baseText is not null )
			{
				var parent = Parse( baseText, include, depth + 1 );
				vmt.Shader = parent.Shader;
				foreach ( var (k, v) in parent.Parameters ) vmt.Parameters[k] = v;
				vmt.Proxies.AddRange( parent.Proxies );
			}
			foreach ( var block in root.Children.Where( x => x.HasChildren ) )
			{
				var key = block.Key.ToLowerInvariant();
				if ( key is not ("insert" or "replace") ) continue;
				vmt.ReadParameters( block, overwrite: true );
			}
			return vmt;
		}

		vmt.Shader = root.Key.ToLowerInvariant();
		vmt.ReadParameters( root, overwrite: true );
		return vmt;
	}

	void ReadParameters( KeyValue block, bool overwrite )
	{
		foreach ( var child in block.Children )
		{
			if ( child.HasChildren )
			{
				if ( child.Key.Equals( "proxies", StringComparison.OrdinalIgnoreCase ) )
					Proxies.AddRange( child.Children );
				// Shader fallback blocks ("LightmappedGeneric_DX9" { ... }) and ">=dx90" etc: the DX9 path is the one we emulate.
				else if ( child.Key.Contains( "dx9", StringComparison.OrdinalIgnoreCase ) || child.Key.Contains( "hdr", StringComparison.OrdinalIgnoreCase ) )
					ReadParameters( child, overwrite );
				continue;
			}
			// Keys are trimmed: some shipped materials have stray spaces inside the quotes ("$hdrcompressedtexture ").
			var key = child.Key.Trim().ToLowerInvariant();
			if ( overwrite || !Parameters.ContainsKey( key ) ) Parameters[key] = child.Value ?? "";
		}
	}

	public string GetString( string key ) => Parameters.TryGetValue( key, out var v ) && !string.IsNullOrWhiteSpace( v ) ? v.Trim() : null;

	public bool GetBool( string key, bool fallback = false )
	{
		var v = GetString( key );
		if ( v is null ) return fallback;
		if ( float.TryParse( v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ) return f != 0;
		return v.Equals( "true", StringComparison.OrdinalIgnoreCase );
	}

	public float GetFloat( string key, float fallback )
	{
		var v = GetString( key );
		if ( v is null ) return fallback;
		var parts = SplitNumbers( v );
		return parts.Length > 0 ? parts[0] : fallback;
	}

	/// <summary>A color or vector: "[1 0.5 0]" (0-1) or "{255 128 0}" (0-255).</summary>
	public Vector3? GetVector( string key )
	{
		var v = GetString( key );
		if ( v is null ) return null;
		var bytes = v.TrimStart().StartsWith( '{' );
		var parts = SplitNumbers( v );
		if ( parts.Length == 0 ) return null;
		var x = parts[0];
		var y = parts.Length > 1 ? parts[1] : x;
		var z = parts.Length > 2 ? parts[2] : x;
		var result = new Vector3( x, y, z );
		return bytes ? result / 255f : result;
	}

	public static float[] SplitNumbers( string value )
	{
		var tokens = value.Split( [' ', '\t', '[', ']', '{', '}', ','], StringSplitOptions.RemoveEmptyEntries );
		var result = new List<float>( tokens.Length );
		foreach ( var t in tokens )
			if ( float.TryParse( t, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ) result.Add( f );
		return result.ToArray();
	}

	/// <summary>A $basetexturetransform style matrix: "center .5 .5 scale 1 1 rotate 0 translate 0 0".</summary>
	public (Vector2 Scale, Vector2 Translate, float Rotate)? GetTransform( string key )
	{
		var v = GetString( key );
		if ( v is null ) return null;
		var tokens = v.Split( [' ', '\t'], StringSplitOptions.RemoveEmptyEntries );
		Vector2 scale = Vector2.One, translate = Vector2.Zero;
		float rotate = 0;
		for ( int i = 0; i < tokens.Length; i++ )
		{
			float Num( int at ) => at < tokens.Length && float.TryParse( tokens[at], NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : 0;
			switch ( tokens[i].ToLowerInvariant() )
			{
				case "scale": scale = new Vector2( Num( i + 1 ), Num( i + 2 ) ); i += 2; break;
				case "translate": translate = new Vector2( Num( i + 1 ), Num( i + 2 ) ); i += 2; break;
				case "rotate": rotate = Num( i + 1 ); i += 1; break;
				case "center": i += 2; break;
			}
		}
		return (scale, translate, rotate);
	}
}
