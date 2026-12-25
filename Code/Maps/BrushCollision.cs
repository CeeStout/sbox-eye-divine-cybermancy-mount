using System;
using EyeMount.Formats.Bsp;

namespace EyeMount.Maps;

/// <summary>
/// Rebuilds brushes as convex point clouds: every point where three of the brush's planes meet that lies inside
/// all the others. A brush is the intersection of its half-spaces, so those points span exactly its hull.
/// </summary>
internal static class BrushCollision
{
	/// <summary>What a brush stops, which decides the tags its collider gets.</summary>
	public enum Barrier
	{
		/// <summary>Nothing: water, triggers, hints.</summary>
		None,
		/// <summary>Everything.</summary>
		Solid,
		/// <summary>Everything but shots: railings, trusses and wire mesh, whose materials have holes.</summary>
		Grate,
		/// <summary>Players and NPCs, never shots.</summary>
		Clip,
		/// <summary>Players only.</summary>
		PlayerClip,
		/// <summary>NPCs only.</summary>
		NpcClip
	}

	public static Barrier BarrierOf( int contents )
	{
		if ( (contents & (BspFile.ContentsSolid | BspFile.ContentsWindow | BspFile.ContentsMoveable)) != 0 ) return Barrier.Solid;
		if ( (contents & BspFile.ContentsGrate) != 0 ) return Barrier.Grate;
		return (contents & BspFile.ContentsPlayerClip) != 0
			? (contents & BspFile.ContentsMonsterClip) != 0 ? Barrier.Clip : Barrier.PlayerClip
			: (contents & BspFile.ContentsMonsterClip) != 0 ? Barrier.NpcClip : Barrier.None;
	}

	/// <summary>
	/// The tags for a collider of this kind. "playerclip" is s&amp;box's own name for a player clip, which its guns
	/// shoot past; "nonav" leaves it out of the navigation mesh. "grate" is the mount's, for its own guns.
	/// </summary>
	public static string[] Tags( Barrier barrier ) => barrier switch
	{
		Barrier.Grate => ["grate"],
		Barrier.Clip => ["playerclip"],
		Barrier.PlayerClip => ["playerclip", "nonav"],
		_ => []
	};

	/// <summary>The upright box that fits a hull best, turned to whichever of the brush's sides makes it smallest.</summary>
	public static (BBox Box, Rotation Rotation) FittedBox( BspFile bsp, int brushIndex, List<Vector3> hull )
	{
		var brush = bsp.Brushes[brushIndex];
		var best = (Box: BBox.FromPoints( hull ), Rotation: Rotation.Identity);
		for ( int s = brush.FirstSide; s < brush.FirstSide + brush.SideCount && s < bsp.BrushSides.Length; s++ )
		{
			var side = bsp.BrushSides[s];
			if ( side.Bevel || side.Plane >= bsp.Planes.Length ) continue;
			var normal = bsp.Planes[side.Plane].Normal.WithZ( 0 );
			if ( normal.Length < 0.5f ) continue;
			var rotation = Rotation.LookAt( normal.Normal );
			var box = BBox.FromPoints( hull.Select( p => rotation.Inverse * p ) );
			if ( box.Size.x * box.Size.y < best.Box.Size.x * best.Box.Size.y - 1 ) best = (box, rotation);
		}
		return best;
	}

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
