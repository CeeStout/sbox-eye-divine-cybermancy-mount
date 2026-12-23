using System;

namespace EyeMount.Entities;

public sealed partial class EyeMapEntity
{
	[Property] public Texture Grade { get; set; }
	internal float Weight( Vector3 camera )
	{
		if ( !IsActiveOnMap || Grade is null ) return 0;
		float weight = Math.Clamp( Keys.GetFloat( "maxweight", 1 ), 0, 1 );
		if ( Kind == "color_correction_volume" )
			return GetComponent<Collider>()?.GetWorldBounds().Contains( camera ) == true ? weight : 0;
		float lo = Keys.GetFloat( "minfalloff" ), hi = Keys.GetFloat( "maxfalloff", -1 );
		return hi <= lo ? weight : weight * Math.Clamp( (hi - WorldPosition.Distance( camera )) / (hi - lo), 0, 1 );
	}

	void LimitDrops()
	{
		var name = Keys.Get( "weaponname" );
		if ( string.IsNullOrWhiteSpace( name ) ) return;
		int limit = Math.Max( 0, Keys.GetInt( "maxpieces", 15 ) );
		void Check()
		{
			if ( !this.IsValid() ) return;
			logic.After( 5, Check );
			if ( disabled ) return;
			foreach ( var weapon in Scene.GetAllComponents<EyeWeapon>().Where( w => w.Holder is null &&
				w.GameObject.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ).Skip( limit ).ToArray() )
				if ( weapon.IsValid() && weapon.Holder is null ) weapon.GameObject.Destroy();
		}
		logic.After( 5, Check );
	}

	internal bool AllowsDamage( in DamageInfo hit )
	{
		var filter = logic?.Find( Keys.Get( "damagefilter" ) ).FirstOrDefault();
		if ( filter?.Kind != "filter_damage_type" ) return true;
		int mask = filter.Keys.GetInt( "damagetype" );
		int type = hit.Tags.Has( "bullet" ) ? 2 : hit.Tags.Has( "melee" ) ? 128 : hit.Tags.Has( "blast" ) ? 64 : hit.Tags.Has( "fire" ) ? 8 : 0;
		return (mask == type || (mask & type) != 0) != (filter.Keys.GetInt( "Negated" ) != 0);
	}
}

public sealed partial class EyeMapLogic
{
	[Property] public List<Vector3> GroundNodes { get; set; } = [];
	[Property] public List<Vector3> AirNodes { get; set; } = [];
	public Vector2 WaterDistances { get; internal set; }
	/// <summary>Water surfaces split out for water_lod_control, at full material opacity; their tint alpha does the fade.</summary>
	[Property] public List<ModelRenderer> WaterRenderers { get; set; } = [];
	TimeUntil nextWater;

	/// <summary>
	/// Source draws expensive (refracting) water up close and cheap water beyond cheapwaterstartdistance, fully
	/// cheap past cheapwaterenddistance. Without refraction here, cheap water is drawn opaque in its fog colour.
	/// </summary>
	void UpdateWater( Vector3 camera )
	{
		if ( WaterRenderers.Count == 0 || nextWater > 0 ) return;
		nextWater = 0.1f;
		foreach ( var water in WaterRenderers )
		{
			if ( !water.IsValid() || water.Model is null ) continue;
			var box = water.Model.Bounds.Transform( water.WorldTransform );
			float distance = box.Contains( camera ) ? 0 : box.ClosestPoint( camera ).Distance( camera );
			float alpha = MathX.Lerp( Loaders.MaterialFactory.WaterOpacity, 1, CheapWaterBlend( distance ) );
			if ( Math.Abs( water.Tint.a - alpha ) > 0.01f ) water.Tint = water.Tint.WithAlpha( alpha );
		}
	}
	public float CheapWaterBlend( float distance ) => WaterDistances.y > WaterDistances.x
		? Math.Clamp( (distance - WaterDistances.x) / (WaterDistances.y - WaterDistances.x), 0, 1 ) : 0;
	public int PlayerFaction { get; internal set; }
	public int Reinforcements { get; internal set; }
	public int Chapter { get; internal set; }
	public bool CampaignFinished { get; internal set; }
	public string DestinyMaster { get; internal set; }
	internal EyeMapEntity sun;
	internal readonly List<EyeMapEntity> grades = [], microphones = [], spawns = [];
	ColorGrading activeGrade;

	public Vector3? NearestNode( Vector3 position, bool airborne = false )
	{
		var nodes = airborne ? AirNodes : GroundNodes;
		return nodes.Count == 0 ? null : nodes.MinBy( p => (position - p).LengthSquared );
	}

	public void ReportSound( Vector3 location, GameObject source )
	{
		foreach ( var mic in microphones )
		{
			if ( !mic.IsValid() || !mic.IsActiveOnMap ) continue;
			float range = mic.Keys.GetFloat( "MaxRange", 1024 );
			if ( range <= 0 || mic.WorldPosition.Distance( location ) <= range ) mic.Emit( "OnHeardSound", source );
		}
	}

	void UpdateGrades()
	{
		if ( Scene.Camera is not { } camera ) return;
		UpdateWater( camera.WorldPosition );
		if ( grades.Count == 0 ) return;
		EyeMapEntity best = null;
		float weight = 0;
		foreach ( var node in grades )
		{
			if ( !node.IsValid() ) continue;
			float w = node.Weight( camera.WorldPosition );
			if ( w <= weight ) continue;
			best = node;
			weight = w;
		}
		if ( activeGrade.IsValid() && activeGrade.GameObject != camera.GameObject ) activeGrade.Destroy();
		if ( best is null )
		{
			if ( activeGrade.IsValid() ) activeGrade.Enabled = false;
			return;
		}
		if ( !activeGrade.IsValid() ) activeGrade = camera.GameObject.Components.Create<ColorGrading>();
		activeGrade.GradingMethod = ColorGrading.GradingType.LUT;
		activeGrade.LookupTexture = best.Grade;
		activeGrade.BlendFactor = weight;
		activeGrade.Enabled = true;
	}

	protected override void OnDestroy()
	{
		if ( activeGrade.IsValid() ) activeGrade.Destroy();
	}
}
