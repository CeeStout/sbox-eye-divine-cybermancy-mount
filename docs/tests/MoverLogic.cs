// Play-mode check for mover blocking, ladder dismounts, occluder culling and water fading.
// Needs a spawned player on an E.Y.E. map with occluders and water_lod_control (cc_sheep).
var scene = Game.ActiveScene;
var player = scene.GetAllComponents<PlayerController>().FirstOrDefault();
var map = scene.GetAllComponents<EyeMount.Entities.EyeMapLogic>().FirstOrDefault();
if ( player is null || map is null ) return "FAIL needs a player on an E.Y.E. map";
var world = new GameObject( false, "eye_mover_tests" );
var logic = world.Components.Create<EyeMount.Entities.EyeMapLogic>();
logic.RestoreLights = false;
EyeMount.Entities.EyeMapEntity Node( string kind, Vector3 at, params string[] data )
{
	var go = new GameObject( world, true, kind );
	go.WorldPosition = at;
	var n = go.Components.Create<EyeMount.Entities.EyeMapEntity>();
	n.Kind = kind;
	n.Data = data.ToList();
	return n;
}
var report = new List<string>();
// Movers step with physics, which a slow editor runs behind real time: wait for the outcome, up to a limit.
async Task Until( Func<bool> done )
{
	for ( int i = 0; i < 160 && !done(); i++ ) await Task.Delay( 50 );
}
var p = player.WorldPosition;
var right = player.EyeAngles.WithPitch( 0 ).ToRotation().Right;
// A slab 72 units to the side of the player, opening sideways through them.
var dir = -right;
var yaw = Rotation.LookAt( dir ).Angles().yaw;
EyeMount.Entities.EyeMapEntity Door( string name, string force )
{
	var door = Node( "func_door", p + right * 72 + Vector3.Up * 40, "targetname", name, "movedir", $"0 {yaw} 0", "movedistance", "150",
		"speed", "200", "wait", "3", "dmg", "0", "forceclosed", force, "OnBlockedOpening", "flag_" + name + ",Enable,,0,-1" );
	door.Size = new Vector3( 8, 48, 72 );
	var box = door.Components.Create<BoxCollider>();
	box.Scale = new Vector3( 8, 48, 72 );
	box.Static = false;
	return door;
}
var plain = Door( "plain", "0" );
var forced = Door( "forced", "1" );
var flagPlain = Node( "logic_relay", p + Vector3.Up * 500, "targetname", "flag_plain", "StartDisabled", "1" );
var dismount = Node( "info_ladder_dismount", p + right * -40 + Vector3.Up * 4, "target", "testladder" );
var ladder = Node( "func_useableladder", p, "targetname", "testladder", "point0", $"{p.x} {p.y} {p.z}", "point1", $"{p.x} {p.y} {p.z + 160}" );
world.Enabled = true;
try
{
	await Task.Delay( 300 );
	// Ladder: leaving at the bottom end puts the player on the dismount point.
	var listener = (Component.ITriggerListener)ladder;
	listener.OnTriggerEnter( player.GameObject );
	listener.OnTriggerExit( player.GameObject );
	float moved = player.WorldPosition.Distance( dismount.WorldPosition + Vector3.Up * 2 );
	report.Add( moved < 1 ? "ladder dismount" : $"FAIL ladder dismount off by {moved:0.0}" );
	player.WorldPosition = p;
	await Task.Delay( 300 );

	// Door blocking: opening into the player must reverse and fire OnBlockedOpening.
	player.WorldPosition = p;
	plain.Input( "Open" );
	await Until( () => flagPlain.IsActiveOnMap && plain.WorldPosition.Distance( p + right * 72 + Vector3.Up * 40 ) < 1 );
	var offset = plain.WorldPosition.Distance( p + right * 72 + Vector3.Up * 40 );
	report.Add( flagPlain.IsActiveOnMap && offset < 1 ? "door reversed when blocked" : $"FAIL door blocked={flagPlain.IsActiveOnMap} offset={offset:0.0}" );

	// forceclosed doors ignore the blocker.
	plain.GameObject.Destroy();
	player.WorldPosition = p;
	forced.Input( "Open" );
	await Until( () => forced.WorldPosition.Distance( p + right * 72 + Vector3.Up * 40 ) > 140 );
	var travel = forced.WorldPosition.Distance( p + right * 72 + Vector3.Up * 40 );
	report.Add( travel > 140 ? "forceclosed door kept moving" : $"FAIL forceclosed moved {travel:0.0}" );

	// Occluders: how many static props an active occluder hides from the ground nodes.
	var vis = scene.GetAllComponents<EyeMount.Entities.EyeVisibility>().FirstOrDefault();
	if ( vis is not null )
	{
		int best = 0;
		var nodes = map.GroundNodes.Take( 400 ).ToArray();
		var polys = new List<(Vector3[] P, Vector3 N)>();
		int at = 0;
		for ( int i = 0; i + 1 < vis.OccluderPolygons.Count; i += 2 )
		{
			var pts = vis.OccluderVertices.GetRange( at, vis.OccluderPolygons[i + 1] ).ToArray();
			at += pts.Length;
			polys.Add( (pts, Vector3.Cross( pts[1] - pts[0], pts[2] - pts[0] ).Normal) );
		}
		var boxes = vis.Props.Where( r => r.IsValid() ).Select( r => r.Model.Bounds.Transform( r.WorldTransform ) ).ToArray();
		foreach ( var eye in nodes )
			best = Math.Max( best, boxes.Count( b => polys.Any( q => EyeMount.Entities.EyeVisibility.Behind( eye + Vector3.Up * 64, b, q.P, q.N ) ) ) );
		int off = vis.Props.Count( r => r.IsValid() && !r.Enabled );
		report.Add( $"occluders hide up to {best} props from {nodes.Length} nodes; {off} hidden now" );
	}
	var alphas = map.WaterRenderers.Where( r => r.IsValid() ).Select( r => r.Tint.a ).ToArray();
	if ( alphas.Length > 0 ) report.Add( $"water alpha {alphas.Min():0.00}..{alphas.Max():0.00} over {alphas.Length} surfaces" );
	return (report.Any( r => r.StartsWith( "FAIL" ) ) ? "FAIL " : "PASS ") + string.Join( "; ", report );
}
finally
{
	player.WorldPosition = p;
	if ( world.IsValid() ) world.Destroy();
}
