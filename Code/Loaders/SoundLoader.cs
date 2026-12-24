using System;
using EyeMount.Formats.Audio;

namespace EyeMount.Loaders;

/// <summary>
/// Loads WAV (PCM, ADPCM, MP3-in-WAV) and MP3 sounds. Source marks looping sounds with a cue point;
/// those loop from the cue to the end, as in the original engine.
/// </summary>
internal sealed class SoundLoader : ResourceLoader<EyeGameMount>
{
	readonly string file;

	public SoundLoader( string file ) => this.file = file;

	protected override object Load()
	{
		var bytes = Host.Content.Read( file );
		if ( bytes is null ) return Host.Report.Fail<SoundFile>( "sound", file, "file missing", null );
		try
		{
			SoundFile sound;
			if ( file.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase ) )
			{
				sound = SoundFile.FromMp3( Path, bytes, new SoundFile.LoadOptions() );
			}
			else
			{
				var wav = WavFile.Read( bytes );
				if ( wav.Mp3 is not null )
					sound = SoundFile.FromMp3( Path, wav.Mp3, new SoundFile.LoadOptions { Loop = wav.LoopStart >= 0, LoopStart = wav.LoopStart } );
				else
				{
					var options = new SoundFile.PcmOptions { Channels = wav.Channels, Rate = (uint)wav.SampleRate, Bits = 16 };
					// A gun's loop no longer than one shot (the Caw Hammer's 0.2 s) is that shot's blast. The game restarts
					// it with every shot and ends it on the same channel before it can repeat; a sound here stops tens
					// of milliseconds late, which is heard as another blast. Played once, it ends by itself.
					bool oneShot = file.StartsWith( "sound/weapons/", StringComparison.OrdinalIgnoreCase ) && wav.SampleFrames < wav.SampleRate / 4;
					if ( wav.LoopStart >= 0 && !oneShot )
					{
						options.Loop = true;
						options.LoopStart = wav.LoopStart;
						options.LoopEnd = wav.LoopEnd > wav.LoopStart ? wav.LoopEnd : wav.SampleFrames;
					}
					sound = SoundFile.FromPcm( Path, wav.Pcm16, options );
				}
			}
			Host.Report.Success( "sound" );
			return sound;
		}
		catch ( Exception e )
		{
			return Host.Report.Fail<SoundFile>( "sound", file, e.Message, null );
		}
	}
}
