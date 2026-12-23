using System;
using System.Buffers.Binary;
using System.Text;

namespace EyeMount.Formats;

/// <summary>Bounds-checked little-endian reads at absolute offsets into a byte array.</summary>
internal readonly struct BinarySpan
{
	public readonly byte[] Data;

	public BinarySpan( byte[] data ) => Data = data;

	public int Length => Data.Length;

	void Check( int offset, int size )
	{
		if ( offset < 0 || offset > Data.Length - size )
			throw new InvalidDataException( $"Read of {size} bytes at {offset} is outside the file ({Data.Length} bytes)" );
	}

	public bool InRange( int offset, int size = 1 ) => offset >= 0 && size >= 0 && offset <= Data.Length - size;

	public byte U8( int o ) { Check( o, 1 ); return Data[o]; }
	public sbyte S8( int o ) { Check( o, 1 ); return (sbyte)Data[o]; }
	public short S16( int o ) { Check( o, 2 ); return BinaryPrimitives.ReadInt16LittleEndian( Data.AsSpan( o ) ); }
	public ushort U16( int o ) { Check( o, 2 ); return BinaryPrimitives.ReadUInt16LittleEndian( Data.AsSpan( o ) ); }
	public int S32( int o ) { Check( o, 4 ); return BinaryPrimitives.ReadInt32LittleEndian( Data.AsSpan( o ) ); }
	public uint U32( int o ) { Check( o, 4 ); return BinaryPrimitives.ReadUInt32LittleEndian( Data.AsSpan( o ) ); }
	public ulong U64( int o ) { Check( o, 8 ); return BinaryPrimitives.ReadUInt64LittleEndian( Data.AsSpan( o ) ); }
	public float F32( int o ) { Check( o, 4 ); return BinaryPrimitives.ReadSingleLittleEndian( Data.AsSpan( o ) ); }
	public float F16( int o ) => (float)BitConverter.UInt16BitsToHalf( U16( o ) );

	public Vector3 Vec3( int o ) => new( F32( o ), F32( o + 4 ), F32( o + 8 ) );
	public Vector2 Vec2( int o ) => new( F32( o ), F32( o + 4 ) );
	public Vector4 Vec4( int o ) => new( F32( o ), F32( o + 4 ), F32( o + 8 ), F32( o + 12 ) );

	/// <summary>A Source quaternion stored x, y, z, w.</summary>
	public Rotation Quat( int o ) => new( F32( o ), F32( o + 4 ), F32( o + 8 ), F32( o + 12 ) );

	/// <summary>A null-terminated string at an absolute offset. Returns "" when the offset is out of range.</summary>
	public string CString( int o, int max = 1024 )
	{
		if ( !InRange( o ) ) return "";
		int end = o;
		int limit = Math.Min( Data.Length, o + max );
		while ( end < limit && Data[end] != 0 ) end++;
		return Encoding.UTF8.GetString( Data, o, end - o );
	}

	/// <summary>A fixed-size char array (like studiohdr_t::name).</summary>
	public string FixedString( int o, int size )
	{
		Check( o, size );
		int end = o;
		while ( end < o + size && Data[end] != 0 ) end++;
		return Encoding.UTF8.GetString( Data, o, end - o );
	}

	/// <summary>A Source matrix3x4_t (row-major 3x4) as position and rotation.</summary>
	public (Vector3 Position, Rotation Rotation) Matrix3x4( int o )
	{
		float m00 = F32( o ), m01 = F32( o + 4 ), m02 = F32( o + 8 ), m03 = F32( o + 12 );
		float m10 = F32( o + 16 ), m11 = F32( o + 20 ), m12 = F32( o + 24 ), m13 = F32( o + 28 );
		float m20 = F32( o + 32 ), m21 = F32( o + 36 ), m22 = F32( o + 40 ), m23 = F32( o + 44 );
		return (new Vector3( m03, m13, m23 ), MathUtil.RotationFromBasis( m00, m01, m02, m10, m11, m12, m20, m21, m22 ));
	}
}

internal static class MathUtil
{
	/// <summary>A rotation from a 3x3 matrix whose columns are the forward, left and up axes.</summary>
	public static Rotation RotationFromBasis( float m00, float m01, float m02, float m10, float m11, float m12, float m20, float m21, float m22 )
	{
		float trace = m00 + m11 + m22;
		float x, y, z, w;
		if ( trace > 0 )
		{
			float s = MathF.Sqrt( trace + 1f ) * 2f;
			w = 0.25f * s;
			x = (m21 - m12) / s;
			y = (m02 - m20) / s;
			z = (m10 - m01) / s;
		}
		else if ( m00 > m11 && m00 > m22 )
		{
			float s = MathF.Sqrt( 1f + m00 - m11 - m22 ) * 2f;
			w = (m21 - m12) / s;
			x = 0.25f * s;
			y = (m01 + m10) / s;
			z = (m02 + m20) / s;
		}
		else if ( m11 > m22 )
		{
			float s = MathF.Sqrt( 1f + m11 - m00 - m22 ) * 2f;
			w = (m02 - m20) / s;
			x = (m01 + m10) / s;
			y = 0.25f * s;
			z = (m12 + m21) / s;
		}
		else
		{
			float s = MathF.Sqrt( 1f + m22 - m00 - m11 ) * 2f;
			w = (m10 - m01) / s;
			x = (m02 + m20) / s;
			y = (m12 + m21) / s;
			z = 0.25f * s;
		}
		return new Rotation( x, y, z, w ).Normal;
	}

	/// <summary>Source's AngleQuaternion for a RadianEuler (x = roll, y = pitch, z = yaw, all radians).</summary>
	public static Rotation FromRadianEuler( float rx, float ry, float rz )
	{
		float sr = MathF.Sin( rx * 0.5f ), cr = MathF.Cos( rx * 0.5f );
		float sp = MathF.Sin( ry * 0.5f ), cp = MathF.Cos( ry * 0.5f );
		float sy = MathF.Sin( rz * 0.5f ), cy = MathF.Cos( rz * 0.5f );
		float srXcp = sr * cp, crXsp = cr * sp;
		float crXcp = cr * cp, srXsp = sr * sp;
		return new Rotation( srXcp * cy - crXsp * sy, crXsp * cy + srXcp * sy, crXcp * sy - srXsp * cy, crXcp * cy + srXsp * sy );
	}
}
