using System;
using EyeMount.Formats.Scripts;

namespace EyeMount.Entities;

public sealed partial class EyeMapEntity
{
	[Property] public List<ChoreoCue> Cues { get; set; } = [];
	int playback, loops;

	void Choreography( string op, GameObject who )
	{
		int ticket = ++playback;
		if ( op == "cancel" ) { Emit( "OnCanceled", who ); return; }
		if ( Cues.Count == 0 ) return;
		Emit( "OnStart", who );
		loops = 0;
		void Schedule( float from )
		{
			if ( !this.IsValid() || playback != ticket ) return;
			var loop = Cues.FirstOrDefault( c => c.Type == "loop" && c.Start > from + 0.05f && (c.Repeats < 0 || c.Repeats > loops) );
			float end = loop?.Start ?? Cues.Max( c => c.End );
			foreach ( var cue in Cues )
			{
				if ( cue.Start < from || cue.Start > end || cue.Type == "loop" ) continue;
				logic.After( cue.Start - from, () =>
				{
					if ( !this.IsValid() || playback != ticket || disabled ) return;
					if ( cue.Type == "firetrigger" ) Emit( $"OnTrigger{(int)Number( cue.Parameter )}", who );
					foreach ( var node in logic.Find( cue.Actor ) )
					{
						if ( cue.Type is "sequence" or "gesture" ) node.PlaySequence( cue.Parameter, cue.End - cue.Start );
						if ( cue.Type == "lookat" && logic.Find( cue.Parameter ).FirstOrDefault() is { } target )
						{
							var d = target.Location - node.Location;
							if ( d.Length > 0.01f ) node.Subject.WorldRotation = Rotation.LookAt( d.Normal );
						}
					}
				} );
			}
			logic.After( end - from, () =>
			{
				if ( !this.IsValid() || playback != ticket || disabled ) return;
				if ( loop is null ) { Emit( "OnCompletion", who ); return; }
				loops++;
				Schedule( Math.Clamp( Number( loop.Parameter ), 0, end - 0.05f ) );
			} );
		}
		Schedule( 0 );
	}

	void PlaySequence( string name, float duration )
	{
		if ( string.IsNullOrEmpty( name ) || Subject.GetComponentInChildren<SkinnedModelRenderer>() is not { } renderer ) return;
		if ( !renderer.Model.AnimationNames.Contains( name, StringComparer.OrdinalIgnoreCase ) ) return;
		renderer.Sequence.Name = name;
		if ( Subject.GetComponentInChildren<EyeNpcAnimator>() is { } animator )
			animator.ScriptTime = Math.Max( duration, 0.05f );
	}
}
