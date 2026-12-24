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
		material.Set( "Color", baseTexture ?? Texture.White );
		// The standard shader samples occlusion from its own texture, and an unset texture is the engine's error
		// checker: ambient light would be darkened in squares. Source materials carry no occlusion map.
		material.Set( "AmbientOcclusion", Texture.White );

		bool translucent = vmt.GetBool( "$translucent" ) || vmt.GetBool( "$vertexalpha" ) && !vmt.GetBool( "$alphatest" );
		bool additive = vmt.GetBool( "$additive" );
		bool alphaTest = vmt.GetBool( "$alphatest" );
		bool selfIllum = vmt.GetBool( "$selfillum" );
		bool noCull = vmt.GetBool( "$nocull" ) || kind is ShaderClass.Unlit && vmt.Shader.StartsWith( "sprite", StringComparison.Ordinal );
		float alpha = vmt.GetFloat( "$alpha", 1 );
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

		if ( additive ) material.SetFeature( "F_ADDITIVE_BLEND", 1 );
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
		if ( ScrollRate( vmt ) is { } scroll ) material.Set( "TexCoordScrollSpeed", scroll );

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

		if ( unlit ) MakeUnlit( material, baseTexture );
		return material;
	}

	/// <summary>Unlit: emissive from the base texture, no diffuse lighting.</summary>
	void MakeUnlit( Material material, Texture baseTexture )
	{
		material.SetFeature( "F_UNLIT", 1 );
		material.SetFeature( "F_SELF_ILLUM", 1 );
		material.Set( "SelfIllumMask", Texture.White );
		material.Set( "SelfIllumAlbedoFactor", 1f );
		material.Set( "SelfIllumScale", 1f );
		material.Set( "FogEnabled", true );
	}

	static Vector2? ScrollRate( VmtFile vmt )
	{
		foreach ( var proxy in vmt.Proxies )
		{
			if ( !proxy.Key.Equals( "TextureScroll", StringComparison.OrdinalIgnoreCase ) ) continue;
			var target = proxy.Get( "texturescrollvar" ) ?? "";
			if ( !target.Equals( "$basetexturetransform", StringComparison.OrdinalIgnoreCase ) ) continue;
			var rate = float.TryParse( proxy.Get( "texturescrollrate", "0" ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var r ) ? r : 0;
			var angle = float.TryParse( proxy.Get( "texturescrollangle", "0" ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a ) ? a : 0;
			var rad = angle * MathF.PI / 180f;
			return new Vector2( MathF.Cos( rad ) * rate, MathF.Sin( rad ) * rate );
		}
		return null;
	}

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
