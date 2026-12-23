using System;
using EyeMount.Content;
using EyeMount.Formats.Scripts;

namespace EyeMount.Loaders;

/// <summary>
/// Registers the game's sound scripts as sound events and its soundscapes as soundscapes. The scripts are
/// small text files, so they're parsed while mounting to learn the entry names; the resources themselves
/// (and the sound files they point at) are only built when used.
/// </summary>
internal static class ScriptResources
{
	const string SoundManifest = "scripts/game_sounds_manifest.txt";
	const string SoundscapeManifest = "scripts/soundscapes_manifest.txt";

	public static void Register( EyeGameMount mount, MountContext context, GameContent content, Dictionary<string, int> counts )
	{
		var sounds = new Dictionary<string, SoundScript>( StringComparer.OrdinalIgnoreCase );
		foreach ( var file in ScriptFiles( content, SoundManifest, "scripts/game_sounds", "scripts/level_sounds" ) )
		{
			try
			{
				// Later files override earlier ones, as when the engine precaches the manifest in order.
				foreach ( var script in SoundScriptParser.ParseSounds( content.ReadText( file ) ) )
					sounds[script.Name] = script;
			}
			catch ( Exception e )
			{
				mount.Report.Fail<object>( "sound script", file, e.Message, null );
			}
		}

		var scapes = new Dictionary<string, SoundscapeScript>( StringComparer.OrdinalIgnoreCase );
		foreach ( var file in ScriptFiles( content, SoundscapeManifest, "scripts/soundscapes" ) )
		{
			try
			{
				foreach ( var scape in SoundScriptParser.ParseSoundscapes( content.ReadText( file ) ) )
					scapes[scape.Name] = scape;
			}
			catch ( Exception e )
			{
				mount.Report.Fail<object>( "soundscape", file, e.Message, null );
			}
		}

		var registry = new SoundScriptRegistry( sounds, scapes );
		mount.SoundScripts = registry;

		// Entries whose sounds the game doesn't ship (E.Y.E. keeps many Half-Life 2 script entries without
		// their waves) would only be broken resources in the browser, so they're counted but not registered.
		bool HasWave( IEnumerable<string> waves ) => waves.Any( w => content.Exists( "sound/" + w ) );
		foreach ( var script in sounds.Values )
		{
			if ( !HasWave( script.Waves ) )
			{
				counts["sound scripts without waves"] = counts.GetValueOrDefault( "sound scripts without waves" ) + 1;
				continue;
			}
			context.Add( ResourceType.GameResource, SoundScriptRegistry.EventPath( script.Name ), new SoundEventLoader( script ) );
			counts["sound events"] = counts.GetValueOrDefault( "sound events" ) + 1;
		}
		foreach ( var scape in scapes.Values )
		{
			if ( !IsPlayable( scape, 0 ) )
			{
				counts["soundscapes without sounds"] = counts.GetValueOrDefault( "soundscapes without sounds" ) + 1;
				continue;
			}
			context.Add( ResourceType.GameResource, SoundScriptRegistry.SoundscapePath( scape.Name ), new SoundscapeLoader( scape ) );
			counts["soundscapes"] = counts.GetValueOrDefault( "soundscapes" ) + 1;
		}

		// Silence (no rules at all, like "automatic") is playable; rules that only name missing files aren't.
		bool IsPlayable( SoundscapeScript scape, int depth )
		{
			bool hasRules = scape.Looping.Count > 0 || scape.Random.Count > 0 || scape.Children.Count > 0;
			if ( !hasRules ) return true;
			if ( HasWave( scape.Looping.Select( x => x.Wave ) ) || scape.Random.Any( r => HasWave( r.Waves ) ) ) return true;
			return depth < 4 && scape.Children.Any( c => scapes.TryGetValue( c.Name, out var child ) && (child.Looping.Count + child.Random.Count + child.Children.Count) > 0 && IsPlayable( child, depth + 1 ) );
		}
	}

	/// <summary>The manifest's files, or every file with one of the prefixes when there's no manifest.</summary>
	static IEnumerable<string> ScriptFiles( GameContent content, string manifest, params string[] prefixes )
	{
		var files = new List<string>();
		if ( content.Exists( manifest ) )
		{
			try { files.AddRange( SoundScriptParser.ManifestFiles( content.ReadText( manifest ) ) ); }
			catch { }
		}
		if ( files.Count == 0 )
			files.AddRange( content.FilesWithExtension( ".txt" ).Where( f => prefixes.Any( p => f.StartsWith( p, StringComparison.Ordinal ) ) ).Order( StringComparer.Ordinal ) );
		return files.Where( content.Exists ).Distinct();
	}
}

/// <summary>Parsed sound scripts and soundscapes, by name.</summary>
internal sealed class SoundScriptRegistry( Dictionary<string, SoundScript> sounds, Dictionary<string, SoundscapeScript> soundscapes )
{
	public IReadOnlyDictionary<string, SoundScript> Sounds => sounds;
	public IReadOnlyDictionary<string, SoundscapeScript> Soundscapes => soundscapes;

	public static string EventPath( string name ) => $"soundscripts/{Sanitize( name )}.sound";
	public static string SoundscapePath( string name ) => $"soundscapes/{Sanitize( name )}.sndscape";

	/// <summary>Script names may hold characters that don't belong in a path.</summary>
	static string Sanitize( string name )
	{
		var chars = name.Trim().ToLowerInvariant().ToCharArray();
		for ( int i = 0; i < chars.Length; i++ )
			if ( !(char.IsLetterOrDigit( chars[i] ) || chars[i] is '.' or '_' or '-') ) chars[i] = '_';
		return new string( chars );
	}

	/// <summary>The engine sound for a wave under sound/, or null when the game doesn't have it.</summary>
	public static SoundFile LoadWave( EyeGameMount mount, string wave )
	{
		var path = "sound/" + wave;
		if ( !mount.Content.Exists( path ) ) return null;
		return SoundFile.Load( $"mount://{mount.Ident}/{path}.vsnd" );
	}
}

/// <summary>Builds a sound event from a sound script entry.</summary>
internal sealed class SoundEventLoader( SoundScript script ) : ResourceLoader<EyeGameMount>
{
	protected override object Load()
	{
		try
		{
			var result = Build( Host, script.Waves, script.Volume, script.Pitch, script.SoundLevel );
			if ( result is null ) return Host.Report.Fail<SoundEvent>( "sound event", Path, "none of its waves exist", null );
			Host.Report.Success( "sound event" );
			return result;
		}
		catch ( Exception e )
		{
			return Host.Report.Fail<SoundEvent>( "sound event", Path, e.Message, null );
		}
	}

	internal static SoundEvent Build( EyeGameMount mount, List<string> waves, (float Min, float Max) volume, (float Min, float Max) pitch, int soundLevel )
	{
		var files = waves.Select( w => SoundScriptRegistry.LoadWave( mount, w ) ).Where( f => f is not null ).ToList();
		if ( files.Count == 0 ) return null;
		return new SoundEvent
		{
			Sounds = files,
			Volume = new RangedFloat( volume.Min, volume.Max ),
			Pitch = new RangedFloat( pitch.Min / 100f, pitch.Max / 100f ),
			// SNDLVL_NONE (0) sounds play everywhere at full volume, like UI sounds.
			UI = soundLevel <= 0,
			DistanceAttenuation = soundLevel > 0,
			// Source attenuates linearly by 20 / (dB - 50) per 1000 units, reaching silence at 50 * (dB - 50).
			Distance = soundLevel > 50 ? Math.Clamp( 50f * (soundLevel - 50), 256f, 20000f ) : 256f,
			SelectionMode = SoundEvent.SoundSelectionMode.Random,
		};
	}
}

/// <summary>
/// Builds a soundscape: looping sounds become looped sounds, random sounds become stings, and nested
/// soundscapes are flattened into their parent with their volume applied.
/// </summary>
internal sealed class SoundscapeLoader( SoundscapeScript scape ) : ResourceLoader<EyeGameMount>
{
	protected override object Load()
	{
		try
		{
			var result = Build( Host, scape );
			// A soundscape without sound rules is valid silence (Source's "automatic" is one); one whose
			// sounds are all missing is a failure.
			bool hasRules = scape.Looping.Count > 0 || scape.Random.Count > 0 || scape.Children.Count > 0;
			if ( hasRules && result.LoopedSounds.Count == 0 && result.StingSounds.Count == 0 )
				return Host.Report.Fail<Soundscape>( "soundscape", Path, "none of its sounds exist", null );
			Host.Report.Success( "soundscape" );
			return result;
		}
		catch ( Exception e )
		{
			return Host.Report.Fail<Soundscape>( "soundscape", Path, e.Message, null );
		}
	}

	internal static Soundscape Build( EyeGameMount mount, SoundscapeScript scape )
	{
		var result = new Soundscape();
		Add( mount, result, scape, 1, 0 );
		return result;
	}

	static void Add( EyeGameMount mount, Soundscape result, SoundscapeScript source, float volume, int depth )
	{
		foreach ( var (wave, loopVolume) in source.Looping )
		{
			var file = SoundScriptRegistry.LoadWave( mount, wave );
			if ( file is null ) continue;
			result.LoopedSounds.Add( new Soundscape.LoopedSound { SoundFile = file, Volume = loopVolume * volume } );
		}
		foreach ( var random in source.Random )
		{
			var sound = SoundEventLoader.Build( mount, random.Waves, (random.Volume.Min * volume, random.Volume.Max * volume), random.Pitch, random.SoundLevel );
			if ( sound is null ) continue;
			result.StingSounds.Add( new Soundscape.StingSound
			{
				SoundFile = sound,
				RepeatTime = new RangedFloat( random.Time.Min, random.Time.Max ),
			} );
		}
		// Nested soundscapes can refer to each other; Source stops at a fixed depth too.
		if ( depth >= 4 || mount.SoundScripts is null ) return;
		foreach ( var (name, childVolume) in source.Children )
			if ( mount.SoundScripts.Soundscapes.TryGetValue( name, out var child ) )
				Add( mount, result, child, volume * childVolume, depth + 1 );
	}
}
