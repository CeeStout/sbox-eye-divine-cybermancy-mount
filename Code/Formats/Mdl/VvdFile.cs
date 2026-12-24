using System;

namespace EyeMount.Formats.Mdl;

/// <summary>One studio vertex with up to three bone weights.</summary>
public struct StudioVertex
{
	public Vector3 Position;
	public Vector3 Normal;
	public Vector2 Uv;
	public Vector4 Tangent;
	public byte BoneCount;
	public byte Bone0, Bone1, Bone2;
	public float Weight0, Weight1, Weight2;
}

/// <summary>
/// A .vvd vertex file. Returns the LOD 0 vertex array, applying the fixup table the way the engine does
/// when a model was compiled with LOD-specific vertices.
/// </summary>
public static class VvdFile
{
	public static StudioVertex[] Read( byte[] bytes, int expectedChecksum, int lod = 0 )
	{
		var d = new BinarySpan( bytes );
		if ( bytes.Length < 64 || d.U8( 0 ) != 'I' || d.U8( 1 ) != 'D' || d.U8( 2 ) != 'S' || d.U8( 3 ) != 'V' )
			throw new InvalidDataException( "Not a VVD file" );
		if ( d.S32( 4 ) != 4 ) throw new NotSupportedException( $"VVD version {d.S32( 4 )} is not supported" );
		if ( expectedChecksum != 0 && d.S32( 8 ) != expectedChecksum ) throw new InvalidDataException( "VVD checksum doesn't match the MDL" );

		int numLods = d.S32( 12 );
		lod = Math.Clamp( lod, 0, Math.Max( 0, numLods - 1 ) );
		int lodVertices = d.S32( 16 + lod * 4 );
		int numFixups = d.S32( 48 );
		int fixupStart = d.S32( 52 );
		int vertexStart = d.S32( 56 );
		int tangentStart = d.S32( 60 );

		var source = new List<int>( lodVertices );
		if ( numFixups > 0 )
		{
			for ( int i = 0; i < numFixups; i++ )
			{
				int o = fixupStart + i * 12;
				int fixupLod = d.S32( o );
				int sourceId = d.S32( o + 4 );
				int count = d.S32( o + 8 );
				if ( fixupLod < lod ) continue;
				for ( int v = 0; v < count; v++ ) source.Add( sourceId + v );
			}
		}
		else
		{
			for ( int v = 0; v < lodVertices; v++ ) source.Add( v );
		}

		bool hasTangents = tangentStart > 0 && tangentStart < bytes.Length;
		var result = new StudioVertex[source.Count];
		for ( int i = 0; i < source.Count; i++ )
		{
			int id = source[i];
			int o = vertexStart + id * 48;
			var v = new StudioVertex
			{
				Weight0 = d.F32( o ),
				Weight1 = d.F32( o + 4 ),
				Weight2 = d.F32( o + 8 ),
				Bone0 = d.U8( o + 12 ),
				Bone1 = d.U8( o + 13 ),
				Bone2 = d.U8( o + 14 ),
				BoneCount = d.U8( o + 15 ),
				Position = d.Vec3( o + 16 ),
				Normal = d.Vec3( o + 28 ),
				Uv = d.Vec2( o + 40 ),
			};
			v.Tangent = hasTangents && d.InRange( tangentStart + id * 16, 16 ) ? d.Vec4( tangentStart + id * 16 ) : new Vector4( 1, 0, 0, 1 );
			result[i] = v;
		}
		return result;
	}
}

/// <summary>One drawable triangle list of a VTX mesh, as indices into the model's vertex array.</summary>
public sealed record VtxMesh( int[] Indices );

/// <summary>
/// A .vtx optimized model (version 7): per body part, per model, per LOD, per mesh, triangle lists that
/// index the mesh's vertices. Strip groups are flattened to triangle lists; tristrips are unrolled.
/// </summary>
public static class VtxFile
{
	/// <summary>[bodypart][model][mesh] → triangle indices into the mesh's vertices (origMeshVertID).</summary>
	public static List<List<List<int[]>>> Read( byte[] bytes, int expectedChecksum, int lod = 0 )
	{
		var d = new BinarySpan( bytes );
		int version = d.S32( 0 );
		if ( version != 7 && version != 6 ) throw new NotSupportedException( $"VTX version {version} is not supported" );
		if ( expectedChecksum != 0 && d.S32( 16 ) != expectedChecksum ) throw new InvalidDataException( "VTX checksum doesn't match the MDL" );

		// Strip group headers grew two fields in later branches; E.Y.E. (2007) uses the 25-byte layout.
		const int stripGroupSize = 25;
		const int stripSize = 27;
		const int vertexSize = 9;

		int numBodyParts = d.S32( 28 );
		int bodyPartOffset = d.S32( 32 );
		var result = new List<List<List<int[]>>>();
		for ( int bp = 0; bp < numBodyParts; bp++ )
		{
			int bpo = bodyPartOffset + bp * 8;
			int numModels = d.S32( bpo );
			int modelOffset = bpo + d.S32( bpo + 4 );
			var models = new List<List<int[]>>();
			for ( int m = 0; m < numModels; m++ )
			{
				int mo = modelOffset + m * 8;
				int numLods = d.S32( mo );
				int lodOffset = mo + d.S32( mo + 4 );
				var meshes = new List<int[]>();
				if ( numLods > 0 )
				{
					int lo = lodOffset + Math.Clamp( lod, 0, numLods - 1 ) * 12;
					int numMeshes = d.S32( lo );
					int meshOffset = lo + d.S32( lo + 4 );
					for ( int k = 0; k < numMeshes; k++ )
					{
						int me = meshOffset + k * 9;
						int numStripGroups = d.S32( me );
						int sgOffset = me + d.S32( me + 4 );
						var indices = new List<int>();
						for ( int g = 0; g < numStripGroups; g++ )
						{
							int sg = sgOffset + g * stripGroupSize;
							int numVerts = d.S32( sg );
							int vertOffset = sg + d.S32( sg + 4 );
							int numIndices = d.S32( sg + 8 );
							int indexOffset = sg + d.S32( sg + 12 );
							int numStrips = d.S32( sg + 16 );
							int stripOffset = sg + d.S32( sg + 20 );

							var vertexIds = new int[numVerts];
							for ( int v = 0; v < numVerts; v++ ) vertexIds[v] = d.U16( vertOffset + v * vertexSize + 4 );

							int Vertex( int i ) => vertexIds[d.U16( indexOffset + i * 2 )];

							for ( int s = 0; s < numStrips; s++ )
							{
								int st = stripOffset + s * stripSize;
								int sIndices = d.S32( st );
								int sIndexOffset = d.S32( st + 4 );
								int flags = d.U8( st + 18 );
								if ( (flags & 2) != 0 )
								{
									for ( int i = 0; i + 2 < sIndices; i++ )
									{
										int a = Vertex( sIndexOffset + i ), b = Vertex( sIndexOffset + i + 1 ), c = Vertex( sIndexOffset + i + 2 );
										if ( a == b || b == c || a == c ) continue;
										if ( (i & 1) == 0 ) { indices.Add( a ); indices.Add( b ); indices.Add( c ); }
										else { indices.Add( b ); indices.Add( a ); indices.Add( c ); }
									}
								}
								else
								{
									for ( int i = 0; i + 2 < sIndices; i += 3 )
									{
										indices.Add( Vertex( sIndexOffset + i ) );
										indices.Add( Vertex( sIndexOffset + i + 1 ) );
										indices.Add( Vertex( sIndexOffset + i + 2 ) );
									}
								}
							}
							if ( numStrips == 0 )
								for ( int i = 0; i + 2 < numIndices; i += 3 )
								{
									indices.Add( Vertex( i ) ); indices.Add( Vertex( i + 1 ) ); indices.Add( Vertex( i + 2 ) );
								}
						}
						meshes.Add( indices.ToArray() );
					}
				}
				models.Add( meshes );
			}
			result.Add( models );
		}
		return result;
	}
}
