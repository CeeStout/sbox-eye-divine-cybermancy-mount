using System;
using EyeMount.Entities;
using EyeMount.Formats.Bsp;

namespace EyeMount.Loaders;

internal sealed partial class MapLoader
{
	void BuildVisibility( GameObject world, List<BspEntity> entities )
	{
		bool portals = bsp.AreaPortals.Length >= 2 && entities.Any( e => e.ClassName.StartsWith( "func_areaportal" ) );
		bool occluders = bsp.Occluders.Length > 0 && entities.Any( e => e.ClassName == "func_occluder" );
		if ( !portals && !occluders ) return;
		var visibility = world.Components.Create<EyeVisibility>();
		// Collapse uniform subtrees. Negative indices encode leaf areas, including unknown area zero.
		int Visit( int index, int depth )
		{
			if ( index < 0 ) return (uint)~index < bsp.Leafs.Length ? ~bsp.Leafs[~index].Area : -1;
			if ( depth > 256 || (uint)index >= bsp.Nodes.Length ) return -1;
			var node = bsp.Nodes[index];
			int left = Visit( node.Front, depth + 1 ), right = Visit( node.Back, depth + 1 );
			if ( left == right ) return left;
			var plane = bsp.Planes[node.Plane];
			visibility.Normals.Add( plane.Normal );
			visibility.Distances.Add( plane.Distance );
			visibility.Children.Add( left );
			visibility.Children.Add( right );
			return visibility.Normals.Count - 1;
		}
		visibility.Root = Visit( bsp.Models[0].HeadNode, 0 );
		for ( int area = 1; area < bsp.Areas.Length; area++ )
		{
			var (count, first) = bsp.Areas[area];
			if ( first < 0 || count < 0 || first > bsp.AreaPortals.Length - count ) continue;
			for ( int i = first; i < first + count; i++ )
			{
				var portal = bsp.AreaPortals[i];
				if ( portal.Other <= 0 || portal.Other >= bsp.Areas.Length ) continue;
				visibility.Edges.AddRange( [area, portal.Other, portal.Number] );
				if ( portal.VertexCount <= 0 || portal.FirstVertex > bsp.PortalVertices.Length - portal.VertexCount ) continue;
				var center = Vector3.Zero;
				for ( int j = 0; j < portal.VertexCount; j++ ) center += bsp.PortalVertices[portal.FirstVertex + j];
				visibility.Centers[portal.Number] = center / portal.VertexCount;
			}
		}
		for ( int i = 0; i < bsp.Occluders.Length; i++ )
			foreach ( var polygon in bsp.Occluders[i].Polygons )
			{
				visibility.OccluderPolygons.Add( i );
				visibility.OccluderPolygons.Add( polygon.Length );
				visibility.OccluderVertices.AddRange( polygon );
			}
		foreach ( var prop in world.GetComponentsInChildren<ModelRenderer>() )
		{
			if ( prop.GameObject.Parent?.Name != "static props" || prop.Tags.Has( "skybox" ) ) continue;
			int area = portals ? visibility.AreaAt( prop.WorldPosition ) : 0;
			if ( area == 0 && !occluders ) continue;
			visibility.Props.Add( prop );
			visibility.PropAreas.Add( area );
		}
	}
}
