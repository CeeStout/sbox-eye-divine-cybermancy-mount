using System;

namespace EyeMount.Formats.Bsp;

/// <summary>A dface_t: one convex polygon of brush geometry, or the base quad of a displacement.</summary>
public readonly record struct BspFace( int Plane, bool Side, int FirstEdge, int EdgeCount, int TexInfo, int DispInfo,
	byte Style0, byte Style1, byte Style2, byte Style3, int LightOffset, int LightmapMinsS, int LightmapMinsT, int LightmapWidth, int LightmapHeight )
{
	/// <summary>Number of lightmap styles stored for this face (255 ends the list).</summary>
	public int StyleCount => Style0 == 255 ? 0 : Style1 == 255 ? 1 : Style2 == 255 ? 2 : Style3 == 255 ? 3 : 4;
}

/// <summary>A texinfo_t: texture and lightmap projection axes, surface flags and the texdata it uses.</summary>
public readonly record struct BspTexInfo( Vector4 TextureS, Vector4 TextureT, Vector4 LightmapS, Vector4 LightmapT, int Flags, int TexData );

public readonly record struct BspTexData( Vector3 Reflectivity, string Name, int Width, int Height );

public readonly record struct BspPlane( Vector3 Normal, float Distance );

/// <summary>A dmodel_t: the world (model 0) or a brush entity's geometry.</summary>
public readonly record struct BspModel( Vector3 Mins, Vector3 Maxs, Vector3 Origin, int HeadNode, int FirstFace, int FaceCount );

public readonly record struct BspNode( int Plane, int Front, int Back, int FirstFace, int FaceCount, int Area );

public readonly record struct BspLeaf( int Contents, int Cluster, int Area, int FirstLeafFace, int LeafFaceCount, int FirstLeafBrush, int LeafBrushCount,
	Vector3 Mins = default, Vector3 Maxs = default );

/// <summary>
/// A sample of the light reaching a point from six directions (Source's ambient cube, in its +X -X +Y -Y +Z -Z
/// order, linear), placed by fractions of its leaf's bounds.
/// </summary>
public readonly record struct BspAmbientSample( Vector3[] Cube, Vector3 Fraction );

public readonly record struct BspBrush( int FirstSide, int SideCount, int Contents );

public readonly record struct BspBrushSide( int Plane, int TexInfo, int DispInfo, bool Bevel );

/// <summary>The part of a ddispinfo_t needed to rebuild the surface.</summary>
public readonly record struct BspDispInfo( Vector3 StartPosition, int FirstVertex, int Power, int Face, int Contents, uint Flags )
{
	/// <summary>Whether players and props collide with it. The flags share a field with an old tessellation setting: the top bit says they are flags.</summary>
	public bool Solid => (Flags & 0x80000000) == 0 || (Flags & 4) == 0;
}

public readonly record struct BspDispVertex( Vector3 Offset, float Distance, float Alpha );

/// <summary>A StaticPropLump_t.</summary>
public readonly record struct BspStaticProp( string Model, Vector3 Origin, Angles Angles, int Solid, int Flags, int Skin, float FadeMin, float FadeMax,
	int FirstLeaf, int LeafCount );

/// <summary>A dworldlight_t: every light vrad used, including the unnamed ones vbsp strips from the entity lump.</summary>
public readonly record struct BspWorldLight( Vector3 Origin, Vector3 Intensity, Vector3 Normal, int Type, int Style, float StopDot, float StopDot2,
	float Exponent, float Radius, float Constant, float Linear, float Quadratic );

public readonly record struct BspCubemap( Vector3 Origin, int Size );

/// <summary>A doccluderdata_t with its polygons resolved to world-space vertex loops.</summary>
public readonly record struct BspOccluder( int Flags, Vector3 Mins, Vector3 Maxs, int Area, Vector3[][] Polygons );

/// <summary>A detail model placed by vbsp from a detail.vbsp type (grass, rocks): DetailObjectLump_t, model kind only.</summary>
public readonly record struct BspDetailModel( string Model, Vector3 Origin, Angles Angles, float Scale );

/// <summary>
/// A doverlay_t: a quad projected onto a list of faces. Its corners are in the overlay's own basis around
/// <see cref="Origin"/>; vbsp keeps the basis U axis in the corners' z components.
/// </summary>
public readonly record struct BspOverlay( int TexInfo, int[] Faces, Vector2 U, Vector2 V, Vector3[] Points, Vector3 Origin, Vector3 Normal )
{
	public Vector3 BasisU => new Vector3( Points[0].z, Points[1].z, Points[2].z ).Normal;
	public Vector3 BasisV => Vector3.Cross( Normal, BasisU ).Normal;
	/// <summary>A corner in world space.</summary>
	public Vector3 Corner( int i ) => Origin + BasisU * Points[i].x + BasisV * Points[i].y;
}

/// <summary>
/// A Source engine map (VBSP, versions 19–21), read eagerly into arrays. Prefers the HDR faces and lighting
/// lumps when present, as E.Y.E.'s maps are compiled HDR-only.
/// </summary>
public sealed class BspFile
{
	public const int SurfLight = 0x1, SurfSky2D = 0x2, SurfSky = 0x4, SurfWarp = 0x8, SurfTrans = 0x10, SurfNoPortal = 0x20,
		SurfTrigger = 0x40, SurfNoDraw = 0x80, SurfHint = 0x100, SurfSkip = 0x200, SurfNoLight = 0x400, SurfBumpLight = 0x800;

	public const int ContentsSolid = 0x1, ContentsWindow = 0x2, ContentsGrate = 0x8, ContentsWater = 0x20, ContentsSlime = 0x10,
		ContentsMoveable = 0x4000, ContentsPlayerClip = 0x10000, ContentsMonsterClip = 0x20000, ContentsLadder = 0x20000000;

	public int Version { get; private init; }
	public int Revision { get; private init; }
	public string EntityText { get; private init; } = "";
	public BspPlane[] Planes { get; private init; } = [];
	public BspTexData[] TexData { get; private init; } = [];
	public Vector3[] Vertices { get; private init; } = [];
	public BspNode[] Nodes { get; private init; } = [];
	public BspTexInfo[] TexInfo { get; private init; } = [];
	public BspFace[] Faces { get; private init; } = [];
	public (int Count, int First)[] Areas { get; private init; } = [];
	public (int Number, int Other, int FirstVertex, int VertexCount)[] AreaPortals { get; private init; } = [];
	public Vector3[] PortalVertices { get; private init; } = [];
	public BspLeaf[] Leafs { get; private init; } = [];
	public (int A, int B)[] Edges { get; private init; } = [];
	public int[] SurfEdges { get; private init; } = [];
	public BspModel[] Models { get; private init; } = [];
	public ushort[] LeafFaces { get; private init; } = [];
	public ushort[] LeafBrushes { get; private init; } = [];
	public BspBrush[] Brushes { get; private init; } = [];
	public BspBrushSide[] BrushSides { get; private init; } = [];
	public BspDispInfo[] DispInfos { get; private init; } = [];
	public BspDispVertex[] DispVertices { get; private init; } = [];
	public BspStaticProp[] StaticProps { get; private init; } = [];
	public BspWorldLight[] WorldLights { get; private init; } = [];
	public BspCubemap[] Cubemaps { get; private init; } = [];
	/// <summary>Occluders from lump 9, indexed by a func_occluder's occludernumber.</summary>
	public BspOccluder[] Occluders { get; private init; } = [];
	public BspDetailModel[] DetailModels { get; private init; } = [];
	public BspOverlay[] Overlays { get; private init; } = [];
	/// <summary>Lightmap samples (ColorRGBExp32), HDR when the map has them.</summary>
	public byte[] Lighting { get; private init; } = [];
	/// <summary>Per leaf, its ambient samples: a range of <see cref="AmbientSamples"/>.</summary>
	public (int Count, int First)[] LeafAmbient { get; private init; } = [];
	public BspAmbientSample[] AmbientSamples { get; private init; } = [];
	public bool HdrLighting { get; private init; }
	/// <summary>The embedded zip of map-specific content, or null.</summary>
	public byte[] PakFile { get; private init; }

	static (int Offset, int Length, int Version, int Uncompressed)[] Header( byte[] bytes )
	{
		var d = new BinarySpan( bytes );
		if ( d.Length < 1036 || d.U8( 0 ) != 'V' || d.U8( 1 ) != 'B' || d.U8( 2 ) != 'S' || d.U8( 3 ) != 'P' )
			throw new InvalidDataException( "not a VBSP map" );
		int version = d.S32( 4 );
		if ( version < 19 || version > 21 ) throw new InvalidDataException( $"unsupported BSP version {version}" );

		var lumps = new (int Offset, int Length, int Version, int Uncompressed)[64];
		for ( int i = 0; i < 64; i++ )
		{
			int o = 8 + i * 16;
			lumps[i] = (d.S32( o ), d.S32( o + 4 ), d.S32( o + 8 ), d.S32( o + 12 ));
			if ( lumps[i].Length > 0 && lumps[i].Uncompressed != 0 )
				throw new InvalidDataException( $"lump {i} is compressed, which this reader does not support" );
			if ( lumps[i].Length > 0 && !d.InRange( lumps[i].Offset, lumps[i].Length ) )
				throw new InvalidDataException( $"lump {i} lies outside the file" );
		}

		return lumps;
	}

	/// <summary>Read ordered key/value pairs for every class without building geometry or loading models.</summary>
	public static List<BspEntity> ReadEntities( byte[] bytes )
	{
		var lump = Header( bytes )[0];
		return lump.Length > 0 ? BspEntity.Parse( new BinarySpan( bytes ).FixedString( lump.Offset, lump.Length ) ) : [];
	}

	public static BspFile Read( byte[] bytes )
	{
		var d = new BinarySpan( bytes );
		var lumps = Header( bytes );
		int version = d.S32( 4 );
		T[] Array<T>( int lump, int size, Func<int, T> read )
		{
			var (offset, length, _, _) = lumps[lump];
			int count = size > 0 ? length / size : 0;
			var result = new T[count];
			for ( int i = 0; i < count; i++ ) result[i] = read( offset + i * size );
			return result;
		}

		var strings = Array( 44, 4, o => d.S32( o ) );
		var stringData = lumps[43];
		string TexName( int index )
		{
			if ( index < 0 || index >= strings.Length ) return "";
			return d.CString( stringData.Offset + strings[index], 256 );
		}

		// HDR faces carry the lightmap offsets into the HDR lighting lump.
		bool hdr = lumps[53].Length > 0;
		int faceLump = hdr && lumps[58].Length > 0 ? 58 : 7;
		int lightLump = hdr ? 53 : 8;

		// Leafs are 56 bytes in version 0 (inline ambient lighting) and 32 bytes from version 1.
		int leafSize = lumps[10].Version == 0 && version == 19 ? 56 : 32;

		var vertices = Array( 3, 12, o => d.Vec3( o ) );
		var file = new BspFile
		{
			Version = version,
			Revision = d.S32( 8 + 64 * 16 ),
			EntityText = lumps[0].Length > 0 ? d.FixedString( lumps[0].Offset, lumps[0].Length ) : "",
			Planes = Array( 1, 20, o => new BspPlane( d.Vec3( o ), d.F32( o + 12 ) ) ),
			TexData = Array( 2, 32, o => new BspTexData( d.Vec3( o ), TexName( d.S32( o + 12 ) ), d.S32( o + 16 ), d.S32( o + 20 ) ) ),
			Vertices = vertices,
			Occluders = ReadOccluders( d, lumps[9], vertices ),
			Nodes = Array( 5, 32, o => new BspNode( d.S32( o ), d.S32( o + 4 ), d.S32( o + 8 ), d.U16( o + 24 ), d.U16( o + 26 ), d.S16( o + 28 ) ) ),
			TexInfo = Array( 6, 72, o => new BspTexInfo( d.Vec4( o ), d.Vec4( o + 16 ), d.Vec4( o + 32 ), d.Vec4( o + 48 ), d.S32( o + 64 ), d.S32( o + 68 ) ) ),
			Faces = Array( faceLump, 56, o => new BspFace( d.U16( o ), d.U8( o + 2 ) != 0, d.S32( o + 4 ), d.S16( o + 8 ), d.S16( o + 10 ), d.S16( o + 12 ),
				d.U8( o + 16 ), d.U8( o + 17 ), d.U8( o + 18 ), d.U8( o + 19 ), d.S32( o + 20 ), d.S32( o + 28 ), d.S32( o + 32 ), d.S32( o + 36 ), d.S32( o + 40 ) ) ),
			Areas = Array( 20, 8, o => (d.S32( o ), d.S32( o + 4 )) ),
			AreaPortals = Array( 21, 12, o => ((int)d.U16( o ), (int)d.U16( o + 2 ), (int)d.U16( o + 4 ), (int)d.U16( o + 6 )) ),
			PortalVertices = Array( 41, 12, o => d.Vec3( o ) ),
			Leafs = Array( 10, leafSize, o => new BspLeaf( d.S32( o ), d.S16( o + 4 ), d.U16( o + 6 ) & 0x1FF, d.U16( o + 20 ), d.U16( o + 22 ), d.U16( o + 24 ), d.U16( o + 26 ),
				new Vector3( d.S16( o + 8 ), d.S16( o + 10 ), d.S16( o + 12 ) ), new Vector3( d.S16( o + 14 ), d.S16( o + 16 ), d.S16( o + 18 ) ) ) ),
			// Version 20 keeps leaf ambient lighting in its own lumps: an index per leaf, and 28-byte samples.
			LeafAmbient = Array( hdr && lumps[51].Length > 0 ? 51 : 52, 4, o => ((int)d.U16( o ), (int)d.U16( o + 2 )) ),
			AmbientSamples = Array( hdr && lumps[55].Length > 0 ? 55 : 56, 28, o => new BspAmbientSample(
				// Unlike lightmaps, these are stored in the 0 to 1 range, which leaves RgbExp's division by 255 out:
				// a sample that sees only sky holds the light_environment's ambient light exactly.
				[RgbExp( d, o ) * 255, RgbExp( d, o + 4 ) * 255, RgbExp( d, o + 8 ) * 255, RgbExp( d, o + 12 ) * 255, RgbExp( d, o + 16 ) * 255, RgbExp( d, o + 20 ) * 255],
				new Vector3( d.U8( o + 24 ), d.U8( o + 25 ), d.U8( o + 26 ) ) / 255f ) ),
			Edges = Array( 12, 4, o => ((int)d.U16( o ), (int)d.U16( o + 2 )) ),
			SurfEdges = Array( 13, 4, o => d.S32( o ) ),
			Models = Array( 14, 48, o => new BspModel( d.Vec3( o ), d.Vec3( o + 12 ), d.Vec3( o + 24 ), d.S32( o + 36 ), d.S32( o + 40 ), d.S32( o + 44 ) ) ),
			LeafFaces = Array( 16, 2, o => d.U16( o ) ),
			LeafBrushes = Array( 17, 2, o => d.U16( o ) ),
			Brushes = Array( 18, 12, o => new BspBrush( d.S32( o ), d.S32( o + 4 ), d.S32( o + 8 ) ) ),
			BrushSides = Array( 19, 8, o => new BspBrushSide( d.U16( o ), d.S16( o + 2 ), d.S16( o + 4 ), d.U8( o + 6 ) != 0 ) ),
			DispInfos = Array( 26, 176, o => new BspDispInfo( d.Vec3( o ), d.S32( o + 12 ), d.S32( o + 20 ), d.U16( o + 36 ), d.S32( o + 32 ), (uint)d.S32( o + 24 ) ) ),
			DispVertices = Array( 33, 20, o => new BspDispVertex( d.Vec3( o ), d.F32( o + 12 ), d.F32( o + 16 ) ) ),
			Cubemaps = Array( 42, 16, o => new BspCubemap( new Vector3( d.S32( o ), d.S32( o + 4 ), d.S32( o + 8 ) ), d.S32( o + 12 ) ) ),
			Lighting = lumps[lightLump].Length > 0 ? d.Data.AsSpan( lumps[lightLump].Offset, lumps[lightLump].Length ).ToArray() : [],
			HdrLighting = hdr,
			PakFile = lumps[40].Length > 0 ? d.Data.AsSpan( lumps[40].Offset, lumps[40].Length ).ToArray() : null,
			WorldLights = ReadWorldLights( d, hdr ? lumps[54] : lumps[15] ),
			StaticProps = ReadStaticProps( d, lumps[35].Offset, lumps[35].Length ),
			DetailModels = ReadDetailModels( d, lumps[35].Offset, lumps[35].Length ),
			Overlays = Array( 45, 352, o => ReadOverlay( d, o ) ),
		};
		return file;
	}

	/// <summary>A ColorRGBExp32 as linear light.</summary>
	static Vector3 RgbExp( BinarySpan d, int o )
	{
		float scale = MathF.Pow( 2, (sbyte)d.U8( o + 3 ) ) / 255f;
		return new Vector3( d.U8( o ), d.U8( o + 1 ), d.U8( o + 2 ) ) * scale;
	}

	static BspOccluder[] ReadOccluders( BinarySpan d, (int Offset, int Length, int Version, int Uncompressed) lump, Vector3[] vertices )
	{
		// count, doccluderdata_t[count] (36 bytes, 40 from version 1 with the area), poly count, doccluderpolydata_t[],
		// index count, int[]. Polygon vertex indices point into the map's vertex lump.
		if ( lump.Length < 12 ) return [];
		int o = lump.Offset, end = lump.Offset + lump.Length;
		int size = lump.Version >= 1 ? 40 : 36;
		int count = d.S32( o );
		if ( count < 0 || count > 4096 || o + 4 + count * size + 4 > end ) return [];
		int polyAt = o + 4 + count * size;
		int polyCount = d.S32( polyAt );
		if ( polyCount < 0 || polyAt + 4 + polyCount * 12 + 4 > end ) return [];
		int indexAt = polyAt + 4 + polyCount * 12;
		int indexCount = d.S32( indexAt );
		if ( indexCount < 0 || indexAt + 4 + indexCount * 4 > end ) return [];
		var result = new BspOccluder[count];
		for ( int i = 0; i < count; i++ )
		{
			int b = o + 4 + i * size;
			int first = d.S32( b + 4 ), polys = d.S32( b + 8 );
			var loops = new List<Vector3[]>();
			for ( int p = Math.Max( 0, first ); p < first + polys && p < polyCount; p++ )
			{
				int pb = polyAt + 4 + p * 12;
				int firstIndex = d.S32( pb ), vertexCount = d.S32( pb + 4 );
				if ( vertexCount < 3 || firstIndex < 0 || firstIndex + vertexCount > indexCount ) continue;
				var loop = new Vector3[vertexCount];
				bool valid = true;
				for ( int v = 0; v < vertexCount && valid; v++ )
				{
					int index = d.S32( indexAt + 4 + (firstIndex + v) * 4 );
					valid = (uint)index < vertices.Length;
					if ( valid ) loop[v] = vertices[index];
				}
				if ( valid ) loops.Add( loop );
			}
			result[i] = new BspOccluder( d.S32( b ), d.Vec3( b + 12 ), d.Vec3( b + 24 ), size == 40 ? d.S32( b + 36 ) : 0, loops.ToArray() );
		}
		return result;
	}

	static BspWorldLight[] ReadWorldLights( BinarySpan d, (int Offset, int Length, int Version, int Uncompressed) lump )
	{
		if ( lump.Length <= 0 ) return [];
		// Version 1 adds a shadow cast offset after the normal.
		int size = lump.Version >= 1 ? 100 : 88;
		int extra = lump.Version >= 1 ? 12 : 0;
		int count = lump.Length / size;
		var lights = new BspWorldLight[count];
		for ( int i = 0; i < count; i++ )
		{
			int o = lump.Offset + i * size;
			int b = o + 36 + extra;
			lights[i] = new BspWorldLight( d.Vec3( o ), d.Vec3( o + 12 ), d.Vec3( o + 24 ), d.S32( b + 4 ), d.S32( b + 8 ),
				d.F32( b + 12 ), d.F32( b + 16 ), d.F32( b + 20 ), d.F32( b + 24 ), d.F32( b + 28 ), d.F32( b + 32 ), d.F32( b + 36 ) );
		}
		return lights;
	}

	/// <summary>The "sprp" game lump: model names, leaf lists and per-prop records (versions 4–7, 10, 11).</summary>
	static BspStaticProp[] ReadStaticProps( BinarySpan d, int gameLumpOffset, int gameLumpLength )
	{
		if ( gameLumpLength < 4 ) return [];
		int count = d.S32( gameLumpOffset );
		for ( int i = 0; i < count; i++ )
		{
			int h = gameLumpOffset + 4 + i * 16;
			if ( !d.InRange( h, 16 ) ) break;
			int id = d.S32( h );
			if ( id != 0x73707270 ) continue; // 'sprp'
			int version = d.U16( h + 6 );
			int offset = d.S32( h + 8 ), length = d.S32( h + 12 );
			if ( length <= 0 || !d.InRange( offset, length ) ) return [];

			int o = offset;
			int dictCount = d.S32( o ); o += 4;
			var names = new string[dictCount];
			for ( int n = 0; n < dictCount; n++, o += 128 ) names[n] = d.FixedString( o, 128 );
			int leafCount = d.S32( o ); o += 4 + leafCount * 2;
			int propCount = d.S32( o ); o += 4;
			if ( propCount <= 0 ) return [];

			int size = (offset + length - o) / propCount;
			int expected = version switch { 4 => 56, 5 => 60, 6 => 64, 7 => 68, 10 => 76, 11 => 80, _ => size };
			if ( size < expected || size < 56 ) return [];

			var props = new BspStaticProp[propCount];
			for ( int p = 0; p < propCount; p++, o += size )
			{
				int type = d.U16( o + 24 );
				props[p] = new BspStaticProp(
					type < names.Length ? names[type] : "",
					d.Vec3( o ), new Angles( d.F32( o + 12 ), d.F32( o + 16 ), d.F32( o + 20 ) ),
					d.U8( o + 30 ), d.U8( o + 31 ), d.S32( o + 32 ), d.F32( o + 36 ), d.F32( o + 40 ),
					d.U16( o + 26 ), d.U16( o + 28 ) );
			}
			return props;
		}
		return [];
	}

	static BspOverlay ReadOverlay( BinarySpan d, int o )
	{
		int count = Math.Min( d.U16( o + 6 ) & 0x3FFF, 64 );
		var faces = new int[count];
		for ( int i = 0; i < count; i++ ) faces[i] = d.S32( o + 8 + i * 4 );
		int p = o + 8 + 64 * 4;
		var points = new Vector3[4];
		for ( int i = 0; i < 4; i++ ) points[i] = d.Vec3( p + 16 + i * 12 );
		return new BspOverlay( d.S16( o + 4 ), faces, new Vector2( d.F32( p ), d.F32( p + 4 ) ), new Vector2( d.F32( p + 8 ), d.F32( p + 12 ) ),
			points, d.Vec3( p + 64 ), d.Vec3( p + 76 ) );
	}

	/// <summary>The "dprp" game lump's detail models (version 4); detail sprites are skipped.</summary>
	static BspDetailModel[] ReadDetailModels( BinarySpan d, int gameLumpOffset, int gameLumpLength )
	{
		if ( gameLumpLength < 4 ) return [];
		int count = d.S32( gameLumpOffset );
		for ( int i = 0; i < count; i++ )
		{
			int h = gameLumpOffset + 4 + i * 16;
			if ( !d.InRange( h, 16 ) ) break;
			if ( d.S32( h ) != 0x64707270 ) continue; // 'dprp'
			int version = d.U16( h + 6 );
			int offset = d.S32( h + 8 ), length = d.S32( h + 12 );
			if ( version != 4 || length <= 12 || !d.InRange( offset, length ) ) return [];

			int o = offset;
			int dictCount = d.S32( o ); o += 4;
			var names = new string[dictCount];
			for ( int n = 0; n < dictCount; n++, o += 128 ) names[n] = d.FixedString( o, 128 );
			int spriteCount = d.S32( o ); o += 4 + spriteCount * 32;
			int objectCount = d.S32( o ); o += 4;
			const int size = 52;
			if ( objectCount <= 0 || !d.InRange( o, objectCount * size ) ) return [];

			var result = new List<BspDetailModel>( objectCount );
			for ( int n = 0; n < objectCount; n++, o += size )
			{
				if ( d.U8( o + 44 ) != 0 ) continue; // 0 = model; sprites and shape sprites need the sprite dictionary
				int model = d.U16( o + 24 );
				if ( model >= names.Length ) continue;
				float scale = d.F32( o + 48 );
				result.Add( new BspDetailModel( names[model], d.Vec3( o ), new Angles( d.F32( o + 12 ), d.F32( o + 16 ), d.F32( o + 20 ) ), scale > 0 ? scale : 1 ) );
			}
			return [.. result];
		}
		return [];
	}

	/// <summary>The polygon of a face, in edge order.</summary>
	public Vector3[] FaceVertices( in BspFace face )
	{
		var result = new Vector3[Math.Max( 0, face.EdgeCount )];
		for ( int i = 0; i < result.Length; i++ )
		{
			int surfEdge = face.FirstEdge + i;
			if ( surfEdge < 0 || surfEdge >= SurfEdges.Length ) return [];
			int e = SurfEdges[surfEdge];
			int edge = Math.Abs( e );
			if ( edge >= Edges.Length ) return [];
			int v = e >= 0 ? Edges[edge].A : Edges[edge].B;
			if ( v >= Vertices.Length ) return [];
			result[i] = Vertices[v];
		}
		return result;
	}

	/// <summary>The leaf containing a point, by walking the BSP tree from a model's head node.</summary>
	public int FindLeaf( Vector3 point, int headNode = 0 )
	{
		int node = headNode;
		int guard = 0;
		while ( node >= 0 && node < Nodes.Length && guard++ < 4096 )
		{
			var n = Nodes[node];
			var plane = Planes[n.Plane];
			node = Vector3.Dot( plane.Normal, point ) - plane.Distance >= 0 ? n.Front : n.Back;
		}
		return node < 0 ? -node - 1 : -1;
	}

	/// <summary>Whether the segment from <paramref name="a"/> to <paramref name="b"/> passes through a solid leaf.</summary>
	public bool LineBlocked( Vector3 a, Vector3 b, int headNode = 0 ) => Blocked( headNode, a, b, 0 );

	bool Blocked( int node, Vector3 a, Vector3 b, int depth )
	{
		if ( depth > 256 ) return false;
		if ( node < 0 )
		{
			int leaf = -node - 1;
			return (uint)leaf < Leafs.Length && (Leafs[leaf].Contents & ContentsSolid) != 0;
		}
		if ( node >= Nodes.Length ) return false;
		var n = Nodes[node];
		var plane = Planes[n.Plane];
		float da = Vector3.Dot( plane.Normal, a ) - plane.Distance;
		float db = Vector3.Dot( plane.Normal, b ) - plane.Distance;
		if ( da >= 0 && db >= 0 ) return Blocked( n.Front, a, b, depth + 1 );
		if ( da < 0 && db < 0 ) return Blocked( n.Back, a, b, depth + 1 );
		var mid = a + (b - a) * (da / (da - db));
		return da >= 0
			? Blocked( n.Front, a, mid, depth + 1 ) || Blocked( n.Back, mid, b, depth + 1 )
			: Blocked( n.Back, a, mid, depth + 1 ) || Blocked( n.Front, mid, b, depth + 1 );
	}

	/// <summary>Whether the first solid thing from <paramref name="a"/> toward <paramref name="b"/> is a sky brush.</summary>
	public bool SeesSky( Vector3 a, Vector3 b, int headNode = 0 ) => FirstSolid( headNode, a, b, 0 ) is { } leaf && IsSky( leaf );

	int? FirstSolid( int node, Vector3 a, Vector3 b, int depth )
	{
		if ( depth > 256 ) return null;
		if ( node < 0 )
		{
			int leaf = -node - 1;
			return (uint)leaf < Leafs.Length && (Leafs[leaf].Contents & ContentsSolid) != 0 ? leaf : null;
		}
		if ( node >= Nodes.Length ) return null;
		var n = Nodes[node];
		var plane = Planes[n.Plane];
		float da = Vector3.Dot( plane.Normal, a ) - plane.Distance;
		float db = Vector3.Dot( plane.Normal, b ) - plane.Distance;
		if ( da >= 0 && db >= 0 ) return FirstSolid( n.Front, a, b, depth + 1 );
		if ( da < 0 && db < 0 ) return FirstSolid( n.Back, a, b, depth + 1 );
		var mid = a + (b - a) * (da / (da - db));
		return da >= 0
			? FirstSolid( n.Front, a, mid, depth + 1 ) ?? FirstSolid( n.Back, mid, b, depth + 1 )
			: FirstSolid( n.Back, a, mid, depth + 1 ) ?? FirstSolid( n.Front, mid, b, depth + 1 );
	}

	/// <summary>Whether a solid leaf is filled by a brush with a sky side.</summary>
	bool IsSky( int leaf )
	{
		var l = Leafs[leaf];
		for ( int i = 0; i < l.LeafBrushCount; i++ )
		{
			int index = l.FirstLeafBrush + i;
			if ( index >= LeafBrushes.Length || LeafBrushes[index] >= Brushes.Length ) continue;
			var brush = Brushes[LeafBrushes[index]];
			for ( int s = brush.FirstSide; s < brush.FirstSide + brush.SideCount && s < BrushSides.Length; s++ )
			{
				int info = BrushSides[s].TexInfo;
				if ( info >= 0 && info < TexInfo.Length && (TexInfo[info].Flags & (SurfSky | SurfSky2D)) != 0 ) return true;
			}
		}
		return false;
	}

	/// <summary>Every leaf below a node.</summary>
	public void CollectLeafs( int node, List<int> leafs )
	{
		var stack = new Stack<int>();
		stack.Push( node );
		while ( stack.Count > 0 )
		{
			int n = stack.Pop();
			if ( n < 0 ) { leafs.Add( -n - 1 ); continue; }
			if ( n >= Nodes.Length ) continue;
			stack.Push( Nodes[n].Front );
			stack.Push( Nodes[n].Back );
		}
	}
}
