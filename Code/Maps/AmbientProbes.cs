using System;
using System.Buffers.Binary;
using EyeMount.Formats.Bsp;

namespace EyeMount.Maps;

/// <summary>
/// The light that models get from their surroundings. Source lit them from ambient cubes vrad baked into the
/// map's leaves; s&amp;box lights them from a <see cref="LightProbeVolume"/>, a grid of the same six-direction
/// cubes. This resamples the leaf samples onto a regular grid over the world: each cell takes the samples of
/// the leaf its centre is in, weighted by distance, and cells in solid space take their neighbours' light.
/// </summary>
internal sealed class AmbientProbes
{
	/// <summary>Grid cells at most, so big maps get coarser cells rather than a huge texture.</summary>
	const int MaxCells = 300_000;
	const float MinCellSize = 64f;

	/// <summary>Source's cube order (+X -X +Y -Y +Z -Z) for each of the volume's face layers (+X +Y +Z -X -Y -Z).</summary>
	static readonly int[] SourceFace = [0, 2, 4, 1, 3, 5];

	public BBox Bounds { get; private set; }
	public Vector3Int Cells { get; private set; }
	public int Filled { get; private set; }

	Vector3[] cubes;

	/// <summary>Whether a map has the ambient samples the probes are built from.</summary>
	public static bool Available( BspFile bsp ) => bsp.Models.Length > 0 && bsp.AmbientSamples.Length > 0 && bsp.LeafAmbient.Length == bsp.Leafs.Length;

	/// <summary>Resample a map's leaf ambient lighting, scaled by the exposure its lightmaps were uploaded with.</summary>
	/// <param name="includes">Which of the map's areas to cover: the 3D skybox, often far off, has its own scene.</param>
	public static AmbientProbes Build( BspFile bsp, float exposure, Func<int, bool> includes )
	{
		if ( !Available( bsp ) ) return null;
		var world = bsp.Models[0];
		// Only as big as the space that can be seen, for the finest grid.
		var mins = new Vector3( float.MaxValue );
		var maxs = new Vector3( float.MinValue );
		foreach ( var leaf in bsp.Leafs )
		{
			if ( (leaf.Contents & BspFile.ContentsSolid) != 0 || leaf.Cluster < 0 || !includes( leaf.Area ) ) continue;
			mins = Vector3.Min( mins, leaf.Mins );
			maxs = Vector3.Max( maxs, leaf.Maxs );
		}
		if ( mins.x > maxs.x ) return null;
		mins = Vector3.Max( mins, world.Mins );
		maxs = Vector3.Min( maxs, world.Maxs );
		var size = maxs - mins;
		if ( size.x <= 0 || size.y <= 0 || size.z <= 0 ) return null;

		float cell = MinCellSize;
		Vector3Int count;
		while ( true )
		{
			count = new Vector3Int( Math.Max( 1, (int)MathF.Ceiling( size.x / cell ) ), Math.Max( 1, (int)MathF.Ceiling( size.y / cell ) ), Math.Max( 1, (int)MathF.Ceiling( size.z / cell ) ) );
			if ( (long)count.x * count.y * count.z <= MaxCells ) break;
			cell *= 1.25f;
		}

		var probes = new AmbientProbes { Cells = count, Bounds = new BBox( mins, mins + new Vector3( count.x, count.y, count.z ) * cell ) };
		int total = count.x * count.y * count.z;
		var cubes = new Vector3[total * 6];
		var known = new bool[total];
		var sum = new Vector3[6];

		for ( int z = 0; z < count.z; z++ )
			for ( int y = 0; y < count.y; y++ )
				for ( int x = 0; x < count.x; x++ )
				{
					var p = mins + new Vector3( x + 0.5f, y + 0.5f, z + 0.5f ) * cell;
					int leaf = bsp.FindLeaf( p, world.HeadNode );
					if ( leaf < 0 || (bsp.Leafs[leaf].Contents & BspFile.ContentsSolid) != 0 ) continue;
					var (n, first) = bsp.LeafAmbient[leaf];
					if ( n == 0 || first + n > bsp.AmbientSamples.Length ) continue;

					var l = bsp.Leafs[leaf];
					Array.Clear( sum );
					float weights = 0;
					for ( int s = first; s < first + n; s++ )
					{
						var sample = bsp.AmbientSamples[s];
						var at = l.Mins + (l.Maxs - l.Mins) * sample.Fraction;
						float w = 1f / (p.DistanceSquared( at ) + 1f);
						for ( int f = 0; f < 6; f++ ) sum[f] += sample.Cube[f] * w;
						weights += w;
					}
					int i = (z * count.y + y) * count.x + x;
					for ( int f = 0; f < 6; f++ ) cubes[i * 6 + f] = sum[f] / weights * exposure;
					known[i] = true;
					probes.Filled++;
				}

		if ( probes.Filled == 0 ) return null;
		probes.AddDirectLight( bsp, cubes, known, mins, cell, exposure );
		Dilate( cubes, known, count );
		probes.cubes = cubes;
		return probes;
	}

	/// <summary>Light below which a world light no longer adds to a cell (linear, before exposure).</summary>
	const float LightCutoff = 0.0005f;
	const float MaxLightRange = 1536f;

	/// <summary>Lights that reached at least one cell, for the log.</summary>
	public int Lights { get; private set; }

	/// <summary>
	/// The leaf samples only hold light that bounced: Source added each world light's direct light to a model as
	/// it was drawn, from the lights its leaf could see. Here each point, spot and surface light adds its direct
	/// light to every cell it reaches with nothing solid in between, with Source's falloff and cone, into the
	/// faces of the cube that look toward it. The sun reaches the cells from which the sky is seen in its
	/// direction. The sky's own light is in the leaf samples.
	/// </summary>
	void AddDirectLight( BspFile bsp, Vector3[] cubes, bool[] known, Vector3 mins, float cell, float exposure )
	{
		var count = Cells;
		int head = bsp.Models[0].HeadNode;
		Span<Vector3> axes = [Vector3.Forward, Vector3.Backward, Vector3.Left, Vector3.Right, Vector3.Up, Vector3.Down];
		foreach ( var light in bsp.WorldLights )
		{
			if ( light.Type is not (0 or 1 or 2 or 3) ) continue;
			float peak = MathF.Max( light.Intensity.x, MathF.Max( light.Intensity.y, light.Intensity.z ) );
			if ( peak <= 0 ) continue;
			if ( light.Type == 3 )
			{
				var toSun = -light.Normal;
				float far = Bounds.Size.Length;
				bool lit = false;
				for ( int i = 0; i < known.Length; i++ )
				{
					if ( !known[i] ) continue;
					var p = mins + new Vector3( i % count.x + 0.5f, i / count.x % count.y + 0.5f, i / (count.x * count.y) + 0.5f ) * cell;
					if ( !bsp.SeesSky( p, p + toSun * far, head ) ) continue;
					for ( int f = 0; f < 6; f++ )
					{
						float d = Vector3.Dot( axes[f], toSun );
						if ( d > 0 ) cubes[i * 6 + f] += light.Intensity * (exposure * d);
					}
					lit = true;
				}
				if ( lit ) Lights++;
				continue;
			}
			float range = Range( light, peak );
			if ( range <= 0 ) continue;
			// Surface lights sit on their surface: trace from just in front of it.
			var origin = light.Type == 0 ? light.Origin + light.Normal * 2 : light.Origin;
			var lo = (origin - range - mins) / cell;
			var hi = (origin + range - mins) / cell;
			int x0 = Math.Max( 0, (int)lo.x ), y0 = Math.Max( 0, (int)lo.y ), z0 = Math.Max( 0, (int)lo.z );
			int x1 = Math.Min( count.x - 1, (int)hi.x ), y1 = Math.Min( count.y - 1, (int)hi.y ), z1 = Math.Min( count.z - 1, (int)hi.z );
			bool reached = false;
			for ( int z = z0; z <= z1; z++ )
				for ( int y = y0; y <= y1; y++ )
					for ( int x = x0; x <= x1; x++ )
					{
						int i = (z * count.y + y) * count.x + x;
						if ( !known[i] ) continue;
						var p = mins + new Vector3( x + 0.5f, y + 0.5f, z + 0.5f ) * cell;
						var delta = origin - p;
						float dist = delta.Length;
						if ( dist > range || dist < 1 ) continue;
						var dir = delta / dist; // toward the light
						// A cell stands for the space around its centre: a light that happens to sit beside the centre
						// must not light everything in the cell as if it touched it.
						float ratio = Falloff( light, dir, MathF.Sqrt( dist * dist + cell * cell * 0.25f ) );
						if ( ratio * peak < LightCutoff ) continue;
						if ( bsp.LineBlocked( p, origin, head ) ) continue;
						var color = light.Intensity * (ratio * exposure);
						for ( int f = 0; f < 6; f++ )
						{
							float d = Vector3.Dot( axes[f], dir );
							if ( d > 0 ) cubes[i * 6 + f] += color * d;
						}
						reached = true;
					}
			if ( reached ) Lights++;
		}
	}

	/// <summary>How much of a light's intensity reaches a point <paramref name="dist"/> away in direction -<paramref name="toLight"/>.</summary>
	static float Falloff( in BspWorldLight light, Vector3 toLight, float dist )
	{
		if ( light.Type == 0 )
		{
			// An emitting surface: Lambertian toward its normal, inverse square.
			float facing = Vector3.Dot( light.Normal, -toLight );
			return facing <= 0 ? 0 : facing / (dist * dist);
		}
		if ( light.Radius > 0 && dist > light.Radius ) return 0;
		float atten = light.Constant + light.Linear * dist + light.Quadratic * dist * dist;
		float ratio = atten > 1e-4f ? 1f / atten : 0;
		if ( light.Type == 2 )
		{
			float dot = Vector3.Dot( light.Normal, -toLight );
			if ( dot <= light.StopDot2 ) return 0;
			if ( dot < light.StopDot ) ratio *= (dot - light.StopDot2) / MathF.Max( light.StopDot - light.StopDot2, 1e-4f );
			if ( light.Exponent > 0 ) ratio *= MathF.Pow( dot, light.Exponent );
		}
		return ratio;
	}

	/// <summary>The distance at which a light falls below <see cref="LightCutoff"/>.</summary>
	static float Range( in BspWorldLight light, float peak )
	{
		float target = peak / LightCutoff;
		float d;
		if ( light.Type == 0 ) d = MathF.Sqrt( target );
		else if ( light.Quadratic > 0 ) d = MathF.Sqrt( target / light.Quadratic );
		else if ( light.Linear > 0 ) d = target / light.Linear;
		else d = MaxLightRange;
		if ( light.Radius > 0 ) d = MathF.Min( d, light.Radius );
		return MathF.Min( d, MaxLightRange );
	}

	/// <summary>
	/// Cells in solid space or leaves without samples take the mean of their known neighbours, pass by pass,
	/// so that models near walls don't blend toward black. Whatever is left takes the map's mean.
	/// </summary>
	static void Dilate( Vector3[] cubes, bool[] known, Vector3Int count )
	{
		int total = known.Length;
		var next = new bool[total];
		Array.Copy( known, next, total );
		var acc = new Vector3[6];
		for ( int pass = 0; pass < 8; pass++ )
		{
			bool changed = false;
			for ( int z = 0; z < count.z; z++ )
				for ( int y = 0; y < count.y; y++ )
					for ( int x = 0; x < count.x; x++ )
					{
						int i = (z * count.y + y) * count.x + x;
						if ( known[i] ) continue;
						Array.Clear( acc );
						int found = 0;
						void Take( int nx, int ny, int nz )
						{
							if ( nx < 0 || ny < 0 || nz < 0 || nx >= count.x || ny >= count.y || nz >= count.z ) return;
							int j = (nz * count.y + ny) * count.x + nx;
							if ( !known[j] ) return;
							for ( int f = 0; f < 6; f++ ) acc[f] += cubes[j * 6 + f];
							found++;
						}
						Take( x - 1, y, z ); Take( x + 1, y, z ); Take( x, y - 1, z ); Take( x, y + 1, z ); Take( x, y, z - 1 ); Take( x, y, z + 1 );
						if ( found == 0 ) continue;
						for ( int f = 0; f < 6; f++ ) cubes[i * 6 + f] = acc[f] / found;
						next[i] = true;
						changed = true;
					}
			Array.Copy( next, known, total );
			if ( !changed ) break;
		}

		var mean = new Vector3[6];
		int n = 0;
		for ( int i = 0; i < total; i++ )
		{
			if ( !known[i] ) continue;
			for ( int f = 0; f < 6; f++ ) mean[f] += cubes[i * 6 + f];
			n++;
		}
		if ( n == 0 ) return;
		for ( int i = 0; i < total; i++ )
			if ( !known[i] )
				for ( int f = 0; f < 6; f++ ) cubes[i * 6 + f] = mean[f] / n;
	}

	/// <summary>
	/// The volume texture <see cref="LightProbeVolume"/> reads: RGBA16F, the grid's x by y, and its z six times
	/// over, one run of slices per face in +X +Y +Z -X -Y -Z order.
	/// </summary>
	public Texture CreateTexture( string name )
	{
		var c = Cells;
		int total = c.x * c.y * c.z;
		var bytes = new byte[total * 6 * 8];
		for ( int layer = 0; layer < 6; layer++ )
		{
			int face = SourceFace[layer];
			for ( int i = 0; i < total; i++ )
			{
				var v = cubes[i * 6 + face];
				var span = bytes.AsSpan( (layer * total + i) * 8, 8 );
				BinaryPrimitives.WriteHalfLittleEndian( span, (Half)v.x );
				BinaryPrimitives.WriteHalfLittleEndian( span[2..], (Half)v.y );
				BinaryPrimitives.WriteHalfLittleEndian( span[4..], (Half)v.z );
				BinaryPrimitives.WriteHalfLittleEndian( span[6..], (Half)1f );
			}
		}
		return Texture.CreateVolume( c.x, c.y, c.z * 6, ImageFormat.RGBA16161616F ).WithName( name ).WithData( bytes ).Finish();
	}
}
