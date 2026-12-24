// Development-only parse check. Do not load SceneFile, GPU resources or full play scenes.
var mount = (EyeMount.EyeGameMount)Sandbox.Mounting.Directory.Get( "eye" );
var content = mount.GetType().GetProperty( "Content", System.Reflection.BindingFlags.NonPublic |
	System.Reflection.BindingFlags.Instance ).GetValue( mount );
if ( content is null ) return "Wait for the eye mount to finish indexing and retry.";
var read = content.GetType().GetMethod( "Read", new[] { typeof( string ) } );
var files = mount.GetAll( Sandbox.Mounting.ResourceType.Scene ).Select( x => x.Path ).Order().ToArray();
int passed = 0, entities = 0, portals = 0, brushes = 0, badModels = 0, badEdges = 0;
var failures = new List<string>();
void Check( string path )
{
	var bytes = (byte[])read.Invoke( content, new object[] { path } );
	var bsp = EyeMount.Formats.Bsp.BspFile.Read( bytes );
	foreach ( var e in EyeMount.Formats.Bsp.BspEntity.Parse( bsp.EntityText ) )
	{
		entities++;
		if ( e.Get( "model" ) is not { } model || !model.StartsWith( '*' ) ) continue;
		brushes++;
		if ( !int.TryParse( model[1..], out var i ) || i <= 0 || i >= bsp.Models.Length ) badModels++;
	}
	foreach ( var area in bsp.Areas )
	{
		if ( area.First < 0 || area.Count < 0 || area.First > bsp.AreaPortals.Length - area.Count )
		{
			badEdges++;
			continue;
		}
		foreach ( var link in bsp.AreaPortals.Skip( area.First ).Take( area.Count ) )
		{
			portals++;
			if ( link.Other >= bsp.Areas.Length || link.FirstVertex > bsp.PortalVertices.Length - link.VertexCount ) badEdges++;
		}
	}
	passed++;
}
foreach ( var file in files )
{
	try { Check( file["mount://eye/".Length..^6] ); }
	catch ( Exception e ) { failures.Add( file + " " + e.Message ); }
	if ( passed % 5 == 0 )
	{
		GC.Collect();
		await Task.Delay( 100 );
	}
	else await Task.Yield();
}
return $"BSPs {passed}/{files.Length}, entities {entities}, brushes {brushes} invalid {badModels}, portal links {portals} invalid {badEdges}\n" + string.Join( "\n", failures );
