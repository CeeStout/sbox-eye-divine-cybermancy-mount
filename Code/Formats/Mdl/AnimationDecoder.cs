using System;

namespace EyeMount.Formats.Mdl;

/// <summary>
/// Decodes studio animation data (mstudioanim_t chains) into per-frame, parent-relative bone transforms.
/// Supports raw and RLE-compressed positions and rotations, Quaternion48/64, Vector48, sectioned animations
/// and animation blocks stored in a separate .ani file.
/// </summary>
public static class AnimationDecoder
{
	const int RawPos = 0x01, RawRot = 0x02, AnimPos = 0x04, AnimRot = 0x08, Delta = 0x10, RawRot2 = 0x20;

	/// <summary>
	/// All frames of an animation. Returns [frame][bone] transforms in <paramref name="mdl"/>'s bone order.
	/// <paramref name="ani"/> is the external animation block file, when the model has one.
	/// </summary>
	public static Transform[][] Decode( MdlFile mdl, MdlAnimDesc anim, byte[] ani )
	{
		int frames = Math.Max( 1, anim.FrameCount );
		var bones = mdl.Bones;
		bool isDelta = (anim.Flags & MdlFile.StudioDelta) != 0;
		var result = new Transform[frames][];
		for ( int f = 0; f < frames; f++ )
		{
			var pose = new Transform[bones.Count];
			for ( int b = 0; b < bones.Count; b++ )
				pose[b] = isDelta ? Transform.Zero : new Transform( bones[b].Position, bones[b].Rotation );
			result[f] = pose;
		}

		if ( (anim.Flags & MdlFile.StudioAllZeros) != 0 ) return result;

		for ( int f = 0; f < frames; f++ )
		{
			if ( !Locate( mdl, anim, ani, f, out var data, out int offset, out int localFrame ) ) continue;
			DecodeFrame( data, offset, localFrame, mdl, isDelta, result[f] );
		}
		return result;
	}

	/// <summary>Find the mstudioanim_t chain that holds a frame, following sections and animation blocks.</summary>
	static bool Locate( MdlFile mdl, MdlAnimDesc anim, byte[] ani, int frame, out BinarySpan data, out int offset, out int localFrame )
	{
		data = mdl.Data;
		offset = 0;
		localFrame = frame;
		int block = anim.AnimBlock;
		int index = anim.AnimIndex;

		if ( anim.SectionFrames > 0 )
		{
			// The last frame of a long sectioned animation lives in a trailing section of its own.
			bool trailing = anim.FrameCount > anim.SectionFrames && frame == anim.FrameCount - 1;
			int section = trailing ? (anim.FrameCount - 1) / anim.SectionFrames + 1 : frame / anim.SectionFrames;
			int so = anim.Offset + anim.SectionIndex + section * 8;
			if ( !data.InRange( so, 8 ) ) return false;
			block = data.S32( so );
			index = data.S32( so + 4 );
			localFrame = trailing ? 0 : frame - section * anim.SectionFrames;
		}

		if ( block == 0 )
		{
			offset = anim.Offset + index;
			return data.InRange( offset, 4 );
		}

		if ( ani is null || block < 0 || block >= mdl.AnimBlocks.Count ) return false;
		data = new BinarySpan( ani );
		offset = mdl.AnimBlocks[block].Start + index;
		return data.InRange( offset, 4 );
	}

	static void DecodeFrame( BinarySpan d, int offset, int frame, MdlFile mdl, bool isDelta, Transform[] pose )
	{
		var bones = mdl.Bones;
		int guard = 0;
		while ( d.InRange( offset, 4 ) && guard++ < 512 )
		{
			int bone = d.U8( offset );
			int flags = d.U8( offset + 1 );
			int next = d.S16( offset + 2 );
			if ( bone >= bones.Count ) break;
			var b = bones[bone];
			int data = offset + 4;

			Rotation rotation = pose[bone].Rotation;
			Vector3 position = pose[bone].Position;

			if ( (flags & RawRot2) != 0 ) rotation = Quaternion64( d, data );
			else if ( (flags & RawRot) != 0 ) rotation = Quaternion48( d, data );
			else if ( (flags & AnimRot) != 0 )
			{
				var euler = new Vector3(
					ExtractValue( d, data, 0, frame, b.RotationScale.x ),
					ExtractValue( d, data, 1, frame, b.RotationScale.y ),
					ExtractValue( d, data, 2, frame, b.RotationScale.z ) );
				if ( !isDelta ) euler += b.EulerRadians;
				rotation = MathUtil.FromRadianEuler( euler.x, euler.y, euler.z );
			}

			// Position data follows whatever rotation data the bone carries.
			int p = data + ((flags & RawRot) != 0 ? 6 : 0) + ((flags & RawRot2) != 0 ? 8 : 0) + ((flags & AnimRot) != 0 ? 6 : 0);
			if ( (flags & RawPos) != 0 )
			{
				position = new Vector3( d.F16( p ), d.F16( p + 2 ), d.F16( p + 4 ) );
			}
			else if ( (flags & AnimPos) != 0 )
			{
				var v = new Vector3(
					ExtractValue( d, p, 0, frame, b.PositionScale.x ),
					ExtractValue( d, p, 1, frame, b.PositionScale.y ),
					ExtractValue( d, p, 2, frame, b.PositionScale.z ) );
				position = isDelta ? v : v + b.Position;
			}

			pose[bone] = new Transform( position, rotation );
			if ( next == 0 ) break;
			offset += next;
		}
	}

	/// <summary>Source's ExtractAnimValue: walk the run-length encoded mstudioanimvalue_t array to a frame.</summary>
	static float ExtractValue( BinarySpan d, int valuePtr, int axis, int frame, float scale )
	{
		int rel = d.S16( valuePtr + axis * 2 );
		if ( rel == 0 ) return 0;
		int p = valuePtr + rel;
		int k = frame;
		int guard = 0;
		while ( d.InRange( p, 2 ) && guard++ < 10000 )
		{
			int valid = d.U8( p );
			int total = d.U8( p + 1 );
			if ( total == 0 ) return 0;
			if ( total > k )
			{
				int index = valid > k ? k + 1 : valid;
				return d.S16( p + index * 2 ) * scale;
			}
			k -= total;
			p += (valid + 1) * 2;
		}
		return 0;
	}

	static Rotation Quaternion48( BinarySpan d, int o )
	{
		int ux = d.U16( o ), uy = d.U16( o + 2 ), uzw = d.U16( o + 4 );
		float x = (ux - 32768) / 32768f;
		float y = (uy - 32768) / 32768f;
		float z = ((uzw & 0x7FFF) - 16384) / 16384f;
		float w = MathF.Sqrt( Math.Max( 0, 1 - x * x - y * y - z * z ) );
		if ( (uzw & 0x8000) != 0 ) w = -w;
		return new Rotation( x, y, z, w );
	}

	static Rotation Quaternion64( BinarySpan d, int o )
	{
		ulong v = d.U64( o );
		float x = ((long)(v & 0x1FFFFF) - 1048576) / 1048576.5f;
		float y = ((long)((v >> 21) & 0x1FFFFF) - 1048576) / 1048576.5f;
		float z = ((long)((v >> 42) & 0x1FFFFF) - 1048576) / 1048576.5f;
		float w = MathF.Sqrt( Math.Max( 0, 1 - x * x - y * y - z * z ) );
		if ( (v >> 63) != 0 ) w = -w;
		return new Rotation( x, y, z, w );
	}
}
