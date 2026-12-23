// Metadata only. No scene builds or resource conversions.
var mount = (EyeMount.EyeGameMount)Sandbox.Mounting.Directory.Get( "eye" );
var paths = mount.GetAll( Sandbox.Mounting.ResourceType.Scene ).Select( x => x.Path ).ToList();
var counts = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
int total = 0, maps = 0, outputs = 0;
foreach ( var path in paths )
{
	var entities = mount.ReadMapEntities( path["mount://eye/".Length..^6] );
	if ( entities.Count > 0 ) maps++;
	foreach ( var entity in entities )
	{
		total++;
		counts[entity.ClassName] = counts.GetValueOrDefault( entity.ClassName ) + 1;
		outputs += entity.Pairs.Count( p => p.Key.StartsWith( "On" ) && p.Value.Contains( "," ) );
	}
	await Task.Yield();
}
return $"{maps} maps / {total} entities / {counts.Count} classes / {outputs} outputs\n"
	+ string.Join( "\n", counts.OrderByDescending( p => p.Value ).Select( p => $"{p.Key} {p.Value}" ) );
