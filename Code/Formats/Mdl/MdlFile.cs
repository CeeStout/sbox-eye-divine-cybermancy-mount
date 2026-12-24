using System;

namespace EyeMount.Formats.Mdl;

public sealed record MdlBone( string Name, int Parent, Vector3 Position, Rotation Rotation, Vector3 EulerRadians,
	Vector3 PositionScale, Vector3 RotationScale, Vector3 PoseToBonePosition, Rotation PoseToBoneRotation, int Flags, string SurfaceProp );

public sealed record MdlAttachment( string Name, int Bone, Vector3 Position, Rotation Rotation );

/// <summary>A hitbox of the model's first hitbox set: a box in its bone's space, in a hit group (1 head, 2 chest, 3 stomach, 4-7 arms and legs, 10 gear).</summary>
public sealed record MdlHitbox( int Bone, int Group, BBox Bounds, string Name );

public sealed record MdlMesh( int Material, int VertexOffset, int VertexCount, int MeshId );

public sealed record MdlSubModel( string Name, int VertexIndex, int VertexCount, IReadOnlyList<MdlMesh> Meshes );

public sealed record MdlBodyPart( string Name, int Base, IReadOnlyList<MdlSubModel> Models );

public sealed record MdlSequence( string Name, string Activity, int Flags, int[] Animations, int GroupWidth, int GroupHeight, float FadeIn, float FadeOut,
	List<MdlEvent> Events = null );

/// <summary>
/// An animation event: at <paramref name="Cycle"/> (0 to 1) of its sequence, event <paramref name="Id"/> with its
/// options. Newer models name the event instead (AE_CL_PLAYSOUND) and leave the id 0.
/// </summary>
public sealed record MdlEvent( float Cycle, int Id, string Name, string Options );

public sealed record MdlAnimDesc( string Name, float Fps, int Flags, int FrameCount, int Offset, int AnimBlock, int AnimIndex,
	int SectionIndex, int SectionFrames );

/// <summary>
/// The header and tables of a studio model (.mdl), versions 44 to 48. Geometry lives in the .vvd and .vtx
/// beside it; this file has the skeleton, materials, skins, body groups, attachments, sequences and,
/// for models without external animation blocks, the animation data itself.
/// </summary>
public sealed partial class MdlFile
{
	public const int StudioLooping = 0x0001;
	public const int StudioDelta = 0x0004;
	public const int StudioAutoplay = 0x0008;
	public const int StudioAllZeros = 0x0020;

	internal BinarySpan Data { get; private init; }

	public int Version { get; private init; }
	public int Checksum { get; private init; }
	public string Name { get; private init; }
	public Vector3 EyePosition { get; private init; }
	public BBox Hull { get; private init; }
	public BBox View { get; private init; }
	public int Flags { get; private init; }
	public float Mass { get; private init; }
	public string SurfaceProp { get; private init; }
	public string KeyValues { get; private init; }

	public List<MdlBone> Bones { get; } = [];
	public List<string> Textures { get; } = [];
	public List<string> TextureDirectories { get; } = [];
	public List<short[]> SkinFamilies { get; } = [];
	public List<MdlBodyPart> BodyParts { get; } = [];
	public List<MdlAttachment> Attachments { get; } = [];
	public List<MdlHitbox> Hitboxes { get; } = [];
	public List<MdlSequence> Sequences { get; } = [];
	public List<MdlAnimDesc> Animations { get; } = [];
	public List<string> IncludeModels { get; } = [];
	public string AnimBlockName { get; private init; }
	public List<(int Start, int End)> AnimBlocks { get; } = [];

	/// <summary>$staticprop models have a single bone and are drawn without skinning.</summary>
	public bool IsStaticProp => (Flags & 0x10) != 0;

	public static MdlFile Read( byte[] bytes )
	{
		var d = new BinarySpan( bytes );
		if ( bytes.Length < 408 || d.U8( 0 ) != 'I' || d.U8( 1 ) != 'D' || d.U8( 2 ) != 'S' || d.U8( 3 ) != 'T' )
			throw new InvalidDataException( "Not a studio model" );
		int version = d.S32( 4 );
		if ( version < 44 || version > 48 ) throw new NotSupportedException( $"MDL version {version} is not supported" );

		var mdl = new MdlFile
		{
			Data = d,
			Version = version,
			Checksum = d.S32( 8 ),
			Name = d.FixedString( 12, 64 ),
			EyePosition = d.Vec3( 80 ),
			Hull = new BBox( d.Vec3( 104 ), d.Vec3( 116 ) ),
			View = new BBox( d.Vec3( 128 ), d.Vec3( 140 ) ),
			Flags = d.S32( 152 ),
			SurfaceProp = d.CString( d.S32( 308 ) ),
			KeyValues = d.S32( 316 ) > 0 ? d.CString( d.S32( 312 ), d.S32( 316 ) ) : null,
			Mass = d.F32( 328 ),
			AnimBlockName = d.S32( 352 ) > 0 ? d.CString( d.S32( 348 ) ) : null,
		};

		mdl.ReadBones( d.S32( 156 ), d.S32( 160 ) );
		mdl.ReadTextures( d.S32( 204 ), d.S32( 208 ), d.S32( 212 ), d.S32( 216 ) );
		mdl.ReadSkins( d.S32( 220 ), d.S32( 224 ), d.S32( 228 ) );
		mdl.ReadBodyParts( d.S32( 232 ), d.S32( 236 ) );
		mdl.ReadAttachments( d.S32( 240 ), d.S32( 244 ) );
		mdl.ReadHitboxes( d.S32( 172 ), d.S32( 176 ) );
		mdl.ReadAnimations( d.S32( 180 ), d.S32( 184 ) );
		mdl.ReadSequences( d.S32( 188 ), d.S32( 192 ) );
		mdl.ReadIncludes( d.S32( 336 ), d.S32( 340 ) );
		for ( int i = 0, count = d.S32( 352 ), index = d.S32( 356 ); i < count; i++ )
			mdl.AnimBlocks.Add( (d.S32( index + i * 8 ), d.S32( index + i * 8 + 4 )) );
		return mdl;
	}

	void ReadBones( int count, int index )
	{
		const int size = 216;
		for ( int i = 0; i < count; i++ )
		{
			int o = index + i * size;
			var (p2bPos, p2bRot) = Data.Matrix3x4( o + 96 );
			Bones.Add( new MdlBone(
				Data.CString( o + Data.S32( o ) ),
				Data.S32( o + 4 ),
				Data.Vec3( o + 32 ),
				Data.Quat( o + 44 ),
				Data.Vec3( o + 60 ),
				Data.Vec3( o + 72 ),
				Data.Vec3( o + 84 ),
				p2bPos, p2bRot,
				Data.S32( o + 160 ),
				Data.CString( o + Data.S32( o + 176 ) ) ) );
		}
	}

	void ReadTextures( int count, int index, int cdCount, int cdIndex )
	{
		for ( int i = 0; i < count; i++ )
		{
			int o = index + i * 64;
			Textures.Add( Data.CString( o + Data.S32( o ) ) );
		}
		for ( int i = 0; i < cdCount; i++ )
			TextureDirectories.Add( Data.CString( Data.S32( cdIndex + i * 4 ) ) );
	}

	void ReadSkins( int refs, int families, int index )
	{
		for ( int f = 0; f < families; f++ )
		{
			var family = new short[refs];
			for ( int r = 0; r < refs; r++ ) family[r] = Data.S16( index + (f * refs + r) * 2 );
			SkinFamilies.Add( family );
		}
	}

	void ReadBodyParts( int count, int index )
	{
		for ( int i = 0; i < count; i++ )
		{
			int o = index + i * 16;
			var name = Data.CString( o + Data.S32( o ) );
			int modelCount = Data.S32( o + 4 );
			int baseValue = Data.S32( o + 8 );
			int modelIndex = o + Data.S32( o + 12 );
			var models = new List<MdlSubModel>();
			for ( int m = 0; m < modelCount; m++ )
			{
				int mo = modelIndex + m * 148;
				var meshes = new List<MdlMesh>();
				int meshCount = Data.S32( mo + 72 );
				int meshIndex = mo + Data.S32( mo + 76 );
				for ( int k = 0; k < meshCount; k++ )
				{
					int me = meshIndex + k * 116;
					meshes.Add( new MdlMesh( Data.S32( me ), Data.S32( me + 12 ), Data.S32( me + 8 ), Data.S32( me + 32 ) ) );
				}
				models.Add( new MdlSubModel( Data.FixedString( mo, 64 ), Data.S32( mo + 84 ) / 48, Data.S32( mo + 80 ), meshes ) );
			}
			BodyParts.Add( new MdlBodyPart( name, baseValue, models ) );
		}
	}

	void ReadAttachments( int count, int index )
	{
		for ( int i = 0; i < count; i++ )
		{
			int o = index + i * 92;
			var (pos, rot) = Data.Matrix3x4( o + 12 );
			Attachments.Add( new MdlAttachment( Data.CString( o + Data.S32( o ) ), Data.S32( o + 8 ), pos, rot ) );
		}
	}

	/// <summary>The first hitbox set (mstudiohitboxset_t), which Source uses unless an entity picks another.</summary>
	void ReadHitboxes( int setCount, int setIndex )
	{
		if ( setCount <= 0 || setIndex <= 0 || setIndex + 12 > Data.Length ) return;
		int count = Data.S32( setIndex + 4 ), index = Data.S32( setIndex + 8 );
		for ( int i = 0; i < count; i++ )
		{
			int o = setIndex + index + i * 68; // mstudiobbox_t
			if ( o < 0 || o + 68 > Data.Length ) break;
			int nameIndex = Data.S32( o + 32 );
			var name = nameIndex != 0 ? Data.CString( o + nameIndex ) : null;
			Hitboxes.Add( new MdlHitbox( Data.S32( o ), Data.S32( o + 4 ), new BBox( Data.Vec3( o + 8 ), Data.Vec3( o + 20 ) ), name ) );
		}
	}

	void ReadAnimations( int count, int index )
	{
		for ( int i = 0; i < count; i++ )
		{
			int o = index + i * 100;
			Animations.Add( new MdlAnimDesc(
				Data.CString( o + Data.S32( o + 4 ) ),
				Data.F32( o + 8 ),
				Data.S32( o + 12 ),
				Data.S32( o + 16 ),
				o,
				Data.S32( o + 52 ),
				Data.S32( o + 56 ),
				Data.S32( o + 80 ),
				Data.S32( o + 84 ) ) );
		}
	}

	void ReadSequences( int count, int index )
	{
		for ( int i = 0; i < count; i++ )
		{
			int o = index + i * 212;
			int width = Math.Max( 1, Data.S32( o + 68 ) );
			int height = Math.Max( 1, Data.S32( o + 72 ) );
			int animIndex = o + Data.S32( o + 60 );
			var anims = new int[width * height];
			for ( int a = 0; a < anims.Length; a++ ) anims[a] = Data.S16( animIndex + a * 2 );
			Sequences.Add( new MdlSequence(
				Data.CString( o + Data.S32( o + 4 ) ),
				Data.CString( o + Data.S32( o + 8 ) ),
				Data.S32( o + 12 ),
				anims, width, height,
				Data.F32( o + 104 ), Data.F32( o + 108 ),
				ReadEvents( o, Data.S32( o + 24 ), Data.S32( o + 28 ) ) ) );
		}
	}

	/// <summary>mstudioevent_t: 80 bytes of cycle, event, type, options[64] and the name's offset (used when type has 0x400).</summary>
	List<MdlEvent> ReadEvents( int sequence, int count, int index )
	{
		var events = new List<MdlEvent>();
		if ( count <= 0 || count > 256 ) return events;
		for ( int i = 0; i < count; i++ )
		{
			int e = sequence + index + i * 80;
			if ( !Data.InRange( e, 80 ) ) break;
			int type = Data.S32( e + 8 );
			int nameOffset = Data.S32( e + 76 );
			string name = (type & 0x400) != 0 && nameOffset != 0 ? Data.CString( e + nameOffset ) : null;
			events.Add( new MdlEvent( Data.F32( e ), Data.S32( e + 4 ), name, Data.CString( e + 12, 64 ) ) );
		}
		return events;
	}

	void ReadIncludes( int count, int index )
	{
		for ( int i = 0; i < count; i++ )
		{
			int o = index + i * 8;
			var name = Data.CString( o + Data.S32( o + 4 ) );
			if ( !string.IsNullOrWhiteSpace( name ) ) IncludeModels.Add( name );
		}
	}

	/// <summary>How long an animation plays, in seconds: its frame count over its frame rate.</summary>
	public float Duration( int animation )
	{
		if ( animation < 0 || animation >= Animations.Count ) return 0;
		var desc = Animations[animation];
		return desc.Fps > 0 && desc.FrameCount > 1 ? (desc.FrameCount - 1) / desc.Fps : 0;
	}

	/// <summary>How long a sequence plays: its neutral (centre) blend's duration.</summary>
	public float Duration( MdlSequence sequence ) => Duration( CentreAnimation( sequence ) );

	/// <summary>The animation a blend sequence plays at its neutral pose parameters, the centre of its grid.</summary>
	public static int CentreAnimation( MdlSequence sequence )
	{
		var blends = sequence.Animations;
		if ( blends.Length == 0 ) return -1;
		int width = Math.Max( 1, sequence.GroupWidth ), height = Math.Max( 1, sequence.GroupHeight );
		return blends.Length == width * height ? blends[(height / 2) * width + width / 2] : blends[0];
	}

	/// <summary>
	/// The ground speed an animation's extracted motion moves at, in units per second: the distance its last
	/// movement block (mstudiomovement_t) ends at over its duration. Zero for animations that stay in place.
	/// </summary>
	public float MoveSpeed( int animation )
	{
		if ( animation < 0 || animation >= Animations.Count ) return 0;
		var desc = Animations[animation];
		int o = desc.Offset;
		int count = Data.S32( o + 20 ), index = Data.S32( o + 24 );
		float duration = Duration( animation );
		if ( count <= 0 || index == 0 || duration <= 0 ) return 0;
		int last = o + index + (count - 1) * 44;
		if ( last < 0 || last + 44 > Data.Length ) return 0;
		var position = Data.Vec3( last + 32 );
		return position.WithZ( 0 ).Length / duration;
	}

	/// <summary>Every bone's model-space bind transform, from the local bone positions.</summary>
	/// <summary>
	/// The model-space pose of the default sequence's first frame (sequence 0, which Source draws a model playing
	/// whenever nothing else plays), or null when it's the bind pose. studiomdl turns models compiled without
	/// $staticprop in their animations rather than in their vertices (a car's idle holds the root at yaw 90 over
	/// a bind of yaw 0), so drawn in its bind pose such a model faces away from how the game shows it, and from
	/// its own collision. <paramref name="ani"/> is the external animation block file.
	/// </summary>
	public Transform[] DrawnPose( byte[] ani )
	{
		if ( Bones.Count == 0 || Sequences.Count == 0 || Sequences[0].Animations.Length == 0 ) return null;
		int index = Sequences[0].Animations[0];
		if ( index < 0 || index >= Animations.Count || (Animations[index].Flags & StudioDelta) != 0 ) return null;
		Transform[] frame;
		try { frame = AnimationDecoder.Decode( this, Animations[index], ani )[0]; }
		catch ( Exception ) { return null; }
		var bind = BindPose();
		var pose = new Transform[Bones.Count];
		bool moved = false;
		for ( int i = 0; i < Bones.Count; i++ )
		{
			int parent = Bones[i].Parent;
			pose[i] = parent >= 0 && parent < i ? pose[parent].ToWorld( frame[i] ) : frame[i];
			moved |= pose[i].Position.Distance( bind[i].Position ) > 0.05f || Math.Abs( Rotation.Difference( pose[i].Rotation, bind[i].Rotation ).Angle() ) > 0.1f;
		}
		return moved ? pose : null;
	}

	public Transform[] BindPose()
	{
		var result = new Transform[Bones.Count];
		for ( int i = 0; i < Bones.Count; i++ )
		{
			var bone = Bones[i];
			var local = new Transform( bone.Position, bone.Rotation );
			result[i] = bone.Parent >= 0 && bone.Parent < i ? result[bone.Parent].ToWorld( local ) : local;
		}
		return result;
	}

	/// <summary>The material path candidates for a texture: each $cdmaterials directory in order.</summary>
	public IEnumerable<string> MaterialCandidates( int texture )
	{
		if ( texture < 0 || texture >= Textures.Count ) yield break;
		var name = Textures[texture].Replace( '\\', '/' ).TrimStart( '/' );
		foreach ( var dir in TextureDirectories )
		{
			var d = dir.Replace( '\\', '/' ).Trim( '/' );
			yield return string.IsNullOrEmpty( d ) ? name : $"{d}/{name}";
		}
		yield return name;
	}
}
