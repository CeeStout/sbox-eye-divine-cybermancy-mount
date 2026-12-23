using System;
using EyeMount.Content;
using EyeMount.Diagnostics;
using EyeMount.Loaders;

namespace EyeMount;

/// <summary>
/// Mounts E.Y.E.: Divine Cybermancy (Streum On Studio, Source 2007 branch). Reads the player's own Steam
/// installation in place; nothing is copied, modified or converted ahead of time. Every resource is
/// converted the first time something asks for it.
/// </summary>
public sealed class EyeGameMount : BaseGameMount
{
	public const long AppId = 91700;

	public override string Ident => "eye";
	public override string Title => "E.Y.E.: Divine Cybermancy";
	public override long? SteamAppId => AppId;

	BaseFileSystem fileSystem;

	internal GameContent Content { get; private set; }
	internal MaterialFactory Materials { get; private set; }
	internal ConversionReport Report { get; } = new();
	internal Formats.Mdl.AnimationCache Animations { get; } = new();
	internal Loaders.SoundScriptRegistry SoundScripts { get; set; }
	internal Formats.Fgd.FgdFile Fgd { get; set; }
	internal Dictionary<string, float> Skill { get; set; } = new();
	internal Dictionary<string, Loaders.WeaponDefinition> Weapons { get; set; } = new();
	internal List<Loaders.NpcDefinition> Npcs { get; set; } = [];

	/// <summary>Read a map's entity lump by its mount-relative BSP path, including unsupported entity types.</summary>
	public IReadOnlyList<Formats.Bsp.BspEntity> ReadMapEntities( string path )
	{
		if ( Content is null || string.IsNullOrWhiteSpace( path ) ) return [];
		path = GameContent.Normalize( path );
		if ( !path.StartsWith( "maps/" ) || !path.EndsWith( ".bsp" ) || path.Contains( ".." ) ) return [];
		return Content.Read( path ) is { } data ? Formats.Bsp.BspFile.ReadEntities( data ) : [];
	}

	/// <summary>The install's filesystem, as Steam reports it. Null when the game isn't installed.</summary>
	internal BaseFileSystem FileSystem => fileSystem;

	/// <summary>Detection only: this runs at startup for every mount, so it must not scan the game.</summary>
	protected override void Initialize( InitializeContext context )
	{
		IsInstalled = false;
		fileSystem = null;
		try
		{
			// GetFileSystem resolves the install through Steam, which knows every library folder.
			// Dedicated servers get the configured server install path instead.
			if ( !context.IsAppInstalled( AppId ) ) return;
			var fs = context.GetFileSystem( AppId );
			if ( fs is null ) return;
			if ( !fs.DirectoryExists( GameContent.GameDirectory ) )
			{
				Log.Warning( $"{Title} is installed but its \"{GameContent.GameDirectory}\" content folder is missing." );
				return;
			}
			fileSystem = fs;
			IsInstalled = true;
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Title} detection failed: {e.Message}" );
		}
	}

	protected override Task Mount( MountContext context )
	{
		if ( fileSystem is null )
		{
			context.AddError( $"{Title} is not installed." );
			return Task.CompletedTask;
		}

		var timer = System.Diagnostics.Stopwatch.StartNew();
		ReleaseContent();
		Report.Reset();

		var content = new GameContent( fileSystem );
		content.Build();
		Content = content;
		Materials = new MaterialFactory( this );
		foreach ( var warning in content.Warnings ) context.AddError( warning );

		var registered = ResourceRegistry.Register( this, context, content );
		Report.IndexMilliseconds = timer.Elapsed.TotalMilliseconds;
		Report.Registered = registered;

		if ( registered.Values.Sum() == 0 )
		{
			context.AddError( $"No {Title} resources were found under {GameContent.GameDirectory}/." );
			return Task.CompletedTask;
		}

		Log.Info( $"{Title}: indexed {content.Count:n0} files, registered {registered.Values.Sum():n0} resources in {timer.Elapsed.TotalMilliseconds:0} ms" );
		IsMounted = true;
		return Task.CompletedTask;
	}

	protected override void Shutdown() => ReleaseContent();

	void ReleaseContent()
	{
		Materials?.Clear();
		Materials = null;
		Animations.Clear();
		SoundScripts = null;
		Fgd = null;
		Weapons = new();
		Npcs = [];
		Content?.Dispose();
		Content = null;
	}
}
