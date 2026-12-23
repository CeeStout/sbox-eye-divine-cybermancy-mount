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
		var child = prefab.Clone( WorldTransform );
		children.Add( child );
		spawned++;
		Emit( "OnSpawnNPC", child );
		if ( Exhausted ) Emit( "OnAllSpawned", child );
	}
}
