using System;
using EyeMount.Formats.Bsp;

namespace EyeMount.Maps;

/// <summary>
/// Rebuilds brushes as convex point clouds: every point where three of the brush's planes meet that lies inside
/// all the others. A brush is the intersection of its half-spaces, so those points span exactly its hull.
/// </summary>
internal static class BrushCollision
{
	/// <summary>Contents that block movement: solid, windows, grates and the clip brushes for players and NPCs.</summary>
	public const int Blocking = BspFile.ContentsSolid | BspFile.ContentsWindow | BspFile.ContentsGrate | BspFile.ContentsMoveable
		| BspFile.ContentsPlayerClip | BspFile.ContentsMonsterClip;

	/// <summary>The brushes a model's BSP tree references.</summary>
	public static List<int> ModelBrushes( BspFile bsp, int model )
	{
		var result = new List<int>();
		if ( model < 0 || model >= bsp.Models.Length ) return result;
		var leafs = new List<int>();
		bsp.CollectLeafs( bsp.Models[model].HeadNode, leafs );
		var seen = new HashSet<int>();
		foreach ( int leaf in leafs )
		{
			if ( leaf < 0 || leaf >= bsp.Leafs.Length ) continue;
			var l = bsp.Leafs[leaf];
			for ( int i = 0; i < l.LeafBrushCount; i++ )
			{
				int index = l.FirstLeafBrush + i;
				if ( index >= bsp.LeafBrushes.Length ) break;
				int brush = bsp.LeafBrushes[index];
				if ( brush < bsp.Brushes.Length && seen.Add( brush ) ) result.Add( brush );
			}
		}
		return result;
	}

	public static List<Vector3> Hull( BspFile bsp, int brushIndex, Vector3 offset = default )
	{
		var brush = bsp.Brushes[brushIndex];
		var planes = new List<BspPlane>( brush.SideCount );
		for ( int s = 0; s < brush.SideCount; s++ )
		{
			int side = brush.FirstSide + s;
			if ( side < 0 || side >= bsp.BrushSides.Length ) return null;
			var bs = bsp.BrushSides[side];
			if ( bs.Bevel || bs.Plane >= bsp.Planes.Length ) continue;
			planes.Add( bsp.Planes[bs.Plane] );
		}
		if ( planes.Count < 4 ) return null;

		var points = new List<Vector3>();
		for ( int i = 0; i < planes.Count; i++ )
		{
			for ( int j = i + 1; j < planes.Count; j++ )
			{
				var ij = Vector3.Cross( planes[i].Normal, planes[j].Normal );
				if ( ij.LengthSquared < 1e-8f ) continue;
				for ( int k = j + 1; k < planes.Count; k++ )
				{
					var a = planes[i]; var b = planes[j]; var c = planes[k];
					float det = Vector3.Dot( a.Normal, Vector3.Cross( b.Normal, c.Normal ) );
					if ( MathF.Abs( det ) < 1e-6f ) continue;
					var p = (Vector3.Cross( b.Normal, c.Normal ) * a.Distance + Vector3.Cross( c.Normal, a.Normal ) * b.Distance + ij * c.Distance) / det;

					bool inside = true;
					foreach ( var plane in planes )
					{
						if ( Vector3.Dot( plane.Normal, p ) - plane.Distance > 0.05f ) { inside = false; break; }
					}
					if ( !inside ) continue;
					bool duplicate = false;
					foreach ( var q in points )
					{
						if ( (q - p).LengthSquared < 0.0025f ) { duplicate = true; break; }
					}
					if ( !duplicate ) points.Add( p - offset );
				}
			}
		}
		return points.Count >= 4 ? points : null;
	}
}
