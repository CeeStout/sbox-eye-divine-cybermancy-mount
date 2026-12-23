using System;
using EyeMount.Formats.Vtf;

namespace EyeMount.Loaders;

/// <summary>
/// Loads a VTF as an s&amp;box texture. DXT data is uploaded as-is; other formats are converted to RGBA8888
/// (or kept as half floats for HDR). Cubemaps become cube textures. Animated textures upload one frame.
/// </summary>
internal sealed class TextureLoader : ResourceLoader<EyeGameMount>
{
	readonly string file;

	public TextureLoader( string file ) => this.file = file;

	protected override object Load()
	{
		var bytes = Host.Content.Read( file );
		if ( bytes is null ) return Host.Report.Fail( "texture", file, "file missing", Texture.Invalid );
		try
		{
			var vtf = VtfFile.Read( bytes );
			var texture = Create( vtf, Path );
			Host.Report.Success( "texture" );
			return texture;
		}
		catch ( Exception e )
		{
			return Host.Report.Fail( "texture", file, e.Message, Texture.Invalid );
		}
	}

	/// <summary>Build a texture from a parsed VTF. <paramref name="frame"/> picks an animation frame.</summary>
	internal static Texture Create( VtfFile vtf, string name, int frame = 0 )
	{
		if ( vtf.IsCubemap ) return CreateCube( vtf, name, frame );

		var format = vtf.Format;
		int width = vtf.Width, height = vtf.Height;

		// The GPU path: block-compressed and half-float data uploaded unchanged, with the VTF's own mip chain
		// supplied as authored levels (the engine can't generate mips for these formats).
		if ( VtfFile.IsCompressed( format ) || format == VtfFormat.RGBA16161616F )
		{
			var imageFormat = format switch
			{
				VtfFormat.DXT3 => ImageFormat.DXT3,
				VtfFormat.DXT5 => ImageFormat.DXT5,
				VtfFormat.RGBA16161616F => ImageFormat.RGBA16161616F,
				_ => ImageFormat.DXT1
			};
			int mips = Math.Min( vtf.MipCount, System.Numerics.BitOperations.Log2( (uint)Math.Max( width, height ) ) + 1 );
			return Texture.Create( width, height, imageFormat ).WithName( name )
				.WithMipSource( mips, request =>
				{
					foreach ( var mip in request.Mips )
					{
						var src = vtf.GetImage( mip.Level, frame );
						var dst = mip.Data;
						src[..Math.Min( src.Length, dst.Length )].CopyTo( dst );
					}
				} )
				.Finish();
		}

		var rgba = PixelDecoder.ToRgba( vtf.GetImage( 0, frame ), format, width, height );
		return Texture.Create( width, height, ImageFormat.RGBA8888 ).WithName( name ).WithMips().WithData( rgba ).Finish();
	}

	/// <summary>Decode the top mip of one frame to RGBA8888, for CPU-side processing.</summary>
	internal static byte[] DecodeRgba( VtfFile vtf, int frame = 0, int face = 0 ) =>
		PixelDecoder.ToRgba( vtf.GetImage( 0, frame, face ), vtf.Format, vtf.Width, vtf.Height );

	static Texture CreateCube( VtfFile vtf, string name, int frame )
	{
		int size = vtf.Width;
		// Source stores right, left, back, front, up, down; upload in that order as +X -X +Y -Y +Z -Z.
		var faceCount = Math.Min( 6, vtf.Faces );
		var faceBytes = size * size * 4;
		var faces = new byte[6][];
		for ( int face = 0; face < 6; face++ )
		{
			faces[face] = new byte[faceBytes];
			if ( face >= faceCount ) continue;
			var rgba = PixelDecoder.ToRgba( vtf.GetImage( 0, frame, face ), vtf.Format, vtf.Width, vtf.Height );
			rgba.AsSpan( 0, Math.Min( faceBytes, rgba.Length ) ).CopyTo( faces[face] );
		}
		return CreateCube( faces, size, name );
	}

	/// <summary>
	/// Upload six square RGBA8888 faces (+X -X +Y -Y +Z -Z) as a single-mip cube map. Cube uploads with a
	/// mip chain come out black in this engine version, so nothing here may rely on the lower mips
	/// (see the sky's indirect lighting in MapLoader).
	/// </summary>
	internal static Texture CreateCube( byte[][] faces, int size, string name )
	{
		int faceBytes = size * size * 4;
		var data = new byte[faceBytes * 6];
		for ( int face = 0; face < 6; face++ )
			faces[face].AsSpan( 0, Math.Min( faceBytes, faces[face].Length ) ).CopyTo( data.AsSpan( face * faceBytes ) );
		return Texture.CreateCube( size, size, ImageFormat.RGBA8888 ).WithName( name ).WithMips( 1 ).WithData( data ).Finish();
	}

}
