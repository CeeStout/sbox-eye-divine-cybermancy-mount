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
/// A Source view model played by sequence. E.Y.E.'s v_ models carry their arms and play one sequence at a
/// time, chosen by activity (ACT_VM_DRAW, ACT_VM_PRIMARYATTACK, ACT_VM_RELOAD...): the sequence names for
/// each are found when the prefab is built and stored here. One-shot sequences return to the idle of the
/// current pose: hip, a sight level (iron sight, scope zooms) or lowered for sprinting. Sounds the model's
/// animation events call for (the reload's magazine and bolt sounds) play as the sequence passes them.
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

	/// <summary>Both barrels or both guns at once (ACT_VM_SECONDARYATTACK), for the second fire mode.</summary>
	[Property] public string AltFireSequence { get; set; }

	[Property] public List<EyeSoundCue> SoundCues { get; set; } = [];

	/// <summary>The attachment muzzle effects come from, made into an object the first time it's needed.</summary>
	[Property] public string MuzzleAttachment { get; set; } = "muzzle";

	string playing;
	bool returnsToIdle;
	TimeSince sinceStarted;
	float lastCycle;
	int aim;
	bool lowered;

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
		string transition = null;
		if ( lowered && !wasLowered ) transition = LowerSequence;
		else if ( !lowered && wasLowered ) transition = RaiseSequence;
		else if ( aim > 0 && aim != wasAim ) transition = At( AimInSequences, aim - 1 );
		if ( !string.IsNullOrEmpty( transition ) ) PlayOnce( transition );
		else Play( CurrentIdle, loop: true );
	}

	public override void OnDeploy()
	{
		base.OnDeploy();
		aim = 0;
		lowered = false;
		PlayOnce( DrawSequence );
	}

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		var weapon = GetComponentInParent<EyeWeapon>( includeDisabled: true );
		if ( weapon is { LastAttackWasMelee: true } )
		{
			var swings = hitPoint.HasValue && HitSequences.Count > 0 ? HitSequences : MissSequences.Count > 0 ? MissSequences : HitSequences;
			PlayOnce( Pick( swings ) );
			return;
		}
		ResolveMuzzle();
		base.OnAttack( hitPoint, origin );

		string sequence = null;
		if ( weapon is { AltMode: true, FireMode: EyeFireMode.Double } ) sequence = AltFireSequence;
		if ( sequence is null && aim > 0 ) sequence = At( AimFireSequences, aim - 1 );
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
		aim = 0;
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
		if ( sequence.Name != playing || sequence.IsFinished || sequence.TimeNormalized >= 0.999f )
			Play( CurrentIdle, loop: true );
	}

	void PlayCues( SkinnedModelRenderer.SequenceAccessor sequence )
	{
		if ( SoundCues.Count == 0 || string.IsNullOrEmpty( playing ) || sequence.Name != playing ) return;
		float cycle = Math.Clamp( sequence.TimeNormalized, 0, 1 );
		if ( cycle < lastCycle ) lastCycle = -0.001f; // looped
		foreach ( var cue in SoundCues )
			if ( cue.Sound is not null && cue.Cycle > lastCycle && cue.Cycle <= cycle && string.Equals( cue.Sequence, playing, StringComparison.OrdinalIgnoreCase ) )
				GameObject.PlaySound( cue.Sound );
		lastCycle = cycle;
	}

	void ResolveMuzzle()
	{
		if ( MuzzleGameObject.IsValid() || !Renderer.IsValid() || string.IsNullOrEmpty( MuzzleAttachment ) ) return;
		MuzzleGameObject = Renderer.GetAttachmentObject( MuzzleAttachment );
	}

	static string Pick( List<string> names ) => names is { Count: > 0 } ? names[Random.Shared.Next( names.Count )] : null;

	void PlayOnce( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return;
		Play( name, loop: false );
		returnsToIdle = true;
	}

	void Play( string name, bool loop )
	{
		if ( string.IsNullOrEmpty( name ) || !Renderer.IsValid() ) return;
		var sequence = Renderer.Sequence;
		sequence.Looping = loop;
		sequence.Name = name;
		sequence.Time = 0;
		playing = name;
		returnsToIdle = false;
		sinceStarted = 0;
		lastCycle = -0.001f;
	}
}
