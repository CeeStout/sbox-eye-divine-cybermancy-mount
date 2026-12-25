using System;
using EyeMount.Content;
using EyeMount.Formats.Bsp;
using EyeMount.Maps;

namespace EyeMount.Loaders;

/// <summary>
/// Builds an s&amp;box scene from a Source map: world brushes and displacements with their baked lightmaps,
/// brush entities, static props, collision, the 2D and 3D skybox, fog, lights and spawn points.
/// Map-specific content from the BSP's pakfile is read from memory and used only by this map.
/// </summary>
internal sealed partial class MapLoader : SceneLoader<EyeGameMount>
{
	readonly string file;

	// Everything built for the scene stays referenced while the scene is alive: the scene file refers to
	// runtime models by name, and they are only resolvable while something holds them.
	readonly List<object> keepAlive = [];

	BspFile bsp;
	PakContent pak;
	MaterialFactory materials;
	LightmapAtlas atlas;
	readonly Dictionary<(string, int), Material> surfaceMaterials = [];
	MapStats stats;

	/// <summary>
	/// True for the scene of the map's 3D skybox alone (maps/x_skybox.bsp.scene): the area around its sky_camera,
	/// at its own small scale. The map shows it through a <see cref="Skybox3D"/>, as Source draws it behind the
	/// world, with the sky_camera's own fog rather than the world's.
	/// </summary>
	readonly bool skyboxOnly;

	public MapLoader( string file, bool skyboxOnly = false )
	{
		this.file = file;
		this.skyboxOnly = skyboxOnly;
	}

	/// <summary>The path the map's 3D skybox scene is registered at.</summary>
	internal static string SkyboxScenePath( string bspPath ) => bspPath[..^4] + "_skybox.bsp";

	public override string Title => skyboxOnly ? $"{MapName} (3D skybox)" : MapName;

	string MapName => System.IO.Path.GetFileNameWithoutExtension( file );

	/// <summary>
	/// The game's own map picture (materials/vgui/maps/menu_thumb_{map}.vmt, a 128x128 image its menus show).
	/// Maps without one borrow their location's: tm_ and cm_cu_ maps share the br_ map's, cm_ maps the cc_ map's.
	/// </summary>
	protected override Texture GetThumbnail()
	{
		if ( Host?.Materials is not { } factory ) return null;
		var name = MapName.ToLowerInvariant();
		if ( name.StartsWith( "zx" ) ) name = name[2..];
		var candidates = new List<string> { name };
		foreach ( var prefix in new[] { "tm_", "cm_cu_", "br_" } )
			if ( name.StartsWith( prefix ) ) candidates.Add( "br_" + name[prefix.Length..] );
		if ( name.StartsWith( "cm_" ) ) candidates.Add( "cc_" + name[3..] );
		foreach ( var candidate in candidates )
		{
			var (_, texture) = factory.BaseTexture( $"vgui/maps/menu_thumb_{candidate}" );
			if ( texture is { IsError: false } ) return texture;
		}
		return ShippedThumbnail();
	}

	/// <summary>
	/// For maps the game has no menu picture for (cc_point's material names a texture it doesn't ship), the
	/// picture s&amp;box's mount_generatethumb took, kept in the repository in the official mounts' layout
	/// (Mounts/eye/thumbs/maps/). Official mounts get those compiled; this build copies them into the mount's
	/// Assets folder, which s&amp;box mounts for an installed mount.
	/// </summary>
	Texture ShippedThumbnail()
	{
		var file = $"eye_thumbs/{RelativePath}.png";
		if ( !FileSystem.Mounted.FileExists( file ) ) return null;
		var texture = Texture.Load( FileSystem.Mounted, file );
		return texture is { IsError: false } ? texture : null;
	}

	/// <summary>
	/// Prefix for the models, materials and textures built for this map. They live only in memory, so they're
	/// named outside mount:// on purpose: the engine resolves a mount:// name by asking the mount's file table
	/// first, which doesn't have them, and warns once per resource when the scene is deserialized.
	/// </summary>
	string RuntimePath => $"eye_runtime/{System.IO.Path.ChangeExtension( file, null )}{(skyboxOnly ? "_skybox" : "")}";

	protected override void BuildScene()
	{
		OnSceneUnloaded();
		var timer = System.Diagnostics.Stopwatch.StartNew();
		stats = new MapStats();
		try
		{
			var bytes = Host.Content.Read( file ) ?? throw new FileNotFoundException( file );
			bsp = BspFile.Read( bytes );
			pak = new PakContent( bsp.PakFile, Host.Content );
			materials = new MaterialFactory( Host, pak );
			var entities = BspEntity.Parse( bsp.EntityText );
			stats.Phase( "parse", timer );

			var sky = SkyboxArea( entities );
			skyInfo = sky;
			BuildLightmaps( entities );
			stats.Phase( "lightmaps", timer );
			if ( skyboxOnly )
			{
				BuildSkyboxScene( entities, sky );
				stats.Phase( "skybox", timer );
				Log.Info( $"[eye] 3D skybox {file}: {stats.SkyboxFaces} faces, {stats.StaticProps + stats.Props} props in {timer.Elapsed.TotalMilliseconds:0} ms" );
				return;
			}
			var world = new GameObject( true, "worldspawn" );
			waterLod = entities.Any( e => e.ClassName == "water_lod_control" );
			BuildWorld( world, sky );
			stats.Phase( "world", timer );
			BuildWorldCollision( world );
			stats.Phase( "collision", timer );
			var logic = world.Components.Create<EyeMount.Entities.EyeMapLogic>();
			logic.WaterRenderers = waterRenderers.ToList();
			waterRenderers.Clear();
			foreach ( var entity in entities )
			{
				if ( entity.ClassName == "info_node" ) logic.GroundNodes.Add( entity.Origin );
				if ( entity.ClassName == "info_node_air" ) logic.AirNodes.Add( entity.Origin + Vector3.Up * entity.GetFloat( "nodeheight" ) );
			}
			BuildBrushEntities( world, entities );
			BuildStaticProps( world, sky );
			BuildVisibility( world, entities );
			stats.Phase( "props", timer );
			BuildEntities( world, entities, sky );
			tokens = null;
			BuildSky( world, entities );
			AddSkybox3D( world, entities, sky );
			stats.Phase( "entities", timer );
			BuildAmbient( world );
			AddTonemapping( world );
			logic.InitialLights = world.GetComponentsInChildren<Light>( true )
				.Where( light => light.Enabled && light is PointLight or SpotLight ).ToList();
			stats.Phase( "ambient", timer );

			Host.Report.Success( "map" );
			Host.Report.Time( "map", timer.Elapsed.TotalMilliseconds );
			Log.Info( $"[eye] map {file}: {stats} in {timer.Elapsed.TotalMilliseconds:0} ms" );
		}
		catch ( Exception e )
		{
			Host.Report.Fail<object>( "map", file, e.Message, null );
			Log.Warning( e, $"[eye] map {file} failed: {e.Message}" );
			throw;
		}
		finally
		{
			// The parsed file and CPU-side lightmaps aren't needed once the scene is built.
			bsp = null;
			atlas = null;
			lightmapRects = null;
		}
	}

	protected override void OnSceneUnloaded()
	{
		keepAlive.Clear();
		grades.Clear();
		surfaceMaterials.Clear();
		sprites.Clear();
		decals.Clear();
		ropeMaterials.Clear();
		materials?.Clear();
		materials = null;
		pak = null;
	}

	protected override void OnShutdown() => OnSceneUnloaded();

	/// <summary>Faces, leaf area and transform of the 3D skybox, when the map has a sky_camera.</summary>
	sealed class SkyboxInfo
	{
		public int Area = -1;
		public Vector3 Origin;
		public float Scale = 16;
		public readonly HashSet<int> Faces = [];
		public BspEntity Camera;
		/// <summary>Where sky_camera content goes. The skybox scene keeps it where it is, at its own scale.</summary>
		public Vector3 ToWorld( Vector3 p ) => (p - Origin) * Scale;
	}

	SkyboxInfo skyInfo;

	/// <summary>
	/// Whether something in (or out of) the 3D skybox area belongs to another scene: the map leaves its 3D skybox
	/// to the skybox scene, and the skybox scene has nothing else.
	/// </summary>
	bool Elsewhere( bool inSky ) => skyboxOnly ? !inSky : inSky && skyInfo is { Area: >= 0 };

	SkyboxInfo SkyboxArea( List<BspEntity> entities )
	{
		var info = new SkyboxInfo();
		var camera = entities.FirstOrDefault( e => e.ClassName == "sky_camera" );
		if ( camera is null || bsp.Models.Length == 0 ) return info;
		info.Camera = camera;
		info.Origin = camera.Origin;
		info.Scale = Math.Max( 1, camera.GetFloat( "scale", 16 ) );
		int leaf = bsp.FindLeaf( info.Origin, bsp.Models[0].HeadNode );
		if ( leaf < 0 ) return info;
		info.Area = bsp.Leafs[leaf].Area;
		// The skybox scene is the area as built, untransformed; the map's Skybox3D scales and moves it.
		if ( skyboxOnly ) { info.Origin = Vector3.Zero; info.Scale = 1; }

		foreach ( var l in bsp.Leafs )
		{
			if ( l.Area != info.Area ) continue;
			for ( int i = 0; i < l.LeafFaceCount; i++ )
			{
				int index = l.FirstLeafFace + i;
				if ( index < bsp.LeafFaces.Length ) info.Faces.Add( bsp.LeafFaces[index] );
			}
		}
		// Displacements aren't in leaf face lists: place them by the centre of their base face.
		var world = bsp.Models[0];
		for ( int f = world.FirstFace; f < world.FirstFace + world.FaceCount && f < bsp.Faces.Length; f++ )
		{
			if ( bsp.Faces[f].DispInfo < 0 ) continue;
			var corners = bsp.FaceVertices( bsp.Faces[f] );
			if ( corners.Length == 0 ) continue;
			var center = corners.Aggregate( Vector3.Zero, ( a, b ) => a + b ) / corners.Length;
			int dl = bsp.FindLeaf( center, world.HeadNode );
			if ( dl >= 0 && bsp.Leafs[dl].Area == info.Area ) info.Faces.Add( f );
		}
		return info;
	}

	LightmapRect?[] lightmapRects;

	void BuildLightmaps( List<BspEntity> entities )
	{
		atlas = new LightmapAtlas();
		bool Lit( int f ) => WorldGeometry.IsDrawn( bsp, f ) && (bsp.TexInfo[bsp.Faces[f].TexInfo].Flags & BspFile.SurfNoLight) == 0;
		// The skybox scene packs only its own faces, exposed as the whole map is so it matches the world.
		lightmapRects = skyboxOnly
			? atlas.Build( bsp, f => Lit( f ) && skyInfo.Faces.Contains( f ), bsp.HdrLighting ? ExposureLimits( entities ) : null, Lit )
			: atlas.Build( bsp, Lit, bsp.HdrLighting ? ExposureLimits( entities ) : null );
		stats.Exposure = atlas.Exposure;
		atlas.Upload( $"{RuntimePath}/{MapName}" );
		foreach ( var t in atlas.Textures ) keepAlive.Add( t );
		stats.LightmapPages = atlas.PageCount;
	}

	/// <summary>
	/// The auto-exposure range the map asks for: env_tonemap_controller is driven by outputs such as
	/// "tonemap,SetAutoExposureMin,.3" from a logic_auto when the map starts, otherwise Source's defaults of 0.5 to 2.
	/// </summary>
	static (float Min, float Max) ExposureLimits( List<BspEntity> entities )
	{
		float min = 0.5f, max = 2f;
		var controllers = entities.Where( e => e.ClassName == "env_tonemap_controller" ).Select( e => e.Get( "targetname" ) )
			.Where( n => !string.IsNullOrEmpty( n ) ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		foreach ( var entity in entities )
		{
			foreach ( var (key, value) in entity.Pairs )
			{
				// Only what fires as the map starts; triggers change exposure later, for one area.
				if ( !key.Equals( "OnMapSpawn", StringComparison.OrdinalIgnoreCase ) && !key.Equals( "OnNewGame", StringComparison.OrdinalIgnoreCase ) ) continue;
				var parts = value.Split( (char)0x1b ) is { Length: > 2 } esc ? esc : value.Split( ',' );
				if ( parts.Length < 3 || !controllers.Contains( parts[0].Trim() ) ) continue;
				if ( !float.TryParse( parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) || v <= 0 ) continue;
				if ( parts[1].Equals( "SetAutoExposureMin", StringComparison.OrdinalIgnoreCase ) ) min = v;
				else if ( parts[1].Equals( "SetAutoExposureMax", StringComparison.OrdinalIgnoreCase ) ) max = v;
			}
		}
		if ( max < min ) (min, max) = (max, min);
		return (Math.Max( min, 0.05f ), Math.Max( max, 0.05f ));
	}

	void BuildWorld( GameObject world, SkyboxInfo sky )
	{
		var model = bsp.Models[0];
		var rects = lightmapRects;
		var geometry = new WorldGeometry( bsp, rects );
		var faces = Enumerable.Range( model.FirstFace, model.FaceCount ).Where( f => sky.Faces.Contains( f ) == skyboxOnly );
		geometry.AddFaces( faces );
		if ( skyboxOnly ) stats.SkyboxFaces = geometry.FaceCount + geometry.DisplacementCount;
		stats.Faces += geometry.FaceCount;
		stats.Displacements += geometry.DisplacementCount;
		stats.Triangles += geometry.TriangleCount;

		var root = new GameObject( world, true, "world" ) { };
		root.Tags.Add( "world" );
		foreach ( var (key, batches) in geometry.Chunks )
		{
			// With water_lod_control, water gets its own renderer per chunk so it can fade to cheap water by distance.
			var water = waterLod ? batches.Values.Where( b => IsWater( b.Material ) ).ToList() : [];
			var renderModel = BuildRenderModel( $"{RuntimePath}/world_{key.X}_{key.Y}_{key.Z}.vmdl", batches.Values.Except( water ) );
			if ( renderModel is not null )
			{
				var chunk = new GameObject( root, true, $"chunk {key.X} {key.Y} {key.Z}" );
				chunk.Tags.Add( "world" );
				chunk.Components.Create<ModelRenderer>().Model = renderModel;
				stats.Chunks++;
			}
			if ( water.Count == 0 ) continue;
			var waterModel = BuildRenderModel( $"{RuntimePath}/water_{key.X}_{key.Y}_{key.Z}.vmdl", water, lodWater: true );
			if ( waterModel is null ) continue;
			var surface = new GameObject( root, true, $"water {key.X} {key.Y} {key.Z}" );
			surface.Tags.Add( "world" );
			var waterRenderer = surface.Components.Create<ModelRenderer>();
			waterRenderer.Model = waterModel;
			waterRenderer.Tint = Color.White.WithAlpha( MaterialFactory.WaterOpacity );
			waterRenderers.Add( waterRenderer );
		}
	}

	bool waterLod;
	readonly List<ModelRenderer> waterRenderers = [];

	bool IsWater( string material ) => materials.GetVmt( material ) is { } vmt && MaterialFactory.Classify( vmt.Shader ) == ShaderClass.Water;

	Model BuildRenderModel( string name, IEnumerable<SurfaceBatch> batches, bool lodWater = false )
	{
		var builder = Model.Builder.WithName( name );
		bool any = false;
		BBox bounds = default;
		foreach ( var batch in batches )
		{
			if ( batch.Indices.Count < 3 ) continue;
			var mesh = new Mesh( lodWater ? LodWaterMaterial( batch.Material, batch.LightmapPage ) : SurfaceMaterial( batch.Material, batch.LightmapPage ) );
			mesh.CreateVertexBuffer<WorldVertex>( batch.Vertices.Count, batch.Vertices );
			mesh.CreateIndexBuffer( batch.Indices.Count, batch.Indices );
			mesh.Bounds = batch.Bounds;
			builder.AddMesh( mesh );
			bounds = any ? bounds.AddBBox( batch.Bounds ) : batch.Bounds;
			any = true;
		}
		if ( !any ) return null;
		builder.WithViewBounds( bounds );
		var model = builder.Create();
		keepAlive.Add( model );
		return model;
	}

	/// <summary>
	/// The material for a brush surface. Lightmapped surfaces get a copy of the shared material that shows the
	/// baked light: it emits its own colour times the lightmap page, on the second UV set. Its occlusion is black,
	/// which takes away the scene's ambient light and probes (the lightmap has both) but leaves the lights that
	/// aren't baked: flashlights, muzzle flashes and the map's switchable lights reach the world as they should.
	/// </summary>
	Material SurfaceMaterial( string name, int page )
	{
		if ( surfaceMaterials.TryGetValue( (name, page), out var cached ) ) return cached;
		var baseMaterial = materials.LoadMaterial( name );
		var material = baseMaterial;
		var vmt = materials.GetVmt( name );
		bool glows = vmt is not null && vmt.GetBool( "$selfillum" );
		var kind = vmt is null ? ShaderClass.Unsupported : MaterialFactory.Classify( vmt.Shader );
		// Screens, signs and glowing additive surfaces aren't lit at all, though the compiler gave them lightmaps.
		bool ownLight = kind == ShaderClass.Unlit || glows && vmt.GetBool( "$additive" );
		if ( page >= 0 && page < atlas.Textures.Count && baseMaterial is not null && !ownLight )
		{
			material = baseMaterial.CreateCopy( $"{RuntimePath}/{name}_lm{page}" );
			material.SetFeature( "F_SECONDARY_UV", 1 );
			if ( kind == ShaderClass.Lit && !glows )
			{
				material.SetFeature( "F_DETAIL_TEXTURE", 0 );
				material.SetFeature( "F_SELF_ILLUM", 1 );
				material.Set( "SelfIllumMask", atlas.Textures[page] );
				material.Set( "SelfIllumBrightness", MathF.Log2( LightmapAtlas.Mod2X ) );
				material.Set( "SelfIllumScale", 1f );
				material.Set( "SelfIllumAlbedoFactor", 1f );
				material.Set( "UseSecondaryUvForSelfIllum", true );
				material.Set( "AmbientOcclusion", Texture.Black );
				// Matte: the lightmap has no reflections, and Source added none from its lights.
				material.Set( "RoughnessScaleFactor", 0f );
			}
			else
			{
				// Self-illuminated surfaces and water already use the emission: the page is a Mod2X detail
				// texture over an unlit copy instead.
				material.SetFeature( "F_DETAIL_TEXTURE", 1 );
				material.SetFeature( "F_UNLIT", 1 );
				material.Set( "Detail", atlas.Textures[page] );
				material.Set( "DetailBlendToFull", 1f );
				material.Set( "DetailBlendFactor", 1f );
				material.Set( "DetailTexCoordScale", Vector2.One );
				material.Set( "DetailTexCoordOffset", Vector2.Zero );
				material.Set( "DetailTexCoordRotation", 0f );
				material.Set( "UseSecondaryUvForDetailTexture", true );
			}
			keepAlive.Add( material );
		}
		surfaceMaterials[(name, page)] = material;
		return material;
	}

	/// <summary>A water material at full opacity: its renderer's tint alpha sets the near opacity instead.</summary>
	Material LodWaterMaterial( string name, int page )
	{
		var key = ("lodwater:" + name, page);
		if ( surfaceMaterials.TryGetValue( key, out var cached ) ) return cached;
		var source = SurfaceMaterial( name, page );
		var material = source?.CreateCopy( $"{RuntimePath}/{name}_lodwater{page}" );
		if ( material is not null )
		{
			material.Set( "OpacityScale", 1f );
			keepAlive.Add( material );
		}
		surfaceMaterials[key] = material;
		return material;
	}

	void BuildWorldCollision( GameObject world )
	{
		var hulls = new Dictionary<BrushCollision.Barrier, List<List<Vector3>>>();
		foreach ( int brush in BrushCollision.ModelBrushes( bsp, 0 ) )
		{
			var barrier = BrushCollision.BarrierOf( bsp.Brushes[brush].Contents );
			if ( barrier == BrushCollision.Barrier.None ) continue;
			var points = BrushCollision.Hull( bsp, brush );
			if ( points is null ) continue;
			if ( barrier == BrushCollision.Barrier.NpcClip )
			{
				// NPCs walk on the navigation mesh, so a brush only they mind is a hole in it.
				var (box, rotation) = BrushCollision.FittedBox( bsp, brush, points );
				var clip = new GameObject( world, true, "npc clip" );
				clip.WorldRotation = rotation;
				var area = clip.Components.Create<NavMeshArea>();
				area.IsBlocker = true;
				area.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Box, Box = box };
				continue;
			}
			if ( !hulls.TryGetValue( barrier, out var list ) ) hulls[barrier] = list = [];
			list.Add( points );
		}

		var vertices = new List<Vector3>();
		var indices = new List<int>();
		var model0 = bsp.Models[0];
		for ( int f = model0.FirstFace; f < model0.FirstFace + model0.FaceCount && f < bsp.Faces.Length; f++ )
		{
			if ( bsp.Faces[f].DispInfo < 0 ) continue;
			WorldGeometry.DisplacementCollision( bsp, f, vertices, indices );
		}
		if ( indices.Count >= 3 ) hulls.TryAdd( BrushCollision.Barrier.Solid, [] );

		// One collider per kind of brush: tags belong to the whole object.
		foreach ( var (barrier, list) in hulls )
		{
			var builder = Model.Builder.WithName( $"{RuntimePath}/world_collision_{barrier.ToString().ToLowerInvariant()}.vmdl" );
			foreach ( var points in list ) builder.AddCollisionHull( points );
			if ( barrier == BrushCollision.Barrier.Solid && indices.Count >= 3 ) builder.AddCollisionMesh( vertices, indices );
			var model = builder.Create();
			keepAlive.Add( model );
			var go = new GameObject( world, true, barrier == BrushCollision.Barrier.Solid ? "world collision" : $"world collision ({barrier.ToString().ToLowerInvariant()})" );
			go.Tags.Add( "world" );
			go.Tags.Add( BrushCollision.Tags( barrier ) );
			var collider = go.Components.Create<ModelCollider>();
			collider.Static = true;
			collider.Model = model;
			stats.CollisionHulls += list.Count;
		}
		stats.CollisionTriangles = indices.Count / 3;
	}
}


