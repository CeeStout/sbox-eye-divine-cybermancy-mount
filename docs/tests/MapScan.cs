// Editor check for the map scene open in the editor (not play mode): missing models, materials with missing
// textures, spawn points as EyeMapLogic.SettleSpawnPoints will leave them, and NPC placements with no floor
// within EyeNpc's 256-unit drop. Open each map with open_scene, run this, then close_scene.
var scene = Editor.SceneEditorSession.Active.Scene;
var lines = new List<string>();
int renderers = 0, materials = 0;
var badMaterials = new Dictionary<string, int>();
foreach ( var renderer in scene.GetComponentsInChildren<ModelRenderer>( true ) )
{
	renderers++;
	if ( renderer.Model is null || renderer.Model.IsError ) { lines.Add( $"  model missing: {renderer.GameObject.Name}" ); continue; }
	foreach ( var material in renderer.Model.Materials )
	{
		materials++;
		var color = material?.GetTexture( "g_tColor" );
		string why = material is null ? "null material" : material.IsError ? "material error" : color is { IsError: true } ? "texture error" : null;
		if ( why is null ) continue;
		var key = $"{material?.ResourcePath} ({why})";
		badMaterials[key] = badMaterials.GetValueOrDefault( key ) + 1;
	}
}
foreach ( var (key, count) in badMaterials.OrderByDescending( x => x.Value ) ) lines.Add( $"  material: {key} x{count}" );

var hull = BBox.FromPositionAndSize( Vector3.Up * 36, new Vector3( 30, 30, 72 ) );
SceneTraceResult Stand( Vector3 from, Vector3 to ) => scene.Trace.Box( hull, from, to ).WithoutTags( "trigger", "player", "playerclip", "npc" ).Run();
int spawns = 0, lifted = 0, removed = 0;
foreach ( var spawn in scene.GetComponentsInChildren<SpawnPoint>( true ) )
{
	spawns++;
	var p = spawn.WorldPosition;
	if ( Stand( p + Vector3.Up, p + Vector3.Up ).StartedSolid )
	{
		var drop = Stand( p + Vector3.Up * 64, p + Vector3.Up );
		if ( drop.StartedSolid || Stand( drop.EndPosition + Vector3.Up, drop.EndPosition + Vector3.Up ).StartedSolid )
		{
			removed++; lines.Add( $"  spawn removed (no room): {spawn.GameObject.Name} at {p}" ); continue;
		}
		lifted++; p = drop.EndPosition;
	}
	if ( !scene.Trace.Ray( p + Vector3.Up * 8, p + Vector3.Down * 1024 ).WithoutTags( "trigger", "player", "npc" ).Run().Hit )
	{
		removed++; lines.Add( $"  spawn removed (no floor): {spawn.GameObject.Name} at {p}" );
	}
}

int npcs = 0, floating = 0;
foreach ( var node in scene.GetComponentsInChildren<EyeMount.Entities.EyeMapEntity>( true ) )
{
	if ( string.IsNullOrEmpty( node.SpawnPath ) ) continue;
	npcs++;
	if ( !GameObject.GetPrefab( node.SpawnPath ).IsValid() ) { lines.Add( $"  prefab missing: {node.SpawnPath}" ); continue; }
	if ( !node.SpawnPath.Contains( "/npcs/" ) ) continue;
	var from = node.WorldPosition + Vector3.Up * 24;
	var floor = scene.Trace.Ray( from, from + Vector3.Down * 280 ).WithoutTags( "npc", "player", "trigger", "ragdoll" ).Run();
	if ( floor.Hit ) continue;
	floating++;
	lines.Add( $"  npc with no floor within 256 (a vehicle or scripted drop?): {node.Kind} at {node.WorldPosition}" );
}

lines.Insert( 0, $"{scene.Name}: {renderers} renderers, {materials} materials ({badMaterials.Count} bad), {spawns} spawns ({lifted} lifted, {removed} removed), {npcs} placements ({floating} without floor)" );
return string.Join( "\n", lines );
