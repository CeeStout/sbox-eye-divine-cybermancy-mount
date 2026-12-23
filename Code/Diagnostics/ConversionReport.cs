using System;
using System.Collections.Concurrent;

namespace EyeMount.Diagnostics;

/// <summary>
/// Thread-safe counters for what the mount converted, what failed and why. Failures are logged once per file
/// at warning level, missing dependencies only at trace level, so a broken asset never spams the console.
/// </summary>
internal sealed class ConversionReport
{
	readonly ConcurrentDictionary<string, int> successes = new();
	readonly ConcurrentDictionary<string, string> failures = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, byte> missing = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, int> fallbacks = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, double> timings = new();

	public IReadOnlyDictionary<string, int> Registered { get; set; } = new Dictionary<string, int>();
	public double IndexMilliseconds { get; set; }

	public IReadOnlyDictionary<string, int> Successes => successes;
	public IReadOnlyDictionary<string, string> Failures => failures;
	public IEnumerable<string> MissingFiles => missing.Keys;
	public IReadOnlyDictionary<string, int> ShaderFallbacks => fallbacks;
	public IReadOnlyDictionary<string, double> Timings => timings;

	public void Reset()
	{
		successes.Clear();
		failures.Clear();
		missing.Clear();
		fallbacks.Clear();
		timings.Clear();
	}

	public void Success( string category ) => successes.AddOrUpdate( category, 1, ( _, n ) => n + 1 );

	public void Time( string category, double milliseconds ) => timings.AddOrUpdate( category, milliseconds, ( _, t ) => t + milliseconds );

	public T Fail<T>( string category, string file, string reason, T fallback )
	{
		if ( failures.TryAdd( $"{category}:{file}", reason ) )
			Log.Warning( $"[eye] {category} {file}: {reason}" );
		return fallback;
	}

	public void Missing( string category, string file )
	{
		if ( missing.TryAdd( $"{category}:{file}", 0 ) )
			Log.Trace( $"[eye] missing {category} {file}" );
	}

	public void Fallback( string shader, string file ) => fallbacks.AddOrUpdate( shader, 1, ( _, n ) => n + 1 );

	public int FailureCount( string category ) => failures.Keys.Count( x => x.StartsWith( category + ":", StringComparison.Ordinal ) );
}
