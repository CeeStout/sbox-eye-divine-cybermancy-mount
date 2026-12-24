using System;
using EyeMount.Formats.KeyValues;

namespace EyeMount.Formats.Mdl;

/// <summary>One convex piece of a collision solid, in Source units.</summary>
public sealed record PhyHull( List<Vector3> Points );

public sealed record PhySolid( int Index, string BoneName, float Mass, string SurfaceProp, List<PhyHull> Hulls );

public sealed record PhyConstraint( int Parent, int Child, Vector3 Min, Vector3 Max );

/// <summary>
/// A .phy collision file: one IVP compact surface per solid, each made of convex ledges, followed by a
/// text section naming the solids' bones, masses and the ragdoll's joint limits.
/// </summary>
public sealed class PhyFile
{
	const float MetersToInches = 1f / 0.0254f;

	public List<PhySolid> Solids { get; } = [];
	public List<PhyConstraint> Constraints { get; } = [];
	/// <summary>
	/// False when the file's checksum isn't the MDL's: the model was recompiled after its collision. The shapes
	/// may still fit (most do; only the stamp is stale), so the caller decides whether to use them.
	/// </summary>
	public bool ChecksumMatches { get; private init; } = true;

	public static PhyFile Read( byte[] bytes, int expectedChecksum )
	{
		var d = new BinarySpan( bytes );
		if ( bytes.Length < 16 ) throw new InvalidDataException( "PHY file is too small" );
		int headerSize = d.S32( 0 );
		int solidCount = d.S32( 8 );
		int checksum = d.S32( 12 );
		var phy = new PhyFile { ChecksumMatches = expectedChecksum == 0 || checksum == expectedChecksum };
		var hullsPerSolid = new List<List<PhyHull>>();
		int offset = headerSize;
		for ( int s = 0; s < solidCount; s++ )
		{
			int size = d.S32( offset );
			int start = offset + 4;
			hullsPerSolid.Add( ReadSolid( d, start, size ) );
			offset = start + size;
		}

		// The rest of the file is text describing the solids and their constraints.
		var text = offset < bytes.Length ? System.Text.Encoding.ASCII.GetString( bytes, offset, bytes.Length - offset ).TrimEnd( '\0' ) : "";
		var kv = KeyValue.ParseAll( text );
		var described = new Dictionary<int, KeyValue>();
		foreach ( var solid in kv.FindAll( "solid" ) )
			if ( int.TryParse( solid.Get( "index" ), out var index ) ) described[index] = solid;

		for ( int s = 0; s < hullsPerSolid.Count; s++ )
		{
			described.TryGetValue( s, out var info );
			phy.Solids.Add( new PhySolid( s, info?.Get( "name" ), ParseFloat( info?.Get( "mass" ), 0 ), info?.Get( "surfaceprop" ), hullsPerSolid[s] ) );
		}

		foreach ( var c in kv.FindAll( "ragdollconstraint" ) )
		{
			if ( !int.TryParse( c.Get( "parent" ), out var parent ) || !int.TryParse( c.Get( "child" ), out var child ) ) continue;
			phy.Constraints.Add( new PhyConstraint( parent, child,
				new Vector3( ParseFloat( c.Get( "xmin" ), 0 ), ParseFloat( c.Get( "ymin" ), 0 ), ParseFloat( c.Get( "zmin" ), 0 ) ),
				new Vector3( ParseFloat( c.Get( "xmax" ), 0 ), ParseFloat( c.Get( "ymax" ), 0 ), ParseFloat( c.Get( "zmax" ), 0 ) ) ) );
		}
		return phy;
	}

	static float ParseFloat( string value, float fallback ) =>
		float.TryParse( value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f ) ? f : fallback;

	static List<PhyHull> ReadSolid( BinarySpan d, int start, int size )
	{
		var hulls = new List<PhyHull>();
		int surface = start;
		// Newer files wrap the IVP surface in a "VPHY" header.
		if ( d.InRange( start, 4 ) && d.U8( start ) == 'V' && d.U8( start + 1 ) == 'P' && d.U8( start + 2 ) == 'H' && d.U8( start + 3 ) == 'Y' )
		{
			int modelType = d.S16( start + 6 );
			if ( modelType != 0 ) return hulls; // polysoup / MOPP solids are not used by props
			surface = start + 28;
		}
		if ( !d.InRange( surface, 48 ) ) return hulls;

		int ledgeTreeRoot = surface + d.S32( surface + 32 );
		int end = Math.Min( start + size, ledgeTreeRoot );
		int ledge = surface + 48;
		int guard = 0;
		while ( ledge + 16 <= end && guard++ < 4096 )
		{
			int pointOffset = ledge + d.S32( ledge );
			int triangles = d.S16( ledge + 12 );
			if ( triangles <= 0 ) break;
			// A ledge with children is the convex hull of the pieces below it in the ledge tree, kept for the
			// broad phase. Adding it as a shape would fill in a concave prop (a corridor's inside becomes solid).
			if ( (d.U32( ledge + 8 ) & 3) != 0 )
			{
				ledge += 16 + triangles * 16;
				continue;
			}

			var indices = new HashSet<int>();
			for ( int t = 0; t < triangles; t++ )
			{
				int tri = ledge + 16 + t * 16;
				for ( int e = 0; e < 3; e++ ) indices.Add( (int)(d.U32( tri + 4 + e * 4 ) & 0xFFFF) );
			}

			var points = new List<Vector3>( indices.Count );
			foreach ( var i in indices )
			{
				int p = pointOffset + i * 16;
				if ( !d.InRange( p, 12 ) ) continue;
				float x = d.F32( p ), y = d.F32( p + 4 ), z = d.F32( p + 8 );
				points.Add( new Vector3( x, z, -y ) * MetersToInches );
			}
			if ( points.Count >= 4 ) hulls.Add( new PhyHull( points ) );
			ledge += 16 + triangles * 16;
		}
		return hulls;
	}
}
