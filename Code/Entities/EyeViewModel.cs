using System;
using EyeMount.Loaders;

namespace EyeMount.Entities;

/// <summary>A sound a view model sequence plays when it reaches a point (Source's AE_CL_PLAYSOUND animation event).</summary>
public sealed class EyeSoundCue
{
	[Property] public string Sequence { get; set; }
	/// <summary>How far through the sequence, 0 to 1.</summary>
	[Property] public float Cycle { get; set; }
	[Property] public SoundEvent Sound { get; set; }
}

/// <summary>
/// One bone's share of an autoplay layer (Source's STUDIO_AUTOPLAY delta sequences, such as E.Y.E.'s "viseur"
/// reticles): an offset from the bone's animated local position for each frame, looping over time.
/// </summary>
public sealed class EyeBoneTrack
{
	[Property] public string Bone { get; set; }
	[Property] public float Fps { get; set; } = 30;
	[Property] public List<Vector3> Offsets { get; set; } = [];
	/// <summary>Per frame rotation on top of the animated one; empty when the layer only moves the bone.</summary>
	[Property] public List<Rotation> Rotations { get; set; } = [];
}

/// <summary>
/// A Source view model played by sequence. E.Y.E.'s v_ models carry their arms and play one sequence at a
/// time, chosen by activity (ACT_VM_DRAW, ACT_VM_PRIMARYATTACK, ACT_VM_RELOAD...): the sequence names for
/// each are found when the prefab is built and stored here. One-shot sequences return to the idle of the
/// current pose: hip, a sight level (iron sight, scope zooms) or lowered for sprinting. Sounds the model's
/// animation events call for (the reload's magazine and bolt sounds) play as the sequence passes them.
/// Autoplay layers, which Source adds on top of every sequence (the sights' animated reticles), are applied to
/// their bones each frame.
/// </summary>
[Title( "E.Y.E. View Model" ), Category( "E.Y.E." ), Icon( "pan_tool" )]
public sealed class EyeViewModel : BaseWeaponModel
{
	[Property] public string IdleSequence { get; set; }
	[Property] public string DrawSequence { get; set; }
	[Property] public List<string> FireSequences { get; set; } = [];
	/// <summary>Played instead of the fire sequence for the second, third and later shots of a burst (ACT_VM_RECOIL1-3).</summary>
	[Property] public List<string> RecoilSequences { get; set; } = [];
	[Property] public string DryFireSequence { get; set; }
	[Property] public string ReloadSequence { get; set; }
	[Property] public List<string> HitSequences { get; set; } = [];
	[Property] public List<string> MissSequences { get; set; } = [];

	/// <summary>Per sight level: the sequence that raises it, its idle and its shot (idletoiron, ironidle, ironattack; draw_z1, z1idle, z1attack...).</summary>
	[Property, Feature( "Sights" )] public List<string> AimInSequences { get; set; } = [];
	[Property, Feature( "Sights" )] public List<string> AimIdleSequences { get; set; } = [];
	[Property, Feature( "Sights" )] public List<string> AimFireSequences { get; set; } = [];

	[Property, Feature( "Sprint" )] public string LowerSequence { get; set; }
	[Property, Feature( "Sprint" )] public string LoweredIdleSequence { get; set; }
	[Property, Feature( "Sprint" )] public string RaiseSequence { get; set; }

	/// <summary>The shot in the second fire mode (ACT_VM_SECONDARYATTACK): both barrels, the high-speed burst.</summary>
	[Property] public string AltFireSequence { get; set; }

	/// <summary>A two-gun weapon's left gun firing (the dual BK13's ACT_VM_SECONDARYATTACK).</summary>
	[Property, Feature( "Offhand" )] public string OffhandFireSequence { get; set; }

	/// <summary>Both guns firing at once (the dual BK13's ACT_VM_AUTO).</summary>
	[Property, Feature( "Offhand" )] public string BothFireSequence { get; set; }

	/// <summary>The left gun's muzzle attachment.</summary>
	[Property, Feature( "Offhand" )] public string OffhandMuzzleAttachment { get; set; }

	/// <summary>The blade raised to block (ACT_VM_PARADECENTER1), and crouched (ACT_VM_CROUCH_PARADE).</summary>
	[Property, Feature( "Melee" )] public string BlockSequence { get; set; }
	[Property, Feature( "Melee" )] public string CrouchBlockSequence { get; set; }

	/// <summary>The blade drawn back while a swing is charged (ACT_VM_CHARGE_MELEE).</summary>
	[Property, Feature( "Melee" )] public string ChargeSequence { get; set; }

	/// <summary>Charged swings: ahead, moving left, moving right and in the air (ACT_VM_POWERHIT, -L, -R and -UP).</summary>
	[Property, Feature( "Melee" )] public List<string> PowerSequences { get; set; } = [];

	/// <summary>Autoplay layers, added to whatever sequence plays.</summary>
	[Property, Feature( "Sights" )] public List<EyeBoneTrack> AutoplayTracks { get; set; } = [];

	[Property] public List<EyeSoundCue> SoundCues { get; set; } = [];
	[Property] public List<EyeCasingCue> CasingCues { get; set; } = [];

	/// <summary>The attachment muzzle effects come from, made into an object the first time it's needed.</summary>
	[Property] public string MuzzleAttachment { get; set; } = "muzzle";

	/// <summary>
	/// The scale the view model is drawn at toward the camera (see WeaponPartLoader.ViewScale): the same picture,
	/// with the gun behind the player's flashlight. Muzzle flashes and tracers come from where the muzzle would be
	/// at full size, so they look as they would unscaled.
	/// </summary>
	[Property] public float ViewScale { get; set; } = 1;

	/// <summary>
	/// The scale that keeps the view model clear of the camera's near plane at 120 degrees across (Sandbox's widest
	/// field of view); between 100 and 120 degrees the view model is drawn between the two scales.
	/// </summary>
	[Property] public float WideViewScale { get; set; } = 1;

	float scale = -1;
	float Scale => scale > 0 ? scale : ViewScale;

	string playing;
	bool returnsToIdle;
	bool reversed;
	TimeSince sinceStarted;
	float lastCycle;
	int aim;
	bool lowered;
	bool blocking, charging;
	GameObject mainMuzzle, offhandMuzzle;
	GameObject mainFullSize, offhandFullSize;

	static string At( List<string> list, int index ) => list is not null && index >= 0 && index < list.Count && !string.IsNullOrEmpty( list[index] ) ? list[index] : null;

	string CurrentIdle => lowered ? LoweredIdleSequence ?? IdleSequence
		: aim > 0 ? At( AimIdleSequences, aim - 1 ) ?? IdleSequence
		: IdleSequence;

	protected override void OnStart()
	{
		base.OnStart();
		if ( !string.IsNullOrEmpty( IdleSequence ) && string.IsNullOrEmpty( playing ) ) Play( IdleSequence, loop: true );
	}

	/// <summary>Move to a pose, playing its transition (raising the sight, lowering the gun) on the way.</summary>
	public void SetPose( int aimLevel, bool isLowered )
	{
		bool wasLowered = lowered;
		int wasAim = aim;
		aim = aimLevel;
		lowered = isLowered;
		if ( charging ) return;
		string transition = null;
		if ( lowered && !wasLowered ) transition = LowerSequence;
		else if ( !lowered && wasLowered ) transition = RaiseSequence;
		else if ( aim > 0 && aim != wasAim ) transition = At( AimInSequences, aim - 1 );
		else if ( aim == 0 && wasAim > 0 && !lowered && At( AimInSequences, wasAim - 1 ) is { } raise )
		{
			// The models have no way back down from a sight: the game fades to idle. Run the raise backwards.
			PlayOnce( raise, reverse: true );
			return;
		}
		if ( !string.IsNullOrEmpty( transition ) ) PlayOnce( transition );
		else Play( CurrentIdle, loop: true );
	}

	/// <summary>Raise the blade and hold it there, or lower it back to idle.</summary>
	public void SetBlock( bool block, bool crouched )
	{
		if ( block == blocking ) return;
		blocking = block;
		var sequence = crouched && !string.IsNullOrEmpty( CrouchBlockSequence ) ? CrouchBlockSequence : BlockSequence;
		if ( block && !string.IsNullOrEmpty( sequence ) ) Play( sequence, loop: false ); // holds its last frame
		else if ( !block ) Play( CurrentIdle, loop: true );
	}

	/// <summary>Draw the blade back and hold it there, or stop, going back to idle unless a swing follows.</summary>
	public void SetCharge( bool charge, bool idle = true )
	{
		if ( charge == charging ) return;
		charging = charge;
		if ( charge ) Play( ChargeSequence, loop: false ); // holds its last frame
		else if ( idle ) Play( CurrentIdle, loop: true );
	}

	/// <summary>The charged swing for how the holder moves, as the game picks it: to either side when moving that way.</summary>
	string PowerSequence( EyeWeapon weapon )
	{
		if ( weapon.Owner is not { } player || !player.IsValid() || !player.IsOnGround ) return At( PowerSequences, 3 ) ?? At( PowerSequences, 0 );
		float ahead = Input.AnalogMove.x, left = Input.AnalogMove.y;
		int swing = MathF.Abs( ahead ) > 0.1f ? 0 : left > 0.1f ? 1 : left < -0.1f ? 2 : Random.Shared.Next( 1, 3 );
		return At( PowerSequences, swing ) ?? At( PowerSequences, 0 );
	}

	/// <summary>Make the muzzle effects and tracers come from the left gun, or back from the right.</summary>
	public void SelectMuzzle( bool offhand )
	{
		ResolveMuzzle();
		var muzzle = offhand && offhandMuzzle.IsValid() ? OffhandMuzzle : MainMuzzle;
		if ( muzzle.IsValid() ) MuzzleGameObject = muzzle;
	}

	GameObject MainMuzzle => Scale < 1 ? mainFullSize : mainMuzzle;
	GameObject OffhandMuzzle => Scale < 1 ? offhandFullSize : offhandMuzzle;

	/// <summary>An unscaled stand-in for a muzzle attachment, where it would be with the view model at full size.</summary>
	GameObject FullSize( GameObject attachment, GameObject current )
	{
		if ( !attachment.IsValid() ) return null;
		var stand = current;
		if ( !stand.IsValid() )
		{
			stand = new GameObject( GameObject, true, attachment.Name + " (full size)" );
			stand.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		}
		stand.LocalTransform = FullSizeLocal( attachment );
		return stand;
	}

	Transform FullSizeLocal( GameObject attachment )
	{
		var local = WorldTransform.ToLocal( attachment.WorldTransform );
		return new Transform( local.Position / Scale, local.Rotation );
	}

	/// <summary>Throw a casing from its port, where that would be with the view model at full size (or short of a wall in between).</summary>
	void ThrowCasing( EyeCasingCue cue )
	{
		if ( Application.IsDedicatedServer || Renderer.GetAttachmentObject( cue.Attachment ) is not { } attachment ) return;
		var port = WorldTransform.ToWorld( FullSizeLocal( attachment ) );
		var weapon = GetComponentInParent<EyeWeapon>( includeDisabled: true );
		var trace = Scene.Trace.Ray( WorldPosition, port.Position ).Radius( 1f ).WithoutTags( "player", "trigger", "particles", "playerclip" );
		if ( weapon.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( weapon.GameObject.Root );
		var tr = trace.Run();
		if ( tr.Hit ) port.Position = tr.EndPosition;
		EyeCasing.Throw( Scene, cue, port, weapon?.Owner is { } owner && owner.IsValid() ? owner.Velocity : default );
	}

	/// <summary>Draw the view model at the scale for the camera's field of view (see <see cref="WideViewScale"/>).</summary>
	void UpdateScale()
	{
		if ( !Renderer.IsValid() || WideViewScale <= ViewScale ) return;
		float target = ViewScale;
		if ( Scene.Camera is { Orthographic: false } camera )
		{
			// The tangent of half the vertical field of view: 0.7 at 100 degrees across at 16:9, 0.974 at 120.
			float tan = MathF.Tan( camera.FieldOfView.Clamp( 1f, 179f ).DegreeToRadian() * 0.5f );
			if ( camera.FovAxis == CameraComponent.Axis.Horizontal )
			{
				var rect = camera.ScreenRect;
				tan = rect.Width > 0 && rect.Height > 0 ? tan * rect.Height / rect.Width : tan * 9f / 16f;
			}
			target = MathX.Lerp( ViewScale, WideViewScale, Math.Clamp( (tan - 0.7f) / (0.974f - 0.7f), 0f, 1f ) );
		}
		if ( scale == target ) return;
		scale = target;
		Renderer.LocalScale = target;
	}

	void UpdateFullSize()
	{
		if ( Scale >= 1 ) return;
		mainFullSize = FullSize( mainMuzzle, mainFullSize );
		offhandFullSize = FullSize( offhandMuzzle, offhandFullSize );
	}

	public override void OnDeploy()
	{
		base.OnDeploy();
		aim = 0;
		lowered = false;
		blocking = charging = false;
		PlayOnce( DrawSequence );
	}

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		var weapon = GetComponentInParent<EyeWeapon>( includeDisabled: true );
		if ( weapon is { LastAttackWasMelee: true } )
		{
			if ( weapon.LastSwingCharged && PowerSequence( weapon ) is { } power )
			{
				PlayOnce( power );
				return;
			}
			var swings = hitPoint.HasValue && HitSequences.Count > 0 ? HitSequences : MissSequences.Count > 0 ? MissSequences : HitSequences;
			PlayOnce( Pick( swings ) );
			return;
		}
		var hand = weapon?.ShotHand ?? EyeHand.Main;
		SelectMuzzle( hand == EyeHand.Offhand );
		base.OnAttack( hitPoint, origin );
		if ( hand == EyeHand.Both && OffhandMuzzle.IsValid() )
		{
			// The left gun's flash as well.
			MuzzleGameObject = OffhandMuzzle;
			base.OnAttack( hitPoint, origin );
			MuzzleGameObject = MainMuzzle;
		}

		string sequence = hand switch
		{
			EyeHand.Offhand => OffhandFireSequence,
			EyeHand.Both => BothFireSequence,
			_ => null,
		};
		if ( string.IsNullOrEmpty( sequence ) ) sequence = null;
		if ( sequence is null && hand != EyeHand.Offhand && aim > 0 ) sequence = At( AimFireSequences, aim - 1 );
		// The second mode's own sequence is fired from the hip: down the sights it would throw the gun off them.
		if ( sequence is null && hand != EyeHand.Offhand && weapon is { AltMode: true } && !string.IsNullOrEmpty( AltFireSequence ) ) sequence = AltFireSequence;
		if ( sequence is null && weapon is { ShotsFired: > 0 } && RecoilSequences.Count > 0 )
			sequence = RecoilSequences[Math.Min( weapon.ShotsFired - 1, RecoilSequences.Count - 1 )];
		PlayOnce( sequence ?? Pick( FireSequences ) );
	}

	public override void OnDryFire()
	{
		base.OnDryFire();
		PlayOnce( DryFireSequence );
	}

	public override void OnReloadStart()
	{
		base.OnReloadStart();
		// The reload starts from wherever the gun is, and ends at the hip.
		aim = 0;
		lowered = false;
		PlayOnce( ReloadSequence );
	}

	public override void OnReloadCancel()
	{
		base.OnReloadCancel();
		Play( CurrentIdle, loop: true );
	}

	protected override void OnUpdate()
	{
		if ( !Renderer.IsValid() ) return;
		var sequence = Renderer.Sequence;
		PlayCues( sequence );
		if ( !returnsToIdle || sinceStarted < 0.1f ) return;
		bool done = reversed ? sequence.TimeNormalized <= 0.001f : sequence.IsFinished || sequence.TimeNormalized >= 0.999f;
		if ( sequence.Name != playing || done )
			Play( CurrentIdle, loop: true );
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		UpdateScale();
		ApplyAutoplay();
		UpdateFullSize();
	}

	// ---- Autoplay layers ------------------------------------------------------------------------------------

	Model autoplayModel;
	int[] autoplayBones; // tracked bones and their descendants, parents first
	Dictionary<int, List<EyeBoneTrack>> tracksByBone;

	void ApplyAutoplay()
	{
		if ( AutoplayTracks is not { Count: > 0 } || !Renderer.IsValid() || Renderer.Model is not { } model ) return;
		if ( autoplayModel != model ) PrepareAutoplay( model );
		if ( autoplayBones is not { Length: > 0 } ) return;

		// Moved through their bone objects, which the renderer leaves to us: a bone override set on the renderer only
		// shows with the next frame's animation, and a layered bone trailed behind a swinging blade.
		var bones = model.Bones;
		float time = Time.Now;
		foreach ( int index in autoplayBones )
		{
			var bone = bones.AllBones[index];
			if ( Renderer.GetBoneObject( index ) is not { } go || !Renderer.TryGetBoneTransformAnimation( bone.Name, out var animated ) ) continue;
			var parent = Renderer.WorldTransform;
			if ( bone.Parent is { } above && Renderer.TryGetBoneTransformAnimation( above.Name, out var p ) ) parent = p;
			var local = parent.ToLocal( animated );
			if ( tracksByBone.TryGetValue( index, out var tracks ) )
				foreach ( var track in tracks ) local = Sample( track, time, local );
			go.Flags |= GameObjectFlags.ProceduralBone;
			go.LocalTransform = local;
		}
	}

	static Transform Sample( EyeBoneTrack track, float time, Transform local )
	{
		int count = track.Offsets.Count;
		if ( count == 0 ) return local;
		float frame = time * MathF.Max( track.Fps, 1 ) % count;
		int a = (int)frame % count, b = (a + 1) % count;
		float t = frame - MathF.Floor( frame );
		local.Position += Vector3.Lerp( track.Offsets[a], track.Offsets[b], t );
		if ( track.Rotations.Count == count ) local.Rotation *= Rotation.Slerp( track.Rotations[a], track.Rotations[b], t );
		return local;
	}

	void PrepareAutoplay( Model model )
	{
		autoplayModel = model;
		tracksByBone = new();
		var all = model.Bones.AllBones;
		var included = new bool[all.Count];
		foreach ( var track in AutoplayTracks )
		{
			var bone = model.Bones.GetBone( track.Bone );
			if ( bone is null ) continue;
			if ( !tracksByBone.TryGetValue( bone.Index, out var list ) ) tracksByBone[bone.Index] = list = [];
			list.Add( track );
			included[bone.Index] = true;
		}
		// Overriding a bone doesn't carry its children with it: move them too, unchanged relative to it.
		var order = new List<int>();
		for ( int i = 0; i < all.Count; i++ )
		{
			if ( !included[i] && all[i].Parent is { } parent && included[parent.Index] ) included[i] = true;
			if ( included[i] ) order.Add( i );
		}
		autoplayBones = order.ToArray();
	}

	void PlayCues( SkinnedModelRenderer.SequenceAccessor sequence )
	{
		// A raise run backwards makes no sounds of its own.
		if ( (SoundCues.Count == 0 && CasingCues.Count == 0) || reversed || string.IsNullOrEmpty( playing ) || sequence.Name != playing ) return;
		float cycle = Math.Clamp( sequence.TimeNormalized, 0, 1 );
		if ( cycle < lastCycle ) lastCycle = -0.001f; // looped
		foreach ( var cue in SoundCues )
			if ( cue.Sound is not null && cue.Cycle > lastCycle && cue.Cycle <= cycle && string.Equals( cue.Sequence, playing, StringComparison.OrdinalIgnoreCase ) )
				GameObject.PlaySound( cue.Sound );
		foreach ( var cue in CasingCues )
			if ( cue.Cycle > lastCycle && cue.Cycle <= cycle && string.Equals( cue.Sequence, playing, StringComparison.OrdinalIgnoreCase ) )
				ThrowCasing( cue );
		lastCycle = cycle;
	}

	void ResolveMuzzle()
	{
		if ( !Renderer.IsValid() ) return;
		if ( !mainMuzzle.IsValid() && !string.IsNullOrEmpty( MuzzleAttachment ) ) mainMuzzle = Renderer.GetAttachmentObject( MuzzleAttachment );
		if ( !offhandMuzzle.IsValid() && !string.IsNullOrEmpty( OffhandMuzzleAttachment ) ) offhandMuzzle = Renderer.GetAttachmentObject( OffhandMuzzleAttachment );
		UpdateFullSize();
		if ( !MuzzleGameObject.IsValid() ) MuzzleGameObject = MainMuzzle;
	}

	static string Pick( List<string> names ) => names is { Count: > 0 } ? names[Random.Shared.Next( names.Count )] : null;

	void PlayOnce( string name, bool reverse = false )
	{
		if ( string.IsNullOrEmpty( name ) ) return;
		Play( name, loop: false, reverse );
		returnsToIdle = true;
	}

	void Play( string name, bool loop, bool reverse = false )
	{
		if ( string.IsNullOrEmpty( name ) || !Renderer.IsValid() ) return;
		var sequence = Renderer.Sequence;
		sequence.Looping = loop;
		sequence.Name = name;
		reversed = reverse;
		Renderer.PlaybackRate = reverse ? -1 : 1;
		sequence.Time = reverse ? MathF.Max( sequence.Duration - 0.001f, 0 ) : 0;
		playing = name;
		returnsToIdle = false;
		sinceStarted = 0;
		lastCycle = -0.001f;
	}
}
