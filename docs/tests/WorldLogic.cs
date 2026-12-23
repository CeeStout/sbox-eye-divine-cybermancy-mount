// Editor check for occluders, water LOD and the occlusion test. Open a map that has them first (cc_sheep has all).
var scene = Game.ActiveScene;
var vis = scene.GetAllComponents<EyeMount.Entities.EyeVisibility>().FirstOrDefault();
var logic = scene.GetAllComponents<EyeMount.Entities.EyeMapLogic>().FirstOrDefault();
if ( logic is null ) return "FAIL open an E.Y.E. map scene first";
var report = new List<string>();

// The occlusion test itself: a 100-unit square 100 units in front of the eye.
Vector3[] square = [new( 100, -50, -50 ), new( 100, 50, -50 ), new( 100, 50, 50 ), new( 100, -50, 50 )];
var normal = Vector3.Cross( square[1] - square[0], square[2] - square[0] ).Normal;
bool hidden = EyeMount.Entities.EyeVisibility.Behind( Vector3.Zero, new BBox( new Vector3( 190, -10, -10 ), new Vector3( 210, 10, 10 ) ), square, normal );
bool partly = EyeMount.Entities.EyeVisibility.Behind( Vector3.Zero, new BBox( new Vector3( 190, 80, -10 ), new Vector3( 210, 120, 10 ) ), square, normal );
bool front = EyeMount.Entities.EyeVisibility.Behind( Vector3.Zero, new BBox( new Vector3( 40, -10, -10 ), new Vector3( 60, 10, 10 ) ), square, normal );
bool reverse = EyeMount.Entities.EyeVisibility.Behind( new Vector3( 300, 0, 0 ), new BBox( new Vector3( -10, -5, -5 ), new Vector3( 10, 5, 5 ) ), square, normal );
if ( !hidden || partly || front || !reverse ) return $"FAIL occlusion math hidden={hidden} partly={partly} front={front} reverse={reverse}";
report.Add( "occlusion math" );

if ( vis is not null )
{
	int polys = vis.OccluderPolygons.Count / 2;
	var occluders = scene.GetAllComponents<EyeMount.Entities.EyeMapEntity>().Count( n => n.Kind == "func_occluder" );
	report.Add( $"{occluders} func_occluder, {polys} polygons, {vis.OccluderVertices.Count} vertices, {vis.Props.Count} culled props" );
}
report.Add( $"{logic.WaterRenderers.Count} LOD water renderers, distances {logic.WaterDistances}" );
return "PASS " + string.Join( "; ", report );
