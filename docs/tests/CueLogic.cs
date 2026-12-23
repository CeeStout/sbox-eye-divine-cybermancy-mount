// Run in play mode after scene startup. No map assets or save state are changed.
var root = new GameObject( false, "eye_cue_tests" );
var world = root.Components.Create<EyeMount.Entities.EyeMapLogic>();
EyeMount.Entities.EyeMapEntity Add( string kind, params string[] fields )
{
	var go = new GameObject( root, true, kind );
	var node = go.Components.Create<EyeMount.Entities.EyeMapEntity>();
	node.Kind = kind;
	node.Data = fields.ToList();
	return node;
}

var marker = Add( "info_objective", "targetname", "flag", "StartActive", "0" );
var talk = Add( "dial_npc", "message1", "Test", "dialoguetype1", "2", "playerresponse1_1", "Proceed",
	"playeroutput1_1", "1", "nextdialplayer1_1", "2", "message2", "Done", "globaloutput2", "2", "OnDialogue2", "flag,Enable,,0,1" );
var scene = Add( "logic_choreographed_scene", "OnCompletion", "flag,Disable,,0,1" );
scene.Cues = EyeMount.Formats.Scripts.ChoreoCue.Read( """
actor "test"
{
	channel "sequence"
	{
		event sequence "idle"
		{
			time 0.00 0.15
			param "idle"
		}
	}
}
actor "inactive"
{
	event gesture "unused"
	{
		time 0.00 30.00
	}
	active "0"
}
""" );
world.GroundNodes.AddRange( [new Vector3( 100, 0, 0 ), Vector3.Zero] );
var visibility = root.Components.Create<EyeMount.Entities.EyeVisibility>();
visibility.Root = 0;
visibility.Normals.Add( Vector3.Forward );
visibility.Distances.Add( 10 );
visibility.Children.AddRange( [~2, ~1] );
root.Enabled = true;
try
{
	await Task.Delay( 200 );
	if ( scene.Cues.Count != 1 || scene.Cues[0].Actor != "test" ) throw new Exception( "inactive cue" );
	if ( world.NearestNode( Vector3.One ) != Vector3.Zero || world.NearestNode( Vector3.One, true ) != null ) throw new Exception( "node selection" );
	if ( visibility.AreaAt( Vector3.Zero ) != 1 || visibility.AreaAt( Vector3.Forward * 10 ) != 2 ) throw new Exception( "portal split" );
	talk.Input( "StartDialogue", "1" );
	if ( talk.Respond( 3 ) || !talk.Respond( 1 ) || talk.DialogueLine != 2 || !talk.Respond( 0 ) ) throw new Exception( "dialogue branch" );
	await Task.Delay( 150 );
	if ( !marker.IsActiveOnMap ) throw new Exception( "dialogue output" );
	scene.Input( "Start" );
	scene.Input( "Cancel" );
	await Task.Delay( 350 );
	if ( !marker.IsActiveOnMap ) throw new Exception( "cancelled cue ran" );
	scene.Input( "Start" );
	await Task.Delay( 350 );
	if ( marker.IsActiveOnMap ) throw new Exception( "completion output" );
	return "PASS navigation, portal boundary, dialogue choice and output, inactive cue, cancellation and completion";
}
finally
{
	if ( root.IsValid() ) root.Destroy();
}
