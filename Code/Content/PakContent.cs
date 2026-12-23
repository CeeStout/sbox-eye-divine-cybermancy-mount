using System;
using System.IO.Compression;

namespace EyeMount.Content;

/// <summary>
/// A map's embedded pakfile (a zip in the BSP's PAKFILE lump) layered over the game's content, the way Source
/// searches it first while that map is loaded. Entries are read into memory once; nothing is written to disk.
/// </summary>
internal sealed class PakContent : IContentSource
{
	readonly IContentSource fallback;
	readonly Dictionary<string, byte[]> entries = new( StringComparer.OrdinalIgnoreCase );

	public int Count => entries.Count;
	public IEnumerable<string> Files => entries.Keys;

	public PakContent( byte[] zip, IContentSource fallback )
	{
		this.fallback = fallback;
		if ( zip is null || zip.Length < 22 ) return;
		using var stream = new MemoryStream( zip, false );
		using var archive = new ZipArchive( stream, ZipArchiveMode.Read );
		foreach ( var entry in archive.Entries )
		{
			if ( entry.Length <= 0 || entry.FullName.EndsWith( '/' ) ) continue;
			using var input = entry.Open();
			var data = new byte[entry.Length];
			int read = 0;
			while ( read < data.Length )
			{
				int n = input.Read( data, read, data.Length - read );
				if ( n <= 0 ) break;
				read += n;
			}
			entries[GameContent.Normalize( entry.FullName )] = data;
		}
	}

	public bool Contains( string path ) => path is not null && entries.ContainsKey( GameContent.Normalize( path ) );

	public bool Exists( string path ) => Contains( path ) || fallback.Exists( path );

	public byte[] Read( string path ) =>
		path is not null && entries.TryGetValue( GameContent.Normalize( path ), out var data ) ? data : fallback.Read( path );

	public string ReadText( string path )
	{
		var bytes = Read( path );
		return bytes is null ? null : System.Text.Encoding.UTF8.GetString( bytes );
	}

	public bool IsShared( string path ) => !Contains( path ) && fallback.IsShared( path );
}
