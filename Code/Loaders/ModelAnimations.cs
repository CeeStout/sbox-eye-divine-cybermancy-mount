using System;
using EyeMount.Formats.Mdl;

namespace EyeMount.Loaders;

/// <summary>
/// Adds a model's sequences as s&amp;box animations: its own, then those of its $includemodel files,
/// matched to its skeleton by bone name. A blend sequence plays its centre blend, and each of its blends is
/// also added as "name@column_row"; blending between them at runtime, IK rules, events and activity metadata
/// aren't converted.
/// </summary>
internal static class ModelAnimations
{
	/// <summary>Upper bound on decoded frames per model, so a pathological file can't exhaust memory.</summary>
	const int MaxFramesPerModel = 20000;

	/// <param name="extra">The fixed place of a bone the model loader added after the model's own, if it did.</param>
	public static void Add( EyeGameMount mount, ModelBuilder builder, string file, MdlFile mdl, string[] boneNames, Transform? extra = null )
	{
		if ( mdl.Bones.Count == 0 ) return;
		var added = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		int frameBudget = MaxFramesPerModel;

		byte[] ani = null;
		if ( mdl.AnimBlocks.Count > 0 )
			ani = mount.Content.Read( mdl.AnimBlockName ?? file[..^4] + ".ani" ) ?? mount.Content.Read( file[..^4] + ".ani" );

		AddFrom( mount, builder, mdl, ani, mdl, null, extra, added, ref frameBudget );

		foreach ( var include in mdl.IncludeModels )
		{
			var path = Content.GameContent.Normalize( include );
			var (source, sourceAni) = mount.Animations.Get( path, mount.Content.Read );
			if ( source is null )
			{
				mount.Report.Missing( "animation", path );
				continue;
			}
			var map = new int[mdl.Bones.Count];
			for ( int b = 0; b < mdl.Bones.Count; b++ )
				map[b] = source.Bones.FindIndex( x => x.Name.Equals( mdl.Bones[b].Name, StringComparison.OrdinalIgnoreCase ) );
			AddFrom( mount, builder, source, sourceAni, mdl, map, extra, added, ref frameBudget );
		}

		// A model with no sequences still needs a pose to be animatable.
		if ( added.Count == 0 && mdl.Sequences.Count == 0 ) return;
	}

	static void AddFrom( EyeGameMount mount, ModelBuilder builder, MdlFile source, byte[] ani, MdlFile target, int[] boneMap, Transform? extra,
		HashSet<string> added, ref int frameBudget )
	{
		// Every sequence first, then the individual blend cells, so the cells can't use up the frame budget
		// before a later sequence is added.
		var cells = new List<(MdlSequence Sequence, string Name, int Animation)>();
		foreach ( var sequence in source.Sequences )
		{
			if ( frameBudget <= 0 ) return;
			if ( string.IsNullOrWhiteSpace( sequence.Name ) || !added.Add( sequence.Name ) ) continue;
			var blends = sequence.Animations;
			if ( blends.Length == 0 ) continue;

			// A blend sequence is a grid of animations picked by pose parameters (aim yaw/pitch, move yaw).
			// Its centre cell is the neutral one (aiming ahead, moving forward), so that's what the sequence
			// plays; every cell is also added on its own as "name@column_row".
			int width = Math.Max( 1, sequence.GroupWidth );
			bool grid = blends.Length == width * Math.Max( 1, sequence.GroupHeight );
			AddAnimation( mount, builder, source, ani, target, boneMap, extra, sequence, sequence.Name, blends[Centre( sequence )], ref frameBudget );
			if ( blends.Length <= 1 ) continue;
			for ( int i = 0; i < blends.Length; i++ )
				cells.Add( (sequence, grid ? $"{sequence.Name}@{i % width}_{i / width}" : $"{sequence.Name}@{i}", blends[i]) );
		}
		foreach ( var (sequence, name, animation) in cells )
		{
			if ( frameBudget <= 0 ) return;
			if ( added.Add( name ) ) AddAnimation( mount, builder, source, ani, target, boneMap, extra, sequence, name, animation, ref frameBudget );
		}
	}

	/// <summary>The index into a sequence's animations of the one it plays: the centre of its blend grid.</summary>
	static int Centre( MdlSequence sequence )
	{
		int width = Math.Max( 1, sequence.GroupWidth ), height = Math.Max( 1, sequence.GroupHeight );
		return sequence.Animations.Length == width * height ? (height / 2) * width + width / 2 : 0;
	}

	/// <summary>
	/// The model-space pose of a sequence's first frame, found the way <see cref="Add"/> finds sequences (the model's
	/// own, then its $includemodel files'), or null when there's no such sequence or it's a delta.
	/// </summary>
	public static Transform[] FirstFrame( EyeGameMount mount, string file, MdlFile mdl, string sequenceName )
	{
		if ( mdl.Bones.Count == 0 || string.IsNullOrWhiteSpace( sequenceName ) ) return null;
		var sources = new List<(string Path, bool Own)> { (file, true) };
		sources.AddRange( mdl.IncludeModels.Select( x => (Content.GameContent.Normalize( x ), false) ) );
		foreach ( var (path, own) in sources )
		{
			MdlFile source;
			byte[] ani;
			if ( own )
			{
				source = mdl;
				ani = mdl.AnimBlocks.Count > 0 ? mount.Content.Read( mdl.AnimBlockName ?? file[..^4] + ".ani" ) ?? mount.Content.Read( file[..^4] + ".ani" ) : null;
			}
			else (source, ani) = mount.Animations.Get( path, mount.Content.Read );
			var sequence = source?.Sequences.FirstOrDefault( s => s.Name.Equals( sequenceName, StringComparison.OrdinalIgnoreCase ) );
			if ( sequence is null || sequence.Animations.Length == 0 ) continue;
			int index = sequence.Animations[Centre( sequence )];
			if ( index < 0 || index >= source.Animations.Count || (source.Animations[index].Flags & MdlFile.StudioDelta) != 0 ) return null;
			Transform[] frame;
			try { frame = AnimationDecoder.Decode( source, source.Animations[index], ani )[0]; }
			catch ( Exception ) { return null; }

			var pose = new Transform[mdl.Bones.Count];
			for ( int b = 0; b < pose.Length; b++ )
			{
				var bone = mdl.Bones[b];
				int from = own ? b : source.Bones.FindIndex( x => x.Name.Equals( bone.Name, StringComparison.OrdinalIgnoreCase ) );
				var local = from >= 0 && from < frame.Length ? frame[from] : new Transform( bone.Position, bone.Rotation );
				pose[b] = bone.Parent >= 0 && bone.Parent < b ? pose[bone.Parent].ToWorld( local ) : local;
			}
			return pose;
		}
		return null;
	}

	static void AddAnimation( EyeGameMount mount, ModelBuilder builder, MdlFile source, byte[] ani, MdlFile target, int[] boneMap, Transform? extra,
		MdlSequence sequence, string name, int animIndex, ref int frameBudget )
	{
		{
			if ( animIndex < 0 || animIndex >= source.Animations.Count ) return;
			var desc = source.Animations[animIndex];

			Transform[][] frames;
			try
			{
				frames = AnimationDecoder.Decode( source, desc, ani );
			}
			catch ( Exception e )
			{
				mount.Report.Fail<object>( "animation", $"{source.Name}:{name}", e.Message, null );
				return;
			}
			frameBudget -= frames.Length;

			bool delta = (desc.Flags & MdlFile.StudioDelta) != 0;
			var animation = builder.AddAnimation( name, desc.Fps > 0 ? desc.Fps : 30 )
				.WithLooping( (sequence.Flags & MdlFile.StudioLooping) != 0 )
				.WithDelta( delta );

			// A bone the mount added after the model's own never moves relative to its parent.
			var pose = new Transform[target.Bones.Count + (extra is null ? 0 : 1)];
			if ( extra is { } still ) pose[^1] = delta ? Transform.Zero : still;
			// q and -q are the same rotation, but the engine blends frames and poses component-wise:
			// keep every frame in the hemisphere of the one before (the bind pose for the first frame).
			var previous = new Rotation[pose.Length];
			for ( int b = 0; b < target.Bones.Count; b++ ) previous[b] = delta ? Rotation.Identity : target.Bones[b].Rotation;
			foreach ( var frame in frames )
			{
				for ( int b = 0; b < target.Bones.Count; b++ )
				{
					int sourceBone = boneMap is null ? b : boneMap[b];
					if ( sourceBone >= 0 && sourceBone < frame.Length ) pose[b] = frame[sourceBone];
					else pose[b] = delta ? Transform.Zero : new Transform( target.Bones[b].Position, target.Bones[b].Rotation );

					var q = pose[b].Rotation;
					var p = previous[b];
					if ( q.x * p.x + q.y * p.y + q.z * p.z + q.w * p.w < 0 ) q = new Rotation( -q.x, -q.y, -q.z, -q.w );
					pose[b] = pose[b].WithRotation( q );
					previous[b] = q;
				}
				animation.AddFrame( pose );
				// A one-frame sequence is a static pose. The engine needs a span of time to sample,
				// so repeat the frame (a looping one-frame clip otherwise samples garbage).
				if ( frames.Length == 1 ) animation.AddFrame( pose );
			}
			mount.Report.Success( "animation" );
		}
	}

	/// <summary>Source joint limits are per-axis ranges; s&amp;box ball joints take a swing cone and a twist range.</summary>
	public static void LimitJoint( BallJointBuilder joint, PhyConstraint c )
	{
		float swing = MathF.Max( MathF.Max( MathF.Abs( c.Min.y ), MathF.Abs( c.Max.y ) ), MathF.Max( MathF.Abs( c.Min.z ), MathF.Abs( c.Max.z ) ) );
		if ( swing > 0 ) joint.WithSwingLimit( Math.Clamp( swing, 1, 180 ) );
		if ( c.Min.x != 0 || c.Max.x != 0 ) joint.WithTwistLimit( Math.Clamp( c.Min.x, -180, 0 ), Math.Clamp( c.Max.x, 0, 180 ) );
	}
}
