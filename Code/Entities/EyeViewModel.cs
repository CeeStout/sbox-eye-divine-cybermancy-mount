using System;

namespace EyeMount.Entities;

/// <summary>
/// A Source view model played by sequence. E.Y.E.'s v_ models carry their arms and play one sequence at a
/// time, chosen by activity (ACT_VM_DRAW, ACT_VM_PRIMARYATTACK, ACT_VM_RELOAD...): the sequence names for
/// each are found when the prefab is built and stored here. One-shot sequences return to idle when done.
/// </summary>
[Title( "E.Y.E. View Model" ), Category( "E.Y.E." ), Icon( "pan_tool" )]
public sealed class EyeViewModel : BaseWeaponModel
{
	[Property] public string IdleSequence { get; set; }
	[Property] public string DrawSequence { get; set; }
	[Property] public List<string> FireSequences { get; set; } = [];
	[Property] public string DryFireSequence { get; set; }
	[Property] public string ReloadSequence { get; set; }
	[Property] public List<string> HitSequences { get; set; } = [];
	[Property] public List<string> MissSequences { get; set; } = [];

	/// <summary>The attachment muzzle effects come from, made into an object the first time it's needed.</summary>
	[Property] public string MuzzleAttachment { get; set; } = "muzzle";

	string playing;
	bool returnsToIdle;
	TimeSince sinceStarted;

	protected override void OnStart()
	{
		base.OnStart();
		if ( !string.IsNullOrEmpty( IdleSequence ) && string.IsNullOrEmpty( playing ) ) Play( IdleSequence, loop: true );
	}

	public override void OnDeploy()
	{
		base.OnDeploy();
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
		PlayOnce( Pick( FireSequences ) );
	}

	public override void OnDryFire()
	{
		base.OnDryFire();
		PlayOnce( DryFireSequence );
	}

	public override void OnReloadStart()
	{
		base.OnReloadStart();
		PlayOnce( ReloadSequence );
	}

	public override void OnReloadCancel()
	{
		base.OnReloadCancel();
		Play( IdleSequence, loop: true );
	}

	protected override void OnUpdate()
	{
		if ( !returnsToIdle || !Renderer.IsValid() || sinceStarted < 0.1f ) return;
		var sequence = Renderer.Sequence;
		if ( sequence.Name != playing || sequence.IsFinished || sequence.TimeNormalized >= 0.999f )
			Play( IdleSequence, loop: true );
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
	}
}
