using System;
using System.Globalization;
using EyeMount.Formats.KeyValues;

namespace EyeMount.Formats.Scripts;

/// <summary>One entry of a Source sound script (scripts/game_sounds*.txt).</summary>
public sealed class SoundScript
{
	public string Name { get; init; }
	public string Channel { get; init; }
	public (float Min, float Max) Volume { get; init; } = (1, 1);
	/// <summary>Pitch in percent, 100 being unchanged.</summary>
	public (float Min, float Max) Pitch { get; init; } = (100, 100);
	/// <summary>Sound level in decibels; 0 means the sound isn't attenuated (2D).</summary>
	public int SoundLevel { get; init; } = 75;
	/// <summary>Wave paths under sound/, without the script's prefix characters.</summary>
	public List<string> Waves { get; init; } = [];
}

/// <summary>One soundscape (scripts/soundscapes*.txt).</summary>
public sealed class SoundscapeScript
{
	public string Name { get; init; }
	public List<(string Wave, float Volume)> Looping { get; } = [];
	public List<RandomSound> Random { get; } = [];
	/// <summary>Other soundscapes this one plays, with their volume.</summary>
	public List<(string Name, float Volume)> Children { get; } = [];

	public sealed class RandomSound
	{
		public List<string> Waves { get; init; } = [];
		public (float Min, float Max) Volume { get; init; } = (1, 1);
		public (float Min, float Max) Pitch { get; init; } = (100, 100);
		public (float Min, float Max) Time { get; init; } = (10, 20);
		public int SoundLevel { get; init; } = 75;
	}
}

/// <summary>
/// Parses Source sound scripts and soundscapes. Values use the engine's names (VOL_NORM, PITCH_LOW,
/// SNDLVL_75dB) or numbers, and ranges are "min,max".
/// </summary>
public static class SoundScriptParser
{
	public static IEnumerable<SoundScript> ParseSounds( string text )
	{
		foreach ( var entry in KeyValue.ParseAll( text ).Children )
		{
			if ( !entry.HasChildren || string.IsNullOrWhiteSpace( entry.Key ) ) continue;
			yield return new SoundScript
			{
				Name = entry.Key,
				Channel = entry.Get( "channel" ),
				Volume = Range( entry.Get( "volume" ), 1, Volume ),
				Pitch = Range( entry.Get( "pitch" ), 100, Pitch ),
				SoundLevel = SoundLevel( entry.Get( "soundlevel" ) ?? entry.Get( "attenuation" ) ),
				Waves = Waves( entry ),
			};
		}
	}

	public static IEnumerable<SoundscapeScript> ParseSoundscapes( string text )
	{
		foreach ( var entry in KeyValue.ParseAll( text ).Children )
		{
			if ( !entry.HasChildren || string.IsNullOrWhiteSpace( entry.Key ) ) continue;
			var scape = new SoundscapeScript { Name = entry.Key };
			foreach ( var rule in entry.Children )
			{
				switch ( rule.Key.ToLowerInvariant() )
				{
					case "playlooping":
						var wave = rule.Get( "wave" );
						if ( wave is not null ) scape.Looping.Add( (WavePath( wave ), Range( rule.Get( "volume" ), 1, Volume ).Max) );
						break;
					case "playrandom":
						var waves = Waves( rule );
						if ( waves.Count == 0 ) break;
						scape.Random.Add( new SoundscapeScript.RandomSound
						{
							Waves = waves,
							Volume = Range( rule.Get( "volume" ), 1, Volume ),
							Pitch = Range( rule.Get( "pitch" ), 100, Pitch ),
							Time = Range( rule.Get( "time" ), 10, null ),
							SoundLevel = SoundLevel( rule.Get( "soundlevel" ) ),
						} );
						break;
					case "playsoundscape":
						var name = rule.Get( "name" );
						if ( name is not null ) scape.Children.Add( (name, Range( rule.Get( "volume" ), 1, Volume ).Max) );
						break;
				}
			}
			yield return scape;
		}
	}

	/// <summary>Files listed by a manifest's "precache_file" or "file" keys.</summary>
	public static IEnumerable<string> ManifestFiles( string text ) =>
		KeyValue.Parse( text ).Children
			.Where( x => x.Key.Equals( "precache_file", StringComparison.OrdinalIgnoreCase ) || x.Key.Equals( "file", StringComparison.OrdinalIgnoreCase ) )
			.Select( x => x.Value?.Replace( '\\', '/' ).ToLowerInvariant() )
			.Where( x => !string.IsNullOrWhiteSpace( x ) );

	static List<string> Waves( KeyValue block )
	{
		var list = new List<string>();
		var single = block.Get( "wave" );
		if ( single is not null ) list.Add( WavePath( single ) );
		foreach ( var random in block.FindAll( "rndwave" ) )
			foreach ( var wave in random.Children )
				if ( !string.IsNullOrWhiteSpace( wave.Value ) ) list.Add( WavePath( wave.Value ) );
		return list;
	}

	/// <summary>
	/// A wave as a path under sound/. Scripts prefix waves with characters that select streaming,
	/// spatialization or mixing (*, #, @, ^, ), etc.); those aren't part of the file name.
	/// </summary>
	public static string WavePath( string wave )
	{
		wave = wave.Replace( '\\', '/' ).Trim();
		int start = 0;
		while ( start < wave.Length && "*#@<>^)}$!?&~`+%(".Contains( wave[start] ) ) start++;
		return wave[start..].TrimStart( '/' ).ToLowerInvariant();
	}

	static (float Min, float Max) Range( string value, float fallback, Func<string, float?> constants )
	{
		if ( string.IsNullOrWhiteSpace( value ) ) return (fallback, fallback);
		var parts = value.Split( ',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries );
		float Parse( string part ) =>
			constants?.Invoke( part.ToUpperInvariant() ) ?? (float.TryParse( part, NumberStyles.Float, CultureInfo.InvariantCulture, out var v ) ? v : fallback);
		if ( parts.Length == 0 ) return (fallback, fallback);
		var min = Parse( parts[0] );
		var max = parts.Length > 1 ? Parse( parts[1] ) : min;
		return (Math.Min( min, max ), Math.Max( min, max ));
	}

	static float? Volume( string name ) => name switch { "VOL_NORM" => 1f, _ => null };

	static float? Pitch( string name ) => name switch { "PITCH_NORM" => 100f, "PITCH_LOW" => 95f, "PITCH_HIGH" => 120f, _ => null };

	/// <summary>Source sound levels in dB; SNDLVL_NONE plays without attenuation.</summary>
	public static int SoundLevel( string value )
	{
		if ( string.IsNullOrWhiteSpace( value ) ) return 75;
		value = value.Trim().ToUpperInvariant();
		if ( int.TryParse( value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number ) ) return number;
		if ( value.StartsWith( "SNDLVL_", StringComparison.Ordinal ) && value.EndsWith( "DB", StringComparison.Ordinal )
			&& int.TryParse( value[7..^2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var db ) )
			return db;
		return value switch
		{
			"SNDLVL_NONE" => 0,
			"SNDLVL_IDLE" => 60,
			"SNDLVL_STATIC" => 66,
			"SNDLVL_NORM" => 75,
			"SNDLVL_TALKING" => 80,
			"SNDLVL_GUNFIRE" => 140,
			"ATTN_NONE" => 0,
			"ATTN_NORM" => 75,
			"ATTN_IDLE" => 60,
			"ATTN_STATIC" => 66,
			"ATTN_RICOCHET" => 65,
			_ => 75,
		};
	}
}
