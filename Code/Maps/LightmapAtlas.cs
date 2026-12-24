using System;
using EyeMount.Formats.Bsp;

namespace EyeMount.Maps;

/// <summary>Where one face's lightmap sits in the atlas.</summary>
internal readonly record struct LightmapRect( int Page, int X, int Y, int Width, int Height );

/// <summary>
/// Packs the faces' baked lightmaps (style 0, unbumped plane) into a few square pages and uploads them as
/// half-float textures. The values are stored divided by the standard shader's Mod2X factor, so a detail
/// texture in Mod2X mode multiplies the base colour by exactly the baked light.
/// </summary>
internal sealed class LightmapAtlas
{
	public const float Mod2X = 1.992156862745098f;
	public const int PageSize = 2048;

	sealed class Page
	{
		public readonly Half[] Pixels = new Half[PageSize * PageSize * 4];
		public readonly List<(int Y, int Height, int X)> Shelves = [];
		public int NextY;
	}

	readonly List<Page> pages = [];
	readonly List<Texture> textures = [];

	public int PageCount => Math.Max( pages.Count, textures.Count );

	/// <summary>The exposure baked into the uploaded light (1 = the map's own values).</summary>
	public float Exposure { get; private set; } = 1;
	public IReadOnlyList<Texture> Textures => textures;

	/// <summary>Allocate every lit face, tallest first so shelves pack tightly. Returns null for unlit faces.</summary>
	/// <param name="exposure">How the light is exposed: <see cref="AutoExposure"/>'s limits, or null for none.</param>
	/// <param name="exposureFaces">The faces the exposure is measured over, when not the ones allocated (a map's
	/// 3D skybox is exposed as the whole map is, so it matches the world around it).</param>
	public LightmapRect?[] Build( BspFile bsp, Func<int, bool> wantsFace, (float Min, float Max)? exposure = null, Func<int, bool> exposureFaces = null )
	{
		var rects = new LightmapRect?[bsp.Faces.Length];
		var order = Lit( bsp, wantsFace );
		order.Sort( ( a, b ) => (bsp.Faces[b].LightmapHeight).CompareTo( bsp.Faces[a].LightmapHeight ) );
		Exposure = exposure is { } limits ? AutoExposure( bsp, exposureFaces is null ? order : Lit( bsp, exposureFaces ), limits.Min, limits.Max ) : 1;

		foreach ( int i in order )
		{
			var f = bsp.Faces[i];
			int w = f.LightmapWidth + 1, h = f.LightmapHeight + 1;
			var rect = Allocate( w, h );
			rects[i] = rect;
			Blit( bsp.Lighting, f.LightOffset, rect );
		}
		return rects;
	}

	LightmapRect Allocate( int w, int h )
	{
		for ( int p = 0; p < pages.Count; p++ )
		{
			if ( TryPlace( pages[p], w, h, out int x, out int y ) ) return new LightmapRect( p, x, y, w, h );
		}
		var page = new Page();
		pages.Add( page );
		TryPlace( page, w, h, out int nx, out int ny );
		return new LightmapRect( pages.Count - 1, nx, ny, w, h );
	}

	static bool TryPlace( Page page, int w, int h, out int x, out int y )
	{
		for ( int s = 0; s < page.Shelves.Count; s++ )
		{
			var shelf = page.Shelves[s];
			if ( h <= shelf.Height && shelf.X + w <= PageSize )
			{
				x = shelf.X; y = shelf.Y;
				page.Shelves[s] = (shelf.Y, shelf.Height, shelf.X + w);
				return true;
			}
		}
		if ( page.NextY + h <= PageSize )
		{
			x = 0; y = page.NextY;
			page.Shelves.Add( (page.NextY, h, w) );
			page.NextY += h;
			return true;
		}
		x = y = 0;
		return false;
	}

	/// <summary>
	/// Source's HDR maps are lit for its auto-exposure, which scales the frame so that its average brightness
	/// lands near a target, within the map's (or the engine's default) min and max exposure. This does the same
	/// once, from the lightmaps: the median luminance of every lit texel is brought to <see cref="TargetLuminance"/>,
	/// within those limits. It does not adapt to where the camera is, as Source's does.
	/// </summary>
	static List<int> Lit( BspFile bsp, Func<int, bool> wantsFace )
	{
		var faces = new List<int>();
		for ( int i = 0; i < bsp.Faces.Length; i++ )
		{
			var f = bsp.Faces[i];
			if ( f.LightOffset < 0 || f.StyleCount == 0 || !wantsFace( i ) ) continue;
			int w = f.LightmapWidth + 1, h = f.LightmapHeight + 1;
			if ( w <= 0 || h <= 0 || w > PageSize || h > PageSize ) continue;
			if ( f.LightOffset + w * h * 4 > bsp.Lighting.Length ) continue;
			faces.Add( i );
		}
		return faces;
	}

	public static float AutoExposure( BspFile bsp, List<int> faces, float min, float max )
	{
		var lum = new List<float>();
		foreach ( int i in faces )
		{
			var f = bsp.Faces[i];
			int count = (f.LightmapWidth + 1) * (f.LightmapHeight + 1);
			for ( int t = 0; t < count; t += 3 )
			{
				int s = f.LightOffset + t * 4;
				float scale = MathF.Pow( 2, (sbyte)bsp.Lighting[s + 3] ) / 255f;
				lum.Add( (bsp.Lighting[s] * 0.2126f + bsp.Lighting[s + 1] * 0.7152f + bsp.Lighting[s + 2] * 0.0722f) * scale );
			}
		}
		if ( lum.Count == 0 ) return 1;
		lum.Sort();
		float median = Math.Max( lum[lum.Count / 2], 1e-4f );
		return Math.Clamp( TargetLuminance / median, min, max );
	}

	/// <summary>The median lightmap luminance auto-exposure aims for.</summary>
	public const float TargetLuminance = 0.5f;

	/// <summary>ColorRGBExp32 samples to linear light, exposed, divided by the Mod2X factor.</summary>
	void Blit( byte[] lighting, int offset, LightmapRect rect )
	{
		var pixels = pages[rect.Page].Pixels;
		for ( int ty = 0; ty < rect.Height; ty++ )
		{
			for ( int tx = 0; tx < rect.Width; tx++ )
			{
				int s = offset + (ty * rect.Width + tx) * 4;
				float scale = MathF.Pow( 2, (sbyte)lighting[s + 3] ) / 255f / Mod2X * Exposure;
				int d = (((rect.Y + ty) * PageSize) + rect.X + tx) * 4;
				pixels[d] = (Half)(lighting[s] * scale);
				pixels[d + 1] = (Half)(lighting[s + 1] * scale);
				pixels[d + 2] = (Half)(lighting[s + 2] * scale);
				pixels[d + 3] = (Half)1f;
			}
		}
	}

	/// <summary>Upload the pages. Only the used height of each page is uploaded; the rest stays black.</summary>
	public void Upload( string name )
	{
		textures.Clear();
		for ( int p = 0; p < pages.Count; p++ )
		{
			var page = pages[p];
			var bytes = new byte[page.Pixels.Length * 2];
			for ( int i = 0; i < page.Pixels.Length; i++ )
			{
				ushort bits = BitConverter.HalfToUInt16Bits( page.Pixels[i] );
				bytes[i * 2] = (byte)bits;
				bytes[i * 2 + 1] = (byte)(bits >> 8);
			}
			var texture = Texture.Create( PageSize, PageSize, ImageFormat.RGBA16161616F ).WithName( $"{name}_lightmap{p}" ).WithData( bytes ).Finish();
			textures.Add( texture );
		}
		// The CPU copies aren't needed once uploaded.
		pages.Clear();
	}

	/// <summary>The atlas coordinate of a point on a face with a lightmap.</summary>
	public static Vector2 Uv( in BspTexInfo info, in BspFace face, in LightmapRect rect, Vector3 position )
	{
		float s = Vector3.Dot( position, new Vector3( info.LightmapS.x, info.LightmapS.y, info.LightmapS.z ) ) + info.LightmapS.w - face.LightmapMinsS;
		float t = Vector3.Dot( position, new Vector3( info.LightmapT.x, info.LightmapT.y, info.LightmapT.z ) ) + info.LightmapT.w - face.LightmapMinsT;
		s = Math.Clamp( s, 0, rect.Width - 1 );
		t = Math.Clamp( t, 0, rect.Height - 1 );
		return new Vector2( (rect.X + s + 0.5f) / PageSize, (rect.Y + t + 0.5f) / PageSize );
	}
}
