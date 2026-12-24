using System;
using System.Runtime.InteropServices;
using EyeMount.Formats.Bsp;
using EyeMount.Formats.Mdl;

namespace EyeMount.Loaders;

/// <summary>A static model vertex, for geometry merged into the map (detail models).</summary>
[StructLayout( LayoutKind.Sequential )]
internal struct StaticVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord;
}

internal sealed partial class MapLoader
{
	/// <summary>The first body of a studio model as triangles per material, in model space.</summary>
	sealed record StaticMesh( Material Material, StudioVertex[] Vertices, int[] Indices );

	/// <summary>
	/// Detail models (vbsp's grass and rubble from detail.vbsp) number in the thousands, so instead of one
	/// object each they're merged into one model per 2048-unit cell. They have no collision, as in Source.
	/// Source fades them out with distance; these stay drawn.
	/// </summary>
	void BuildDetailModels( GameObject world )
	{
		if ( bsp.DetailModels.Length == 0 ) return;
		const float cell = 2048;
		var meshes = new Dictionary<string, List<StaticMesh>>( StringComparer.OrdinalIgnoreCase );
		var cells = new Dictionary<(int, int, int), Dictionary<Material, (List<StaticVertex> Vertices, List<int> Indices)>>();
		foreach ( var detail in bsp.DetailModels )
		{
			if ( !meshes.TryGetValue( detail.Model, out var parts ) )
			{
				parts = ReadStaticMesh( detail.Model );
				meshes[detail.Model] = parts;
			}
			if ( parts is null ) continue;
			// A few records hold garbage (NaN angles); Source skips what it can't place too.
			if ( !float.IsFinite( detail.Origin.x + detail.Origin.y + detail.Origin.z + detail.Angles.pitch + detail.Angles.yaw + detail.Angles.roll + detail.Scale )
				|| detail.Scale > 100 ) continue;

			var key = ((int)MathF.Floor( detail.Origin.x / cell ), (int)MathF.Floor( detail.Origin.y / cell ), (int)MathF.Floor( detail.Origin.z / cell ));
			if ( !cells.TryGetValue( key, out var batches ) ) cells[key] = batches = [];
			var rotation = detail.Angles.ToRotation();
			foreach ( var part in parts )
			{
				if ( !batches.TryGetValue( part.Material, out var batch ) ) batches[part.Material] = batch = ([], []);
				int start = batch.Vertices.Count;
				foreach ( var v in part.Vertices )
				{
					var tangent = rotation * new Vector3( v.Tangent.x, v.Tangent.y, v.Tangent.z );
					batch.Vertices.Add( new StaticVertex
					{
						Position = detail.Origin + rotation * (v.Position * detail.Scale),
						Normal = rotation * v.Normal,
						Tangent = new Vector4( tangent, v.Tangent.w ),
						TexCoord = v.Uv,
					} );
				}
				foreach ( int index in part.Indices ) batch.Indices.Add( start + index );
			}
			stats.DetailModels++;
		}

		GameObject parent = null;
		foreach ( var ((x, y, z), batches) in cells )
		{
			var builder = Model.Builder.WithName( $"{RuntimePath}/detail_{x}_{y}_{z}.vmdl" );
			bool any = false;
			foreach ( var (material, batch) in batches )
			{
				if ( batch.Indices.Count < 3 ) continue;
				var mesh = new Mesh( material );
				mesh.CreateVertexBuffer<StaticVertex>( batch.Vertices.Count, batch.Vertices );
				mesh.CreateIndexBuffer( batch.Indices.Count, batch.Indices );
				var min = new Vector3( float.MaxValue );
				var max = new Vector3( float.MinValue );
				foreach ( var v in batch.Vertices ) { min = Vector3.Min( min, v.Position ); max = Vector3.Max( max, v.Position ); }
				mesh.Bounds = new BBox( min, max );
				builder.AddMesh( mesh );
				any = true;
			}
			if ( !any ) continue;
			var model = builder.Create();
			keepAlive.Add( model );
			parent ??= new GameObject( world, true, "detail models" );
			var go = new GameObject( parent, true, $"detail {x} {y} {z}" );
			var renderer = go.Components.Create<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
	}

	/// <summary>Body part 0, model 0 of a studio model, with Source's winding flipped; null if it can't be read.</summary>
	List<StaticMesh> ReadStaticMesh( string sourcePath )
	{
		var path = Content.GameContent.Normalize( sourcePath );
		if ( !path.EndsWith( ".mdl", StringComparison.Ordinal ) ) path += ".mdl";
		try
		{
			var mdlBytes = pak.Read( path );
			var vvdBytes = pak.Read( path[..^4] + ".vvd" );
			var vtxBytes = pak.Read( path[..^4] + ".dx90.vtx" ) ?? pak.Read( path[..^4] + ".vtx" );
			if ( mdlBytes is null || vvdBytes is null || vtxBytes is null )
			{
				Host.Report.Missing( "model", path );
				return null;
			}
			var mdl = MdlFile.Read( mdlBytes );
			var vertices = VvdFile.Read( vvdBytes, mdl.Checksum );
			var vtx = VtxFile.Read( vtxBytes, mdl.Checksum );
			if ( mdl.BodyParts.Count == 0 || vtx.Count == 0 || mdl.BodyParts[0].Models.Count == 0 || vtx[0].Count == 0 ) return null;

			var textures = new Material[mdl.Textures.Count];
			for ( int t = 0; t < textures.Length; t++ )
			{
				var candidate = mdl.MaterialCandidates( t ).FirstOrDefault( c => pak.Exists( MaterialFactory.MaterialPath( c ) ) );
				textures[t] = materials.LoadMaterial( candidate ?? mdl.Textures[t] );
			}
			int Skin( int reference ) => mdl.SkinFamilies.Count > 0 && reference < mdl.SkinFamilies[0].Length ? mdl.SkinFamilies[0][reference] : reference;

			var result = new List<StaticMesh>();
			var subModel = mdl.BodyParts[0].Models[0];
			for ( int k = 0; k < subModel.Meshes.Count && k < vtx[0][0].Count; k++ )
			{
				var studioMesh = subModel.Meshes[k];
				var indices = vtx[0][0][k];
				int first = subModel.VertexIndex + studioMesh.VertexOffset;
				int count = studioMesh.VertexCount;
				if ( indices.Length < 3 || first < 0 || count <= 0 || first + count > vertices.Length ) continue;
				var tris = new int[indices.Length - indices.Length % 3];
				bool valid = true;
				for ( int i = 0; i + 2 < indices.Length; i += 3 )
				{
					tris[i] = indices[i];
					tris[i + 1] = indices[i + 2];
					tris[i + 2] = indices[i + 1];
					valid &= indices[i] < count && indices[i + 1] < count && indices[i + 2] < count && indices[i] >= 0 && indices[i + 1] >= 0 && indices[i + 2] >= 0;
				}
				if ( !valid ) continue;
				int texture = Skin( studioMesh.Material );
				var material = texture >= 0 && texture < textures.Length ? textures[texture] : textures.FirstOrDefault();
				if ( material is null ) continue;
				result.Add( new StaticMesh( material, vertices.AsSpan( first, count ).ToArray(), tris ) );
			}
			return result.Count > 0 ? result : null;
		}
		catch ( Exception e )
		{
			Host.Report.Fail<object>( "detail model", $"{file}:{path}", e.Message, null );
			return null;
		}
	}

	/// <summary>
	/// info_overlay quads (vbsp moves them into the overlay lump): each is projected as a decal the size of its
	/// quad, facing along its basis normal, in the light of the first face it lies on.
	/// </summary>
	void BuildOverlays( GameObject world, SkyboxInfo sky )
	{
		GameObject parent = null;
		foreach ( var overlay in bsp.Overlays )
		{
			try
			{
				if ( overlay.TexInfo < 0 || overlay.TexInfo >= bsp.TexInfo.Length ) continue;
				var texData = bsp.TexInfo[overlay.TexInfo].TexData;
				if ( texData < 0 || texData >= bsp.TexData.Length ) continue;
				var definition = OverlayDefinition( bsp.TexData[texData].Name );
				if ( definition is null ) continue;

				var p0 = overlay.Corner( 0 );
				var p1 = overlay.Corner( 1 );
				var p3 = overlay.Corner( 3 );
				var center = (p0 + overlay.Corner( 1 ) + overlay.Corner( 2 ) + p3) / 4;
				float width = p0.Distance( p3 ), height = p0.Distance( p1 );
				if ( width < 0.5f || height < 0.5f ) continue;

				// Texture v runs from corner 0 to corner 1 (u from 0 to 3); a reversed range reverses the axis.
				// The decal draws v down its own up axis, and its handedness is fixed, so a quad the mapper
				// mirrored shows its texture mirrored.
				var down = (p1 - p0).Normal * MathF.Sign( overlay.V.y - overlay.V.x == 0 ? 1 : overlay.V.y - overlay.V.x );
				var forward = -overlay.Normal.Normal;

				bool inSky = InSkybox( center, sky );
				if ( Elsewhere( inSky ) ) continue;
				parent ??= new GameObject( world, true, "overlays" );
				var go = new GameObject( parent, true, $"info_overlay {System.IO.Path.GetFileName( bsp.TexData[texData].Name )}" );
				go.WorldPosition = inSky ? sky.ToWorld( center ) : center;
				go.WorldRotation = Rotation.LookAt( forward, -down );
				if ( inSky ) go.WorldScale = sky.Scale;
				var decal = go.Components.Create<Decal>();
				decal.Decals = [definition];
				decal.Size = new Vector2( width, height );
				decal.Depth = 8;
				decal.LifeTime = 0;
				int face = overlay.Faces.FirstOrDefault( f => f >= 0 && f < bsp.Faces.Length, -1 );
				if ( face >= 0 ) decal.ColorTint = LightAt( face, center );
				stats.Overlays++;
			}
			catch ( Exception e )
			{
				Host.Report.Fail<object>( "map entity", $"{file}:info_overlay", e.Message, null );
			}
		}
	}

	DecalDefinition OverlayDefinition( string material )
	{
		var key = "overlay:" + material;
		if ( decals.TryGetValue( key, out var cached ) ) return cached;
		DecalDefinition definition = null;
		var (vmt, texture) = materials.BaseTexture( material );
		if ( texture is not null )
		{
			definition = Embed( new DecalDefinition
			{
				ColorTexture = texture,
				Width = 1,
				Height = 1,
				BlendMode = vmt.Shader == "decalmodulate" ? Sandbox.Rendering.DecalBlendMode.Multiply : Sandbox.Rendering.DecalBlendMode.Alpha,
			} );
		}
		else Host.Report.Missing( "overlay", $"{file}:{material}" );
		decals[key] = definition;
		return definition;
	}
}
