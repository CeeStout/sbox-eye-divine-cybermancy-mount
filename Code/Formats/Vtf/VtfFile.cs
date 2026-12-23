using System;
using System.Buffers.Binary;

namespace EyeMount.Formats.Vtf;

/// <summary>Source texture formats, in the order of VTF's IMAGE_FORMAT enum.</summary>
public enum VtfFormat
{
	None = -1,
	RGBA8888 = 0, ABGR8888, RGB888, BGR888, RGB565, I8, IA88, P8, A8, RGB888_Bluescreen, BGR888_Bluescreen,
	ARGB8888, BGRA8888, DXT1, DXT3, DXT5, BGRX8888, BGR565, BGRX5551, BGRA4444, DXT1_OneBitAlpha, BGRA5551,
	UV88, UVWQ8888, RGBA16161616F, RGBA16161616, UVLX8888
}

[Flags]
public enum VtfFlags : uint
{
	PointSample = 0x1,
	Trilinear = 0x2,
	ClampS = 0x4,
	ClampT = 0x8,
	Anisotropic = 0x10,
	HintDxt5 = 0x20,
	Normal = 0x80,
	NoMip = 0x100,
	NoLod = 0x200,
	OneBitAlpha = 0x1000,
	EightBitAlpha = 0x2000,
	EnvMap = 0x4000,
	RenderTarget = 0x8000,
	DepthRenderTarget = 0x10000,
	NoDebugOverride = 0x20000,
	SingleCopy = 0x40000,
	SrgbPre7_5 = 0x80000,
	ClampU = 0x2000000,
	Ssbump = 0x8000000,
	Border = 0x20000000,
}

/// <summary>
/// A parsed Valve Texture Format file, versions 7.0 to 7.5. Holds the raw high-resolution image data and
/// knows where each mip, frame, face and slice lives in it.
/// </summary>
public sealed class VtfFile
{
	public int VersionMajor { get; private init; }
	public int VersionMinor { get; private init; }
	public int Width { get; private init; }
	public int Height { get; private init; }
	public int Depth { get; private init; } = 1;
	public VtfFlags Flags { get; private init; }
	public int Frames { get; private init; } = 1;
	public int FirstFrame { get; private init; }
	public Vector3 Reflectivity { get; private init; }
	public float BumpScale { get; private init; }
	public VtfFormat Format { get; private init; }
	public int MipCount { get; private set; } = 1;
	public int Faces { get; private init; } = 1;

	public bool IsCubemap => Flags.HasFlag( VtfFlags.EnvMap );
	public bool IsNormalMap => Flags.HasFlag( VtfFlags.Normal );
	public bool HasAlpha => Flags.HasFlag( VtfFlags.OneBitAlpha ) || Flags.HasFlag( VtfFlags.EightBitAlpha );

	byte[] data;
	int highResOffset;

	public static VtfFile Read( byte[] bytes )
	{
		if ( bytes is null || bytes.Length < 64 ) throw new InvalidDataException( "File is too small to be a VTF" );
		var span = bytes.AsSpan();
		if ( span[0] != 'V' || span[1] != 'T' || span[2] != 'F' || span[3] != 0 ) throw new InvalidDataException( "Not a VTF file" );

		int major = BinaryPrimitives.ReadInt32LittleEndian( span[4..] );
		int minor = BinaryPrimitives.ReadInt32LittleEndian( span[8..] );
		if ( major != 7 || minor > 5 ) throw new InvalidDataException( $"Unsupported VTF version {major}.{minor}" );

		int headerSize = BinaryPrimitives.ReadInt32LittleEndian( span[12..] );
		int width = BinaryPrimitives.ReadUInt16LittleEndian( span[16..] );
		int height = BinaryPrimitives.ReadUInt16LittleEndian( span[18..] );
		var flags = (VtfFlags)BinaryPrimitives.ReadUInt32LittleEndian( span[20..] );
		int frames = Math.Max( 1, (int)BinaryPrimitives.ReadUInt16LittleEndian( span[24..] ) );
		int firstFrame = BinaryPrimitives.ReadUInt16LittleEndian( span[26..] );
		var reflectivity = new Vector3(
			BinaryPrimitives.ReadSingleLittleEndian( span[32..] ),
			BinaryPrimitives.ReadSingleLittleEndian( span[36..] ),
			BinaryPrimitives.ReadSingleLittleEndian( span[40..] ) );
		float bumpScale = BinaryPrimitives.ReadSingleLittleEndian( span[48..] );
		var format = (VtfFormat)BinaryPrimitives.ReadInt32LittleEndian( span[52..] );
		int mipCount = Math.Max( 1, (int)span[56] );
		var lowFormat = (VtfFormat)BinaryPrimitives.ReadInt32LittleEndian( span[57..] );
		int lowWidth = span[61];
		int lowHeight = span[62];
		int depth = minor >= 2 ? Math.Max( 1, (int)BinaryPrimitives.ReadUInt16LittleEndian( span[63..] ) ) : 1;

		if ( width == 0 || height == 0 ) throw new InvalidDataException( "VTF has no size" );

		int faces = 1;
		if ( flags.HasFlag( VtfFlags.EnvMap ) )
			faces = minor < 5 && firstFrame != 0xFFFF ? 7 : 6;

		int highOffset = -1;
		if ( minor >= 3 )
		{
			int resourceCount = BinaryPrimitives.ReadInt32LittleEndian( span[68..] );
			for ( int i = 0; i < resourceCount; i++ )
			{
				int entry = 80 + i * 8;
				if ( entry + 8 > bytes.Length ) break;
				uint tag = (uint)(span[entry] | span[entry + 1] << 8 | span[entry + 2] << 16);
				int offset = BinaryPrimitives.ReadInt32LittleEndian( span[(entry + 4)..] );
				if ( tag == 0x30 ) highOffset = offset; // high-resolution image data
			}
		}

		if ( highOffset < 0 )
		{
			int lowSize = lowFormat == VtfFormat.None || lowWidth == 0 || lowHeight == 0 ? 0 : ImageSize( lowFormat, lowWidth, lowHeight );
			highOffset = headerSize + lowSize;
		}

		var vtf = new VtfFile
		{
			VersionMajor = major,
			VersionMinor = minor,
			Width = width,
			Height = height,
			Depth = depth,
			Flags = flags,
			Frames = frames,
			FirstFrame = firstFrame == 0xFFFF ? 0 : firstFrame,
			Reflectivity = reflectivity,
			BumpScale = bumpScale,
			Format = format,
			MipCount = mipCount,
			Faces = faces,
			data = bytes,
			highResOffset = highOffset,
		};

		// Some files claim more mips than they contain; clamp to what's actually there.
		while ( vtf.MipCount > 1 && vtf.highResOffset + vtf.TotalSize() > bytes.Length ) vtf.MipCount--;
		if ( vtf.highResOffset + vtf.TotalSize() > bytes.Length ) throw new InvalidDataException( "VTF image data is truncated" );
		return vtf;
	}

	public static bool IsCompressed( VtfFormat format ) =>
		format is VtfFormat.DXT1 or VtfFormat.DXT1_OneBitAlpha or VtfFormat.DXT3 or VtfFormat.DXT5;

	public static int BytesPerPixel( VtfFormat format ) => format switch
	{
		VtfFormat.RGBA8888 or VtfFormat.ABGR8888 or VtfFormat.ARGB8888 or VtfFormat.BGRA8888 or VtfFormat.BGRX8888
			or VtfFormat.UVWQ8888 or VtfFormat.UVLX8888 => 4,
		VtfFormat.RGB888 or VtfFormat.BGR888 or VtfFormat.RGB888_Bluescreen or VtfFormat.BGR888_Bluescreen => 3,
		VtfFormat.RGB565 or VtfFormat.BGR565 or VtfFormat.BGRX5551 or VtfFormat.BGRA5551 or VtfFormat.BGRA4444
			or VtfFormat.IA88 or VtfFormat.UV88 => 2,
		VtfFormat.I8 or VtfFormat.A8 or VtfFormat.P8 => 1,
		VtfFormat.RGBA16161616F or VtfFormat.RGBA16161616 => 8,
		_ => 0
	};

	public static int ImageSize( VtfFormat format, int width, int height )
	{
		width = Math.Max( 1, width );
		height = Math.Max( 1, height );
		if ( IsCompressed( format ) )
		{
			int blocks = Math.Max( 1, (width + 3) / 4 ) * Math.Max( 1, (height + 3) / 4 );
			return blocks * (format is VtfFormat.DXT1 or VtfFormat.DXT1_OneBitAlpha ? 8 : 16);
		}
		var bpp = BytesPerPixel( format );
		if ( bpp == 0 ) throw new NotSupportedException( $"VTF format {format} is not supported" );
		return width * height * bpp;
	}

	public int MipWidth( int mip ) => Math.Max( 1, Width >> mip );
	public int MipHeight( int mip ) => Math.Max( 1, Height >> mip );
	public int MipDepth( int mip ) => Math.Max( 1, Depth >> mip );

	int MipSize( int mip ) => ImageSize( Format, MipWidth( mip ), MipHeight( mip ) );

	long TotalSize()
	{
		long total = 0;
		for ( int mip = 0; mip < MipCount; mip++ )
			total += (long)MipSize( mip ) * Frames * Faces * MipDepth( mip );
		return total;
	}

	/// <summary>
	/// The bytes of one image. High-resolution data is stored smallest mip first, then per mip:
	/// frames, faces, slices.
	/// </summary>
	public ReadOnlySpan<byte> GetImage( int mip, int frame = 0, int face = 0, int slice = 0 )
	{
		mip = Math.Clamp( mip, 0, MipCount - 1 );
		frame = Math.Clamp( frame, 0, Frames - 1 );
		face = Math.Clamp( face, 0, Faces - 1 );

		long offset = highResOffset;
		for ( int m = MipCount - 1; m > mip; m-- )
			offset += (long)MipSize( m ) * Frames * Faces * MipDepth( m );

		int size = MipSize( mip );
		int depth = MipDepth( mip );
		slice = Math.Clamp( slice, 0, depth - 1 );
		offset += (((long)frame * Faces + face) * depth + slice) * size;
		return data.AsSpan( (int)offset, size );
	}
}
