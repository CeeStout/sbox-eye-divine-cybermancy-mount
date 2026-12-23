using System;
using System.Buffers.Binary;

namespace EyeMount.Formats.Audio;

/// <summary>
/// A RIFF WAVE file as Source uses it: PCM (8 or 16 bit), Microsoft ADPCM, or MP3 in a WAV container.
/// Decodes to 16-bit PCM and reads the loop start from a "cue " chunk, which is how Source marks looping sounds.
/// </summary>
public sealed class WavFile
{
	public int Format { get; private set; }
	public int Channels { get; private set; }
	public int SampleRate { get; private set; }
	public int BitsPerSample { get; private set; }

	/// <summary>16-bit little endian interleaved samples. Null for MP3 payloads.</summary>
	public byte[] Pcm16 { get; private set; }

	/// <summary>MP3 frames when <see cref="Format"/> is 0x55.</summary>
	public byte[] Mp3 { get; private set; }

	/// <summary>Sample frame the loop starts at, or -1 for a one-shot sound.</summary>
	public int LoopStart { get; private set; } = -1;
	public int LoopEnd { get; private set; } = -1;

	public int SampleFrames => Pcm16 is null || Channels == 0 ? 0 : Pcm16.Length / (2 * Channels);

	public static WavFile Read( byte[] bytes )
	{
		if ( bytes is null || bytes.Length < 12 ) throw new InvalidDataException( "File too small for WAV" );
		var s = bytes.AsSpan();
		if ( s[0] != 'R' || s[1] != 'I' || s[2] != 'F' || s[3] != 'F' || s[8] != 'W' || s[9] != 'A' || s[10] != 'V' || s[11] != 'E' )
			throw new InvalidDataException( "Not a RIFF WAVE file" );

		var wav = new WavFile();
		int blockAlign = 0, samplesPerBlock = 0;
		short[] coefficients = null;
		ReadOnlySpan<byte> data = default;
		bool hasData = false;

		int pos = 12;
		while ( pos + 8 <= s.Length )
		{
			var id = System.Text.Encoding.ASCII.GetString( s.Slice( pos, 4 ) );
			int size = BinaryPrimitives.ReadInt32LittleEndian( s[(pos + 4)..] );
			int body = pos + 8;
			if ( size < 0 || body + size > s.Length ) size = s.Length - body; // tolerate truncated chunks
			var chunk = s.Slice( body, size );

			switch ( id )
			{
				case "fmt ":
					wav.Format = BinaryPrimitives.ReadUInt16LittleEndian( chunk );
					wav.Channels = BinaryPrimitives.ReadUInt16LittleEndian( chunk[2..] );
					wav.SampleRate = BinaryPrimitives.ReadInt32LittleEndian( chunk[4..] );
					blockAlign = BinaryPrimitives.ReadUInt16LittleEndian( chunk[12..] );
					wav.BitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian( chunk[14..] );
					if ( wav.Format == 2 && chunk.Length >= 22 )
					{
						samplesPerBlock = BinaryPrimitives.ReadUInt16LittleEndian( chunk[18..] );
						int count = BinaryPrimitives.ReadUInt16LittleEndian( chunk[20..] );
						coefficients = new short[count * 2];
						for ( int i = 0; i < count * 2 && 22 + i * 2 + 2 <= chunk.Length; i++ )
							coefficients[i] = BinaryPrimitives.ReadInt16LittleEndian( chunk[(22 + i * 2)..] );
					}
					break;
				case "data":
					data = chunk;
					hasData = true;
					break;
				case "cue ":
					if ( chunk.Length >= 4 + 24 && BinaryPrimitives.ReadInt32LittleEndian( chunk ) > 0 )
						wav.LoopStart = BinaryPrimitives.ReadInt32LittleEndian( chunk[(4 + 20)..] ); // dwSampleOffset of the first cue
					break;
				case "smpl":
					if ( chunk.Length >= 36 + 24 && BinaryPrimitives.ReadInt32LittleEndian( chunk[28..] ) > 0 )
					{
						wav.LoopStart = BinaryPrimitives.ReadInt32LittleEndian( chunk[(36 + 8)..] );
						wav.LoopEnd = BinaryPrimitives.ReadInt32LittleEndian( chunk[(36 + 12)..] );
					}
					break;
			}
			pos = body + size + (size & 1);
		}

		if ( !hasData ) throw new InvalidDataException( "WAV has no data chunk" );
		if ( wav.Channels <= 0 || wav.SampleRate <= 0 ) throw new InvalidDataException( "WAV has no valid format chunk" );

		switch ( wav.Format )
		{
			case 1: // PCM
				wav.Pcm16 = wav.BitsPerSample switch
				{
					16 => data[..(data.Length & ~1)].ToArray(),
					8 => Expand8( data ),
					24 => Shrink24( data ),
					_ => throw new NotSupportedException( $"{wav.BitsPerSample}-bit PCM is not supported" )
				};
				break;
			case 2: // Microsoft ADPCM
				wav.Pcm16 = DecodeMsAdpcm( data, wav.Channels, blockAlign, samplesPerBlock, coefficients );
				wav.BitsPerSample = 16;
				break;
			case 0x55: // MPEG layer 3
				wav.Mp3 = data.ToArray();
				break;
			default:
				throw new NotSupportedException( $"WAV format 0x{wav.Format:X} is not supported" );
		}

		if ( wav.Pcm16 is not null && wav.LoopStart >= wav.SampleFrames ) wav.LoopStart = -1;
		return wav;
	}

	static byte[] Expand8( ReadOnlySpan<byte> data )
	{
		var result = new byte[data.Length * 2];
		for ( int i = 0; i < data.Length; i++ )
		{
			short v = (short)((data[i] - 128) << 8);
			result[i * 2] = (byte)v;
			result[i * 2 + 1] = (byte)(v >> 8);
		}
		return result;
	}

	static byte[] Shrink24( ReadOnlySpan<byte> data )
	{
		int count = data.Length / 3;
		var result = new byte[count * 2];
		for ( int i = 0; i < count; i++ )
		{
			result[i * 2] = data[i * 3 + 1];
			result[i * 2 + 1] = data[i * 3 + 2];
		}
		return result;
	}

	static readonly int[] AdaptationTable = [230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230];
	static readonly short[] DefaultCoefficients = [256, 0, 512, -256, 0, 0, 192, 64, 240, 0, 460, -208, 392, -232];

	static byte[] DecodeMsAdpcm( ReadOnlySpan<byte> data, int channels, int blockAlign, int samplesPerBlock, short[] coef )
	{
		if ( blockAlign <= 0 ) throw new InvalidDataException( "ADPCM block size missing" );
		coef = coef is { Length: > 0 } ? coef : DefaultCoefficients;
		if ( samplesPerBlock <= 0 ) samplesPerBlock = (blockAlign - 7 * channels) * 8 / (4 * channels) + 2;

		var output = new List<short>( data.Length * 4 );
		Span<int> predictor = stackalloc int[2], delta = stackalloc int[2], s1 = stackalloc int[2], s2 = stackalloc int[2];
		for ( int block = 0; block + 7 * channels <= data.Length; block += blockAlign )
		{
			var b = data.Slice( block, Math.Min( blockAlign, data.Length - block ) );
			int p = 0;
			for ( int c = 0; c < channels; c++ ) predictor[c] = Math.Min( b[p++], coef.Length / 2 - 1 );
			for ( int c = 0; c < channels; c++ ) { delta[c] = BinaryPrimitives.ReadInt16LittleEndian( b[p..] ); p += 2; }
			for ( int c = 0; c < channels; c++ ) { s1[c] = BinaryPrimitives.ReadInt16LittleEndian( b[p..] ); p += 2; }
			for ( int c = 0; c < channels; c++ ) { s2[c] = BinaryPrimitives.ReadInt16LittleEndian( b[p..] ); p += 2; }
			for ( int c = 0; c < channels; c++ ) output.Add( (short)s2[c] );
			for ( int c = 0; c < channels; c++ ) output.Add( (short)s1[c] );

			int nibbles = (samplesPerBlock - 2) * channels;
			for ( int n = 0; n < nibbles && p < b.Length; n++ )
			{
				int c = channels == 2 ? n & 1 : 0;
				int nibble = (n & 1) == 0 ? b[p] >> 4 : b[p++] & 0xF;
				int signed = nibble >= 8 ? nibble - 16 : nibble;
				int pred = (s1[c] * coef[predictor[c] * 2] + s2[c] * coef[predictor[c] * 2 + 1]) / 256;
				int sample = Math.Clamp( pred + signed * delta[c], short.MinValue, short.MaxValue );
				s2[c] = s1[c];
				s1[c] = sample;
				delta[c] = Math.Max( 16, AdaptationTable[nibble] * delta[c] / 256 );
				output.Add( (short)sample );
			}
		}

		var bytes = new byte[output.Count * 2];
		for ( int i = 0; i < output.Count; i++ ) BinaryPrimitives.WriteInt16LittleEndian( bytes.AsSpan( i * 2 ), output[i] );
		return bytes;
	}
}
