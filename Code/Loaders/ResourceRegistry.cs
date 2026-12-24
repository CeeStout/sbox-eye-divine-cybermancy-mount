using System;
using EyeMount.Content;

namespace EyeMount.Loaders;

/// <summary>
/// Decides which indexed files become mount resources and with which loader. Registration only records
/// paths; nothing is read until a resource is used. Original paths are kept, so "models/foo.mdl" is
/// "mount://eye/models/foo.mdl.vmdl".
/// </summary>
internal static class ResourceRegistry
{
	public static Dictionary<string, int> Register( EyeGameMount mount, MountContext context, GameContent content )
	{
		var counts = new Dictionary<string, int>();
		void Count( string category ) => counts[category] = counts.GetValueOrDefault( category ) + 1;

		foreach ( var path in content.Files.OrderBy( x => x, StringComparer.Ordinal ) )
		{
			var extension = System.IO.Path.GetExtension( path );
			switch ( extension )
			{
				case ".vtf":
					context.Add( ResourceType.Texture, path, new TextureLoader( path ) { Flags = DeveloperOnlyTexture( path ) } );
					Count( "textures" );
					break;

				case ".vmt":
					var loader = new MaterialLoader( path );
					if ( IsDeveloperMaterial( path ) ) loader.Flags = ResourceFlags.DeveloperOnly;
					context.Add( ResourceType.Material, path, loader );
					Count( "materials" );
					break;

				case ".wav":
				case ".mp3":
					if ( !path.StartsWith( "sound/", StringComparison.Ordinal ) ) break;
					context.Add( ResourceType.Sound, path, new SoundLoader( path ) );
					Count( "sounds" );
					break;

				case ".mdl":
					if ( !path.StartsWith( "models/", StringComparison.Ordinal ) ) break;
					// A model needs its vertex data; .mdl files without a .vvd are animation-only includes.
					var vvd = path[..^4] + ".vvd";
					if ( !content.Exists( vvd ) )
					{
						if ( Formats.Mdl.MdlFile.LooksLikeAnimationInclude( path ) ) Count( "animation includes" );
						break;
					}
					context.Add( ResourceType.Model, path, new ModelLoader( path ) { Flags = ModelFlags( path ) } );
					Count( "models" );
					break;

				case ".bsp":
					if ( !path.StartsWith( "maps/", StringComparison.Ordinal ) ) break;
					context.Add( ResourceType.Scene, path, new MapLoader( path ) );
					// The same level without its story, to play in without dialogue and NPCs: maps/x_scriptless.bsp.scene.
					context.Add( ResourceType.Scene, path[..^4] + "_scriptless.bsp", new MapLoader( path, scripted: false ) );
					// Its 3D skybox, which the map's Skybox3D renders: maps/x_skybox.bsp.scene. Not a level to open.
					context.Add( ResourceType.Scene, MapLoader.SkyboxScenePath( path ), new MapLoader( path, skyboxOnly: true ) { Flags = ResourceFlags.DeveloperOnly } );
					Count( "maps" );
					break;
			}
		}

		ScriptResources.Register( mount, context, content, counts );
		EntityResources.Register( mount, context, content, counts );
		return counts;
	}

	/// <summary>Textures used only by engine passes or tools stay out of the in-game browser.</summary>
	static ResourceFlags DeveloperOnlyTexture( string path ) =>
		path.StartsWith( "materials/dev/", StringComparison.Ordinal ) || path.StartsWith( "materials/debug/", StringComparison.Ordinal )
		|| path.StartsWith( "materials/editor/", StringComparison.Ordinal ) || path.StartsWith( "materials/tools/", StringComparison.Ordinal )
		|| path.StartsWith( "materials/vgui/", StringComparison.Ordinal ) || path.StartsWith( "materials/console/", StringComparison.Ordinal )
			? ResourceFlags.DeveloperOnly : 0;

	static bool IsDeveloperMaterial( string path ) =>
		DeveloperOnlyTexture( path ) != 0 || path.StartsWith( "materials/engine/", StringComparison.Ordinal )
		|| path.StartsWith( "materials/effects/", StringComparison.Ordinal ) && path.Contains( "/rt", StringComparison.Ordinal );

	static ResourceFlags ModelFlags( string path )
	{
		ResourceFlags flags = 0;
		// View models and gibs aren't things to place in a scene by hand.
		if ( path.Contains( "/v_", StringComparison.Ordinal ) || path.StartsWith( "models/weapons/v_", StringComparison.Ordinal ) )
			flags |= ResourceFlags.NeverRagdoll;
		if ( path.StartsWith( "models/effects/", StringComparison.Ordinal ) || path.StartsWith( "models/particle/", StringComparison.Ordinal ) )
			flags |= ResourceFlags.Effect;
		return flags;
	}
}
