using System;
using System.Buffers.Binary;

namespace EyeMount.Formats.Vtf;

/// <summary>
/// Converts VTF image data to tightly packed RGBA8888. Used for formats the GPU path can't take directly
/// and for maps the mount rewrites on the CPU (normal maps, specular masks).
/// </summary>
public static class PixelDecoder
{
	public static byte[] ToRgba( ReadOnlySpan<byte> src, VtfFormat format, int width, int height )
	{
		var dst = new byte[width * height * 4];
		switch ( format )
		{
			case VtfFormat.DXT1:
			case VtfFormat.DXT1_OneBitAlpha:
				DecodeBlocks( src, dst, width, height, 8, DecodeDxt1Block );
				break;
			case VtfFormat.DXT3:
				DecodeBlocks( src, dst, width, height, 16, DecodeDxt3Block );
				break;
			case VtfFormat.DXT5:
				DecodeBlocks( src, dst, width, height, 16, DecodeDxt5Block );
				break;
			default:
				DecodeUncompressed( src, dst, format, width * height );
				break;
		}
		return dst;
	}

	static void DecodeUncompressed( ReadOnlySpan<byte> s, byte[] d, VtfFormat format, int count )
	{
		for ( int i = 0; i < count; i++ )
		{
			int o = i * 4;
			byte r, g, b, a = 255;
			switch ( format )
			{
				case VtfFormat.RGBA8888: r = s[i * 4]; g = s[i * 4 + 1]; b = s[i * 4 + 2]; a = s[i * 4 + 3]; break;
				case VtfFormat.ABGR8888: a = s[i * 4]; b = s[i * 4 + 1]; g = s[i * 4 + 2]; r = s[i * 4 + 3]; break;
				case VtfFormat.ARGB8888: a = s[i * 4]; r = s[i * 4 + 1]; g = s[i * 4 + 2]; b = s[i * 4 + 3]; break;
				case VtfFormat.BGRA8888: b = s[i * 4]; g = s[i * 4 + 1]; r = s[i * 4 + 2]; a = s[i * 4 + 3]; break;
				case VtfFormat.BGRX8888: b = s[i * 4]; g = s[i * 4 + 1]; r = s[i * 4 + 2]; break;
				case VtfFormat.UVWQ8888:
				case VtfFormat.UVLX8888: r = s[i * 4]; g = s[i * 4 + 1]; b = s[i * 4 + 2]; a = s[i * 4 + 3]; break;
				case VtfFormat.RGB888: r = s[i * 3]; g = s[i * 3 + 1]; b = s[i * 3 + 2]; break;
				case VtfFormat.BGR888: b = s[i * 3]; g = s[i * 3 + 1]; r = s[i * 3 + 2]; break;
				case VtfFormat.RGB888_Bluescreen:
					r = s[i * 3]; g = s[i * 3 + 1]; b = s[i * 3 + 2];
					if ( r == 0 && g == 0 && b == 255 ) { a = 0; b = 0; }
					break;
				case VtfFormat.BGR888_Bluescreen:
					b = s[i * 3]; g = s[i * 3 + 1]; r = s[i * 3 + 2];
					if ( r == 0 && g == 0 && b == 255 ) { a = 0; b = 0; }
					break;
				case VtfFormat.RGB565:
					{
						int v = BinaryPrimitives.ReadUInt16LittleEndian( s[(i * 2)..] );
						r = Expand5( v >> 11 ); g = Expand6( v >> 5 ); b = Expand5( v );
						break;
					}
				case VtfFormat.BGR565:
					{
						int v = BinaryPrimitives.ReadUInt16LittleEndian( s[(i * 2)..] );
						b = Expand5( v >> 11 ); g = Expand6( v >> 5 ); r = Expand5( v );
						break;
					}
				case VtfFormat.BGRX5551:
				case VtfFormat.BGRA5551:
					{
						int v = BinaryPrimitives.ReadUInt16LittleEndian( s[(i * 2)..] );
						b = Expand5( v ); g = Expand5( v >> 5 ); r = Expand5( v >> 10 );
						if ( format == VtfFormat.BGRA5551 ) a = (byte)((v & 0x8000) != 0 ? 255 : 0);
						break;
					}
				case VtfFormat.BGRA4444:
					{
						int v = BinaryPrimitives.ReadUInt16LittleEndian( s[(i * 2)..] );
						b = (byte)((v & 0xF) * 17); g = (byte)(((v >> 4) & 0xF) * 17); r = (byte)(((v >> 8) & 0xF) * 17); a = (byte)(((v >> 12) & 0xF) * 17);
						break;
					}
				case VtfFormat.I8: r = g = b = s[i]; break;
				case VtfFormat.P8: r = g = b = s[i]; break;
				case VtfFormat.A8: r = g = b = 255; a = s[i]; break;
				case VtfFormat.IA88: r = g = b = s[i * 2]; a = s[i * 2 + 1]; break;
				case VtfFormat.UV88:
					// Signed du/dv offsets: shift to unsigned so they can be viewed and reused.
					r = (byte)(s[i * 2] ^ 0x80); g = (byte)(s[i * 2 + 1] ^ 0x80); b = 255;
					break;
				case VtfFormat.RGBA16161616F:
					{
						r = HalfToByte( s[(i * 8)..] ); g = HalfToByte( s[(i * 8 + 2)..] ); b = HalfToByte( s[(i * 8 + 4)..] );
						a = HalfToByte( s[(i * 8 + 6)..] );
						break;
					}
				case VtfFormat.RGBA16161616:
					r = s[i * 8 + 1]; g = s[i * 8 + 3]; b = s[i * 8 + 5]; a = s[i * 8 + 7];
					break;
				default:
					throw new NotSupportedException( $"VTF format {format} is not supported" );
			}
			d[o] = r; d[o + 1] = g; d[o + 2] = b; d[o + 3] = a;
		}
	}

	static byte HalfToByte( ReadOnlySpan<byte> s )
	{
		var h = BitConverter.UInt16BitsToHalf( BinaryPrimitives.ReadUInt16LittleEndian( s ) );
		var f = (float)h;
		// HDR values: tone down to LDR with a simple clamp after Source's typical 1.0 white point.
		return (byte)Math.Clamp( MathF.Pow( Math.Clamp( f, 0, 1 ), 1 / 2.2f ) * 255f + 0.5f, 0, 255 );
	}

	static byte Expand5( int v ) { v &= 31; return (byte)((v << 3) | (v >> 2)); }
	static byte Expand6( int v ) { v &= 63; return (byte)((v << 2) | (v >> 4)); }

	delegate void BlockDecoder( ReadOnlySpan<byte> block, Span<byte> pixels );

	static void DecodeBlocks( ReadOnlySpan<byte> src, byte[] dst, int width, int height, int blockSize, BlockDecoder decode )
	{
		int bw = Math.Max( 1, (width + 3) / 4 );
		int bh = Math.Max( 1, (height + 3) / 4 );
		Span<byte> pixels = stackalloc byte[64];
		for ( int by = 0; by < bh; by++ )
		{
			for ( int bx = 0; bx < bw; bx++ )
			{
				int offset = (by * bw + bx) * blockSize;
				if ( offset + blockSize > src.Length ) return;
				decode( src.Slice( offset, blockSize ), pixels );
				for ( int py = 0; py < 4; py++ )
				{
					int y = by * 4 + py;
					if ( y >= height ) break;
					for ( int px = 0; px < 4; px++ )
					{
						int x = bx * 4 + px;
						if ( x >= width ) break;
						int s = (py * 4 + px) * 4;
						int d = (y * width + x) * 4;
						dst[d] = pixels[s]; dst[d + 1] = pixels[s + 1]; dst[d + 2] = pixels[s + 2]; dst[d + 3] = pixels[s + 3];
					}
				}
			}
		}
	}

	static void DecodeColors( ReadOnlySpan<byte> block, Span<byte> pixels, bool allowTransparent )
	{
		int c0 = block[0] | block[1] << 8;
		int c1 = block[2] | block[3] << 8;
		Span<byte> palette = stackalloc byte[16];
		palette[0] = Expand5( c0 >> 11 ); palette[1] = Expand6( c0 >> 5 ); palette[2] = Expand5( c0 ); palette[3] = 255;
		palette[4] = Expand5( c1 >> 11 ); palette[5] = Expand6( c1 >> 5 ); palette[6] = Expand5( c1 ); palette[7] = 255;
		if ( c0 > c1 || !allowTransparent )
		{
			for ( int c = 0; c < 3; c++ )
			{
				palette[8 + c] = (byte)((2 * palette[c] + palette[4 + c] + 1) / 3);
				palette[12 + c] = (byte)((palette[c] + 2 * palette[4 + c] + 1) / 3);
			}
			palette[11] = 255; palette[15] = 255;
		}
		else
		{
			for ( int c = 0; c < 3; c++ ) palette[8 + c] = (byte)((palette[c] + palette[4 + c]) / 2);
			palette[11] = 255;
			palette[12] = palette[13] = palette[14] = 0; palette[15] = 0;
		}

		uint indices = BinaryPrimitives.ReadUInt32LittleEndian( block[4..] );
		for ( int i = 0; i < 16; i++ )
		{
			int idx = (int)((indices >> (i * 2)) & 3) * 4;
			pixels[i * 4] = palette[idx]; pixels[i * 4 + 1] = palette[idx + 1]; pixels[i * 4 + 2] = palette[idx + 2]; pixels[i * 4 + 3] = palette[idx + 3];
		}
	}

	static void DecodeDxt1Block( ReadOnlySpan<byte> block, Span<byte> pixels ) => DecodeColors( block, pixels, true );

	static void DecodeDxt3Block( ReadOnlySpan<byte> block, Span<byte> pixels )
	{
		DecodeColors( block[8..], pixels, false );
		for ( int i = 0; i < 16; i++ )
		{
			int nibble = (block[i / 2] >> ((i & 1) * 4)) & 0xF;
			pixels[i * 4 + 3] = (byte)(nibble * 17);
		}
	}

	static void DecodeDxt5Block( ReadOnlySpan<byte> block, Span<byte> pixels )
	{
		DecodeColors( block[8..], pixels, false );
		int a0 = block[0], a1 = block[1];
		Span<byte> alpha = stackalloc byte[8];
		alpha[0] = (byte)a0; alpha[1] = (byte)a1;
		if ( a0 > a1 )
			for ( int i = 1; i < 7; i++ ) alpha[i + 1] = (byte)(((7 - i) * a0 + i * a1 + 3) / 7);
		else
		{
			for ( int i = 1; i < 5; i++ ) alpha[i + 1] = (byte)(((5 - i) * a0 + i * a1 + 2) / 5);
			alpha[6] = 0; alpha[7] = 255;
		}

		ulong bits = 0;
		for ( int i = 0; i < 6; i++ ) bits |= (ulong)block[2 + i] << (8 * i);
		for ( int i = 0; i < 16; i++ ) pixels[i * 4 + 3] = alpha[(int)((bits >> (3 * i)) & 7)];
	}
}
