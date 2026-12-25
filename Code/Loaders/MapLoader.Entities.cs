using System;
using EyeMount.Entities;
using EyeMount.Formats.Bsp;
using EyeMount.Formats.KeyValues;
using EyeMount.Formats.Vtf;
using EyeMount.Maps;

namespace EyeMount.Loaders;

internal sealed partial class MapLoader
{
	/// <summary>Brush entities that are never drawn: volumes, portals, clips and tool helpers.</summary>
	static bool IsInvisibleBrushEntity( string classname ) =>
		classname.StartsWith( "trigger_", StringComparison.Ordinal ) || classname.StartsWith( "func_areaportal", StringComparison.Ordinal )
		|| classname is "func_occluder" or "func_viscluster" or "func_clip_vphysics" or "func_ladder" or "func_buyzone" or "func_bomb_target"
			or "func_hostage_rescue" or "func_nav_blocker" or "func_nav_avoid" or "func_precipitation" or "func_dustmotes" or "func_dustcloud"
			or "func_smokevolume" or "func_vehicleclip" or "func_playerclip" or "func_combine_ball_spawner" or "func_no_build" or "func_respawnroom"
			or "env_embers" or "func_fish_pool";

	/// <summary>
	/// Whether spawnflags make a brush entity one that nothing collides with: "Not Solid" on fans and other moving
	/// parts, "Passable" on doors and trains. A door that's only passable to players (4) counts too: the game has
	/// one, a swivelling camera.
	/// </summary>
	static bool PassableByFlag( string classname, int flags ) => classname switch
	{
		"func_rotating" => (flags & 64) != 0,
		"func_movelinear" or "func_tracktrain" or "func_tanktrain" => (flags & 8) != 0,
		"func_door" or "func_door_rotating" => (flags & (4 | 8)) != 0,
		_ => false
	};

	void BuildBrushEntities( GameObject world, List<BspEntity> entities )
	{
		var parent = new GameObject( world, true, "brush entities" );
		foreach ( var entity in entities )
		{
			var model = entity.Get( "model" );
			if ( model is null || !model.StartsWith( '*' ) || !int.TryParse( model[1..], out int index ) ) continue;
			if ( index <= 0 || index >= bsp.Models.Length ) continue;
			var classname = entity.ClassName;
			bool volume = EyeMapEntity.IsVolume( classname.ToLowerInvariant() );
			bool visible = classname is not ("env_bubbles" or "eye_mortar_field") && !volume && !IsInvisibleBrushEntity( classname ) && entity.GetInt( "rendermode" ) != 10;
			bool solid = classname is not ("func_smokevolume" or "func_dustmotes" or "env_bubbles" or "eye_mortar_field") && !volume && !classname.StartsWith( "trigger_", StringComparison.Ordinal ) && classname is not ("func_illusionary" or "func_areaportal" or "func_areaportalwindow")
				&& entity.GetInt( "Solidity" ) != 1 && !PassableByFlag( classname, entity.GetInt( "spawnflags" ) )
				// A func_lod's Solid key means the opposite of a prop's: 0 is solid, 1 isn't.
				&& (classname == "func_lod" ? entity.GetInt( "solid" ) == 0 : entity.GetInt( "solid", 6 ) != 0);

			var go = new GameObject( parent, true, string.IsNullOrEmpty( entity.Get( "targetname" ) ) ? classname : $"{classname} {entity.Get( "targetname" )}" );
			go.WorldPosition = entity.Origin;
			go.WorldRotation = entity.Angles.ToRotation();

			var bm = bsp.Models[index];
			if ( EyeMapEntity.Supports( classname.ToLowerInvariant() ) || entity.Get( "targetname" ) is not null )
				BindEntity( go, entity, bm.Maxs - bm.Mins );
			if ( classname is "func_smokevolume" or "func_dustmotes" or "env_bubbles" )
				AddParticleFallback( go, entity, classname, bm.Maxs - bm.Mins );
			if ( classname == "color_correction_volume" ) AddGrade( go.GetComponent<EyeMapEntity>(), entity );
			if ( volume )
				AddBrushCollision( go, index, trigger: true );

			if ( visible )
			{
				var geometry = new WorldGeometry( bsp, lightmapRects );
				geometry.AddFaces( Enumerable.Range( bm.FirstFace, bm.FaceCount ), chunked: false );
				var render = BuildRenderModel( $"{RuntimePath}/brush_{index}.vmdl", geometry.Chunks.Values.SelectMany( b => b.Values ) );
				if ( render is not null )
				{
					var renderer = go.Components.Create<ModelRenderer>();
					renderer.Model = render;
					var color = entity.GetNumbers( "rendercolor" );
					// Source ignores renderamt in render mode 0 (normal): such brushes are opaque whatever it says.
					float amount = entity.GetInt( "rendermode" ) == 0 ? 1f : entity.GetFloat( "renderamt", 255 ) / 255f;
					if ( color.Length >= 3 ) renderer.Tint = new Color( color[0] / 255f, color[1] / 255f, color[2] / 255f, amount );
				}
				stats.BrushEntities++;
			}

			// func_physbox simulates unless spawnflag 32768 (motion disabled); 4096 starts it asleep.
			int flags = entity.GetInt( "spawnflags" );
			bool dynamic = classname is ("func_physbox" or "func_physbox_multiplayer") && (flags & 32768) == 0;
			if ( solid && AddBrushCollision( go, index, dynamic ) && dynamic )
			{
				go.Components.Create<Rigidbody>().StartAsleep = (flags & 4096) != 0;
				stats.PhysicsProps++;
			}
		}
	}

	bool AddBrushCollision( GameObject go, int model, bool dynamic = false, bool trigger = false )
	{
		var builder = Model.Builder.WithName( $"{RuntimePath}/brush_{model}_collision.vmdl" );
		int hulls = 0;
		var barriers = new HashSet<BrushCollision.Barrier>();
		bool propsOnly = go.Name.StartsWith( "func_clip_vphysics" );
		foreach ( int brush in BrushCollision.ModelBrushes( bsp, model ) )
		{
			var barrier = BrushCollision.BarrierOf( bsp.Brushes[brush].Contents );
			if ( !trigger && !propsOnly && barrier is BrushCollision.Barrier.None or BrushCollision.Barrier.NpcClip ) continue;
			var points = BrushCollision.Hull( bsp, brush );
			if ( points is null ) continue;
			builder.AddCollisionHull( points );
			hulls++;
			barriers.Add( barrier );
		}
		if ( hulls == 0 ) return false;
		// "effect" is s&box's tag for what meets props and the world, but not players or shots.
		if ( propsOnly ) go.Tags.Add( "effect", "nonav" );
		// A breakable grate still has to be shot to break.
		else if ( !trigger && barriers.Count == 1 && !go.Name.StartsWith( "func_breakable" ) ) go.Tags.Add( BrushCollision.Tags( barriers.First() ) );
		var collision = builder.Create();
		keepAlive.Add( collision );
		var collider = go.Components.Create<ModelCollider>();
		collider.Static = !dynamic && !EyeMapEntity.Moves( go.GetComponent<EyeMapEntity>()?.Kind );
		collider.IsTrigger = trigger;
		collider.Model = collision;
		return true;
	}

	/// <summary>A model by its Source path, or null when the game doesn't have it (or it's only in the pakfile).</summary>
	Model LoadModel( string sourcePath )
	{
		if ( string.IsNullOrWhiteSpace( sourcePath ) ) return null;
		var path = Content.GameContent.Normalize( sourcePath );
		if ( !path.EndsWith( ".mdl", StringComparison.Ordinal ) ) path += ".mdl";
		if ( !Host.Content.Exists( path ) || !Host.Content.Exists( path[..^4] + ".vvd" ) )
		{
			Host.Report.Missing( "model", path );
			stats.MissingModels++;
			return null;
		}
		var model = Model.Load( $"mount://{Host.Ident}/{path}.vmdl" );
		return model is { IsError: false } ? model : null;
	}

	readonly Dictionary<string, bool> grates = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Whether a model's own contents (studiohdr_t.contents) are a grate's, as the game's wire fences are.</summary>
	bool IsGrate( string sourcePath )
	{
		if ( grates.TryGetValue( sourcePath, out bool grate ) ) return grate;
		var path = Content.GameContent.Normalize( sourcePath );
		if ( !path.EndsWith( ".mdl", StringComparison.Ordinal ) ) path += ".mdl";
		var header = Host.Content.Read( path );
		return grates[sourcePath] = header is { Length: > 336 }
			&& BrushCollision.BarrierOf( BitConverter.ToInt32( header, 332 ) ) == BrushCollision.Barrier.Grate;
	}

	void BuildStaticProps( GameObject world, SkyboxInfo sky )
	{
		if ( bsp.StaticProps.Length == 0 ) return;
		var parent = new GameObject( world, true, "static props" );
		foreach ( var prop in bsp.StaticProps )
		{
			// Props in the 3D skybox belong to the skybox scene.
			bool inSky = InSkybox( prop.Origin, sky );
			if ( Elsewhere( inSky ) ) continue;
			var model = LoadModel( prop.Model );
			if ( model is null ) continue;

			var go = new GameObject( parent, true, System.IO.Path.GetFileNameWithoutExtension( prop.Model ) );
			go.WorldPosition = inSky ? sky.ToWorld( prop.Origin ) : prop.Origin;
			go.WorldRotation = prop.Angles.ToRotation();
			if ( inSky ) go.WorldScale = sky.Scale;
			go.Tags.Add( inSky ? "skybox" : "prop" );

			var renderer = go.Components.Create<ModelRenderer>();
			renderer.Model = model;
			if ( prop.Skin > 0 ) renderer.MaterialGroup = $"skin{prop.Skin}";

			// Solid 0 is not solid; anything else uses the model's own collision.
			if ( prop.Solid != 0 && !inSky && model.Physics is not null )
			{
				var collider = go.Components.Create<ModelCollider>();
				collider.Static = true;
				collider.Model = model;
				if ( IsGrate( prop.Model ) ) go.Tags.Add( "grate" );
			}
			stats.StaticProps++;
		}
	}

	void BuildEntities( GameObject world, List<BspEntity> entities, SkyboxInfo sky )
	{
		var parent = new GameObject( world, true, "entities" );
		foreach ( var entity in entities )
		{
			var classname = entity.ClassName;
			try
			{
				switch ( classname )
				{
					case "info_player_start" or "info_player_deathmatch" or "info_player_teamspawn" or "info_player_combine" or "info_player_rebel"
						or "info_player_terrorist" or "info_player_counterterrorist":
						AddSpawnPoint( parent, entity );
						break;
					case "point_spotlight" or "light_dynamic":
						AddSpot( parent, entity );
						break;
					case "env_fog_controller":
						// A map's fog is its master controller's, or its first one's.
						if ( entity == entities.Where( e => e.ClassName == "env_fog_controller" ).OrderByDescending( e => e.GetInt( "spawnflags" ) & 1 ).First() )
							AddFog( world, entity );
						break;
					case "prop_dynamic" or "prop_dynamic_override" or "prop_physics" or "prop_physics_override" or "prop_physics_multiplayer"
						or "prop_door_rotating" or "prop_ragdoll" or "prop_static" or "cycler" or "prop_detail":
						AddProp( parent, entity, sky );
						break;
					case "prop_vgui_equipment" or "prop_vgui_interface":
						AddProp( parent, entity, sky );
						break;
					case "ambient_generic":
						AddAmbientSound( parent, entity, sky );
						break;
					case "env_soundscape" or "env_soundscape_proxy" or "env_soundscape_triggerable":
						AddSoundscape( parent, entity );
						break;
					case "env_sprite" or "env_sprite_oriented" or "env_glow":
						AddSprite( parent, entity, sky );
						break;
					case "env_lightglow":
						AddLightGlow( parent, entity, sky );
						break;
					case "infodecal":
						AddDecal( parent, entity, sky );
						break;
					default:
						if ( classname.StartsWith( "info_player_", StringComparison.Ordinal ) ) AddSpawnPoint( parent, entity );
						else if ( entity.Get( "model" )?.StartsWith( '*' ) != true ) AddPointEntity( parent, entity );
						break;
				}
			}
			catch ( Exception e )
			{
				Host.Report.Fail<object>( "map entity", $"{file}:{classname}", e.Message, null );
			}
		}
		AddLights( world );
		BuildRopes( world, entities, sky );
		BuildOverlays( world, sky );
		BuildDetailModels( world );
		AddEnvmapProbes( world, sky );
	}

	void AddSpot( GameObject parent, BspEntity entity )
	{
		bool beam = entity.ClassName == "point_spotlight";
		var go = new GameObject( parent, true, entity.Get( "targetname" ) ?? entity.ClassName );
		go.WorldPosition = entity.Origin;
		go.WorldRotation = entity.Angles.ToRotation();
		var light = go.Components.Create<SpotLight>();
		var rgb = entity.GetVector( beam ? "rendercolor" : "_light", Vector3.One * 255 );
		light.LightColor = new Color( rgb.x / 255, rgb.y / 255, rgb.z / 255 );
		light.Intensity = Math.Clamp( entity.GetFloat( "HDRColorScale", 1 ) * entity.GetFloat( "renderamt", 255 ) / 255, 0, 8 );
		light.Radius = Math.Clamp( entity.GetFloat( beam ? "spotlightlength" : "distance", 500 ), 1, 4096 );
		light.ConeOuter = Math.Clamp( beam ? MathF.Atan2( entity.GetFloat( "spotlightwidth", 50 ), light.Radius ) * 180 / MathF.PI : entity.GetFloat( "_cone", 45 ), 1, 89 );
		light.ConeInner = light.ConeOuter * 0.7f;
		light.Shadows = false;
		light.Enabled = !beam || (entity.GetInt( "spawnflags" ) & 1) != 0;
		if ( entity.Get( "targetname" ) is not null ) BindEntity( go, entity, Vector3.Zero );
		stats.Lights++;
	}

	void AddSpawnPoint( GameObject parent, BspEntity entity )
	{
		var go = new GameObject( parent, true, entity.ClassName );
		go.WorldPosition = entity.Origin;
		go.WorldRotation = Rotation.FromYaw( entity.Angles.yaw );
		go.Components.Create<SpawnPoint>();
		BindEntity( go, entity, Vector3.Zero );
		stats.SpawnPoints++;
	}

	void AddFog( GameObject world, BspEntity entity )
	{
		if ( entity.GetInt( "fogenable" ) == 0 ) return;
		var go = new GameObject( world, true, "fog" );
		SourceFog( go.Components.Create<Fog>(), entity, stats.Exposure );
		stats.Fog = true;
	}

	/// <summary>
	/// Source's fog, from an env_fog_controller or a sky_camera (they share their keys), from fogstart to fogend
	/// along the view direction in fogcolor. Source's shaders square the fog amount, after limiting it to
	/// fogmaxdensity, so it stays thin until close to its end. With fogblend the colour runs from fogcolor looking
	/// along fogdir (or, with use_angles, against the entity's own angles) to fogcolor2 looking away, as the
	/// game's client blends them. The fog colour is exposed like the rest of the picture. Source doesn't fog the
	/// 2D sky, and its fog has no sun glare.
	/// </summary>
	static void SourceFog( Fog fog, BspEntity entity, float exposure )
	{
		// Source's fog colours are gamma-space bytes; s&box blends fog in linear colour.
		static float Linear( float c ) => MathF.Pow( Math.Clamp( c / 255f, 0, 1 ), 2.2f );
		Color Rgb( float[] c ) => c.Length >= 3 ? new Color( Linear( c[0] ) * exposure, Linear( c[1] ) * exposure, Linear( c[2] ) * exposure ) : new Color( 0.03f, 0.03f, 0.03f );
		fog.FogEnabled = entity.GetInt( "fogenable" ) != 0;
		fog.DistanceEnabled = true;
		fog.Mode = Sandbox.Rendering.FogMode.Distance;
		fog.DistanceMetric = Sandbox.Rendering.FogDistanceMetric.ViewDepth;
		fog.FalloffExponent = 2;
		fog.HeightEnabled = false;
		fog.ColorSource = FogColorSource.Constant;
		fog.Color = Rgb( entity.GetNumbers( "fogcolor" ) );
		if ( entity.GetInt( "fogblend" ) != 0 && entity.GetNumbers( "fogcolor2" ) is { Length: >= 3 } second )
		{
			fog.DirectionalColorEnabled = true;
			fog.SecondaryColor = Rgb( second );
			var dir = entity.GetInt( "use_angles" ) != 0 ? -entity.Angles.Forward : entity.GetVector( "fogdir", Vector3.Forward );
			fog.ColorDirection = dir.LengthSquared > 1e-6f ? dir.Normal : Vector3.Forward;
		}
		float start = entity.GetFloat( "fogstart", 0 );
		float end = Math.Max( start + 1, entity.GetFloat( "fogend", 4000 ) );
		fog.DistanceRange = new Vector2( start, end );
		float density = Math.Clamp( entity.GetFloat( "fogmaxdensity", 1 ), 0, 1 );
		fog.MaximumOpacity = density * density;
		fog.SkyAffect = 0;
		fog.SunLightingEnabled = false;
	}

	/// <summary>
	/// The map's view of its 3D skybox: the skybox scene, scaled up by the sky_camera's scale about its origin,
	/// fogged by the sky_camera's fog. Source gives that fog in world units, as s&amp;box's skybox fog wants it.
	/// </summary>
	void AddSkybox3D( GameObject world, List<BspEntity> entities, SkyboxInfo sky )
	{
		if ( sky.Area < 0 || sky.Faces.Count == 0 || sky.Camera is null ) return;
		var go = new GameObject( world, true, "3d skybox" );
		go.WorldPosition = -sky.Origin * sky.Scale;
		go.WorldScale = sky.Scale;
		var fogObject = new GameObject( go, true, "3d skybox fog" );
		var fog = fogObject.Components.Create<Fog>();
		SourceFog( fog, sky.Camera, stats.Exposure );
		// Disabled, so it fogs only the skybox, which reads it through Skybox3D.FogOverride.
		fog.Enabled = false;
		go.Components.Create<Skybox3D>().FogOverride = fog;
		go.Components.Create<EyeMount.Entities.EyeSkybox>().SkyboxScenePath = $"mount://{Host.Ident}/{SkyboxScenePath( file )}.scene";
	}

	/// <summary>The skybox scene: the 3D skybox area's faces, props, sprites, overlays, decals and ropes, and its light.</summary>
	void BuildSkyboxScene( List<BspEntity> entities, SkyboxInfo sky )
	{
		var world = new GameObject( true, "3d skybox" );
		if ( sky.Area < 0 ) return;
		BuildWorld( world, sky );
		waterRenderers.Clear();
		BuildStaticProps( world, sky );
		var parent = new GameObject( world, true, "entities" );
		foreach ( var entity in entities )
		{
			try
			{
				switch ( entity.ClassName )
				{
					case "prop_dynamic" or "prop_dynamic_override" or "prop_physics" or "prop_physics_override" or "prop_physics_multiplayer"
						or "prop_static" or "cycler" or "prop_detail":
						AddProp( parent, entity, sky );
						break;
					case "env_sprite" or "env_sprite_oriented" or "env_glow":
						AddSprite( parent, entity, sky );
						break;
					case "env_lightglow":
						AddLightGlow( parent, entity, sky );
						break;
					case "infodecal":
						AddDecal( parent, entity, sky );
						break;
				}
			}
			catch ( Exception e )
			{
				Host.Report.Fail<object>( "map entity", $"{file}:{entity.ClassName}", e.Message, null );
			}
		}
		AddLights( world );
		// The 2D sky behind it: with a 3D skybox the engine draws the skybox scene's sky, not the map's.
		BuildSky( world, entities );
		BuildRopes( world, entities, sky );
		BuildOverlays( world, sky );
		BuildAmbient( world );
	}

	void AddProp( GameObject parent, BspEntity entity, SkyboxInfo sky )
	{
		bool inSky = InSkybox( entity.Origin, sky );
		if ( Elsewhere( inSky ) ) return;
		var model = LoadModel( entity.Get( "model" ) );
		if ( model is null ) return;
		var go = new GameObject( parent, true, string.IsNullOrEmpty( entity.Get( "targetname" ) ) ? entity.ClassName : entity.Get( "targetname" ) );
		go.WorldPosition = inSky ? sky.ToWorld( entity.Origin ) : entity.Origin;
		go.WorldRotation = entity.Angles.ToRotation();
		float scale = entity.GetFloat( "modelscale", 1 );
		go.WorldScale = (inSky ? sky.Scale : 1) * (scale > 0 ? scale : 1);

		ModelRenderer renderer;
		if ( model.BoneCount > 1 && model.AnimationCount > 0 )
		{
			var skinned = go.Components.Create<SkinnedModelRenderer>();
			skinned.Model = model;
			skinned.UseAnimGraph = false;
			var anim = entity.Get( "DefaultAnim" );
			if ( !string.IsNullOrEmpty( anim ) ) skinned.Sequence.Name = anim;
			renderer = skinned;
		}
		else
		{
			renderer = go.Components.Create<ModelRenderer>();
			renderer.Model = model;
		}
		int skin = entity.GetInt( "skin" );
		if ( skin > 0 ) renderer.MaterialGroup = $"skin{skin}";
		var color = entity.GetNumbers( "rendercolor" );
		if ( color.Length >= 3 && (color[0] < 255 || color[1] < 255 || color[2] < 255) )
			renderer.Tint = new Color( color[0] / 255f, color[1] / 255f, color[2] / 255f );

		if ( !inSky && entity.GetInt( "solid", 6 ) != 0 && model.Physics is not null )
		{
			// prop_physics simulates unless spawnflag 8 (motion disabled); spawnflag 1 starts it asleep.
			int flags = entity.GetInt( "spawnflags" );
			bool dynamic = entity.ClassName.StartsWith( "prop_physics", StringComparison.Ordinal ) && (flags & 8) == 0;
			var collider = go.Components.Create<ModelCollider>();
			collider.Static = !dynamic && entity.ClassName != "prop_door_rotating";
			collider.Model = model;
			if ( IsGrate( entity.Get( "model" ) ) ) go.Tags.Add( "grate" );
			if ( dynamic )
			{
				var body = go.Components.Create<Rigidbody>();
				body.StartAsleep = (flags & 1) != 0;
				stats.PhysicsProps++;
			}
		}
		if ( entity.ClassName is "prop_door_rotating" or "prop_vgui_equipment" or "prop_vgui_interface" || entity.Get( "targetname" ) is not null )
		{
			var node = BindEntity( go, entity, model.Bounds.Size );
			if ( entity.ClassName.StartsWith( "prop_vgui_" ) )
			{
				go.Components.Create<EyeUse>();
				for ( int i = 1; i < node.Data.Count; i += 2 ) node.Data[i] = Localize( node.Data[i] );
			}
		}
		stats.Props++;
	}

	/// <summary>
	/// The baked lights, as real-time lights. The lightmaps and the ambient probes already hold their light, so
	/// where a map has probes these only add highlights to models; otherwise they light them too. Source light
	/// intensities don't map one to one onto s&amp;box's, so brightness and range are approximations.
	/// </summary>
	void AddLights( GameObject world )
	{
		var contribution = AmbientProbes.Available( bsp ) ? Light.LightContribution.Specular : Light.LightContribution.Diffuse | Light.LightContribution.Specular;
		if ( bsp.WorldLights.Length == 0 ) return;
		var parent = new GameObject( world, true, "lights" );
		const int maxLights = 256;
		var ordered = bsp.WorldLights
			.Where( l => l.Type is 1 or 2 )
			.OrderByDescending( l => MathF.Max( l.Intensity.x, MathF.Max( l.Intensity.y, l.Intensity.z ) ) )
			.Take( maxLights );
		foreach ( var light in ordered )
		{
			float max = MathF.Max( light.Intensity.x, MathF.Max( light.Intensity.y, light.Intensity.z ) );
			if ( max <= 0 || skyInfo is not null && Elsewhere( InSkybox( light.Origin, skyInfo ) ) ) continue;
			var color = new Color( light.Intensity.x / max, light.Intensity.y / max, light.Intensity.z / max );
			float range = LightRange( light, max );
			// Brightness at 100 units, which is how Hammer's light values are normalised.
			float atten = light.Constant + light.Linear * 100 + light.Quadratic * 10000;
			float intensity = Math.Clamp( max / Math.Max( atten, 1e-3f ), 0.05f, 8f );

			var go = new GameObject( parent, true, light.Type == 2 ? "light_spot" : "light" );
			go.WorldPosition = light.Origin;
			if ( light.Type == 2 )
			{
				go.WorldRotation = Rotation.LookAt( light.Normal );
				var spot = go.Components.Create<SpotLight>();
				spot.LightColor = color;
				spot.Intensity = intensity;
				spot.Radius = range;
				spot.ConeOuter = MathF.Acos( Math.Clamp( light.StopDot2, -1, 1 ) ) * 180f / MathF.PI;
				spot.ConeInner = MathF.Acos( Math.Clamp( light.StopDot, -1, 1 ) ) * 180f / MathF.PI;
				spot.Shadows = false;
				spot.Contribution = contribution;
			}
			else
			{
				var point = go.Components.Create<PointLight>();
				point.LightColor = color;
				point.Intensity = intensity;
				point.Radius = range;
				point.Shadows = false;
				point.Contribution = contribution;
			}
			stats.Lights++;
		}

		// The sun and sky ambient.
		var sun = bsp.WorldLights.FirstOrDefault( l => l.Type == 3 );
		if ( sun.Type == 3 )
		{
			float max = MathF.Max( sun.Intensity.x, MathF.Max( sun.Intensity.y, sun.Intensity.z ) );
			var go = new GameObject( parent, true, "light_environment" );
			go.WorldRotation = Rotation.LookAt( sun.Normal );
			var directional = go.Components.Create<DirectionalLight>();
			directional.LightColor = max > 0 ? new Color( sun.Intensity.x / max, sun.Intensity.y / max, sun.Intensity.z / max ) : Color.White;
			// The skybox is far away and small: its sun lights it but needn't cast shadows.
			directional.Shadows = !skyboxOnly;
			directional.Contribution = contribution;
			stats.Lights++;
		}
		// The probes hold the sky's light too.
		var ambient = bsp.WorldLights.FirstOrDefault( l => l.Type == 5 );
		if ( ambient.Type == 5 && !AmbientProbes.Available( bsp ) )
		{
			var go = new GameObject( parent, true, "ambient" );
			var amb = go.Components.Create<AmbientLight>();
			var a = ambient.Intensity;
			float max = MathF.Max( a.x, MathF.Max( a.y, a.z ) );
			float scale = max > 1 ? 1 / max : 1;
			amb.Color = new Color( a.x * scale, a.y * scale, a.z * scale );
		}
	}

	static float LightRange( in BspWorldLight light, float max )
	{
		if ( light.Radius > 0 ) return Math.Clamp( light.Radius, 32, 4096 );
		// Where the light falls to about 1/100 of its 100-unit brightness.
		float target = max / Math.Max( light.Constant + light.Linear * 100 + light.Quadratic * 10000, 1e-3f ) * 0.01f;
		float d;
		if ( light.Quadratic > 0 ) d = MathF.Sqrt( max / (light.Quadratic * Math.Max( target, 1e-4f )) );
		else if ( light.Linear > 0 ) d = max / (light.Linear * Math.Max( target, 1e-4f ));
		else d = 1024;
		return Math.Clamp( d, 64, 4096 );
	}

	/// <summary>
	/// Source shows the exposed light as it is, clipped at white. The games' cameras put a film curve over it that
	/// crushes the dark this game is mostly made of, and adapt to it on top of the map's own exposure. A volume
	/// over the whole map replaces both; the Sandbox game's default gives way to one.
	/// </summary>
	static void AddTonemapping( GameObject world )
	{
		var go = new GameObject( world, true, "tonemapping" );
		var volume = go.Components.Create<PostProcessVolume>();
		volume.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		var tonemapping = go.Components.Create<Tonemapping>();
		tonemapping.Mode = Tonemapping.TonemappingMode.Linear;
		tonemapping.AutoExposureEnabled = false;
	}

	/// <summary>Leaf ambient lighting as a light probe volume, so models are lit by their surroundings as in Source.</summary>
	void BuildAmbient( GameObject world )
	{
		var probes = AmbientProbes.Build( bsp, stats.Exposure, area => skyInfo is null || !Elsewhere( area == skyInfo.Area ) );
		if ( probes is null ) return;
		// Named, so the serialized scene finds the texture again while the loader keeps it alive.
		var texture = probes.CreateTexture( $"{RuntimePath}/ambient_probes.vtex" );
		keepAlive.Add( texture );
		var go = new GameObject( world, true, "ambient probes" );
		var volume = go.Components.Create<LightProbeVolume>();
		volume.Bounds = probes.Bounds;
		volume.Texture = texture;
		stats.AmbientGrid = $"{probes.Cells.x}x{probes.Cells.y}x{probes.Cells.z} ({probes.Lights} lights)";
	}

	/// <summary>The 2D skybox: the six faces of worldspawn's skyname, as a cube map on the sky shader.</summary>
	void BuildSky( GameObject world, List<BspEntity> entities )
	{
		var worldspawn = entities.FirstOrDefault( e => e.ClassName == "worldspawn" );
		var skyname = worldspawn?.Get( "skyname" );
		if ( string.IsNullOrWhiteSpace( skyname ) ) return;
		var cube = SkyCube( skyname );
		if ( cube is null ) return;
		keepAlive.Add( cube );

		// Not anonymous: the built scene is serialized and the sky component finds its material again by name.
		var material = Material.Create( $"{RuntimePath}/sky_{skyname}.vmat", "shaders/sky.shader", anonymous: false );
		// Linear half floats, so skies keep the brightness their HDR textures have.
		material.SetFeature( "F_TEXTURE_FORMAT2", 0 );
		material.Set( "SkyTexture", cube );
		material.Set( "g_tSkyTexture", cube );
		keepAlive.Add( material );

		var go = new GameObject( world, true, "2d skybox" );
		var sky = go.Components.Create<SkyBox2D>();
		sky.SkyMaterial = material;
		// The sky's indirect lighting samples the cube's lower mips, which a runtime cube doesn't have; it
		// would light props with garbage. Source lit props from ambient and world lights instead anyway.
		sky.SkyIndirectLighting = false;
		stats.Sky = skyname;
	}

	/// <summary>
	/// Source sky faces are named by side (rt, lf, bk, ft, up, dn) and each is rotated to fit its edge;
	/// they're decoded and arranged into a cube map in the engine's +X, -X, +Y, -Y, +Z, -Z order.
	/// </summary>
	Texture SkyCube( string skyname )
	{
		// Source's faces, in the cube's +X -X +Y -Y +Z -Z order.
		string[] suffix = ["rt", "lf", "bk", "ft", "up", "dn"];
		var faces = new (VtfFile Vtf, SkyEncoding Encoding)[6];
		int size = 0;
		for ( int i = 0; i < 6; i++ )
		{
			faces[i] = SkyFace( $"skybox/{skyname}{suffix[i]}" ) ?? SkyFace( $"skybox/{skyname}_hdr{suffix[i]}" ) ?? default;
			if ( faces[i].Vtf is null ) return null;
			size = Math.Max( size, Math.Max( faces[i].Vtf.Width, faces[i].Vtf.Height ) );
		}
		size = Math.Min( size, 1024 );
		var data = new byte[size * size * 8 * 6];
		for ( int i = 0; i < 6; i++ )
		{
			var (vtf, encoding) = faces[i];
			var texels = SkyTexels( vtf, encoding, stats.Exposure );
			Reorient( FitFace( texels, vtf.Width, vtf.Height, size, side: i < 4 ), size, i, data.AsSpan( i * size * size * 8 ) );
		}
		return Texture.CreateCube( size, size, ImageFormat.RGBA16161616F ).WithName( $"{RuntimePath}/sky_{skyname}" ).WithMips( 1 ).WithData( data ).Finish();
	}

	/// <summary>How a sky texture stores its light.</summary>
	enum SkyEncoding { Srgb, Hdr, Compressed }

	/// <summary>
	/// The best sky texture of a face material that the game actually has: Source draws the HDR one in HDR maps.
	/// E.Y.E.'s sky materials often name an LDR $basetexture that was never shipped next to the HDR one that was.
	/// </summary>
	(VtfFile, SkyEncoding)? SkyFace( string material )
	{
		var vmt = materials.GetVmt( material );
		if ( vmt is null ) return null;
		var keys = new List<(string, SkyEncoding)> { ("$hdrcompressedtexture", SkyEncoding.Compressed), ("$hdrbasetexture", SkyEncoding.Hdr) };
		keys.Insert( bsp.HdrLighting ? 2 : 0, ("$basetexture", SkyEncoding.Srgb) );
		foreach ( var (key, encoding) in keys )
		{
			var texture = vmt.GetString( key );
			if ( texture is null ) continue;
			var bytes = pak.Read( MaterialFactory.TexturePath( texture ) );
			if ( bytes is null ) continue;
			try
			{
				var vtf = VtfFile.Read( bytes );
				return (vtf, vtf.Format == VtfFormat.RGBA16161616F ? SkyEncoding.Hdr : encoding == SkyEncoding.Hdr ? SkyEncoding.Srgb : encoding);
			}
			catch { }
		}
		return null;
	}

	/// <summary>
	/// A sky face as linear half floats, exposed as the map is. Compressed HDR textures hold linear light as
	/// colour * alpha * 8; the ones whose alpha is opaque throughout don't use it (some are plain DXT5 exports).
	/// </summary>
	static Half[] SkyTexels( VtfFile vtf, SkyEncoding encoding, float exposure )
	{
		var result = new Half[vtf.Width * vtf.Height * 4];
		if ( encoding == SkyEncoding.Hdr )
		{
			var image = vtf.GetImage( 0 );
			for ( int i = 0; i < result.Length && i * 2 + 1 < image.Length; i++ )
			{
				float v = (float)BitConverter.UInt16BitsToHalf( (ushort)(image[i * 2] | image[i * 2 + 1] << 8) );
				result[i] = i % 4 == 3 ? (Half)1f : (Half)Math.Clamp( float.IsFinite( v ) ? v * exposure : 0, 0, 1000 );
			}
			return result;
		}
		var rgba = TextureLoader.DecodeRgba( vtf );
		if ( encoding == SkyEncoding.Compressed )
		{
			long alpha = 0;
			for ( int i = 3; i < rgba.Length; i += 4 ) alpha += rgba[i];
			if ( alpha >= 250L * (rgba.Length / 4) ) encoding = SkyEncoding.Srgb;
		}
		for ( int i = 0; i + 3 < rgba.Length; i += 4 )
		{
			float scale = exposure * rgba[i + 3] * 8f / (255f * 255f);
			for ( int c = 0; c < 3; c++ )
				result[i + c] = (Half)(encoding == SkyEncoding.Compressed ? rgba[i + c] * scale : MathF.Pow( rgba[i + c] / 255f, 2.2f ) * exposure);
			result[i + 3] = (Half)1f;
		}
		return result;
	}

	/// <summary>
	/// Scale a sky face to the cube's size. Side faces are often half height: the image is the upper half
	/// of the face and its last row continues below the horizon.
	/// </summary>
	static Half[] FitFace( Half[] rgba, int w, int h, int size, bool side )
	{
		if ( w == size && h == size ) return rgba;
		var result = new Half[size * size * 4];
		bool half = side && w == h * 2;
		int coveredRows = half ? size / 2 : size;
		for ( int y = 0; y < size; y++ )
		{
			int sy = Math.Min( h - 1, Math.Min( y, coveredRows - 1 ) * h / coveredRows );
			for ( int x = 0; x < size; x++ )
			{
				int sx = Math.Min( w - 1, x * w / size );
				Array.Copy( rgba, (sy * w + sx) * 4, result, (y * size + x) * 4, 4 );
			}
		}
		return result;
	}

	// World directions of a face image's +u (right) and +v (down) axes, as ±1 X, ±2 Y, ±3 Z.
	// Source's come from its sky table (the image's top is +t); the engine's were measured by rendering
	// a cube whose faces were marked on their top and left edges.
	static readonly (int U, int V)[] SourceFaceAxes = [(-2, -3), (2, -3), (1, -3), (-1, -3), (-2, 1), (-2, -1)];
	static readonly (int U, int V)[] CubeFaceAxes = [(-3, -2), (3, -2), (1, 3), (1, -3), (1, -2), (-1, -2)];

	/// <summary>Write a Source sky face so it lands in cube face <paramref name="face"/> the right way round.</summary>
	static void Reorient( Half[] rgba, int size, int face, Span<byte> into )
	{
		var (su, sv) = SourceFaceAxes[face];
		var (cu, cv) = CubeFaceAxes[face];
		// Component of a cube axis along a Source axis: +1, -1 or 0.
		static int Dot( int a, int b ) => Math.Abs( a ) != Math.Abs( b ) ? 0 : Math.Sign( a ) * Math.Sign( b );
		for ( int y = 0; y < size; y++ )
		{
			for ( int x = 0; x < size; x++ )
			{
				// Centred coordinates of this cube pixel, then the same point in the Source image.
				int cx = 2 * x + 1 - size, cy = 2 * y + 1 - size;
				int ux = Dot( cu, su ) * cx + Dot( cv, su ) * cy;
				int uy = Dot( cu, sv ) * cx + Dot( cv, sv ) * cy;
				int sx = (ux + size - 1) / 2, sy = (uy + size - 1) / 2;
				for ( int c = 0; c < 4; c++ )
				{
					ushort bits = BitConverter.HalfToUInt16Bits( rgba[(sy * size + sx) * 4 + c] );
					int at = ((y * size + x) * 4 + c) * 2;
					into[at] = (byte)bits;
					into[at + 1] = (byte)(bits >> 8);
				}
			}
		}
	}
}

/// <summary>What a map build produced, for the log and the diagnostics report.</summary>
internal sealed class MapStats
{
	public int Faces, Displacements, Triangles, Chunks, LightmapPages, CollisionHulls, CollisionTriangles, BrushEntities,
		StaticProps, Props, PhysicsProps, Lights, SpawnPoints, MissingModels, SkyboxFaces, Probes, Sounds, Soundscapes, Sprites, Decals, Overlays, Ropes, DetailModels;
	public float Exposure = 1;
	public bool Fog;
	public string Sky;
	public string AmbientGrid;
	readonly List<string> phases = [];
	double last;

	public void Phase( string name, System.Diagnostics.Stopwatch timer )
	{
		var now = timer.Elapsed.TotalMilliseconds;
		phases.Add( $"{name} {now - last:0}ms" );
		last = now;
	}

	public override string ToString() =>
		$"{Faces} faces, {Displacements} displacements, {Triangles} triangles in {Chunks} chunks, {LightmapPages} lightmap pages, " +
		$"{CollisionHulls} hulls + {CollisionTriangles} collision triangles, {BrushEntities} brush entities, {StaticProps} static props, " +
		$"{Props} props ({PhysicsProps} physics), {Lights} lights, {SpawnPoints} spawns, sky {Sky ?? "none"}, 3D sky faces {SkyboxFaces}, fog {Fog}, " +
		$"exposure {Exposure:0.00}, ambient probes {AmbientGrid ?? "none"}, {Probes} envmap probes, {Sounds} sounds, {Soundscapes} soundscapes, {Sprites} sprites, {Decals} decals, {Overlays} overlays, {Ropes} ropes, {DetailModels} detail models, " +
		$"{MissingModels} missing models [{string.Join( ", ", phases )}]";
}
