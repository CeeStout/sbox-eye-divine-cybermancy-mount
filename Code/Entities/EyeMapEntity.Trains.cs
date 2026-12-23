using System;

namespace EyeMount.Entities;

public sealed partial class EyeMapEntity
{
	EyeMapEntity station;
	float trainSpeed;
	Vector3 trainHeight;

	void InitTrain()
	{
		station = logic.Find( Keys.Get( "target" ) ).FirstOrDefault();
		if ( !station.IsValid() ) return;
		trainHeight = Vector3.Up * Keys.GetFloat( "height" );
		WorldPosition = station.WorldPosition + trainHeight;
		trainSpeed = Keys.GetFloat( "startspeed" );
		if ( trainSpeed != 0 ) logic.Track( this );
	}

	void TrainInput( string op, string arg )
	{
		float max = Math.Abs( Keys.GetFloat( "speed", 100 ) );
		trainSpeed = op switch
		{
			"startforward" or "start" or "resume" => max,
			"startbackward" => -max,
			"stop" => 0,
			"toggle" or "use" => trainSpeed == 0 ? max : 0,
			"setspeed" => Math.Clamp( Number( arg ), -1, 1 ) * max,
			"setspeedreal" => Number( arg ),
			_ => trainSpeed
		};
		if ( trainSpeed != 0 ) logic.Track( this );
	}

	bool MoveTrain()
	{
		if ( !station.IsValid() || trainSpeed == 0 ) return false;
		var dest = trainSpeed > 0 ? logic.Find( station.Keys.Get( "target" ) ).FirstOrDefault()
			: logic.Previous( station.Keys.Get( "targetname" ) );
		if ( !dest.IsValid() || dest == station || dest.disabled ) { trainSpeed = 0; return false; }
		var delta = dest.WorldPosition + trainHeight - WorldPosition;
		float step = Math.Abs( trainSpeed ) * Time.Delta;
		var next = WorldPosition + (delta.Length > step ? delta.Normal * step : delta);
		if ( Obstructed( new Transform( next, WorldRotation, WorldScale ), trainSpeed > 0 ) ) return true;
		if ( delta.Length > step ) WorldPosition += delta.Normal * step;
		else
		{
			WorldPosition += delta;
			station = dest;
			station.Emit( "OnPass", GameObject );
		}
		return true;
	}
}
