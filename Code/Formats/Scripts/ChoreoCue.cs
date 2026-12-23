using System;
using System.Globalization;

namespace EyeMount.Formats.Scripts;

public sealed class ChoreoCue
{
	public string Actor { get; set; }
	public string Type { get; set; }
	public string Parameter { get; set; }
	public float Start { get; set; }
	public float End { get; set; }
	public int Repeats { get; set; }

	// Choreo text uses nested actor/channel/event blocks. Inactive blocks may declare
	// their flag after the events they contain, so prune the whole range on close.
	public static List<ChoreoCue> Read( string text )
	{
		var cues = new List<ChoreoCue>();
		var blocks = new Stack<(string Actor, ChoreoCue Cue, int First, bool Active)>();
		string actor = null, pendingActor = null;
		ChoreoCue cue = null, pendingCue = null;
		bool active = true;
		foreach ( var raw in text.Split( (char)10 ) )
		{
			var line = raw.Trim();
			if ( line.Length == 0 || line.StartsWith( "//" ) ) continue;
			var words = line.Split( [' ', (char)9], 2, StringSplitOptions.RemoveEmptyEntries );
			string arg = words.Length > 1 ? words[1].Trim().Trim( '"' ) : "";
			switch ( words[0] )
			{
				case "actor": pendingActor = arg; break;
				case "event": pendingCue = new() { Actor = actor, Type = arg.Split( ' ' )[0] }; break;
				case "{":
					blocks.Push( (actor, cue, cues.Count, active) );
					actor = pendingActor ?? actor;
					pendingActor = null;
					cue = pendingCue;
					pendingCue = null;
					active = true;
					if ( cue is not null ) cues.Add( cue );
					break;
				case "}" when blocks.Count > 0:
					var block = blocks.Pop();
					if ( !active ) cues.RemoveRange( block.First, cues.Count - block.First );
					(actor, cue, active) = (block.Actor, block.Cue, block.Active);
					break;
				case "active": active = arg != "0"; break;
				case "time" when cue is not null:
					var times = arg.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
					if ( times.Length < 2 ) break;
					cue.Start = Seconds( times[0] );
					cue.End = Math.Max( cue.Start, Seconds( times[1] ) );
					break;
				case "param" when cue is not null: cue.Parameter = arg; break;
				case "loopcount" when cue is not null && int.TryParse( arg, out var count ): cue.Repeats = count; break;
			}
		}
		return cues.OrderBy( c => c.Start ).ToList();
	}

	static float Seconds( string text ) => float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f )
		&& float.IsFinite( f ) ? Math.Clamp( f, 0, 3600 ) : 0;
}
