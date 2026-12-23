namespace EyeMount.Content;

/// <summary>
/// Somewhere Source content is read from: the game's search paths, or a map's pakfile layered over them.
/// Paths are Source paths ("materials/foo.vmt"), matched case-insensitively.
/// </summary>
internal interface IContentSource
{
	bool Exists( string path );

	/// <summary>The whole file, or null when it doesn't exist or can't be read.</summary>
	byte[] Read( string path );

	string ReadText( string path );

	/// <summary>
	/// True when the file comes from the game's search paths, so it is registered with the mount and can be loaded
	/// by its mount path (and shared). False for files only a map's pakfile has.
	/// </summary>
	bool IsShared( string path );
}
