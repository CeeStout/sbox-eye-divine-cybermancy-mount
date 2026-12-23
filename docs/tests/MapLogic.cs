// Run with sbox-cli run_csharp after play mode finishes loading.
var root = new GameObject( false, "eye_test" );
root.Components.Create<EyeMount.Entities.EyeMapLogic>();

void Add( string kind, params string[] data )
{
	var go = new GameObject( root, true, kind );
	var node = go.Components.Create<EyeMount.Entities.EyeMapEntity>();
	node.Kind = kind;
	node.Data = data.ToList();
}

Add( "logic_auto", "OnMapSpawn", "relay,Trigger,,0,1" );
Add( "logic_relay", "targetname", "relay", "OnTrigger", "counter,Add,1,0,1", "OnTrigger", "counter,Add,1,0,1" );
Add( "math_counter", "targetname", "counter", "max", "2", "OnHitMax", "door,Open,,0.05,1" );
Add( "func_movelinear", "targetname", "door", "movedistance", "80", "speed", "320" );
root.Enabled = true;
try
{
	for ( int check = 0; check < 240; check++ )
	{
		await Task.Delay( 20 );
		if ( !root.IsValid() ) throw new Exception( "Test scene closed" );
		var door = root.GetComponentsInChildren<EyeMount.Entities.EyeMapEntity>().First( n => n.Kind == "func_movelinear" );
		if ( door.WorldPosition.Distance( new Vector3( 80, 0, 0 ) ) < 0.001f )
			return "PASS: relay, duplicate outputs, counter, delayed Open, linear motion";
	}
	throw new Exception( "Mover did not reach 80 units in 240 checks" );
}
finally
{
	if ( root.IsValid() ) root.Destroy();
}
