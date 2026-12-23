// Play-mode check: every mounted weapon's world model held on a citizen's hold_R bone.
// A gun passes when its muzzle points along hold_R +X (forward) with +Z up and the hand bone sits on hold_R.
var scene = Game.ActiveScene;
var mount = Sandbox.Mounting.Directory.Get( "eye" );
var ids = Enum.GetValues<Sandbox.Mounting.ResourceType>().SelectMany( t => mount.GetAll( t ) ).Select( x => x.Path )
	.Where( x => x.Contains( "/entities/weapons/" ) && x.EndsWith( ".prefab" ) )
	.Select( x => x[(x.LastIndexOf( '/' ) + 1)..^7] ).Distinct().Order().ToArray();
var body = new GameObject( true, "grip_test_citizen" );
body.WorldPosition = new Vector3( 0, 0, -10000 );
var r = body.AddComponent<SkinnedModelRenderer>();
r.Model = Model.Load( "models/citizen/citizen.vmdl" );
r.CreateBoneObjects = true;
await Task.Delay( 200 );
var hold = r.GetBoneObject( "hold_R" );
if ( hold is null ) { body.Destroy(); return "FAIL citizen has no hold_R"; }
var lines = new List<string>();
int pass = 0, total = 0;
foreach ( var id in ids )
{
	var prefab = GameObject.GetPrefab( $"mount://eye/entities/weapons/{id}.prefab" );
	var w = prefab?.GetComponent<EyeMount.Entities.EyeWeapon>();
	if ( w is null ) { lines.Add( $"{id}: no prefab" ); continue; }
	var wm = GameObject.GetPrefab( $"mount://eye/entities/parts/{id}_wm.prefab" ).Clone( new CloneConfig { Parent = hold, Transform = w.HoldCorrection.ToWorld( w.HandOffset ), StartEnabled = true } );
	var mr = wm.GetComponentInChildren<SkinnedModelRenderer>();
	await Task.Delay( 50 );
	var ht = hold.WorldTransform;
	float grip = mr.TryGetBoneTransform( w.HandBone, out var handBone ) ? ht.PointToLocal( handBone.Position ).Length : -1;
	var mz = mr.GetAttachment( "muzzle" );
	total++;
	if ( mz is { } m )
	{
		var f = ht.NormalToLocal( m.Rotation.Forward );
		var u = ht.NormalToLocal( m.Rotation.Up );
		// Up is the model's +Z (its height axis), so compare that rather than the muzzle attachment's own roll.
		u = ht.NormalToLocal( mr.WorldRotation.Up );
		bool ok = f.x > 0.98f && u.z > 0.9f && grip >= 0 && grip < 1;
		if ( ok ) pass++;
		lines.Add( $"{id}: {(ok ? "ok" : "BAD")} barrel={f.x:0.000} up={u.z:0.000} grip={grip:0.00}" );
	}
	else
	{
		// No muzzle (melee): report the model's longest axis in hold_R space.
		var b = mr.Model.Bounds;
		var size = b.Size;
		var axis = size.x >= size.y && size.x >= size.z ? Vector3.Forward : size.y >= size.z ? Vector3.Left : Vector3.Up;
		var dir = ht.NormalToLocal( mr.WorldRotation * axis );
		bool ok = grip >= 0 && grip < 1;
		if ( ok ) pass++;
		lines.Add( $"{id}: {(ok ? "ok" : "BAD")} melee long axis in hold_R={dir} grip={grip:0.00}" );
	}
	wm.Destroy();
}
body.Destroy();
return $"{pass}/{total} weapons aligned\n" + string.Join( "\n", lines );
