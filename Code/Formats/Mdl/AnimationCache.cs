using System;

namespace EyeMount.Formats.Mdl;

/// <summary>
/// Parsed animation sources shared between models: many characters $includemodel the same animation
/// files, so those are read once per mount, not once per character. Cleared on unmount.
/// </summary>
internal sealed class AnimationCache
{
	readonly Dictionary<string, (MdlFile Mdl, byte[] Ani)> sources = new( StringComparer.OrdinalIgnoreCase );
	readonly object sync = new();

	public (MdlFile Mdl, byte[] Ani) Get( string path, Func<string, byte[]> read )
	{
		lock ( sync )
		{
			if ( sources.TryGetValue( path, out var cached ) ) return cached;
		}

		(MdlFile, byte[]) entry = (null, null);
		var bytes = read( path );
		if ( bytes is not null )
		{
			try
			{
				var mdl = MdlFile.Read( bytes );
				byte[] ani = null;
				if ( mdl.AnimBlocks.Count > 0 )
					ani = read( mdl.AnimBlockName ?? path[..^4] + ".ani" ) ?? read( path[..^4] + ".ani" );
				entry = (mdl, ani);
			}
			catch ( Exception e )
			{
				Log.Trace( $"[eye] animation source {path}: {e.Message}" );
			}
		}

		lock ( sync ) sources[path] = entry;
		return entry;
	}

	public void Clear()
	{
		lock ( sync ) sources.Clear();
	}
}

public sealed partial class MdlFile
{
	/// <summary>Animation-only files ($includemodel targets) have no meshes of their own.</summary>
	public static bool LooksLikeAnimationInclude( string path ) =>
		path.Contains( "anim", StringComparison.OrdinalIgnoreCase ) || path.Contains( "gestures", StringComparison.OrdinalIgnoreCase )
		|| path.Contains( "postures", StringComparison.OrdinalIgnoreCase );
}
