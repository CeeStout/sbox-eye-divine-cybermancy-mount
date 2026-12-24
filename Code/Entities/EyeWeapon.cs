using System;
using EyeMount.Loaders;

namespace EyeMount.Entities;

/// <summary>
/// An E.Y.E. weapon. Firing, ammo, reloading, damage and NPC use are the engine's <see cref="BaseCombatWeapon"/>;
/// this adds what the game's weapons do beyond that: view kick, sights (Attack2), a second fire mode
/// (Use + Attack2), the gun lowered while sprinting, blades that swing instead of fire, a world model that sits on
/// the hand bone of E.Y.E.'s own skeletons (and on a citizen's hold bone), and the pickup model shown while the
/// weapon lies in the world.
/// </summary>
[Title( "E.Y.E. Weapon" ), Category( "E.Y.E." ), Icon( "sports_martial_arts" )]
public sealed class EyeWeapon : BaseCombatWeapon
{
	/// <summary>The primary attack swings: a short trace in front of the holder rather than a bullet.</summary>
	[Property, Feature( "Melee" )] public bool PrimaryMelee { get; set; }

	/// <summary>The secondary attack swings a blade (E.Y.E.'s pistol and katana combinations).</summary>
	[Property, Feature( "Melee" )] public bool SecondaryMelee { get; set; }

	[Property, Feature( "Melee" )] public float MeleeRange { get; set; } = 80f;
	[Property, Feature( "Melee" )] public float MeleeDamage { get; set; } = 35f;
	[Property, Feature( "Melee" )] public float MeleeDelay { get; set; } = 0.6f;
	[Property, Feature( "Melee" )] public SoundEvent MeleeSound { get; set; }

	/// <summary>Shown while nobody holds the weapon; hidden while it's in an inventory.</summary>
	[Property] public GameObject PickupModel { get; set; }

	/// <summary>
	/// The bone the world model is authored around, such as "SOSBiped_Bip01_R_Hand". On a holder with the same
	/// bone (E.Y.E.'s characters) the world model follows it with <see cref="HandOffset"/>.
	/// </summary>
	[Property, Feature( "World Model" )] public string HandBone { get; set; }

	/// <summary>The world model's transform relative to <see cref="HandBone"/>: the inverse of that bone's bind pose.</summary>
	[Property, Feature( "World Model" )] public Transform HandOffset { get; set; } = global::Transform.Zero;

	/// <summary>Turns a Source biped hand into a citizen hold bone, for holders without <see cref="HandBone"/>.</summary>
	[Property, Feature( "World Model" )] public Transform HoldCorrection { get; set; } = global::Transform.Zero;

	/// <summary>The E.Y.E. NPC animation set this weapon is held with: REVOLVER, RIFLE, SNIPER, DEPEZADOR...</summary>
	[Property] public string NpcStance { get; set; }

	/// <summary>View kick per shot, as E.Y.E. rolls it: pitch between x and z, yaw between y and w, in degrees. Halved while crouched.</summary>
	[Property, Feature( "Handling" )] public Vector4 Kick { get; set; }

	/// <summary>
	/// The field of view of each sight level Attack2 steps through (iron sight, then scope zooms), as a fraction
	/// of the normal one. Empty when the weapon has no sights. The fractions are mount defaults.
	/// </summary>
	[Property, Feature( "Handling" )] public List<float> AimZoom { get; set; } = [];

	/// <summary>Bullet spread while aiming, as a fraction of the hip-fire spread (mount default).</summary>
	[Property, Feature( "Handling" )] public float AimSpreadScale { get; set; } = 0.5f;

	/// <summary>The second fire mode, switched with Use + Attack2.</summary>
	[Property, Feature( "Handling" )] public EyeFireMode FireMode { get; set; }

	/// <summary>Seconds between shots in the second mode; 0 keeps the primary rate.</summary>
	[Property, Feature( "Handling" )] public float AltDelay { get; set; }

	/// <summary>
	/// A looping fire sound played while the trigger is held in the first mode, in place of <see cref="BaseCombatWeapon.AttackSound"/>
	/// (E.Y.E.'s automatic guns loop one sound and end it with a tail).
	/// </summary>
	[Property, Feature( "Sounds" )] public SoundEvent LoopSound { get; set; }
	[Property, Feature( "Sounds" )] public SoundEvent LoopTailSound { get; set; }

	/// <summary>The second mode's loop and tail. Without them the second mode plays <see cref="BaseCombatWeapon.AttackSound"/> per shot.</summary>
	[Property, Feature( "Sounds" )] public SoundEvent AltLoopSound { get; set; }
	[Property, Feature( "Sounds" )] public SoundEvent AltLoopTailSound { get; set; }

	/// <summary>True while the second fire mode is selected.</summary>
	[Sync] public bool AltMode { get; set; }

	/// <summary>The sight level in use: 0 is hip fire, 1 the first entry of <see cref="AimZoom"/>.</summary>
	public int AimLevel { get; private set; }

	/// <summary>True while the gun is lowered for sprinting.</summary>
	public bool Lowered { get; private set; }

	/// <summary>True while the swing in progress came from <see cref="SecondaryMelee"/> or <see cref="PrimaryMelee"/>.</summary>
	public bool LastAttackWasMelee { get; private set; }

	/// <summary>Shots fired since the trigger was last released, for the view model's recoil sequences.</summary>
	public int ShotsFired { get; private set; }

	bool InNoFireZone => Holder?.GameObject?.GetComponent<EyeFireBlock>()?.Blocked == true;
	public override bool CanPrimaryAttack() => !InNoFireZone && base.CanPrimaryAttack();

	EyeViewModel EyeView => ViewModel.IsValid() ? ViewModel.GetComponentInChildren<EyeViewModel>( true ) : null;

	bool baseAutomatic;
	float baseDelay = -1;

	public override void PrimaryAttack()
	{
		if ( PrimaryMelee )
		{
			Swing();
			SetNextPrimaryFire( MeleeDelay );
			return;
		}
		LastAttackWasMelee = false;
		if ( AltMode && FireMode == EyeFireMode.Double && IsHeld && Clip1 >= 2 ) FireVolley( 2 );
		else base.PrimaryAttack();
		ShotsFired++;
		AddKick( AltMode && FireMode == EyeFireMode.Double ? 2 : 1 );
	}

	/// <summary>Both barrels or both guns at once: the base shot, with <paramref name="shots"/> times the pellets and ammo.</summary>
	void FireVolley( int shots )
	{
		if ( !TakePrimaryAmmo( shots ) ) return;
		var ballistics = Ballistics;
		var traces = ShootBullets( ballistics.Pellets * shots, CurrentSpread, ballistics.Range, ballistics.Radius, ballistics.Damage, ballistics.Force );
		TimeSinceShoot = 0f;
		var effects = new ShotEffect[traces.Length];
		for ( int i = 0; i < traces.Length; i++ )
		{
			var tr = traces[i];
			effects[i] = new ShotEffect( tr.EndPosition, tr.Hit, tr.Normal, tr.GameObject, tr.Surface, null, i > 0 );
		}
		ShootEffects( effects );
	}

	public override void SecondaryAttack()
	{
		if ( !SecondaryMelee ) return;
		Swing();
		SetNextFire( MeleeDelay );
	}

	// Attack2 aims and switches modes for guns (see Think); only blades use it as an attack.
	protected override bool WantsSecondaryAttack() => SecondaryMelee && base.WantsSecondaryAttack();
	public override bool CanSecondaryAttack() => !InNoFireZone && SecondaryMelee && base.CanSecondaryAttack();

	void Swing()
	{
		LastAttackWasMelee = true;
		TimeSinceShoot = 0f;
		var ray = AimRay;
		var tr = ShootBullet( MeleeRange, 8f, MeleeDamage, 400f, new TagSet { "melee" } );
		// Origin marks the shot as a swing on every peer: guns leave it null, so their muzzle is used.
		ShootEffects( new ShotEffect( tr.Hit ? tr.EndPosition : default, tr.Hit, tr.Normal, tr.GameObject, tr.Surface, ray.Position ) );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		if ( !IsProxy ) foreach ( var map in Scene.GetAllComponents<EyeMapLogic>() ) map.ReportSound( WorldPosition, GameObject );
		bool swing = PrimaryMelee || (SecondaryMelee && shot.Origin.HasValue);
		if ( !swing )
		{
			if ( CurrentLoop is null || shot.NoEvents )
			{
				base.OnShootEffects( shot );
				return;
			}
			// The loop replaces the per-shot sound.
			var single = AttackSound;
			AttackSound = null;
			try { base.OnShootEffects( shot ); }
			finally { AttackSound = single; }
			if ( !Application.IsDedicatedServer ) ShotSound();
			return;
		}
		LastAttackWasMelee = true;
		if ( !Application.IsDedicatedServer )
		{
			if ( shot.Hit ) OnShootImpact( in shot );
			if ( !shot.NoEvents )
			{
				var sound = MeleeSound ?? (PrimaryMelee ? AttackSound : null);
				if ( sound is not null ) GameObject.PlaySound( sound );
				WeaponModel?.OnAttack( shot.Hit ? shot.HitPosition : null, shot.Origin );
			}
		}
		if ( !shot.NoEvents ) PostWeaponEvent( "attack" );
	}

	// ---- Sights, fire modes and sprinting -------------------------------------------------------------------

	protected override void Think()
	{
		base.Think();
		DecayPunch( Time.Delta );
		if ( !Input.Down( "attack1" ) ) ShotsFired = 0;

		if ( !PrimaryMelee && !SecondaryMelee && Input.Pressed( "attack2" ) )
		{
			if ( Input.Down( "use" ) && FireMode != EyeFireMode.None ) SetAltMode( !AltMode );
			else if ( AimZoom.Count > 0 && !IsReloading && !Lowered ) SetAim( (AimLevel + 1) % (AimZoom.Count + 1) );
		}

		var player = Owner;
		bool sprinting = player.IsValid() && player.IsOnGround && !player.IsDucking
			&& player.Velocity.WithZ( 0 ).Length > MathF.Max( player.WalkSpeed, player.RunSpeed * 0.8f );
		bool lower = sprinting && !IsReloading && TimeSinceShoot > 0.3f && !Input.Down( "attack1" );
		if ( lower && AimLevel > 0 ) SetAim( 0 );
		if ( lower != Lowered )
		{
			Lowered = lower;
			EyeView?.SetPose( AimLevel, Lowered );
		}
	}

	void SetAim( int level )
	{
		level = Math.Clamp( level, 0, AimZoom.Count );
		if ( level == AimLevel ) return;
		AimLevel = level;
		EyeView?.SetPose( AimLevel, Lowered );
	}

	void SetAltMode( bool alt )
	{
		AltMode = alt;
		if ( baseDelay < 0 ) { baseDelay = PrimaryDelay; baseAutomatic = PrimaryAutomatic; }
		bool single = alt && FireMode == EyeFireMode.Single;
		bool rate = alt && FireMode is EyeFireMode.Single or EyeFireMode.Rate;
		PrimaryAutomatic = !single && baseAutomatic;
		PrimaryDelay = rate && AltDelay > 0 ? AltDelay : baseDelay;
		StopLoop( tail: false );
		if ( DryFireSound is not null ) GameObject.PlaySound( DryFireSound );
	}

	// ---- Fire loops -----------------------------------------------------------------------------------------
	// Played on every peer from the shot effects; the loop stops, and its tail plays, once shots stop coming.

	SoundHandle loop;
	SoundEvent loopTail;
	TimeSince sinceLoopShot;

	SoundEvent CurrentLoop => AltMode ? AltLoopSound : LoopSound;

	void ShotSound()
	{
		var sound = CurrentLoop;
		sinceLoopShot = 0;
		if ( loop is { IsPlaying: true } ) return;
		loop = GameObject.PlaySound( sound );
		loopTail = AltMode ? AltLoopTailSound : LoopTailSound;
	}

	void StopLoop( bool tail )
	{
		if ( loop is null ) return;
		loop.Stop( 0.05f );
		loop = null;
		if ( tail && loopTail is not null ) GameObject.PlaySound( loopTail );
	}

	void UpdateLoop()
	{
		if ( loop is null ) return;
		// A shot is due every PrimaryDelay; allow a frame or two of slack before calling the burst over.
		if ( sinceLoopShot > PrimaryDelay + 0.08f || !IsHeld ) StopLoop( tail: true );
	}

	public override Vector2 CurrentSpread => base.CurrentSpread * (AimLevel > 0 ? AimSpreadScale : 1f);

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		SetAim( 0 );
	}

	protected override void OnHolstered()
	{
		base.OnHolstered();
		StopLoop( tail: false );
		AimLevel = 0;
		Lowered = false;
		punch = punchVelocity = default;
		zoom = 1;
	}

	// ---- View kick ------------------------------------------------------------------------------------------
	// Source's view punch: each shot kicks the punch angle's velocity, and a damped spring pulls it back.

	const float PunchSpring = 65f, PunchDamping = 9f, PunchVelocityScale = 20f;
	Angles punch, punchVelocity;
	float zoom = 1;

	void AddKick( int shots )
	{
		if ( IsProxy || Kick == default || !Owner.IsValid() ) return;
		float pitch = Random.Shared.Float( MathF.Min( Kick.x, Kick.z ), MathF.Max( Kick.x, Kick.z ) );
		float yaw = Random.Shared.Float( MathF.Min( Kick.y, Kick.w ), MathF.Max( Kick.y, Kick.w ) );
		float scale = (Owner.IsDucking ? 0.5f : 1f) * shots;
		punchVelocity += new Angles( pitch * scale, yaw * scale, 0 ) * PunchVelocityScale;
	}

	void DecayPunch( float dt )
	{
		if ( dt <= 0 ) return;
		if ( punch.AsVector3().LengthSquared < 0.001f && punchVelocity.AsVector3().LengthSquared < 0.001f )
		{
			punch = punchVelocity = default;
			return;
		}
		punch += punchVelocity * dt;
		punchVelocity *= MathF.Max( 0, 1 - PunchDamping * dt );
		punchVelocity -= punch * Math.Clamp( PunchSpring * dt, 0, 2 );
		punch = new Angles( Math.Clamp( punch.pitch, -89, 89 ), Math.Clamp( punch.yaw, -179, 179 ), 0 );
	}

	Rotation PunchRotation => Rotation.From( punch );

	/// <summary>Shots go where the kicked view points, as in Source.</summary>
	public override Ray AimRay
	{
		get
		{
			var ray = base.AimRay;
			if ( punch == default || IsProxy ) return ray;
			return new Ray( ray.Position, (Rotation.LookAt( ray.Forward ) * PunchRotation).Forward );
		}
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		base.ModifyCamera( camera, ref view );
		if ( punch != default ) view.Rotation *= PunchRotation;
		float target = AimLevel > 0 && AimLevel <= AimZoom.Count ? Math.Clamp( AimZoom[AimLevel - 1], 0.05f, 1f ) : 1f;
		zoom = MathX.Lerp( zoom, target, 1 - MathF.Exp( -Time.Delta * 14f ) );
		view.FieldOfView *= zoom;
	}

	// ---- World model ----------------------------------------------------------------------------------------

	protected override void CreateWorldModel()
	{
		DestroyWorldModel();
		followBone = null;
		if ( WorldModelPrefab is null ) return;
		var holder = HolderRenderer;
		if ( holder is null ) return;

		var (parent, local, follow) = Attachment( holder );
		WorldModel = WorldModelPrefab.Clone( new CloneConfig { Parent = parent, StartEnabled = true, Transform = local } );
		WorldModel.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		followBone = follow;
		followOffset = local;
	}

	// Renderers that don't make bone objects (other players' bodies, as seen on this peer) leave the world model
	// on the holder; it follows the bone's animated transform every frame instead.
	string followBone;
	Transform followOffset;

	(GameObject Parent, Transform Local, string Follow) Attachment( SkinnedModelRenderer holder )
	{
		var bones = holder.Model?.Bones?.AllBones;
		if ( bones is not null && !string.IsNullOrEmpty( HandBone ) )
		{
			// E.Y.E.'s rigs spell the same bone "SOSBiped", "SosBiped" and "sosBiped".
			for ( int i = 0; i < bones.Count; i++ )
			{
				if ( !bones[i].Name.Equals( HandBone, StringComparison.OrdinalIgnoreCase ) ) continue;
				if ( holder.GetBoneObject( i ) is { } hand ) return (hand, HandOffset, null);
				return (holder.GameObject, HandOffset, bones[i].Name);
			}
		}
		if ( holder.GetBoneObject( HoldBone ) is { } hold ) return (hold, HoldCorrection.ToWorld( HandOffset ), null);
		if ( bones is not null && bones.Any( b => b.Name.Equals( HoldBone, StringComparison.OrdinalIgnoreCase ) ) )
			return (holder.GameObject, HoldCorrection.ToWorld( HandOffset ), HoldBone);
		return (holder.GameObject, global::Transform.Zero, null);
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( followBone is null || !WorldModel.IsValid() ) return;
		var holder = HolderRenderer;
		if ( holder is null || !holder.TryGetBoneTransform( followBone, out var bone ) ) return;
		WorldModel.WorldTransform = bone.ToWorld( followOffset );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( PickupModel.IsValid() && PickupModel.Enabled == IsHeld ) PickupModel.Enabled = !IsHeld;
		UpdateLoop();
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		StopLoop( tail: false );
	}
}
