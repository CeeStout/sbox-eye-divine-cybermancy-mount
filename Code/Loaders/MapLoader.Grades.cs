using System;
using EyeMount.Entities;
using EyeMount.Formats.Bsp;

namespace EyeMount.Loaders;

internal sealed partial class MapLoader
{
	readonly Dictionary<string, Texture> grades = new( StringComparer.OrdinalIgnoreCase );

	void AddGrade( EyeMapEntity node, BspEntity entity )
	{
		string path = entity.Get( "filename" );
		if ( string.IsNullOrWhiteSpace( path ) ) return;
		if ( !grades.TryGetValue( path, out var texture ) )
		{
			if ( Host.Content.Read( path ) is not { Length: 98304 } raw ) return;
			var pixels = ConvertGrade( raw );
			texture = Texture.Create( 256, 16, ImageFormat.RGBA8888 ).WithName( $"{RuntimePath}/grade_{grades.Count}.vtex" )
				.WithData( pixels ).Finish();
			grades[path] = texture;
			keepAlive.Add( texture );
		}
		node.Grade = texture;
	}

	// Source stores a 32^3 RGB cube. The engine shader expects 16 blue slices in a single row.
	internal static byte[] ConvertGrade( byte[] raw )
	{
		var output = new byte[256 * 16 * 4];
		for ( int b = 0; b < 16; b++ )
			for ( int g = 0; g < 16; g++ )
				for ( int r = 0; r < 16; r++ )
				{
					int i = (g * 256 + b * 16 + r) * 4;
					int j = ((b * 31 + 7) / 15 * 1024 + (g * 31 + 7) / 15 * 32 + (r * 31 + 7) / 15) * 3;
					Array.Copy( raw, j, output, i, 3 );
					output[i + 3] = 255;
				}
		return output;
	}
}
