using System;
using System.Runtime.InteropServices;
using EyeMount.Formats.Bsp;

namespace EyeMount.Maps;

/// <summary>A brush or displacement vertex: base texture coordinates plus the lightmap atlas coordinates.</summary>
[StructLayout( LayoutKind.Sequential )]
internal struct WorldVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord( 0 )] public Vector2 TexCoord;
	[VertexLayout.TexCoord( 1 )] public Vector2 LightmapUv;
}

/// <summary>Triangles that share one material and lightmap page.</summary>
internal sealed class SurfaceBatch
{
	public readonly string Material;
	public readonly int LightmapPage;
	public readonly List<WorldVertex> Vertices = [];
	public readonly List<int> Indices = [];
	public BBox Bounds;
	bool hasBounds;

	public SurfaceBatch( string material, int page )
	{
		Material = material;
		LightmapPage = page;
	}

	public int Add( WorldVertex v )
	{
		Bounds = hasBounds ? Bounds.AddPoint( v.Position ) : new BBox( v.Position, v.Position );
		hasBounds = true;
		Vertices.Add( v );
		return Vertices.Count - 1;
	}
}

/// <summary>
/// Turns brush faces and displacements into triangle batches grouped by spatial chunk and material, so the
/// renderer can cull a large map piece by piece. Faces that Source doesn't draw (sky, nodraw, tool textures,
/// triggers, hints) are left out.
/// </summary>
internal sealed class WorldGeometry
{
	public const float ChunkSize = 2048;

	readonly BspFile bsp;
	readonly LightmapRect?[] lightmaps;

	/// <summary>Chunk key to its batches, keyed by material and lightmap page.</summary>
	public readonly Dictionary<(int X, int Y, int Z), Dictionary<(string, int), SurfaceBatch>> Chunks = [];

	public int FaceCount { get; private set; }
	public int DisplacementCount { get; private set; }
	public int TriangleCount { get; private set; }

	public WorldGeometry( BspFile bsp, LightmapRect?[] lightmaps )
	{
		this.bsp = bsp;
		this.lightmaps = lightmaps;
	}

	/// <summary>Whether a face is drawn at all, by its surface flags and material.</summary>
	public static bool IsDrawn( BspFile bsp, int faceIndex )
	{
		var face = bsp.Faces[faceIndex];
		if ( face.TexInfo < 0 || face.TexInfo >= bsp.TexInfo.Length ) return false;
		var info = bsp.TexInfo[face.TexInfo];
		const int hidden = BspFile.SurfSky2D | BspFile.SurfSky | BspFile.SurfNoDraw | BspFile.SurfTrigger | BspFile.SurfHint | BspFile.SurfSkip;
		if ( (info.Flags & hidden) != 0 ) return false;
		var name = MaterialName( bsp, face );
		if ( name.StartsWith( "tools/", StringComparison.OrdinalIgnoreCase ) && !name.Equals( "tools/toolsblack", StringComparison.OrdinalIgnoreCase ) )
			return false;
		return true;
	}

	public static string MaterialName( BspFile bsp, in BspFace face )
	{
		if ( face.TexInfo < 0 || face.TexInfo >= bsp.TexInfo.Length ) return "";
		int td = bsp.TexInfo[face.TexInfo].TexData;
		return td >= 0 && td < bsp.TexData.Length ? Content.GameContent.Normalize( bsp.TexData[td].Name ) : "";
	}

	/// <summary>Add faces, transformed by <paramref name="transform"/> (used to shrink-wrap the 3D skybox).</summary>
	public void AddFaces( IEnumerable<int> faces, Func<Vector3, Vector3> transform = null, bool chunked = true )
	{
		foreach ( int f in faces )
		{
			if ( f < 0 || f >= bsp.Faces.Length || !IsDrawn( bsp, f ) ) continue;
			var face = bsp.Faces[f];
			if ( face.DispInfo >= 0 && face.DispInfo < bsp.DispInfos.Length ) AddDisplacement( f, face.DispInfo, transform, chunked );
			else AddPolygon( f, transform, chunked );
		}
	}

	SurfaceBatch Batch( Vector3 center, string material, int page, bool chunked )
	{
		var key = chunked
			? ((int)MathF.Floor( center.x / ChunkSize ), (int)MathF.Floor( center.y / ChunkSize ), (int)MathF.Floor( center.z / ChunkSize ))
			: (0, 0, 0);
		if ( !Chunks.TryGetValue( key, out var batches ) ) Chunks[key] = batches = [];
		if ( !batches.TryGetValue( (material, page), out var batch ) ) batches[(material, page)] = batch = new SurfaceBatch( material, page );
		return batch;
	}

	/// <summary>
	/// Source stores a face's plane number unmasked: it already names the plane of the pair that faces the
	/// face's front, and Side only repeats its low bit. Flipping by Side, as in Quake's format, turns
	/// every face on an odd plane around, and its back is culled.
	/// </summary>
	Vector3 FaceNormal( in BspFace face ) => bsp.Planes[face.Plane].Normal;

	static Vector4 Tangent( in BspTexInfo info, Vector3 normal )
	{
		var s = new Vector3( info.TextureS.x, info.TextureS.y, info.TextureS.z ).Normal;
		var t = new Vector3( info.TextureT.x, info.TextureT.y, info.TextureT.z ).Normal;
		// Texture t runs down the image; the bitangent sign says which way it runs relative to normal x tangent.
		float sign = Vector3.Dot( Vector3.Cross( normal, s ), t ) < 0 ? 1 : -1;
		return new Vector4( s, sign );
	}

	Vector2 TexCoord( in BspTexInfo info, Vector3 p )
	{
		var td = info.TexData >= 0 && info.TexData < bsp.TexData.Length ? bsp.TexData[info.TexData] : default;
		float w = td.Width > 0 ? td.Width : 1, h = td.Height > 0 ? td.Height : 1;
		float u = Vector3.Dot( p, new Vector3( info.TextureS.x, info.TextureS.y, info.TextureS.z ) ) + info.TextureS.w;
		float v = Vector3.Dot( p, new Vector3( info.TextureT.x, info.TextureT.y, info.TextureT.z ) ) + info.TextureT.w;
		return new Vector2( u / w, v / h );
	}

	void AddPolygon( int faceIndex, Func<Vector3, Vector3> transform, bool chunked )
	{
		var face = bsp.Faces[faceIndex];
		var points = bsp.FaceVertices( face );
		if ( points.Length < 3 ) return;
		var info = bsp.TexInfo[face.TexInfo];
		var normal = FaceNormal( face );
		var tangent = Tangent( info, normal );
		var rect = lightmaps[faceIndex];

		var center = Vector3.Zero;
		foreach ( var p in points ) center += p;
		center /= points.Length;
		var batch = Batch( transform?.Invoke( center ) ?? center, MaterialName( bsp, face ), rect?.Page ?? -1, chunked );

		int first = -1;
		var indices = new int[points.Length];
		for ( int i = 0; i < points.Length; i++ )
		{
			var p = points[i];
			indices[i] = batch.Add( new WorldVertex
			{
				Position = transform?.Invoke( p ) ?? p,
				Normal = normal,
				Tangent = tangent,
				TexCoord = TexCoord( info, p ),
				LightmapUv = rect is { } r ? LightmapAtlas.Uv( info, face, r, p ) : default,
			} );
			if ( first < 0 ) first = indices[i];
		}

		// Fan triangulation, wound so the front face is the plane's side.
		for ( int i = 1; i + 1 < points.Length; i++ )
			AddTriangle( batch, indices[0], indices[i], indices[i + 1], points[0], points[i], points[i + 1], normal );
		FaceCount++;
	}

	void AddTriangle( SurfaceBatch batch, int a, int b, int c, Vector3 pa, Vector3 pb, Vector3 pc, Vector3 front )
	{
		var n = Vector3.Cross( pb - pa, pc - pa );
		if ( n.LengthSquared < 1e-10f ) return;
		if ( Vector3.Dot( n, front ) > 0 ) { batch.Indices.Add( a ); batch.Indices.Add( b ); batch.Indices.Add( c ); }
		else { batch.Indices.Add( a ); batch.Indices.Add( c ); batch.Indices.Add( b ); }
		TriangleCount++;
	}

	/// <summary>Rebuild a displacement from its base quad, power and per-vertex offsets.</summary>
	void AddDisplacement( int faceIndex, int dispIndex, Func<Vector3, Vector3> transform, bool chunked )
	{
		var disp = bsp.DispInfos[dispIndex];
		var face = bsp.Faces[faceIndex];
		var corners = bsp.FaceVertices( face );
		if ( corners.Length != 4 || disp.Power < 1 || disp.Power > 4 ) return;
		int n = (1 << disp.Power) + 1;
		if ( disp.FirstVertex < 0 || disp.FirstVertex + n * n > bsp.DispVertices.Length ) return;

		// The corner nearest the start position is corner 0.
		int start = 0;
		float best = float.MaxValue;
		for ( int i = 0; i < 4; i++ )
		{
			float dist = (corners[i] - disp.StartPosition).LengthSquared;
			if ( dist < best ) { best = dist; start = i; }
		}
		var c = new Vector3[4];
		for ( int i = 0; i < 4; i++ ) c[i] = corners[(start + i) % 4];

		var info = bsp.TexInfo[face.TexInfo];
		var faceNormal = FaceNormal( face );
		var tangent = Tangent( info, faceNormal );
		var rect = lightmaps[faceIndex];

		var flat = new Vector3[n * n];
		var pos = new Vector3[n * n];
		for ( int row = 0; row < n; row++ )
		{
			float t = row / (float)(n - 1);
			var left = Vector3.Lerp( c[0], c[1], t );
			var right = Vector3.Lerp( c[3], c[2], t );
			for ( int col = 0; col < n; col++ )
			{
				int i = row * n + col;
				var dv = bsp.DispVertices[disp.FirstVertex + i];
				flat[i] = Vector3.Lerp( left, right, col / (float)(n - 1) );
				pos[i] = flat[i] + dv.Offset * dv.Distance;
			}
		}

		var tris = Tessellate( n );

		// Smooth normals from the displaced surface, oriented to the base face's front.
		var normals = new Vector3[n * n];
		foreach ( var (a, b, d) in tris )
		{
			var tn = Vector3.Cross( pos[b] - pos[a], pos[d] - pos[a] );
			if ( Vector3.Dot( Vector3.Cross( flat[b] - flat[a], flat[d] - flat[a] ), faceNormal ) < 0 ) tn = -tn;
			normals[a] += tn; normals[b] += tn; normals[d] += tn;
		}

		var center = Vector3.Zero;
		foreach ( var p in pos ) center += p;
		center /= pos.Length;
		var batch = Batch( transform?.Invoke( center ) ?? center, MaterialName( bsp, face ), rect?.Page ?? -1, chunked );

		var map = new int[n * n];
		for ( int i = 0; i < n * n; i++ )
		{
			var normal = normals[i].LengthSquared > 1e-12f ? normals[i].Normal : faceNormal;
			map[i] = batch.Add( new WorldVertex
			{
				Position = transform?.Invoke( pos[i] ) ?? pos[i],
				Normal = normal,
				Tangent = tangent,
				TexCoord = TexCoord( info, flat[i] ),
				LightmapUv = rect is { } r ? LightmapAtlas.Uv( info, face, r, flat[i] ) : default,
			} );
		}
		foreach ( var (a, b, d) in tris )
		{
			// Wind by the flat triangle so folded displacements stay consistent.
			if ( Vector3.Dot( Vector3.Cross( flat[b] - flat[a], flat[d] - flat[a] ), faceNormal ) > 0 )
			{ batch.Indices.Add( map[a] ); batch.Indices.Add( map[b] ); batch.Indices.Add( map[d] ); }
			else { batch.Indices.Add( map[a] ); batch.Indices.Add( map[d] ); batch.Indices.Add( map[b] ); }
			TriangleCount++;
		}
		DisplacementCount++;
	}

	/// <summary>Displaced triangles for collision, in world space.</summary>
	public static void DisplacementCollision( BspFile bsp, int faceIndex, List<Vector3> vertices, List<int> indices )
	{
		var face = bsp.Faces[faceIndex];
		if ( face.DispInfo < 0 || face.DispInfo >= bsp.DispInfos.Length ) return;
		var disp = bsp.DispInfos[face.DispInfo];
		if ( !disp.Solid ) return;
		var corners = bsp.FaceVertices( face );
		if ( corners.Length != 4 || disp.Power < 1 || disp.Power > 4 ) return;
		int n = (1 << disp.Power) + 1;
		if ( disp.FirstVertex < 0 || disp.FirstVertex + n * n > bsp.DispVertices.Length ) return;
		int start = 0;
		float best = float.MaxValue;
		for ( int i = 0; i < 4; i++ )
		{
			float dist = (corners[i] - disp.StartPosition).LengthSquared;
			if ( dist < best ) { best = dist; start = i; }
		}
		int baseIndex = vertices.Count;
		for ( int row = 0; row < n; row++ )
		{
			float t = row / (float)(n - 1);
			var left = Vector3.Lerp( corners[start], corners[(start + 1) % 4], t );
			var right = Vector3.Lerp( corners[(start + 3) % 4], corners[(start + 2) % 4], t );
			for ( int col = 0; col < n; col++ )
			{
				var dv = bsp.DispVertices[disp.FirstVertex + row * n + col];
				vertices.Add( Vector3.Lerp( left, right, col / (float)(n - 1) ) + dv.Offset * dv.Distance );
			}
		}
		// Collision meshes only stop what comes at their front, so the triangles are wound, and split, as they're drawn.
		var across = corners[(start + 3) % 4] - corners[start];
		var along = corners[(start + 1) % 4] - corners[start];
		bool flip = Vector3.Dot( Vector3.Cross( along, across ), bsp.Planes[face.Plane].Normal ) < 0;
		foreach ( var (a, b, d) in Tessellate( n ) )
		{
			indices.Add( baseIndex + a );
			indices.Add( baseIndex + (flip ? d : b) );
			indices.Add( baseIndex + (flip ? b : d) );
		}
	}

	/// <summary>A displacement grid's triangles, in the alternating pattern Source tessellates them with.</summary>
	static List<(int A, int B, int C)> Tessellate( int n )
	{
		var tris = new List<(int, int, int)>( (n - 1) * (n - 1) * 2 );
		for ( int row = 0; row < n - 1; row++ )
		{
			for ( int col = 0; col < n - 1; col++ )
			{
				int a = row * n + col, b = a + 1, d = a + n, e = d + 1;
				if ( (a % 2) == 1 ) { tris.Add( (a, d, b) ); tris.Add( (b, d, e) ); }
				else { tris.Add( (a, d, e) ); tris.Add( (a, e, b) ); }
			}
		}
		return tris;
	}
}
