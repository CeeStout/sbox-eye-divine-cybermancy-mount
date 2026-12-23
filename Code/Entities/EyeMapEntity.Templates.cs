namespace EyeMount.Entities;

public sealed partial class EyeMapEntity
{
	internal bool TemplateOnly { get; private set; }
	readonly List<(EyeMapEntity Source, Transform Local)> parts = [];
	readonly List<GameObject> copies = [];

	internal void PrepareTemplate()
	{
		for ( int i = 1; i <= 16; i++ )
		{
			string name = Keys.Get( $"Template{i:00}" );
			if ( string.IsNullOrEmpty( name ) ) continue;
			foreach ( var node in logic.Find( name ) )
			{
				if ( !node.Kind.StartsWith( "prop_" ) && node.Kind is not ("func_breakable" or "func_brush" or "func_physbox") ) continue;
				parts.Add( (node, WorldTransform.ToLocal( node.WorldTransform )) );
				if ( (flags & 1) != 0 ) continue;
				node.TemplateOnly = true;
				node.GameObject.Enabled = false;
			}
		}
	}

	bool SpawnGroup( Transform transform )
	{
		copies.RemoveAll( g => !g.IsValid() );
		if ( copies.Count + parts.Count > 256 ) return false;
		int before = copies.Count;
		foreach ( var (source, local) in parts )
		{
			if ( !source.IsValid() ) continue;
			var copy = source.GameObject.Clone( transform.ToWorld( local ) );
			copies.Add( copy );
			copy.Enabled = true;
			if ( copy.GetComponent<EyeMapEntity>() is not { } node ) continue;
			logic.Register( node );
			node.Begin();
		}
		if ( copies.Count == before ) return false;
		Emit( "OnEntitySpawned", copies[before] );
		return true;
	}
}
