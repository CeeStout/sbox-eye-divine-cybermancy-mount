using System;
using EyeMount.Formats.KeyValues;
using EyeMount.Formats.Vtf;

namespace EyeMount.Loaders;

/// <summary>
/// Converts a VMT into a material on s&amp;box's standard shader. Source shaders are mapped by what they look like:
/// lit (LightmappedGeneric, VertexLitGeneric, WorldVertexTransition), unlit (UnlitGeneric, UnlitTwoTexture, Sprite),
/// and a few special cases (Water, Refract, decals). Anything else falls back to an unlit material from $basetexture.
/// </summary>
internal sealed class MaterialLoader : ResourceLoader<EyeGameMount>
{
	readonly string file;

	public MaterialLoader( string file ) => this.file = file;

	protected override object Load()
	{
		try
		{
			var material = Host.Materials.Build( file, Path );
			if ( material is null ) return Host.Report.Fail( "material", file, "unreadable VMT", Material.Load( "materials/dev/dev_measuregeneric01.vmat" ) );
			Host.Report.Success( "material" );
			return material;
		}
		catch ( Exception e )
		{
			return Host.Report.Fail( "material", file, e.Message, Material.Load( "materials/dev/dev_measuregeneric01.vmat" ) );
		}
	}
}

/// <summary>How a Source shader is reproduced.</summary>
internal enum ShaderClass { Lit, Unlit, Water, Refract, Decal, Sky, Unsupported }

/// <summary>Builds materials and the textures they derive (repacked normal maps, masks), sharing them between materials.</summary>
internal sealed class MaterialFactory
{
	const string StandardShader = "shaders/standard.shader";
	/// <summary>Mount default opacity for Source water surfaces, which have no refraction here.</summary>
	internal const float WaterOpacity = 0.6f;

	readonly EyeGameMount mount;
	readonly Content.IContentSource content;
	readonly Dictionary<string, Texture> derived = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, VmtFile> vmts = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Material> local = new( StringComparer.OrdinalIgnoreCase );
	readonly object sync = new();

	/// <summary>
	/// A factory reading from <paramref name="content"/>: the game's search paths by default, or a map's pakfile
	/// layered over them. Files the game has are loaded through their mount paths and shared; files only the
	/// pakfile has are built here and cached by this factory.
	/// </summary>
	public MaterialFactory( EyeGameMount mount, Content.IContentSource content = null )
	{
		this.mount = mount;
		this.content = content ?? mount.Content;
	}

	public void Clear()
	{
		lock ( sync )
		{
			derived.Clear();
			vmts.Clear();
			local.Clear();
		}
	}

	public static ShaderClass Classify( string shader ) => shader switch
	{
		"lightmappedgeneric" or "vertexlitgeneric" or "worldvertextransition" or "lightmappedtwotexture"
			or "vertexlitgeneric_dx6" or "lightmappedgeneric_dx9" or "basetimesmod2xenvmap" or "cable"
			or "decalbasetimeslightmapalphablendselfillum" or "teeth" or "eyes" or "eyerefract" => ShaderClass.Lit,
		"unlitgeneric" or "unlittwotexture" or "sprite" or "spritecard" or "monitorscreen" or "windowimposter"
			or "particlesphere" or "wireframe" or "modulate" => ShaderClass.Unlit,
		"water" => ShaderClass.Water,
		"refract" => ShaderClass.Refract,
		"decalmodulate" => ShaderClass.Decal,
		"sky" => ShaderClass.Sky,
		_ => ShaderClass.Unsupported
	};

	/// <summary>Read and cache a VMT by its path (with or without "materials/" and ".vmt").</summary>
	public VmtFile GetVmt( string path )
	{
		path = MaterialPath( path );
		lock ( sync )
		{
			if ( vmts.TryGetValue( path, out var cached ) ) return cached;
		}
		var text = content.ReadText( path );
		var vmt = text is null ? null : VmtFile.Parse( text, inc => content.ReadText( MaterialPath( inc ) ) );
		lock ( sync ) vmts[path] = vmt;
		return vmt;
	}

	public static string MaterialPath( string name )
	{
		name = Content.GameContent.Normalize( name );
		if ( !name.StartsWith( "materials/", StringComparison.Ordinal ) ) name = "materials/" + name;
		if ( !name.EndsWith( ".vmt", StringComparison.Ordinal ) ) name += ".vmt";
		return name;
	}

	public static string TexturePath( string name )
	{
		name = Content.GameContent.Normalize( name );
		// Source drops the extension of a texture name, so "skybox/noctis_hdrbk.hdr" is noctis_hdrbk.vtf.
		var extension = System.IO.Path.GetExtension( name );
		if ( extension is ".vtf" or ".hdr" or ".tga" or ".psd" or ".png" or ".jpg" ) name = name[..^extension.Length];
		if ( !name.StartsWith( "materials/", StringComparison.Ordinal ) ) name = "materials/" + name;
		return name + ".vtf";
	}

	/// <summary>The mount path of a material by Source name, or null if it doesn't exist.</summary>
	public string MountMaterialPath( string name )
	{
		var path = MaterialPath( name );
		return content.IsShared( path ) ? $"mount://{mount.Ident}/{path}.vmat" : null;
	}

	/// <summary>Load a material by Source name, falling back to an error material when it's missing.</summary>
	public Material LoadMaterial( string name )
	{
		var path = MountMaterialPath( name );
		if ( path is not null ) return Material.Load( path );

		var file = MaterialPath( name );
		if ( content.Exists( file ) )
		{
			lock ( sync )
			{
				if ( local.TryGetValue( file, out var cached ) ) return cached;
			}
			Material built = null;
			try { built = Build( file, file + ".vmat" ); }
			catch ( Exception e ) { mount.Report.Fail<object>( "material", file, e.Message, null ); }
			built ??= Material.Load( "materials/dev/dev_measuregeneric01.vmat" );
			lock ( sync ) local[file] = built;
			return built;
		}

		mount.Report.Missing( "material", file );
		return Material.Load( "materials/dev/dev_measuregeneric01.vmat" );
	}

	/// <summary>A material's VMT and base texture, for entities that draw a texture themselves (sprites, decals).</summary>
	public (VmtFile Vmt, Texture Texture) BaseTexture( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) return (null, null);
		var vmt = GetVmt( name );
		return (vmt, vmt is null ? null : LoadTexture( vmt.GetString( "$basetexture" ) ));
	}

	Texture LoadTexture( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) return null;
		var path = TexturePath( name );
		if ( !content.Exists( path ) )
		{
			// Render targets and engine textures ("_rt_FullFrameFB", "engine/...") are not files.
			if ( !name.StartsWith( '_' ) && !name.StartsWith( "engine", StringComparison.OrdinalIgnoreCase ) )
				mount.Report.Missing( "texture", path );
			return null;
		}
		if ( content.IsShared( path ) )
		{
			var shared = Texture.Load( $"mount://{mount.Ident}/{path}.vtex", false );
			return shared is { IsError: false } ? shared : null;
		}

		// Only the map's pakfile has it: build it here, once per factory.
		var key = "pak:" + path;
		lock ( sync )
		{
			if ( derived.TryGetValue( key, out var cached ) ) return cached;
		}
		Texture texture = null;
		try
		{
			var vtf = VtfFile.Read( content.Read( path ) );
			texture = TextureLoader.Create( vtf, path );
		}
		catch ( Exception e ) { mount.Report.Fail<object>( "texture", path, e.Message, null ); }
		lock ( sync ) derived[key] = texture;
		return texture;
	}

	VtfFile ReadVtf( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) return null;
		var bytes = content.Read( TexturePath( name ) );
		if ( bytes is null ) return null;
		try { return VtfFile.Read( bytes ); } catch { return null; }
	}

	public Material Build( string file, string resourcePath )
	{
		var vmt = GetVmt( file );
		if ( vmt is null ) return null;
		var kind = Classify( vmt.Shader );
		var material = Material.Create( resourcePath, StandardShader );
		if ( material is null ) return null;

		var baseName = vmt.GetString( "$basetexture" );
		var baseTexture = LoadTexture( baseName );
		// The standard shader samples occlusion from its own texture, and an unset texture is the engine's error
		// checker: ambient light would be darkened in squares. Source materials carry no occlusion map.
		material.Set( "AmbientOcclusion", Texture.White );
		// The engine takes this from a compiled material. One made at runtime has to say it itself, or models
		// that use it are never lit by light probe volumes: not by the maps' ambient light, only by their lights.
		material.Attributes.Set( "NeedsLightProbe", true );

		bool translucent = vmt.GetBool( "$translucent" ) || vmt.GetBool( "$vertexalpha" ) && !vmt.GetBool( "$alphatest" );
		bool additive = vmt.GetBool( "$additive" );
		bool alphaTest = vmt.GetBool( "$alphatest" );
		bool selfIllum = vmt.GetBool( "$selfillum" );
		bool noCull = vmt.GetBool( "$nocull" ) || kind is ShaderClass.Unlit && vmt.Shader.StartsWith( "sprite", StringComparison.Ordinal );
		float alpha = vmt.GetFloat( "$alpha", 1 );
		// A material that flickers through $alpha shows its middle value: materials here don't change over time.
		if ( SineMiddle( vmt, "$alpha" ) is { } middle ) alpha = middle;
		if ( alpha < 0.999f ) translucent = true;

		// Shader specifics
		switch ( kind )
		{
			case ShaderClass.Water:
			case ShaderClass.Refract:
				translucent = true;
				alpha = kind == ShaderClass.Water ? WaterOpacity : 0.25f;
				break;
			case ShaderClass.Decal:
				// DecalModulate darkens what's under it: approximate with translucent darkening.
				translucent = true;
				break;
			case ShaderClass.Unsupported:
				mount.Report.Fallback( vmt.Shader, file );
				break;
		}

		bool unlit = kind is ShaderClass.Unlit or ShaderClass.Sky or ShaderClass.Unsupported;
		if ( vmt.Shader is "sprite" or "spritecard" && !translucent && !alphaTest ) additive = vmt.GetBool( "$additive", true );
		// Glowing additive surfaces (energy doors, grilles) add their own light, whatever falls on them.
		if ( additive && selfIllum ) unlit = true;

		// Source adds a texture at full strength unless the material is also translucent; the standard shader
		// always scales by alpha, so an alpha meant for something else is left out of the texture.
		if ( additive && !translucent && baseTexture is not null ) baseTexture = WithoutAlpha( baseName ) ?? baseTexture;
		bool dark = kind == ShaderClass.Lit && !unlit && !additive && !translucent;
		var darkened = dark ? DarkAlbedo( vmt, baseName, alphaTest ) : null;
		if ( darkened is not null ) material.SetFeature( "F_METALNESS_TEXTURE", 1 );
		// With an alpha test the colour's alpha is the cutout, and the shader reads metalness from a map of its own.
		if ( alphaTest && darkened is not null ) material.Set( "MetalnessMap", darkened );
		material.Set( "Color", (alphaTest ? null : darkened) ?? baseTexture ?? Texture.White );

		if ( additive )
		{
			// The additive blend state only applies to a translucent material; alone, it draws opaque.
			material.SetFeature( "F_ADDITIVE_BLEND", 1 );
			material.SetFeature( "F_TRANSLUCENT", 1 );
		}
		else if ( translucent ) material.SetFeature( "F_TRANSLUCENT", 1 );
		else if ( alphaTest ) material.SetFeature( "F_ALPHA_TEST", 1 );
		if ( alphaTest ) material.Set( "AlphaTestReference", Math.Clamp( vmt.GetFloat( "$alphatestreference", 0.5f ), 0.01f, 0.99f ) );
		if ( translucent || additive ) material.Set( "OpacityScale", Math.Clamp( alpha, 0, 1 ) );
		if ( noCull ) material.SetFeature( "F_RENDER_BACKFACES", 1 );

		// Tint: $color for brushes/unlit, $color2 for models. Source colors are gamma-space like s&box's ColorTint.
		var tint = vmt.GetVector( "$color2" ) ?? vmt.GetVector( "$color" );
		if ( kind == ShaderClass.Water && vmt.GetVector( "$fogcolor" ) is { } fog ) tint = fog;
		if ( kind == ShaderClass.Decal ) tint = new Vector3( 0.35f );
		if ( tint is { } t ) material.Set( "ColorTint", t );

		// Texture transform and scrolling
		if ( vmt.GetTransform( "$basetexturetransform" ) is { } xf )
		{
			material.Set( "TexCoordScale", xf.Scale );
			material.Set( "TexCoordOffset", xf.Translate );
		}
		var scroll = ScrollRate( vmt, "$basetexturetransform" );
		if ( scroll is { } rate ) material.Set( "TexCoordScrollSpeed", rate );

		// Normal + roughness, packed the way the standard shader's "complex" layout reads them.
		var normalName = vmt.GetString( "$bumpmap" ) ?? vmt.GetString( "$normalmap" );
		if ( vmt.GetBool( "$ssbump" ) ) normalName = null; // self-shadowed bump maps are not tangent normals
		material.Set( "Normal", NormalRoughness( vmt, normalName, unlit ) );
		material.Set( "Metalness", 0f );

		// Self-illumination: the base alpha (or $selfillummask) masks the base colour.
		if ( selfIllum && !unlit )
		{
			var mask = SelfIllumMask( vmt, baseName );
			if ( mask is not null )
			{
				material.SetFeature( "F_SELF_ILLUM", 1 );
				material.Set( "SelfIllumMask", mask );
				material.Set( "SelfIllumAlbedoFactor", 1f );
				material.Set( "SelfIllumScale", 1f );
				if ( vmt.GetVector( "$selfillumtint" ) is { } sit ) material.Set( "SelfIllumTint", sit );
			}
		}

		// Detail textures: Mod2X maps directly, the other blend modes are approximated by overlay.
		if ( LoadTexture( vmt.GetString( "$detail" ) ) is { } detail && !unlit )
		{
			int mode = (int)vmt.GetFloat( "$detailblendmode", 0 );
			material.SetFeature( "F_DETAIL_TEXTURE", mode == 0 ? 1 : 2 );
			material.Set( "Detail", detail );
			material.Set( "DetailBlendToFull", 1f );
			material.Set( "DetailBlendFactor", Math.Clamp( vmt.GetFloat( "$detailblendfactor", 1 ), 0, 1 ) );
			var scale = vmt.GetFloat( "$detailscale", 4 );
			material.Set( "DetailTexCoordScale", new Vector2( scale, scale ) );
		}

		if ( unlit ) MakeUnlit( material, vmt, scroll ?? Vector2.Zero );
		return material;
	}

	/// <summary>
	/// Unlit: the base texture as it is, without lighting. UnlitTwoTexture multiplies it by a second texture, the
	/// scan lines and pixel grids of the game's screens, advertisements and holograms: the material is made fully
	/// metallic, which leaves an unlit surface no colour of its own, and emits the product of the two.
	/// </summary>
	void MakeUnlit( Material material, VmtFile vmt, Vector2 baseScroll )
	{
		material.SetFeature( "F_UNLIT", 1 );
		material.Set( "FogEnabled", true );
		if ( vmt.Shader != "unlittwotexture" || LoadTexture( vmt.GetString( "$texture2" ) ) is not { } second ) return;
		material.Set( "Metalness", 1f );
		material.SetFeature( "F_SELF_ILLUM", 1 );
		material.Set( "SelfIllumMask", second );
		material.Set( "SelfIllumAlbedoFactor", 1f );
		material.Set( "SelfIllumScale", 1f );
		// The shader scrolls the second texture on top of the first one's movement.
		var speed = (ScrollRate( vmt, "$texture2transform" ) ?? Vector2.Zero) - baseScroll;
		if ( speed != Vector2.Zero ) material.Set( "SelfIllumScrollSpeed", speed );
	}

	static bool Named( KeyValue proxy, string key, string value ) => (proxy.Get( key ) ?? "").Trim().Equals( value, StringComparison.OrdinalIgnoreCase );

	static float Number( KeyValue proxy, string key, float fallback = 0 ) =>
		float.TryParse( proxy.Get( key ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) ? v : fallback;

	static IEnumerable<KeyValue> ProxiesOf( VmtFile vmt, string name ) => vmt.Proxies.Where( p => p.Key.Equals( name, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>How fast a texture transform moves: a TextureScroll proxy, or LinearRamps feeding a TextureTransform.</summary>
	static Vector2? ScrollRate( VmtFile vmt, string target )
	{
		foreach ( var proxy in ProxiesOf( vmt, "TextureScroll" ) )
		{
			if ( !Named( proxy, "texturescrollvar", target ) ) continue;
			var rate = Number( proxy, "texturescrollrate" );
			var rad = Number( proxy, "texturescrollangle" ) * MathF.PI / 180f;
			return new Vector2( MathF.Cos( rad ) * rate, MathF.Sin( rad ) * rate );
		}
		foreach ( var proxy in ProxiesOf( vmt, "TextureTransform" ) )
		{
			if ( !Named( proxy, "resultVar", target ) || proxy.Get( "translateVar" ) is not { Length: > 0 } offset ) continue;
			var speed = Vector2.Zero;
			foreach ( var ramp in ProxiesOf( vmt, "LinearRamp" ) )
			{
				if ( Named( ramp, "resultVar", offset + "[0]" ) ) speed.x = Number( ramp, "rate" );
				if ( Named( ramp, "resultVar", offset + "[1]" ) ) speed.y = Number( ramp, "rate" );
			}
			if ( speed != Vector2.Zero ) return speed;
		}
		return null;
	}

	/// <summary>The middle of the range a Sine proxy moves a parameter through, if one does.</summary>
	static float? SineMiddle( VmtFile vmt, string target )
	{
		foreach ( var proxy in ProxiesOf( vmt, "Sine" ) )
			if ( Named( proxy, "resultVar", target ) ) return Math.Clamp( (Number( proxy, "sinemin" ) + Number( proxy, "sinemax", 1 )) / 2, 0, 1 );
		return null;
	}

	/// <summary>A copy of a texture with opaque alpha, or null when its alpha is opaque already.</summary>
	Texture WithoutAlpha( string name )
	{
		var key = "opaque:" + name;
		lock ( sync )
		{
			if ( derived.TryGetValue( key, out var cached ) ) return cached;
		}
		Texture texture = null;
		if ( ReadVtf( name ) is { HasAlpha: true, IsCubemap: false } vtf )
		{
			var rgba = TextureLoader.DecodeRgba( vtf );
			for ( int i = 3; i < rgba.Length; i += 4 ) rgba[i] = 255;
			texture = Texture.Create( vtf.Width, vtf.Height, ImageFormat.RGBA8888 ).WithName( key ).WithMips().WithData( rgba ).Finish();
		}
		lock ( sync ) derived[key] = texture;
		return texture;
	}

	/// <summary>Linear luminance at which a texel is no longer treated as dark (see <see cref="DarkAlbedo"/>).</summary>
	const float DarkLuminance = 0.08f;

	/// <summary>
	/// The base texture of a phong or environment mapped model whose dark parts would wash out. Source gives those
	/// no reflection where the mask is black, while a physically based surface always reflects 4% of its surroundings,
	/// more than a nearly black texel's own colour: a gun drawn almost black turns flat grey. Metalness, which the
	/// shader reads from the colour's alpha, replaces that 4% with the texel's own colour, so it is raised where a
	/// texel is both dark and masked. Null when too little of the texture is, and the plain texture is right.
	/// With <paramref name="separate"/> it's the metalness alone, as a map of its own.
	/// </summary>
	Texture DarkAlbedo( VmtFile vmt, string baseName, bool separate )
	{
		if ( !vmt.Shader.StartsWith( "vertexlitgeneric", StringComparison.Ordinal ) ) return null;
		bool phong = vmt.GetBool( "$phong" );
		if ( !phong && vmt.GetString( "$envmap" ) is null ) return null;
		bool inBase = phong ? vmt.GetBool( "$basemapalphaphongmask" ) : vmt.GetBool( "$basealphaenvmapmask" );
		var normalName = inBase || !phong && !vmt.GetBool( "$normalmapalphaenvmapmask" ) ? null : vmt.GetString( "$bumpmap" ) ?? vmt.GetString( "$normalmap" );
		if ( !inBase && normalName is null ) return null;

		var key = $"dark:{baseName}:{normalName}:{inBase}:{phong}:{separate}";
		lock ( sync )
		{
			if ( derived.TryGetValue( key, out var cached ) ) return cached;
		}
		Texture texture = null;
		var vtf = ReadVtf( baseName );
		var maskVtf = inBase ? vtf : ReadVtf( normalName );
		if ( vtf is { IsCubemap: false } && maskVtf is not null )
		{
			var rgba = TextureLoader.DecodeRgba( vtf );
			var mask = inBase ? rgba : TextureLoader.DecodeRgba( maskVtf );
			int width = vtf.Width, height = vtf.Height, affected = 0;
			for ( int y = 0; y < height; y++ )
			{
				int maskRow = y * maskVtf.Height / height * maskVtf.Width;
				for ( int x = 0; x < width; x++ )
				{
					int i = (y * width + x) * 4;
					float gloss = mask[(maskRow + x * maskVtf.Width / width) * 4 + 3] / 255f;
					// $basealphaenvmapmask is inverted: opaque alpha means no reflection.
					if ( inBase && !phong ) gloss = 1 - gloss;
					float luminance = 0.2126f * Linear[rgba[i]] + 0.7152f * Linear[rgba[i + 1]] + 0.0722f * Linear[rgba[i + 2]];
					float metal = (1 - gloss) * Math.Clamp( 1.5f - 1.5f * luminance / DarkLuminance, 0, 1 );
					if ( metal > 0.5f ) affected++;
					if ( separate )
					{
						rgba[i] = rgba[i + 1] = rgba[i + 2] = ToByte( metal );
						rgba[i + 3] = 255;
					}
					else rgba[i + 3] = ToByte( metal );
				}
			}
			if ( affected > width * height / 8 )
				texture = Texture.Create( width, height, ImageFormat.RGBA8888 ).WithName( key ).WithMips().WithData( rgba ).Finish();
		}
		lock ( sync ) derived[key] = texture;
		return texture;
	}

	/// <summary>sRGB bytes as linear light.</summary>
	static readonly float[] Linear = Enumerable.Range( 0, 256 ).Select( i => i / 255f <= 0.04045f ? i / 255f / 12.92f : MathF.Pow( (i / 255f + 0.055f) / 1.055f, 2.4f ) ).ToArray();

	/// <summary>
	/// Source's specular response as a roughness value. Phong exponents map through the Blinn-Phong to GGX
	/// approximation; envmapped surfaces are moderately glossy; everything else is matte.
	/// </summary>
	static float BaseRoughness( VmtFile vmt, bool unlit )
	{
		if ( unlit ) return 1;
		if ( vmt.GetBool( "$phong" ) )
		{
			var exponent = Math.Max( 1, vmt.GetFloat( "$phongexponent", 5 ) );
			var boost = Math.Max( 0.1f, vmt.GetFloat( "$phongboost", 1 ) );
			var r = MathF.Sqrt( 2f / (exponent + 2f) );
			return Math.Clamp( r / MathF.Sqrt( MathF.Min( boost, 4 ) ), 0.25f, 0.95f );
		}
		if ( vmt.GetString( "$envmap" ) is not null )
		{
			var tint = vmt.GetVector( "$envmaptint" ) ?? Vector3.One;
			var strength = (tint.x + tint.y + tint.z) / 3f;
			return Math.Clamp( 0.85f - strength * 0.45f, 0.35f, 0.9f );
		}
		return 0.95f;
	}

	Texture NormalRoughness( VmtFile vmt, string normalName, bool unlit )
	{
		float baseRoughness = BaseRoughness( vmt, unlit );
		bool maskInNormalAlpha = vmt.GetBool( "$normalmapalphaenvmapmask" ) || vmt.GetBool( "$phong" ) && !vmt.GetBool( "$basemapalphaphongmask" );
		var key = $"normal:{normalName}:{baseRoughness:0.00}:{maskInNormalAlpha}";
		lock ( sync )
		{
			if ( derived.TryGetValue( key, out var cached ) ) return cached;
		}

		Texture texture;
		var vtf = ReadVtf( normalName );
		if ( vtf is null )
		{
			texture = FlatNormal( baseRoughness );
		}
		else
		{
			var rgba = TextureLoader.DecodeRgba( vtf );
			var packed = new byte[rgba.Length];
			for ( int i = 0; i < rgba.Length; i += 4 )
			{
				float x = rgba[i] / 127.5f - 1f;
				float y = rgba[i + 1] / 127.5f - 1f;
				float z = rgba[i + 2] / 127.5f - 1f;
				if ( z < 0 ) z = 0;
				float sum = MathF.Abs( x ) + MathF.Abs( y ) + z;
				if ( sum < 1e-5f ) { x = 0; y = 0; sum = 1; z = 1; }
				float px = x / sum, py = y / sum;
				packed[i] = ToByte( (px + py + 1.00392163f) * 0.5f );
				packed[i + 1] = ToByte( (px - py + 1.00392163f) * 0.5f );
				float mask = maskInNormalAlpha ? rgba[i + 3] / 255f : 1f;
				float roughness = maskInNormalAlpha ? 1f - (1f - baseRoughness) * mask : baseRoughness;
				packed[i + 2] = ToByte( roughness );
				packed[i + 3] = 255;
			}
			texture = Texture.Create( vtf.Width, vtf.Height, ImageFormat.RGBA8888 ).WithName( $"{normalName}_normal" ).WithMips().WithData( packed ).Finish();
		}

		lock ( sync ) derived[key] = texture;
		return texture;
	}

	Texture FlatNormal( float roughness )
	{
		var key = $"flat:{roughness:0.00}";
		lock ( sync )
		{
			if ( derived.TryGetValue( key, out var cached ) ) return cached;
		}
		var data = new byte[4 * 4 * 4];
		for ( int i = 0; i < data.Length; i += 4 )
		{
			data[i] = 128; data[i + 1] = 128; data[i + 2] = ToByte( roughness ); data[i + 3] = 255;
		}
		var texture = Texture.Create( 4, 4, ImageFormat.RGBA8888 ).WithName( key ).WithData( data ).Finish();
		lock ( sync ) derived[key] = texture;
		return texture;
	}

	Texture SelfIllumMask( VmtFile vmt, string baseName )
	{
		var maskName = vmt.GetString( "$selfillummask" );
		var source = maskName ?? baseName;
		if ( source is null ) return null;
		var key = $"selfillum:{source}:{maskName is not null}";
		lock ( sync )
		{
			if ( derived.TryGetValue( key, out var cached ) ) return cached;
		}
		var vtf = ReadVtf( source );
		if ( vtf is null ) return null;
		var rgba = TextureLoader.DecodeRgba( vtf );
		var mask = new byte[rgba.Length];
		for ( int i = 0; i < rgba.Length; i += 4 )
		{
			// A separate mask texture is greyscale in rgb; otherwise the mask is the base alpha.
			byte m = maskName is not null ? rgba[i] : rgba[i + 3];
			mask[i] = mask[i + 1] = mask[i + 2] = m;
			mask[i + 3] = 255;
		}
		var texture = Texture.Create( vtf.Width, vtf.Height, ImageFormat.RGBA8888 ).WithName( key ).WithMips().WithData( mask ).Finish();
		lock ( sync ) derived[key] = texture;
		return texture;
	}

	static byte ToByte( float v ) => (byte)Math.Clamp( (int)(v * 255f + 0.5f), 0, 255 );
}
