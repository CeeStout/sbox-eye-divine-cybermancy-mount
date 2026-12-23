using System;

namespace EyeMount.Content;

/// <summary>
/// Where one indexed file lives: on disk below a search path, or inside a VPK.
/// </summary>
internal readonly record struct ContentFile( string RelativePath, string DiskPath, Sandbox.Mounting.VpkFile Archive, int Priority );

/// <summary>
/// The game's virtual filesystem, built the way Source builds it from gameinfo.txt: every "Game" search path,
/// in order, with earlier paths overriding later ones. Lookups are case-insensitive and use forward slashes,
/// so a model that asks for "Materials\Models\Foo.VMT" finds "materials/models/foo.vmt".
/// </summary>
internal sealed class GameContent : IContentSource, IDisposable
{
	/// <summary>The directory under the Steam install that holds gameinfo.txt.</summary>
	public const string GameDirectory = "EYE";

	/// <summary>Top-level folders that hold content. Everything else in the game directory is configuration, saves or logs.</summary>
	static readonly string[] ContentFolders = ["materials", "models", "sound", "maps", "particles", "resource", "scripts", "scenes", "expressions", "media"];

	readonly BaseFileSystem fs;
	readonly Dictionary<string, ContentFile> files = new( StringComparer.OrdinalIgnoreCase );
	readonly List<Sandbox.Mounting.VpkFile> archives = [];

	public IReadOnlyList<string> SearchPaths { get; private set; } = [];
	public IReadOnlyCollection<string> Files => files.Keys;
	public int Count => files.Count;
	public List<string> Warnings { get; } = [];

	public GameContent( BaseFileSystem fs ) => this.fs = fs;

	public static string Normalize( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return path;
		path = path.Replace( '\\', '/' ).Trim();
		while ( path.Contains( "//", StringComparison.Ordinal ) ) path = path.Replace( "//", "/", StringComparison.Ordinal );
		return path.TrimStart( '/' ).ToLowerInvariant();
	}

	/// <summary>Read gameinfo.txt and index every search path. Call once per mount.</summary>
	public void Build()
	{
		var paths = ReadSearchPaths();
		SearchPaths = paths;
		for ( int priority = 0; priority < paths.Count; priority++ )
		{
			var path = paths[priority];
			if ( path.EndsWith( ".vpk", StringComparison.OrdinalIgnoreCase ) ) IndexArchive( path, priority );
			else IndexDirectory( path, priority );
		}
	}

	/// <summary>
	/// The "Game" search paths from gameinfo.txt, relative to the install root. |gameinfo_path| is the game directory.
	/// Source also adds a localized "&lt;dir&gt;_&lt;language&gt;" path in front of each; we add the English one when it exists.
	/// </summary>
	List<string> ReadSearchPaths()
	{
		var result = new List<string>();
		var gameInfoPath = FindGameInfo();
		if ( gameInfoPath is not null )
		{
			try
			{
				var kv = Formats.KeyValues.KeyValue.Parse( fs.ReadAllText( gameInfoPath ) );
				var searchPaths = kv?.Find( "FileSystem" )?.Find( "SearchPaths" );
				if ( searchPaths is not null )
				{
					foreach ( var entry in searchPaths.Children )
					{
						// "game+mod", "game" etc. Only paths that contribute game content matter here.
						var kinds = entry.Key.ToLowerInvariant().Split( '+' );
						if ( !kinds.Contains( "game" ) ) continue;
						var value = entry.Value ?? "";
						value = value.Replace( "|gameinfo_path|", GameDirectory + "/", StringComparison.OrdinalIgnoreCase )
							.Replace( "|all_source_engine_paths|", "", StringComparison.OrdinalIgnoreCase );
						value = Normalize( value ).TrimEnd( '.' ).TrimEnd( '/' );
						if ( value.EndsWith( "/*", StringComparison.Ordinal ) ) continue; // wildcard addon folders: none ship with E.Y.E.
						if ( string.IsNullOrEmpty( value ) ) value = GameDirectory.ToLowerInvariant();
						AddSearchPath( result, value );
					}
				}
			}
			catch ( Exception e )
			{
				Warnings.Add( $"gameinfo.txt could not be parsed ({e.Message}); using the default search path." );
			}
		}
		else
		{
			Warnings.Add( "gameinfo.txt was not found; using the default search path." );
		}

		if ( result.Count == 0 ) AddSearchPath( result, GameDirectory.ToLowerInvariant() );
		return result;
	}

	void AddSearchPath( List<string> result, string path )
	{
		var localized = $"{path}_english";
		if ( !path.EndsWith( ".vpk", StringComparison.OrdinalIgnoreCase ) && fs.DirectoryExists( localized ) && !result.Contains( localized ) )
			result.Add( localized );
		if ( !result.Contains( path ) ) result.Add( path );
	}

	string FindGameInfo()
	{
		foreach ( var name in new[] { "gameinfo.txt", "GameInfo.txt", "GAMEINFO.TXT" } )
		{
			var path = $"{GameDirectory}/{name}";
			if ( fs.FileExists( path ) ) return path;
		}
		return fs.FindFile( GameDirectory, "*.txt" ).FirstOrDefault( x => x.Equals( "gameinfo.txt", StringComparison.OrdinalIgnoreCase ) ) is { } found
			? $"{GameDirectory}/{found}" : null;
	}

	void IndexDirectory( string root, int priority )
	{
		if ( !fs.DirectoryExists( root ) ) return;

		// Only descend into folders that hold content; the game directory also holds saves, screenshots and logs.
		foreach ( var folder in fs.FindDirectory( root ) )
		{
			if ( !ContentFolders.Contains( folder.ToLowerInvariant() ) ) continue;
			foreach ( var file in fs.FindFile( $"{root}/{folder}", "*", recursive: true ) )
			{
				var relative = Normalize( $"{folder}/{file}" );
				files.TryAdd( relative, new ContentFile( relative, $"{root}/{folder}/{file}", null, priority ) );
			}
		}

		// VPKs in the root of a search path (pak01_dir.vpk) are mounted by Source in front of the loose files.
		foreach ( var vpk in fs.FindFile( root, "*_dir.vpk" ) )
			IndexArchive( $"{root}/{vpk}", priority );
	}

	void IndexArchive( string path, int priority )
	{
		try
		{
			if ( !fs.FileExists( path ) ) return;
			var vpk = Sandbox.Mounting.VpkFile.Open( fs, path, null );
			if ( vpk is null ) return;
			archives.Add( vpk );
			foreach ( var file in vpk.Files )
			{
				var relative = Normalize( file );
				files.TryAdd( relative, new ContentFile( relative, file, vpk, priority ) );
			}
		}
		catch ( Exception e )
		{
			Warnings.Add( $"{path}: {e.Message}" );
		}
	}

	public bool Exists( string path ) => path is not null && files.ContainsKey( Normalize( path ) );

	/// <summary>Everything in the game's own search paths is registered with the mount.</summary>
	public bool IsShared( string path ) => Exists( path );

	public bool TryGet( string path, out ContentFile file )
	{
		file = default;
		return path is not null && files.TryGetValue( Normalize( path ), out file );
	}

	/// <summary>Read a whole file, or null if it doesn't exist or can't be read.</summary>
	public byte[] Read( string path )
	{
		if ( !TryGet( path, out var file ) ) return null;
		try
		{
			if ( file.Archive is not null ) return file.Archive.Read( file.DiskPath );
			return fs.ReadAllBytes( file.DiskPath ).ToArray();
		}
		catch ( Exception e )
		{
			Log.Warning( $"[eye] Couldn't read {path}: {e.Message}" );
			return null;
		}
	}

	public string ReadText( string path )
	{
		var bytes = Read( path );
		return bytes is null ? null : System.Text.Encoding.UTF8.GetString( bytes );
	}

	/// <summary>Size and modification fingerprint used to invalidate cached index data.</summary>
	public long Size( string path )
	{
		if ( !TryGet( path, out var file ) || file.Archive is not null ) return -1;
		try { return fs.FileSize( file.DiskPath ); } catch { return -1; }
	}

	public IEnumerable<string> FilesWithExtension( string extension ) =>
		files.Keys.Where( x => x.EndsWith( extension, StringComparison.OrdinalIgnoreCase ) );

	public IEnumerable<string> FilesUnder( string folder )
	{
		folder = Normalize( folder ).TrimEnd( '/' ) + "/";
		return files.Keys.Where( x => x.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) );
	}

	public void Dispose()
	{
		foreach ( var archive in archives ) archive.Dispose();
		archives.Clear();
		files.Clear();
	}
}
