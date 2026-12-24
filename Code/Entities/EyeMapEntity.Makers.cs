namespace EyeMount.Entities;

public sealed partial class EyeMapEntity
{
	[Property] public Dictionary<string, int> Choices { get; set; } = [];
	readonly List<GameObject> children = [];
	int spawned;
	bool IsMaker => Kind is "npc_template_maker" or "npc_randomise_maker";
	bool Exhausted => (flags & 32) == 0 && Keys.GetInt( "MaxNPCCount", -1 ) is >= 0 and var limit && spawned >= limit;

	void StartMaker()
	{
		int token = ++generation;
		float frequency = Keys.GetFloat( "SpawnFrequency", -1 );
		void Check()
		{
			if ( !this.IsValid() || token != generation || disabled ) return;
			Prune();
			if ( Exhausted && children.Count == 0 ) return;
			if ( frequency >= 0 || children.Count == 0 ) SpawnOne();
			logic.After( frequency < 0 ? 1 : System.Math.Max( 0.25f, frequency ), Check );
		}
		logic.After( 0, Check );
	}

	void Prune()
	{
		if ( children.RemoveAll( g => !g.IsValid() || g.GetComponentInChildren<EyeNpc>() is not { Health: > 0 } ) == 0 ) return;
		Emit( "OnChildDied" );
		if ( children.Count != 0 ) return;
		Emit( "OnAllLiveChildrenDead" );
		if ( Exhausted ) Emit( "OnAllSpawnedDead" );
	}

	/// <summary>
	/// For a maker with "Player Area" set: one of the map's active info_spawn_streum points, chosen among those
	/// around the players (within 4000 units, and not closer than the maker's "Distance to player for spawn" or
	/// 256 units; these ranges are mount defaults), else any active one.
	/// </summary>
	EyeMapEntity AreaSpawn()
	{
		if ( Keys.GetInt( "PlayerArea" ) != 1 ) return null;
		var points = logic.areaSpawns.Where( p => p.IsValid() && !p.disabled ).ToList();
		if ( points.Count == 0 ) return null;
		var players = Scene.GetAllComponents<PlayerController>().Select( p => p.WorldPosition ).ToList();
		float near = System.Math.Max( 256, Keys.GetFloat( "DistanceNoSpawn" ) );
		var around = points.Where( p => players.Count == 0 || players.Any( pos => p.WorldPosition.Distance( pos ) is var d && d >= near && d <= 4000 ) ).ToList();
		if ( around.Count > 0 ) points = around;
		return points[Game.Random.Int( 0, points.Count - 1 )];
	}

	void SpawnOne()
	{
		Prune();
		int cap = Keys.GetInt( "MaxLiveChildren", 3 );
		if ( Exhausted || cap >= 0 && children.Count >= cap ) return;
		string path = null;
		if ( Kind == "npc_template_maker" )
			path = logic.Find( Keys.Get( "TemplateName" ) ).FirstOrDefault()?.SpawnPath;
		else if ( Choices.Count > 0 )
		{
			int roll = Game.Random.Int( 0, Choices.Values.Sum() - 1 );
			foreach ( var (candidate, weight) in Choices )
				if ( (roll -= weight) < 0 ) { path = candidate; break; }
		}
		if ( string.IsNullOrEmpty( path ) ) return;
		var prefab = GameObject.GetPrefab( path );
		if ( !prefab.IsValid() ) return;
		var child = prefab.Clone( AreaSpawn()?.WorldTransform ?? WorldTransform );
		children.Add( child );
		// A random maker carries the crew and stances its NPCs get; a template maker's come from the template.
		var keys = Kind == "npc_template_maker" ? logic.Find( Keys.Get( "TemplateName" ) ).FirstOrDefault() ?? this : this;
		if ( child.GetComponent<EyeNpc>() is { } npc ) SetUpNpc( npc, keys );
		spawned++;
		Emit( "OnSpawnNPC", child );
		if ( Exhausted ) Emit( "OnAllSpawned", child );
	}
}
