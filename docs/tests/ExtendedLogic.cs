var world = new GameObject( false, "eye_extended_tests" );
var logic = world.Components.Create<EyeMount.Entities.EyeMapLogic>();
EyeMount.Entities.EyeMapEntity Node( string kind, params string[] data )
{
	var go = new GameObject( world, true, kind );
	var n = go.Components.Create<EyeMount.Entities.EyeMapEntity>();
	n.Kind = kind;
	n.Data = data.ToList();
	return n;
}
var objective = Node( "info_objective", "targetname", "marker", "StartActive", "0" );
var mission = Node( "point_eyemymission" );
var check = Node( "point_eyemission", "OutMissionDone3", "marker,Enable,,0,1" );
var relay = Node( "point_teleport", "target", "marker" );
relay.WorldPosition = new Vector3( 12, 34, 56 );
var mic = Node( "env_microphone", "MaxRange", "100", "OnHeardSound", "marker,Disable,,0,1" );
var a = Node( "trigger_noshoot" );
var b = Node( "trigger_noshoot" );
var player = Game.ActiveScene.GetAllComponents<PlayerController>().First();
var blocked = false;
var command = Node( "point_servercommand" );
logic.MapInput += ( n, op, arg, who ) => { if ( n == command ) blocked = true; };
world.Enabled = true;
try
{
	await Task.Delay( 200 );
	if ( objective.IsActiveOnMap ) throw new Exception( "inactive objective" );
	mission.Input( "MissionDone", "3" );
	check.Input( "CheckMission" );
	await Task.Delay( 200 );
	if ( !objective.IsActiveOnMap ) throw new Exception( "mission output" );
	relay.Input( "Teleport" );
	if ( objective.WorldPosition.Distance( relay.WorldPosition ) > 0.01f ) throw new Exception( "teleport" );
	logic.ReportSound( Vector3.Zero, player.GameObject );
	await Task.Delay( 200 );
	if ( objective.IsActiveOnMap ) throw new Exception( "microphone" );
	command.Input( "Command", "ignored" );
	if ( blocked ) throw new Exception( "command escaped" );
	var x = (Component.ITriggerListener)a;
	var y = (Component.ITriggerListener)b;
	x.OnTriggerEnter( player.GameObject );
	y.OnTriggerEnter( player.GameObject );
	x.OnTriggerExit( player.GameObject );
	var state = player.GetComponent<EyeMount.Entities.EyeFireBlock>();
	if ( state?.Blocked != true ) throw new Exception( "overlap" );
	y.OnTriggerExit( player.GameObject );
	if ( state.Blocked ) throw new Exception( "exit" );
	return "PASS mission outputs, objective, teleport, sound, command isolation, overlapping fire blockers";
}
finally { if ( world.IsValid() ) world.Destroy(); }
