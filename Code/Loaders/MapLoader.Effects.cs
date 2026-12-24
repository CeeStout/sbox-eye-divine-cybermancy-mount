using System;
using EyeMount.Formats.Bsp;
using EyeMount.Formats.Scripts;
using Sandbox.Resources;

namespace EyeMount.Loaders;

/// <summary>
/// The map's non-geometry content: reflection probes, placed sounds and soundscapes, sprites and light glows,
/// decals and ropes. None of these run Source's entity logic (inputs/outputs); they show and play as the map
/// is when it starts.
/// </summary>
internal sealed partial class MapLoader
{
	/// <summary>
	/// Resources built for this map that components refer to (sprites, decal definitions, sound events and
	/// soundscapes) have no file, so they're embedded in the scene: the scene file then carries their
	/// properties and rebuilds them when it is loaded, instead of a path nothing can resolve.
	/// </summary>
	internal static T Embed<T>( T resource ) where T : GameResource
	{
		resource.EmbeddedResource = new EmbeddedResource { ResourceCompiler = "embed" };
		return resource;
	}

	/// <summary>
	/// vbsp turns env_cubemap entities into the cubemap lump, and Source lets each surface use the nearest
	/// one. Here each becomes a probe that renders the map around it once when it's enabled, as s&amp;box's own
	/// legacy map loader does: no box is stored, so each probe's influence reaches halfway to its neighbours.
	/// </summary>
	void AddEnvmapProbes( GameObject world, SkyboxInfo sky )
	{
		const int maxProbes = 64;
		var points = bsp.Cubemaps.Select( c => c.Origin ).Where( p => !InSkybox( p, sky ) ).ToList();
		if ( points.Count == 0 ) return;
		if ( points.Count > maxProbes )
		{
			// Keep an even spread: repeatedly take the point farthest from those already taken.
			var taken = new List<Vector3> { points[0] };
			var nearest = points.Select( p => p.DistanceSquared( points[0] ) ).ToArray();
			while ( taken.Count < maxProbes )
			{
				int best = Array.IndexOf( nearest, nearest.Max() );
				taken.Add( points[best] );
				for ( int i = 0; i < points.Count; i++ ) nearest[i] = MathF.Min( nearest[i], points[i].DistanceSquared( points[best] ) );
			}
			points = taken;
		}

		var parent = new GameObject( world, true, "envmap probes" );
		foreach ( var point in points )
		{
			float neighbour = points.Where( p => p != point ).Select( p => p.Distance( point ) ).DefaultIfEmpty( 2048 ).Min();
			float half = Math.Clamp( neighbour * 0.6f, 128f, 2048f );
			var go = new GameObject( parent, true, "env_cubemap" );
			go.WorldPosition = point;
			var probe = go.Components.Create<EnvmapProbe>();
			probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
			probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
			probe.Resolution = EnvmapProbe.CubemapResolution.Small;
			probe.Projection = SceneCubemap.ProjectionMode.Sphere;
			probe.Bounds = BBox.FromPositionAndSize( Vector3.Zero, half * 2 );
			probe.Feathering = Math.Min( half * 0.25f, 64f );
			// Smaller probes are more local, so they win where they overlap a larger one.
			probe.Priority = Math.Clamp( (int)(2048 / half), 0, 100 );
			stats.Probes++;
		}
	}

	bool InSkybox( Vector3 point, SkyboxInfo sky )
	{
		if ( sky.Area < 0 ) return false;
		int leaf = bsp.FindLeaf( point, bsp.Models[0].HeadNode );
		return leaf >= 0 && bsp.Leafs[leaf].Area == sky.Area;
	}

	/// <summary>
	/// An ambient_generic: a sound script or a wave, positioned, looping as the wave's cue point says.
	/// Health is volume (0–10), radius the distance it's heard to; it starts silent if spawnflag 16 is set.
	/// </summary>
	void AddAmbientSound( GameObject parent, BspEntity entity, SkyboxInfo sky )
	{
		var message = entity.Get( "message" );
		if ( string.IsNullOrWhiteSpace( message ) ) return;
		int flags = entity.GetInt( "spawnflags" );
		bool everywhere = (flags & 1) != 0;
		float radius = entity.GetFloat( "radius", 1250 );
		float volume = Math.Clamp( entity.GetFloat( "health", 10 ) / 10f, 0, 1 );
		float pitch = Math.Clamp( entity.GetFloat( "pitch", 100 ), 1, 255 ) / 100f;

		SoundEvent sound;
		if ( Host.SoundScripts?.Sounds.TryGetValue( message.Trim(), out var script ) == true )
			sound = SoundEventLoader.Build( Host, script.Waves, script.Volume, script.Pitch, everywhere ? 0 : script.SoundLevel );
		else
			sound = SoundEventLoader.Build( Host, [SoundScriptParser.WavePath( message )], (1, 1), (100, 100), everywhere ? 0 : 75 );
		if ( sound is null )
		{
			Host.Report.Missing( "sound", $"{file}:{message}" );
			return;
		}
		if ( !everywhere ) sound.Distance = Math.Clamp( radius, 64, 20000 );

		var go = new GameObject( parent, true, $"ambient_generic {message}" );
		go.WorldPosition = InSkybox( entity.Origin, sky ) ? sky.ToWorld( entity.Origin ) : entity.Origin;
		if ( entity.Get( "targetname" ) is not null ) BindEntity( go, entity, Vector3.Zero );
		var point = go.Components.Create<SoundPointComponent>();
		point.SoundEvent = Embed( sound );
		point.PlayOnStart = (flags & 16) == 0;
		point.SoundOverride = true;
		point.Volume = volume;
		point.Pitch = pitch;
		point.Force2d = everywhere;
		if ( !everywhere )
		{
			point.DistanceAttenuationOverride = true;
			point.DistanceAttenuation = true;
			point.Distance = sound.Distance;
		}
		stats.Sounds++;
	}

	/// <summary>
	/// An env_soundscape: the scene's soundscape system plays the nearest one whose radius the listener is in
	/// and keeps it after the listener leaves, as Source does (Source also requires line of sight; this doesn't).
	/// </summary>
	void AddSoundscape( GameObject parent, BspEntity entity )
	{
		var name = entity.Get( "soundscape" );
		if ( string.IsNullOrWhiteSpace( name ) || Host.SoundScripts is null ) return;
		if ( !Host.SoundScripts.Soundscapes.TryGetValue( name.Trim(), out var script ) )
		{
			Host.Report.Missing( "soundscape", $"{file}:{name}" );
			return;
		}
		var go = new GameObject( parent, true, $"{entity.ClassName} {name}" );
		go.WorldPosition = entity.Origin;
		var trigger = go.Components.Create<SoundscapeTrigger>();
		trigger.Soundscape = Embed( SoundscapeLoader.Build( Host, script ) );
		float radius = entity.GetFloat( "radius", 128 );
		trigger.Type = radius < 0 ? SoundscapeTrigger.TriggerType.Point : SoundscapeTrigger.TriggerType.Sphere;
		trigger.Radius = radius < 0 ? 100000 : Math.Max( radius, 16 );
		trigger.StayActiveOnExit = true;
		// env_soundscape_triggerable is started by a trigger, which isn't run here, so it's left off.
		go.Enabled = entity.ClassName != "env_soundscape_triggerable" && entity.GetInt( "StartDisabled" ) == 0;
		stats.Soundscapes++;
	}

	/// <summary>
	/// env_sprite and env_glow: a camera-facing sprite of the material's base texture, sized as the texture
	/// times its scale. Render modes 3 (glow), 5 (additive) and 9 (world glow) are additive.
	/// </summary>
	void AddSprite( GameObject parent, BspEntity entity, SkyboxInfo sky )
	{
		var name = entity.Get( "model" );
		if ( string.IsNullOrWhiteSpace( name ) ) return;
		int rendermode = entity.GetInt( "rendermode" );
		if ( rendermode == 10 ) return;
		float scale = entity.GetFloat( "scale", 1 );
		if ( scale <= 0 ) scale = 1;
		// A scale above 25 is a size in units in some Source branches; otherwise it multiplies the texture.
		var sprite = SpriteFor( SpriteMaterial( name ), out var size );
		if ( sprite is null ) return;
		bool inSky = InSkybox( entity.Origin, sky );
		if ( Elsewhere( inSky ) ) return;
		var color = RenderColor( entity );
		var go = new GameObject( parent, true, $"{entity.ClassName} {System.IO.Path.GetFileNameWithoutExtension( name )}" );
		go.WorldPosition = inSky ? sky.ToWorld( entity.Origin ) : entity.Origin;
		var renderer = go.Components.Create<SpriteRenderer>();
		renderer.Sprite = sprite;
		renderer.Size = size * scale * (inSky ? sky.Scale : 1);
		renderer.Color = color;
		renderer.Additive = rendermode is 3 or 5 or 9 || entity.ClassName == "env_glow";
		renderer.Lighting = false;
		renderer.Shadows = false;
		renderer.Billboard = SpriteRenderer.BillboardMode.Always;
		// Spawnflag 1 is "start on"; a sprite nothing can name can't be turned on, so Source shows it anyway.
		if ( !string.IsNullOrEmpty( entity.Get( "targetname" ) ) )
		{
			BindEntity( go, entity, Vector3.Zero );
			renderer.Enabled = (entity.GetInt( "spawnflags" ) & 1) != 0;
		}
		stats.Sprites++;
	}

	/// <summary>env_lightglow: an additive glow of the given size, in the entity's colour.</summary>
	void AddLightGlow( GameObject parent, BspEntity entity, SkyboxInfo sky )
	{
		var sprite = SpriteFor( "sprites/light_glow03", out _ );
		if ( sprite is null ) return;
		float w = entity.GetFloat( "HorizontalGlowSize", 30 ), h = entity.GetFloat( "VerticalGlowSize", 30 );
		bool inSky = InSkybox( entity.Origin, sky );
		if ( Elsewhere( inSky ) ) return;
		var go = new GameObject( parent, true, "env_lightglow" );
		go.WorldPosition = inSky ? sky.ToWorld( entity.Origin ) : entity.Origin;
		var renderer = go.Components.Create<SpriteRenderer>();
		renderer.Sprite = sprite;
		// Source sizes the glow on screen; at its usual viewing distances about four units per unit of size.
		renderer.Size = new Vector2( w, h ) * 4 * (inSky ? sky.Scale : 1);
		renderer.Color = RenderColor( entity );
		renderer.Additive = true;
		renderer.Lighting = false;
		renderer.Shadows = false;
		renderer.Billboard = SpriteRenderer.BillboardMode.Always;
		stats.Sprites++;
	}

	static string SpriteMaterial( string model )
	{
		var name = Content.GameContent.Normalize( model );
		var extension = System.IO.Path.GetExtension( name );
		if ( extension is ".vmt" or ".spr" ) name = name[..^extension.Length];
		if ( name.StartsWith( "materials/", StringComparison.Ordinal ) ) name = name["materials/".Length..];
		return name;
	}

	static Color RenderColor( BspEntity entity )
	{
		var c = entity.GetNumbers( "rendercolor" );
		float a = entity.GetFloat( "renderamt", 255 ) / 255f;
		return c.Length >= 3 ? new Color( c[0] / 255f, c[1] / 255f, c[2] / 255f, a ) : Color.White.WithAlpha( a );
	}

	readonly Dictionary<string, (Sprite Sprite, Vector2 Size)> sprites = new( StringComparer.OrdinalIgnoreCase );

	Sprite SpriteFor( string material, out Vector2 size )
	{
		if ( !sprites.TryGetValue( material, out var entry ) )
		{
			var (_, texture) = materials.BaseTexture( material );
			entry = texture is null ? (null, default) : (Embed( Sprite.FromTexture( texture ) ), new Vector2( texture.Width, texture.Height ));
			if ( texture is null ) Host.Report.Missing( "sprite", $"{file}:{material}" );
			sprites[material] = entry;
		}
		size = entry.Size;
		return entry.Sprite;
	}

	/// <summary>
	/// An infodecal, projected onto the nearest brush surface within a few units, as the texture's size times
	/// $decalscale. DecalModulate decals darken what they're on, so they multiply; the rest blend by alpha.
	/// </summary>
	void AddDecal( GameObject parent, BspEntity entity, SkyboxInfo sky )
	{
		var name = entity.Get( "texture" );
		if ( string.IsNullOrWhiteSpace( name ) ) return;
		var definition = DecalFor( name );
		if ( definition is null ) return;
		if ( NearestSurface( entity.Origin, 12 ) is not { } hit ) return;

		bool inSky = InSkybox( entity.Origin, sky );
		if ( Elsewhere( inSky ) ) return;
		var go = new GameObject( parent, true, $"infodecal {System.IO.Path.GetFileName( name )}" );
		go.WorldPosition = inSky ? sky.ToWorld( hit.Point ) : hit.Point;
		// The decal projects along its forward axis, into the surface; Source aligns its up with world up
		// where it can (walls), and with world forward on floors and ceilings.
		var forward = -hit.Normal;
		var up = MathF.Abs( forward.z ) > 0.9f ? Vector3.Forward : Vector3.Up;
		go.WorldRotation = Rotation.LookAt( forward, up );
		if ( inSky ) go.WorldScale = sky.Scale;
		var decal = go.Components.Create<Decal>();
		decal.Decals = [definition];
		decal.Size = Vector2.One;
		decal.Depth = 8;
		decal.LifeTime = 0;
		// The world is drawn with its lightmap baked into its colour, which a decal replaces, so the decal
		// carries the light of the spot it's on.
		decal.ColorTint = LightAt( hit.Face, hit.Point );
		stats.Decals++;
	}

	readonly Dictionary<string, DecalDefinition> decals = new( StringComparer.OrdinalIgnoreCase );

	DecalDefinition DecalFor( string material )
	{
		if ( decals.TryGetValue( material, out var cached ) ) return cached;
		DecalDefinition definition = null;
		var (vmt, texture) = materials.BaseTexture( material );
		if ( texture is not null )
		{
			float scale = vmt.GetFloat( "$decalscale", 1 );
			definition = Embed( new DecalDefinition
			{
				ColorTexture = texture,
				Width = texture.Width * scale,
				Height = texture.Height * scale,
				BlendMode = vmt.Shader == "decalmodulate" ? Sandbox.Rendering.DecalBlendMode.Multiply : Sandbox.Rendering.DecalBlendMode.Alpha,
			} );
		}
		else Host.Report.Missing( "decal", $"{file}:{material}" );
		decals[material] = definition;
		return definition;
	}

	/// <summary>The closest brush face to a point within <paramref name="range"/>, with the point projected onto it.</summary>
	(Vector3 Point, Vector3 Normal, int Face)? NearestSurface( Vector3 point, float range )
	{
		(Vector3, Vector3, int)? best = null;
		float bestDistance = range;
		for ( int f = 0; f < bsp.Faces.Length; f++ )
		{
			var face = bsp.Faces[f];
			if ( face.EdgeCount < 3 || face.Plane >= bsp.Planes.Length ) continue;
			if ( (bsp.TexInfo[face.TexInfo].Flags & (BspFile.SurfSky | BspFile.SurfSky2D | BspFile.SurfNoDraw | BspFile.SurfTrigger)) != 0 ) continue;
			var plane = bsp.Planes[face.Plane];
			// The plane number already names the plane facing the face's front (see WorldGeometry.FaceNormal).
			var normal = plane.Normal;
			float dist = plane.Distance;
			float d = Vector3.Dot( normal, point ) - dist;
			// Decals sit on the front of a surface.
			if ( d < -1 || d >= bestDistance ) continue;
			var projected = point - normal * d;
			if ( !InsidePolygon( bsp.FaceVertices( face ), normal, projected ) ) continue;
			bestDistance = MathF.Max( d, 0 );
			best = (projected, normal, f);
		}
		return best;
	}

	/// <summary>The baked light at a point on a face, exposed as the world is, or white for unlit faces.</summary>
	Color LightAt( int faceIndex, Vector3 point )
	{
		var face = bsp.Faces[faceIndex];
		if ( face.LightOffset < 0 || face.StyleCount == 0 ) return Color.White;
		var info = bsp.TexInfo[face.TexInfo];
		int w = face.LightmapWidth + 1, h = face.LightmapHeight + 1;
		float s = Vector3.Dot( point, new Vector3( info.LightmapS.x, info.LightmapS.y, info.LightmapS.z ) ) + info.LightmapS.w - face.LightmapMinsS;
		float t = Vector3.Dot( point, new Vector3( info.LightmapT.x, info.LightmapT.y, info.LightmapT.z ) ) + info.LightmapT.w - face.LightmapMinsT;
		int x = Math.Clamp( (int)MathF.Round( s ), 0, w - 1 ), y = Math.Clamp( (int)MathF.Round( t ), 0, h - 1 );
		int o = face.LightOffset + (y * w + x) * 4;
		if ( o + 4 > bsp.Lighting.Length ) return Color.White;
		float scale = MathF.Pow( 2, (sbyte)bsp.Lighting[o + 3] ) / 255f * stats.Exposure;
		return new Color( Math.Min( bsp.Lighting[o] * scale, 1 ), Math.Min( bsp.Lighting[o + 1] * scale, 1 ), Math.Min( bsp.Lighting[o + 2] * scale, 1 ) );
	}

	static bool InsidePolygon( Vector3[] polygon, Vector3 normal, Vector3 point )
	{
		if ( polygon.Length < 3 ) return false;
		// A point inside a convex polygon is on the same side of every edge, whichever way it's wound.
		int sign = 0;
		for ( int i = 0; i < polygon.Length; i++ )
		{
			var a = polygon[i];
			var b = polygon[(i + 1) % polygon.Length];
			var edge = b - a;
			float side = Vector3.Dot( Vector3.Cross( edge, point - a ), normal ) / Math.Max( edge.Length, 1e-3f );
			if ( MathF.Abs( side ) < 0.25f ) continue;
			int s = side > 0 ? 1 : -1;
			if ( sign == 0 ) sign = s;
			else if ( s != sign ) return false;
		}
		return true;
	}

	/// <summary>
	/// move_rope and keyframe_rope chains, linked by NextKey, drawn as sagging cylinders. Source simulates
	/// the rope; this hangs each span as a parabola whose length is the span plus its Slack.
	/// </summary>
	void BuildRopes( GameObject world, List<BspEntity> entities, SkyboxInfo sky )
	{
		var byName = new Dictionary<string, BspEntity>( StringComparer.OrdinalIgnoreCase );
		foreach ( var e in entities )
		{
			if ( e.ClassName is not ("move_rope" or "keyframe_rope") ) continue;
			var name = e.Get( "targetname" );
			if ( !string.IsNullOrEmpty( name ) ) byName.TryAdd( name, e );
		}
		GameObject parent = null;
		foreach ( var start in entities.Where( e => e.ClassName == "move_rope" ) )
		{
			try
			{
				var current = start;
				var seen = new HashSet<BspEntity>();
				while ( current is not null && seen.Add( current ) )
				{
					var nextName = current.Get( "NextKey" );
					if ( string.IsNullOrEmpty( nextName ) || !byName.TryGetValue( nextName, out var next ) ) break;
					parent ??= new GameObject( world, true, "ropes" );
					AddRope( parent, current, next, sky );
					current = next;
				}
			}
			catch ( Exception e )
			{
				Host.Report.Fail<object>( "map entity", $"{file}:move_rope", e.Message, null );
			}
		}
	}

	readonly Dictionary<string, Material> ropeMaterials = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The rope's texture on the line shader, which is what the line renderer draws with.</summary>
	Material RopeMaterial( string name )
	{
		if ( ropeMaterials.TryGetValue( name, out var cached ) ) return cached;
		Material material = null;
		var (_, texture) = materials.BaseTexture( name );
		if ( texture is not null )
		{
			material = Material.Create( $"{RuntimePath}/rope_{name.Replace( '/', '_' )}.vmat", "shaders/line.shader", anonymous: false );
			material?.Set( "g_tColor", texture );
			if ( material is not null ) keepAlive.Add( material );
		}
		ropeMaterials[name] = material;
		return material;
	}

	void AddRope( GameObject parent, BspEntity from, BspEntity to, SkyboxInfo sky )
	{
		var a = from.Origin;
		var b = to.Origin;
		float span = a.Distance( b );
		if ( span < 1 ) return;
		float slack = Math.Max( 0, from.GetFloat( "Slack", 25 ) );
		// A parabola of span L and sag h is about L + 8h²/(3L) long.
		float sag = MathF.Sqrt( 3f * span * slack / 8f );
		int segments = Math.Clamp( (int)(span / 16), 12, 48 );
		bool inSky = InSkybox( a, sky );
		if ( Elsewhere( inSky ) ) return;
		var points = new List<Vector3>( segments + 1 );
		for ( int i = 0; i <= segments; i++ )
		{
			float t = i / (float)segments;
			var p = Vector3.Lerp( a, b, t ) - Vector3.Up * (4 * sag * t * (1 - t));
			points.Add( inSky ? sky.ToWorld( p ) : p );
		}

		var go = new GameObject( parent, true, string.IsNullOrEmpty( from.Get( "targetname" ) ) ? "rope" : $"rope {from.Get( "targetname" )}" );
		go.WorldPosition = points[0];
		var line = go.Components.Create<LineRenderer>();
		line.UseVectorPoints = true;
		line.VectorPoints = points;
		line.Face = SceneLineObject.FaceMode.Cylinder;
		line.CylinderSegments = 6;
		float width = Math.Max( 0.5f, from.GetFloat( "Width", 2 ) ) * (inSky ? sky.Scale : 1);
		line.Width = width;
		line.Lighting = true;
		line.Opaque = true;
		line.CastShadows = false;
		var material = RopeMaterial( SpriteMaterial( from.Get( "RopeMaterial" ) ?? "cable/cable" ) );
		if ( material is not null )
		{
			var texturing = TrailTextureConfig.Default;
			texturing.Material = material;
			texturing.WorldSpace = true;
			texturing.UnitsPerTexture = Math.Max( 8, width * 8 );
			line.Texturing = texturing;
			line.Color = Color.White;
		}
		else line.Color = new Color( 0.1f, 0.1f, 0.1f );
		stats.Ropes++;
	}
}
