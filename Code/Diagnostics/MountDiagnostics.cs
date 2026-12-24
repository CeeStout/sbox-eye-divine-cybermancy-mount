using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;

namespace EyeMount.Diagnostics;

/// <summary>
/// Developer tool: loads the mount's resources through the engine's own loaders, checks each result and
/// writes a markdown report with counts, success rates, failure reasons and timings.
/// It's for testing the mount against a real install, not for players. Loaded resources stay cached until
/// the mount is unmounted, so a full run of a large category uses a lot of memory; pass a sample size.
/// <code>
/// var report = await EyeMount.Diagnostics.MountDiagnostics.RunAsync( sample: 300 );
/// </code>
/// </summary>
public static class MountDiagnostics
{
	public static readonly string[] Categories = ["textures", "materials", "models", "sounds", "sound events", "soundscapes", "entity prefabs", "maps"];

	/// <summary>
	/// Run the diagnostics. <paramref name="sample"/> limits how many resources of each category are
	/// loaded (0 for all): an even spread over the sorted list, so repeated runs test the same files.
	/// Maps are slow to build and use a lot of memory; they're limited separately by <paramref name="maps"/>
	/// (0 skips them, -1 builds every map).
	/// </summary>
	public static async Task<string> RunAsync( int sample = 300, int maps = 3, string[] categories = null )
	{
		var mount = Sandbox.Mounting.Directory.Get( "eye" ) as EyeGameMount;
		if ( mount is null || !mount.IsMounted ) return "E.Y.E.: Divine Cybermancy is not mounted.";

		var results = new List<CategoryResult>();
		foreach ( var category in categories ?? Categories )
		{
			var limit = category == "maps" ? maps : sample;
			if ( category == "maps" && maps == 0 ) continue;
			if ( category == "maps" && maps < 0 ) limit = 0;
			results.Add( await RunCategory( mount, category, limit ) );
		}
		return Format( mount, results, sample );
	}

	sealed class CategoryResult
	{
		public string Name;
		public int Registered;
		public int Tested;
		public int Passed;
		public double Milliseconds;
		public List<(string Path, double Ms)> Slowest = [];
		public Dictionary<string, List<string>> Failures = [];
		public Dictionary<string, long> Totals = [];

		public void Fail( string path, string reason )
		{
			if ( !Failures.TryGetValue( reason, out var list ) ) Failures[reason] = list = [];
			list.Add( path );
		}

		public void Add( string key, long value ) => Totals[key] = Totals.GetValueOrDefault( key ) + value;
	}

	static ResourceType TypeOf( string category ) => category switch
	{
		"textures" => ResourceType.Texture,
		"materials" => ResourceType.Material,
		"models" => ResourceType.Model,
		"sounds" => ResourceType.Sound,
		"maps" => ResourceType.Scene,
		"entity prefabs" => ResourceType.PrefabFile,
		_ => ResourceType.GameResource,
	};

	static async Task<CategoryResult> RunCategory( EyeGameMount mount, string category, int limit )
	{
		var type = TypeOf( category );
		var all = mount.GetAll( type ).Select( x => x.Path ).Where( p => category switch
		{
			"sound events" => p.EndsWith( ".sound", StringComparison.Ordinal ),
			"soundscapes" => p.EndsWith( ".sndscape", StringComparison.Ordinal ),
			_ => true,
		} ).Order( StringComparer.Ordinal ).ToList();

		var result = new CategoryResult { Name = category, Registered = all.Count };
		var chosen = Sample( all, limit );
		result.Tested = chosen.Count;

		var total = Stopwatch.StartNew();
		int index = 0;
		foreach ( var path in chosen )
		{
			var timer = Stopwatch.StartNew();
			string failure;
			try
			{
				failure = await Check( category, path, result );
			}
			catch ( Exception e )
			{
				failure = $"exception: {e.GetType().Name}: {e.Message}";
			}
			timer.Stop();
			result.Slowest.Add( (path, timer.Elapsed.TotalMilliseconds) );
			if ( failure is null ) result.Passed++;
			else result.Fail( path, Reason( mount, category, path, failure ) );

			// Give the editor a frame now and then so a long run doesn't freeze it.
			if ( ++index % 8 == 0 ) await Task.Yield();
		}
		result.Milliseconds = total.Elapsed.TotalMilliseconds;
		result.Slowest = result.Slowest.OrderByDescending( x => x.Ms ).Take( 5 ).ToList();
		return result;
	}

	static List<string> Sample( List<string> all, int limit )
	{
		if ( limit <= 0 || all.Count <= limit ) return all;
		var chosen = new List<string>( limit );
		double step = all.Count / (double)limit;
		for ( int i = 0; i < limit; i++ ) chosen.Add( all[(int)(i * step)] );
		return chosen;
	}

	/// <summary>Load one resource and validate it; returns null when it passes, else why it failed.</summary>
	static async Task<string> Check( string category, string path, CategoryResult result )
	{
		switch ( category )
		{
			case "textures":
				{
					var texture = Texture.Load( path, false );
					if ( texture is null || texture.IsError ) return "texture didn't load";
					if ( texture.Width <= 0 || texture.Height <= 0 ) return "texture has no size";
					result.Add( "texels", (long)texture.Width * texture.Height );
					return null;
				}
			case "materials":
				{
					var material = Material.Load( path );
					if ( material is null ) return "material didn't load";
					var shader = material.ShaderName ?? "";
					if ( shader.Contains( "error", StringComparison.OrdinalIgnoreCase ) || shader == "invalid" ) return "material uses the error shader";
					result.Add( $"shader {System.IO.Path.GetFileNameWithoutExtension( shader )}", 1 );
					return null;
				}
			case "models":
				{
					var model = Model.Load( path );
					if ( model is null || model.IsError ) return "model didn't load";
					if ( model.MeshCount == 0 && model.AnimationCount == 0 ) return "model has no meshes or animations";
					result.Add( "meshes", model.MeshCount );
					result.Add( "bones", model.BoneCount );
					result.Add( "animations", model.AnimationCount );
					result.Add( "attachments", model.Attachments.Count );
					result.Add( "material groups", model.MaterialGroupCount );
					if ( model.Physics is not null ) result.Add( "with physics", 1 );
					if ( model.AnimationCount > 0 ) result.Add( "animated", 1 );
					return null;
				}
			case "sounds":
				{
					var sound = SoundFile.Load( path );
					if ( sound is null ) return "sound didn't load";
					if ( !await sound.LoadAsync() || !sound.IsLoaded ) return "sound data didn't decode";
					if ( sound.Duration <= 0 ) return "sound has no length";
					result.Add( "milliseconds of audio", (long)(sound.Duration * 1000) );
					return null;
				}
			case "sound events":
				{
					var sound = await ResourceLibrary.LoadAsync<SoundEvent>( path );
					if ( sound is null ) return "sound event didn't load";
					if ( sound.Sounds is null || sound.Sounds.Count == 0 ) return "sound event has no sounds";
					result.Add( "waves", sound.Sounds.Count );
					return null;
				}
			case "soundscapes":
				{
					var scape = await ResourceLibrary.LoadAsync<Soundscape>( path );
					if ( scape is null ) return "soundscape didn't load";
					result.Add( "looped sounds", scape.LoopedSounds.Count );
					result.Add( "random sounds", scape.StingSounds.Count );
					return null;
				}
			case "entity prefabs":
				{
					var prefab = GameObject.GetPrefab( path );
					if ( !prefab.IsValid() ) return "missing prefab";
					if ( path.Contains( "/npcs/" ) )
					{
						var npc = prefab.GetComponentInChildren<Entities.EyeNpc>( true );
						if ( npc?.Renderer?.Model is not { IsError: false } ) return "missing NPC renderer";
						result.Add( "NPCs", 1 );
					}
					else if ( path.Contains( "/weapons/" ) )
					{
						var weapon = prefab.GetComponentInChildren<Entities.EyeWeapon>( true );
						if ( weapon?.WorldModelPrefab is null ) return "missing weapon world model";
						result.Add( weapon.ViewModelPrefab is null ? "NPC-only weapons" : "player weapons", 1 );
					}
					else if ( prefab.GetComponentInChildren<ModelRenderer>( true ) is null ) return "missing part renderer";
					return null;
				}
			case "maps":
				{
					var scene = await ResourceLibrary.LoadAsync<SceneFile>( path );
					if ( scene is null ) return "map didn't build";
					return null;
				}
		}
		return "unknown category";
	}

	/// <summary>The loader's own reason for a failure is more useful than "didn't load".</summary>
	static string Reason( EyeGameMount mount, string category, string path, string fallback )
	{
		var relative = path.StartsWith( "mount://eye/", StringComparison.Ordinal ) ? path["mount://eye/".Length..] : path;
		foreach ( var (key, reason) in mount.Report.Failures )
		{
			var colon = key.IndexOf( ':' );
			if ( colon < 0 ) continue;
			var file = key[(colon + 1)..];
			if ( file.Equals( path, StringComparison.OrdinalIgnoreCase ) || relative.StartsWith( file, StringComparison.OrdinalIgnoreCase ) ) return reason;
		}
		return fallback;
	}

	static string Format( EyeGameMount mount, List<CategoryResult> results, int sample )
	{
		var sb = new StringBuilder();
		sb.AppendLine( $"# E.Y.E. mount diagnostics" );
		sb.AppendLine();
		sb.AppendLine( $"- Indexed and registered in {mount.Report.IndexMilliseconds:0} ms; {mount.Content?.Count:n0} files indexed." );
		sb.AppendLine( $"- Search paths: {string.Join( ", ", mount.Content?.SearchPaths ?? [] )}" );
		sb.AppendLine( "- Registered: " + string.Join( ", ", mount.Report.Registered.OrderBy( x => x.Key, StringComparer.Ordinal ).Select( x => $"{x.Key} {x.Value:n0}" ) ) );
		sb.AppendLine( $"- Sample per category: {(sample <= 0 ? "all" : sample.ToString())}" );
		sb.AppendLine();
		sb.AppendLine( "| Category | Registered | Tested | Passed | Success | Total ms | ms / item |" );
		sb.AppendLine( "|---|---:|---:|---:|---:|---:|---:|" );
		foreach ( var r in results )
		{
			var rate = r.Tested == 0 ? "-" : $"{100.0 * r.Passed / r.Tested:0.0}%";
			var per = r.Tested == 0 ? "-" : $"{r.Milliseconds / r.Tested:0.0}";
			sb.AppendLine( $"| {r.Name} | {r.Registered:n0} | {r.Tested:n0} | {r.Passed:n0} | {rate} | {r.Milliseconds:0} | {per} |" );
		}
		foreach ( var r in results )
		{
			sb.AppendLine();
			sb.AppendLine( $"## {r.Name}" );
			if ( r.Totals.Count > 0 )
				sb.AppendLine( "- Totals: " + string.Join( ", ", r.Totals.OrderBy( x => x.Key, StringComparer.Ordinal ).Select( x => $"{x.Key} {x.Value:n0}" ) ) );
			if ( r.Slowest.Count > 0 )
				sb.AppendLine( "- Slowest: " + string.Join( ", ", r.Slowest.Select( x => $"{Short( x.Path )} {x.Ms:0} ms" ) ) );
			foreach ( var (reason, paths) in r.Failures.OrderByDescending( x => x.Value.Count ) )
				sb.AppendLine( $"- Failed ({paths.Count}): {reason} — e.g. {string.Join( ", ", paths.Take( 4 ).Select( Short ) )}" );
		}
		if ( mount.Report.ShaderFallbacks.Count > 0 )
		{
			sb.AppendLine();
			sb.AppendLine( "## Shader fallbacks" );
			foreach ( var (shader, count) in mount.Report.ShaderFallbacks.OrderByDescending( x => x.Value ) )
				sb.AppendLine( $"- {shader}: {count:n0}" );
		}
		return sb.ToString();
	}

	/// <summary>
	/// Console command for developers: <c>eye_diagnostics [sample] [maps]</c>. Writes the report to the
	/// log and to eye-diagnostics.md in the data folder. Editor only.
	/// </summary>
	[ConCmd( "eye_diagnostics", Help = "E.Y.E. mount: load a sample of every resource category and report the results" )]
	static async void RunCommand( int sample = 100, int maps = 1 )
	{
		if ( !Application.IsEditor )
		{
			Log.Warning( "eye_diagnostics is a development tool and only runs in the editor." );
			return;
		}
		try
		{
			var report = await RunAsync( sample, maps );
			FileSystem.Data.WriteAllText( "eye-diagnostics.md", report );
			Log.Info( report );
			Log.Info( "[eye] diagnostics written to eye-diagnostics.md in the data folder" );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"[eye] diagnostics failed: {e.Message}" );
		}
	}

	static string Short( string path ) => path.StartsWith( "mount://eye/", StringComparison.Ordinal ) ? path["mount://eye/".Length..] : path;
}
