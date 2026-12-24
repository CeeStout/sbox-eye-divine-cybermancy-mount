using System;

namespace EyeMount.Entities;

/// <summary>
/// Only cull static prop renderers. Physics and simulation continue in disconnected areas.
/// Area portals hide props in areas the camera can't reach through open portals; active func_occluder
/// polygons hide props whose whole bounds sit behind one polygon as seen from the camera.
/// </summary>
public sealed class EyeVisibility : Component
{
	[Property] public int Root { get; set; }
	[Property] public List<Vector3> Normals { get; set; } = [];
	[Property] public List<float> Distances { get; set; } = [];
	[Property] public List<int> Children { get; set; } = [];
	[Property] public List<int> Edges { get; set; } = [];
	[Property] public Dictionary<int, Vector3> Centers { get; set; } = [];
	[Property] public List<ModelRenderer> Props { get; set; } = [];
	[Property] public List<int> PropAreas { get; set; } = [];
	/// <summary>Occluder polygons: for each, its occluder number then its vertex count, into <see cref="OccluderVertices"/>.</summary>
	[Property] public List<int> OccluderPolygons { get; set; } = [];
	[Property] public List<Vector3> OccluderVertices { get; set; } = [];
	readonly HashSet<int> blocked = [], visible = [], previous = [];
	readonly List<EyeMapEntity> portals = [];
	readonly Dictionary<int, EyeMapEntity> occluders = [];
	readonly HashSet<ModelRenderer> hidden = [];
	readonly List<(int Occluder, Vector3[] Points, Vector3 Normal)> polygons = [];
	BBox[] bounds = [];
	TimeUntil refresh;
	bool occluding;

	public int AreaAt( Vector3 point )
	{
		int n = Root;
		for ( int i = 0; n >= 0 && i < 256; i++ )
		{
			if ( n >= Normals.Count || n >= Distances.Count || n >= Children.Count / 2 ) return 0;
			n = Children[2 * n + (Vector3.Dot( point, Normals[n] ) >= Distances[n] ? 0 : 1)];
		}
		return n < 0 ? ~n : 0;
	}

	protected override void OnStart()
	{
		foreach ( var node in GetComponentsInChildren<EyeMapEntity>() )
		{
			if ( node.Kind is "func_areaportal" or "func_areaportalwindow" ) portals.Add( node );
			if ( node.Kind == "func_occluder" ) occluders[node.Keys.GetInt( "occludernumber" )] = node;
		}
		int at = 0;
		for ( int i = 0; i + 1 < OccluderPolygons.Count; i += 2 )
		{
			int count = OccluderPolygons[i + 1];
			if ( count < 3 || at + count > OccluderVertices.Count ) break;
			var points = OccluderVertices.GetRange( at, count ).ToArray();
			at += count;
			var normal = Vector3.Cross( points[1] - points[0], points[2] - points[0] );
			if ( normal.Length < 0.001f ) continue;
			polygons.Add( (OccluderPolygons[i], points, normal.Normal) );
		}
		bounds = Props.Select( p => p.IsValid() && p.Model is { } m ? m.Bounds.Transform( p.WorldTransform ) : default ).ToArray();
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || refresh > 0 || Scene.Camera is not { } camera ) return;
		refresh = 0.2f;
		var position = camera.WorldPosition;
		int area = AreaAt( position );
		blocked.Clear();
		foreach ( var portal in portals )
		{
			if ( !portal.IsValid() ) continue;
			int id = portal.Keys.GetInt( "portalnumber" );
			if ( !portal.IsActiveOnMap || (portal.Kind == "func_areaportalwindow" && Centers.TryGetValue( id, out var center )
				&& position.Distance( center ) > portal.Keys.GetFloat( "FadeDist", 1200 )) ) blocked.Add( id );
		}
		visible.Clear();
		if ( area > 0 && blocked.Count > 0 )
		{
			visible.Add( area );
			bool changed;
			do
			{
				changed = false;
				for ( int i = 0; i + 2 < Edges.Count; i += 3 )
					if ( visible.Contains( Edges[i] ) && !blocked.Contains( Edges[i + 2] ) ) changed |= visible.Add( Edges[i + 1] );
			} while ( changed );
		}
		var active = polygons.Where( p => occluders.TryGetValue( p.Occluder, out var node ) && node.IsValid() && node.IsActiveOnMap ).ToArray();
		// Nothing to redo while no occluder is on and the areas are the same, unless one just went off: the props it
		// hid come back.
		if ( active.Length == 0 && !occluding && previous.SetEquals( visible ) ) return;
		occluding = active.Length > 0;
		previous.Clear();
		previous.UnionWith( visible );
		for ( int i = 0; i < Props.Count; i++ )
		{
			var prop = Props[i];
			if ( !prop.IsValid() ) continue;
			int propArea = i < PropAreas.Count ? PropAreas[i] : 0;
			bool show = (visible.Count == 0 || propArea == 0 || visible.Contains( propArea ))
				&& (i >= bounds.Length || !active.Any( p => Behind( position, bounds[i], p.Points, p.Normal ) ));
			if ( show )
			{
				if ( hidden.Remove( prop ) ) prop.Enabled = true;
			}
			else if ( prop.Enabled ) { hidden.Add( prop ); prop.Enabled = false; }
		}
	}

	/// <summary>True when every corner of the box is past the polygon's plane and inside its view cone from the eye.</summary>
	public static bool Behind( Vector3 eye, BBox box, Vector3[] polygon, Vector3 normal )
	{
		if ( box.Size.IsNearZeroLength ) return false;
		float eyeSide = Vector3.Dot( eye - polygon[0], normal );
		if ( Math.Abs( eyeSide ) < 0.5f ) return false;
		foreach ( var corner in box.Corners )
		{
			float side = Vector3.Dot( corner - polygon[0], normal );
			if ( Math.Sign( side ) == Math.Sign( eyeSide ) || Math.Abs( side ) < 0.01f ) return false;
			// Where the line of sight to this corner crosses the polygon's plane.
			var hit = eye + (corner - eye) * (eyeSide / (eyeSide - side));
			if ( !Inside( hit, polygon, normal ) ) return false;
		}
		return true;
	}

	static bool Inside( Vector3 point, Vector3[] polygon, Vector3 normal )
	{
		int sign = 0;
		for ( int i = 0; i < polygon.Length; i++ )
		{
			var a = polygon[i];
			var b = polygon[(i + 1) % polygon.Length];
			float s = Vector3.Dot( Vector3.Cross( b - a, point - a ), normal );
			if ( Math.Abs( s ) < 0.001f ) continue;
			int now = Math.Sign( s );
			if ( sign != 0 && now != sign ) return false;
			sign = now;
		}
		return true;
	}

	protected override void OnDisabled()
	{
		foreach ( var prop in hidden ) if ( prop.IsValid() ) prop.Enabled = true;
		hidden.Clear();
		previous.Clear();
		occluding = false;
	}
}
