using System;
using EyeMount.Loaders;

namespace EyeMount.Entities;

/// <summary>
/// An E.Y.E. weapon. Firing, ammo, reloading, damage and NPC use are the engine's <see cref="BaseCombatWeapon"/>;
/// this adds what the game's weapons do beyond that, with E.Y.E.'s controls: view kick, sights (Attack2), a second
/// fire mode (Use, E), the dual BK13's second gun on Attack2, blades that swing on Attack1 and
/// block on Attack2, the gun lowered while sprinting, a world model that sits on
/// the hand bone of E.Y.E.'s own skeletons (and on a citizen's hold bone), and the pickup model shown while the
/// weapon lies in the world.
/// </summary>
[Title( "E.Y.E. Weapon" ), Category( "E.Y.E." ), Icon( "sports_martial_arts" )]
public sealed class EyeWeapon : BaseCombatWeapon, Component.IDamageable.IEvents
{
	/// <summary>The primary attack swings: a short trace in front of the holder rather than a bullet.</summary>
	[Property, Feature( "Melee" )] public bool PrimaryMelee { get; set; }

	/// <summary>The secondary attack swings a blade (E.Y.E.'s pistol and katana combinations).</summary>
	[Property, Feature( "Melee" )] public bool SecondaryMelee { get; set; }

	[Property, Feature( "Melee" )] public float MeleeRange { get; set; } = 80f;
	[Property, Feature( "Melee" )] public float MeleeDamage { get; set; } = 35f;
	[Property, Feature( "Melee" )] public float MeleeDelay { get; set; } = 0.6f;
	[Property, Feature( "Melee" )] public SoundEvent MeleeSound { get; set; }

	/// <summary>
	/// Above 0, holding Attack1 draws the blade back and letting go swings it; held this many seconds, the swing is
	/// charged. Attack2 calls it off. NPCs swing at once.
	/// </summary>
	[Property, Feature( "Melee" )] public float ChargeTime { get; set; }

	/// <summary>How much harder a charged swing hits.</summary>
	[Property, Feature( "Melee" )] public float ChargeDamageScale { get; set; } = 2f;

	/// <summary>Heard by the holder once the swing is charged.</summary>
	[Property, Feature( "Melee" )] public SoundEvent ChargeSound { get; set; }

	/// <summary>Holding Attack2 raises the blade to block (E.Y.E.'s parade): no swings, and less damage from the front.</summary>
	[Property, Feature( "Melee" )] public bool CanBlock { get; set; }

	/// <summary>The part of a blocked hit that still lands (mount default).</summary>
	[Property, Feature( "Melee" )] public float BlockDamageScale { get; set; } = 0.25f;

	/// <summary>Seconds after raising the block in which a hit is parried outright (mount default).</summary>
	[Property, Feature( "Melee" )] public float ParryWindow { get; set; } = 0.25f;

	/// <summary>Hits from within this angle of the holder's facing, in degrees either side, are blocked (mount default).</summary>
	[Property, Feature( "Melee" )] public float BlockAngle { get; set; } = 70f;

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

	/// <summary>
	/// How far a player's shots stray, by stance and sustained fire. Without it, and for NPCs, shots stray by
	/// <see cref="BaseCombatWeapon.Ballistics"/>.
	/// </summary>
	[Property, Feature( "Handling" )] public EyeSpread Spread { get; set; }

	/// <summary>Seconds between shots in an NPC's hands; 0 keeps the player's rate.</summary>
	[Property, Feature( "Handling" )] public float NpcDelay { get; set; }

	/// <summary>Rounds fired, and used, by each shot, and by each in the second mode.</summary>
	[Property, Feature( "Handling" )] public int Volley { get; set; } = 1;
	[Property, Feature( "Handling" )] public int AltVolley { get; set; } = 1;

	/// <summary>Above 0, the weapon launches an <see cref="EyeProjectile"/> at this speed instead of firing bullets.</summary>
	[Property, Feature( "Projectile" )] public float ProjectileSpeed { get; set; }
	/// <summary>Its speed when fired under water, when it differs.</summary>
	[Property, Feature( "Projectile" )] public float ProjectileWaterSpeed { get; set; }
	[Property, Feature( "Projectile" )] public float ProjectileGravity { get; set; }
	/// <summary>Above 0, it sticks to what it hits and goes off once somebody comes this near.</summary>
	[Property, Feature( "Projectile" )] public float ProjectileProximity { get; set; }
	[Property, Feature( "Projectile" )] public float ProjectileLifetime { get; set; }
	[Property, Feature( "Projectile" )] public Model ProjectileModel { get; set; }
	[Property, Feature( "Projectile" )] public float BlastRadius { get; set; }
	[Property, Feature( "Projectile" )] public SoundEvent BlastSound { get; set; }

	/// <summary>Above 0, a blow that lands also explodes, this far around (the Arrancadora).</summary>
	[Property, Feature( "Melee" )] public float MeleeBlastRadius { get; set; }

	/// <summary>The second fire mode, switched with Use (E) when not looking at something usable.</summary>
	[Property, Feature( "Handling" )] public EyeFireMode FireMode { get; set; }

	/// <summary>Seconds between shots in the second mode; 0 keeps the primary rate.</summary>
	[Property, Feature( "Handling" )] public float AltDelay { get; set; }

	/// <summary>
	/// A gun in each hand (the dual BK13): in the first mode Attack1 fires the right one and Attack2 the left;
	/// the second mode fires both on Attack1.
	/// </summary>
	[Property, Feature( "Handling" )] public bool OffhandGun { get; set; }

	/// <summary>
	/// A looping fire sound played while the trigger is held in the first mode, in place of <see cref="BaseCombatWeapon.AttackSound"/>
	/// (E.Y.E.'s automatic guns loop one sound and end it with a tail).
	/// </summary>
	[Property, Feature( "Sounds" )] public SoundEvent LoopSound { get; set; }
	[Property, Feature( "Sounds" )] public SoundEvent LoopTailSound { get; set; }

	/// <summary>The second mode's loop and tail. Without them the second mode plays <see cref="BaseCombatWeapon.AttackSound"/> per shot.</summary>
	[Property, Feature( "Sounds" )] public SoundEvent AltLoopSound { get; set; }
	[Property, Feature( "Sounds" )] public SoundEvent AltLoopTailSound { get; set; }
	/// <summary>The loop is one shot long: start it again on every shot instead of letting it run.</summary>
	[Property, Feature( "Sounds" )] public bool LoopPerShot { get; set; }
	[Property, Feature( "Sounds" )] public bool AltLoopPerShot { get; set; }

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

	/// <summary>True while a blade is held back for a swing (see <see cref="ChargeTime"/>).</summary>
	public bool Charging { get; private set; }

	/// <summary>True once letting go would swing a charged blow.</summary>
	public bool Charged => Charging && sinceCharging >= ChargeTime;

	/// <summary>True while the swing being shown is a charged one. Set on the swinger only.</summary>
	public bool LastSwingCharged { get; private set; }

	TimeSince sinceCharging;
	bool chargeHeard;

	/// <summary>True while the blade is raised to block.</summary>
	[Sync] public bool Blocking { get; set; }

	/// <summary>Which gun the shot being shown came from, for <see cref="OffhandGun"/> weapons. Set on the shooter only.</summary>
	public EyeHand ShotHand { get; private set; }

	bool InNoFireZone => Holder?.GameObject?.GetComponent<EyeFireBlock>()?.Blocked == true;
	public override bool CanPrimaryAttack() => !InNoFireZone && !Blocking && !Charging && base.CanPrimaryAttack();

	EyeViewModel EyeView => ViewModel.IsValid() ? ViewModel.GetComponentInChildren<EyeViewModel>( true ) : null;

	bool baseAutomatic;
	float baseDelay = -1;
	int volleyPellet;
	bool modeApplied, npcApplied;

	public override void PrimaryAttack()
	{
		if ( PrimaryMelee )
		{
			if ( ChargeTime > 0 && Owner.IsValid() && !HeldByNpc )
			{
				StartCharging();
				return;
			}
			Swing();
			SetNextPrimaryFire( MeleeDelay );
			return;
		}
		LastAttackWasMelee = false;
		if ( ProjectileSpeed > 0 )
		{
			LaunchProjectile();
			return;
		}
		bool both = AltMode && FireMode == EyeFireMode.Double && IsHeld && Clip1 >= 2;
		int volley = both ? 2 : AltMode ? AltVolley : Volley;
		ShotHand = both ? EyeHand.Both : EyeHand.Main;
		try
		{
			if ( volley > 1 && IsHeld && Clip1 >= volley ) FireVolley( volley );
			else base.PrimaryAttack();
		}
		finally { ShotHand = EyeHand.Main; }
		AfterShot( both ? 2 : 1 );
	}

	void AfterShot( int kicks )
	{
		ShotsFired++;
		AddKick( kicks );
		if ( Spread is not null && Owner is { } player && player.IsValid() ) strayed = Spread.Fired( strayed, AimLevel > 0, player.IsDucking );
	}

	/// <summary>Launch a projectile from the eyes, as the game does, so it goes where the sights point.</summary>
	void LaunchProjectile()
	{
		LastAttackWasMelee = false;
		if ( IsHeld && !TakePrimaryAmmo() ) return;
		TimeSinceShoot = 0f;
		var ray = AimRay;
		var angle = MathF.Max( 0, CurrentSpread.x * 0.5f );
		var direction = Rotation.LookAt( ray.Forward ) * Rotation.From( Random.Shared.Float( -angle, angle ), Random.Shared.Float( -angle, angle ), 0 );
		EyeProjectile.Launch( this, ray.Position, direction );
		ShootEffects();
		AfterShot( 1 );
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
		if ( OffhandFires )
		{
			FireOffhand();
			return;
		}
		if ( !SecondaryMelee ) return;
		Swing();
		SetNextFire( MeleeDelay );
	}

	/// <summary>Attack2 fires the left gun: an offhand gun in its first mode.</summary>
	bool OffhandFires => OffhandGun && !AltMode && !PrimaryMelee && !SecondaryMelee;

	// Attack2 aims for guns (see Think) and blocks for blades; it attacks only with the pistol-and-blade pairs'
	// blade and the dual BK13's left gun.
	protected override bool WantsSecondaryAttack() => (SecondaryMelee || OffhandFires) && base.WantsSecondaryAttack();
	public override bool CanSecondaryAttack() => !InNoFireZone && (SecondaryMelee || OffhandFires) && base.CanSecondaryAttack();

	// Both guns feed from the one magazine.
	public override bool HasSecondaryAmmo() => OffhandGun ? HasPrimaryAmmo() : base.HasSecondaryAmmo();

	void FireOffhand()
	{
		LastAttackWasMelee = false;
		if ( IsHeld && !TakePrimaryAmmo() ) return;
		var ballistics = Ballistics;
		var traces = ShootBullets( ballistics.Pellets, CurrentSpread, ballistics.Range, ballistics.Radius, ballistics.Damage, ballistics.Force );
		TimeSinceShoot = 0f;
		var effects = new ShotEffect[traces.Length];
		for ( int i = 0; i < traces.Length; i++ )
		{
			var tr = traces[i];
			effects[i] = new ShotEffect( tr.EndPosition, tr.Hit, tr.Normal, tr.GameObject, tr.Surface, null, i > 0 );
		}
		ShotHand = EyeHand.Offhand;
		try { ShootEffects( effects ); }
		finally { ShotHand = EyeHand.Main; }
		AfterShot( 1 );
	}

	void StartCharging()
	{
		Charging = true;
		chargeHeard = false;
		sinceCharging = 0;
		EyeView?.SetCharge( true );
	}

	/// <summary>Swing once Attack1 is let go, charged if it was held long enough, or call it off on Attack2.</summary>
	void UpdateCharging()
	{
		if ( !Charging ) return;
		if ( Charged && !chargeHeard )
		{
			chargeHeard = true;
			if ( ChargeSound is not null ) GameObject.PlaySound( ChargeSound );
		}
		if ( Input.Down( "attack1" ) && !Input.Down( "attack2" ) && !InNoFireZone ) return;
		bool swings = !Input.Down( "attack2" ) && !InNoFireZone, charged = Charged;
		StopCharging( idle: !swings );
		if ( swings ) Swing( charged );
		SetNextPrimaryFire( MeleeDelay );
	}

	void StopCharging( bool idle )
	{
		if ( !Charging ) return;
		Charging = false;
		EyeView?.SetCharge( false, idle );
	}

	void Swing( bool charged = false )
	{
		LastSwingCharged = charged;
		float damage = MeleeDamage * (charged ? ChargeDamageScale : 1);
		LastAttackWasMelee = true;
		TimeSinceShoot = 0f;
		var ray = AimRay;
		var tr = ShootBullet( MeleeRange, 8f, damage, 400f, new TagSet { "melee" } );
		// Origin marks the shot as a swing on every peer: guns leave it null, so their muzzle is used.
		ShootEffects( new ShotEffect( tr.Hit ? tr.EndPosition : default, tr.Hit, tr.Normal, tr.GameObject, tr.Surface, ray.Position ) );
		if ( MeleeBlastRadius <= 0 || !tr.Hit ) return;
		// The hammer's blast takes in everyone near the blow but its wielder and whoever it struck.
		BlastEffects( tr.EndPosition, tr.Normal );
		EyeProjectile.Blast( Scene, tr.EndPosition + tr.Normal * 4, MeleeBlastRadius, damage, Holder?.GameObject, GameObject, Holder?.GameObject?.Root, tr.GameObject );
	}

	[Rpc.Broadcast]
	void BlastEffects( Vector3 position, Vector3 normal ) => EyeProjectile.Effects( Scene, position, normal, BlastSound );

	/// <summary>The spread the last shots left, as the sine of its half angle.</summary>
	float strayed;

	void UpdateSpread()
	{
		if ( Spread is null || Owner is not { } player || !player.IsValid() ) return;
		strayed = Spread.Settle( strayed, player, AimLevel > 0, Time.Delta );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		if ( !IsProxy ) foreach ( var map in Scene.GetAllComponents<EyeMapLogic>() ) map.ReportSound( WorldPosition, GameObject );
		bool swing = PrimaryMelee || (SecondaryMelee && shot.Origin.HasValue);
		if ( !swing )
		{
			// The tracer leaves from the gun that fired; a volley from both guns alternates between them.
			if ( !shot.NoEvents ) volleyPellet = 0;
			bool offhand = ShotHand == EyeHand.Offhand || (ShotHand == EyeHand.Both && volleyPellet++ % 2 == 1);
			if ( !IsProxy ) EyeView?.SelectMuzzle( offhand );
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
		// The mode is synced, its fire rate isn't: a gun dropped in its second mode comes to another player with it.
		if ( modeApplied != AltMode ) ApplyMode();
		DecayPunch( Time.Delta );
		UpdateSpread();
		if ( !Input.Down( "attack1" ) ) ShotsFired = 0;

		// E.Y.E. switches fire modes on its own key; here it is Use (E), left to doors and buttons when one is
		// under the crosshair.
		if ( FireMode != EyeFireMode.None && Input.Pressed( "use" ) && !LookingAtUsable() ) SetAltMode( !AltMode );

		if ( !PrimaryMelee && !SecondaryMelee && !OffhandGun && Input.Pressed( "attack2" ) )
		{
			if ( AimZoom.Count > 0 && !IsReloading && !Lowered ) SetAim( (AimLevel + 1) % (AimZoom.Count + 1) );
		}

		UpdateCharging();

		var player = Owner;
		bool block = CanBlock && Input.Down( "attack2" ) && !IsReloading && NextPrimaryFire <= 0;
		if ( block != Blocking ) SetBlocking( block );

		bool sprinting = player.IsValid() && player.IsOnGround && !player.IsDucking
			&& player.Velocity.WithZ( 0 ).Length > MathF.Max( player.WalkSpeed, player.RunSpeed * 0.8f );
		bool lower = sprinting && !Blocking && !IsReloading && TimeSinceShoot > 0.3f && !Input.Down( "attack1" );
		if ( lower && AimLevel > 0 ) SetAim( 0 );
		if ( lower != Lowered )
		{
			Lowered = lower;
			EyeView?.SetPose( AimLevel, Lowered );
		}

		ReloadWhenEmpty();
	}

	/// <summary>Whether Use would press something: a pressable within reach under the crosshair.</summary>
	bool LookingAtUsable()
	{
		var holder = Holder?.GameObject;
		var ray = Owner.IsValid() ? new Ray( Owner.EyeTransform.Position, Owner.EyeTransform.Rotation.Forward ) : AimRay;
		var trace = Scene.Trace.Ray( ray, 130f ).Radius( 2f );
		if ( holder.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( holder.Root );
		var tr = trace.Run();
		return tr.Hit && tr.GameObject.IsValid() && tr.GameObject.GetComponentInParent<Component.IPressable>( includeDisabled: false ) is not null;
	}

	void SetAim( int level )
	{
		level = Math.Clamp( level, 0, AimZoom.Count );
		if ( level == AimLevel ) return;
		AimLevel = level;
		EyeView?.SetPose( AimLevel, Lowered );
	}

	bool HeldByNpc => Holder is Sandbox.Npcs.BaseNpc;

	void SetAltMode( bool alt )
	{
		AltMode = alt;
		ApplyMode();
		StopLoop( tail: false );
		if ( DryFireSound is not null ) GameObject.PlaySound( DryFireSound );
	}

	void ApplyMode()
	{
		bool alt = modeApplied = AltMode;
		npcApplied = HeldByNpc;
		if ( baseDelay < 0 ) { baseDelay = PrimaryDelay; baseAutomatic = PrimaryAutomatic; }
		if ( npcApplied )
		{
			// NPCs fire at their own rate, in the first mode.
			PrimaryAutomatic = baseAutomatic;
			PrimaryDelay = NpcDelay > 0 ? NpcDelay : baseDelay;
			return;
		}
		bool single = alt && FireMode == EyeFireMode.Single;
		bool rate = alt && FireMode is EyeFireMode.Single or EyeFireMode.Rate or EyeFireMode.Double or EyeFireMode.Auto;
		PrimaryAutomatic = alt && FireMode == EyeFireMode.Auto || !single && baseAutomatic;
		PrimaryDelay = rate && AltDelay > 0 ? AltDelay : baseDelay;
	}

	// ---- Blocking ---------------------------------------------------------------------------------------------
	// The block is raised on the owner and synced; the host, where hits are dealt, scales the ones it stops.

	TimeSince sinceBlockRaised;
	bool wasBlocking;

	void SetBlocking( bool block )
	{
		Blocking = block;
		EyeView?.SetBlock( block, Owner.IsValid() && Owner.IsDucking );
	}

	void UpdateBlockTimer()
	{
		if ( Blocking && !wasBlocking ) sinceBlockRaised = 0;
		wasBlocking = Blocking;
	}

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( !Blocking || !IsHeld || e.Cancelled ) return;
		var holder = Holder?.GameObject;
		if ( !holder.IsValid() || !e.Victim.IsValid() || e.Victim.Root != holder.Root ) return;
		var info = e.DamageInfo;
		// A blade stops blows and bullets, not blasts or falls.
		if ( info?.Tags is { } tags && (tags.Has( "explosion" ) || tags.Has( "blast" ) || tags.Has( "fall" )) ) return;
		Vector3 from = info is not null && info.Origin != default ? info.Origin
			: e.Instigator.IsValid() ? e.Instigator.WorldPosition : info?.Position ?? default;
		if ( from == default ) return;
		var facing = (Owner.IsValid() ? Owner.EyeAngles.ToRotation().Forward : holder.WorldRotation.Forward).WithZ( 0 ).Normal;
		var toAttacker = (from - holder.WorldPosition).WithZ( 0 ).Normal;
		if ( facing.IsNearZeroLength || toAttacker.IsNearZeroLength ) return;
		if ( Vector3.Dot( facing, toAttacker ) < MathF.Cos( BlockAngle * MathF.PI / 180f ) ) return;
		if ( sinceBlockRaised < ParryWindow ) e.Cancelled = true;
		else e.AcceptedDamage *= Math.Clamp( BlockDamageScale, 0, 1 );
	}

	// ---- Fire loops -----------------------------------------------------------------------------------------
	// Played on every peer from the shot effects; the loop stops, and its tail plays, once shots stop coming.

	SoundHandle loop, tailing;
	SoundEvent loopTail;
	TimeSince sinceLoopShot;

	SoundEvent CurrentLoop => AltMode ? AltLoopSound : LoopSound;

	void ShotSound()
	{
		var sound = CurrentLoop;
		sinceLoopShot = 0;
		if ( loop is { IsPlaying: true } )
		{
			// The game sounds its loop slot on every shot, on the weapon channel, which cuts the last one off. Its
			// long loops are recordings of a whole burst and play through; a "loop" no longer than one shot (the
			// Caw Hammer's 0.2 s) is a single shot's sound, so it starts again with every shot to stay in step.
			if ( !(AltMode ? AltLoopPerShot : LoopPerShot) ) return;
			loop.Stop( 0.01f );
		}
		// Same channel: a new burst cuts off what's left of the last one's tail.
		tailing?.Stop( 0.01f );
		tailing = null;
		loop = GameObject.PlaySound( sound );
		loopTail = AltMode ? AltLoopTailSound : LoopTailSound;
	}

	void StopLoop( bool tail )
	{
		if ( loop is null ) return;
		loop.Stop( 0.05f );
		loop = null;
		if ( tail && loopTail is not null ) tailing = GameObject.PlaySound( loopTail );
	}

	void UpdateLoop()
	{
		if ( loop is null ) return;
		// A shot is due every PrimaryDelay; allow some slack before calling the burst over. A sound of one shot has
		// ended by then, so its tail follows on the first frame without another shot (others' shots arrive less evenly).
		float slack = !(AltMode ? AltLoopPerShot : LoopPerShot) ? 0.08f : MathF.Max( Time.Delta * 1.5f, IsProxy ? 0.03f : 0 );
		if ( sinceLoopShot > PrimaryDelay + slack || !IsHeld ) StopLoop( tail: true );
	}

	public override Vector2 CurrentSpread
	{
		get
		{
			if ( Spread is null || HeldByNpc || !Owner.IsValid() ) return base.CurrentSpread * (AimLevel > 0 ? AimSpreadScale : 1f);
			// The game's spread is the sine of half its angle; the engine's is the full angle.
			float angle = 2f * MathF.Asin( Math.Clamp( strayed, 0, 1 ) ) * 180f / MathF.PI;
			return new Vector2( angle, angle );
		}
	}

	// The reload leaves the sight and the lowered pose at once: their transitions would play over it.
	protected override void OnReloadStarted()
	{
		AimLevel = 0;
		Lowered = false;
		base.OnReloadStarted();
	}

	// ---- Ammo -----------------------------------------------------------------------------------------------
	// Players draw on their inventory's reserve; NPCs hold a BaseNpcInventory, whose reserve never runs out.

	/// <summary>
	/// Source shoots characters through their hitboxes, never their movement hull. The hull here is a box
	/// (tagged "playercontroller") wider than the body, which a trace meets first; when a shot hits one whose
	/// character has hitboxes, look past it so the hitbox behind decides the hit and its hit group (a headshot).
	/// </summary>
	protected override SceneTrace BulletTrace( Ray ray, float distance, float radius )
	{
		// Source's shots go through grates and clip brushes; a blade stops at a grate.
		var trace = base.BulletTrace( ray, distance, radius ).WithoutTags( "playerclip" );
		if ( !LastAttackWasMelee ) trace = trace.WithoutTags( "grate" );
		for ( int i = 0; i < 4; i++ )
		{
			var tr = trace.Run();
			if ( !tr.Hit || tr.Hitbox is not null || tr.Shape?.Collider?.GameObject is not { } hull ) break;
			if ( !hull.Tags.Has( "playercontroller" ) || hull.Root.GetComponentInChildren<ModelHitboxes>() is null ) break;
			trace = trace.IgnoreGameObject( hull );
		}
		return trace;
	}

	TimeSince sinceAutoReload;

	/// <summary>
	/// Source reloads an empty magazine by itself once the last shot is done (CBaseCombatWeapon::ItemPostFrame),
	/// without waiting for another pull of the trigger.
	/// </summary>
	void ReloadWhenEmpty()
	{
		if ( !AutoReload || !UsesPrimaryClip || Clip1 > 0 || IsReloading || NextPrimaryFire > 0 || sinceAutoReload < 0.5f ) return;
		if ( !CanReload() ) return;
		sinceAutoReload = 0;
		Reload();
	}

	protected override void OnHolstered()
	{
		base.OnHolstered();
		StopLoop( tail: false );
		AimLevel = 0;
		Lowered = false;
		if ( !IsProxy ) Blocking = false;
		StopCharging( idle: false );
		punch = punchVelocity = default;
		zoom = 1;
		strayed = 0;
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
		// Nothing to hold it with: better unseen than lying at the holder's feet.
		if ( parent is null ) return;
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
		// Another Source character: its right hand is the same bone under another rig's name.
		if ( bones is not null && !string.IsNullOrEmpty( HandBone ) )
			for ( int i = 0; i < bones.Count; i++ )
				if ( bones[i].Name.EndsWith( "Bip01_R_Hand", StringComparison.OrdinalIgnoreCase ) )
					return holder.GetBoneObject( i ) is { } other ? (other, HandOffset, null) : (holder.GameObject, HandOffset, bones[i].Name);
		if ( holder.GetBoneObject( HoldBone ) is { } hold ) return (hold, HoldCorrection.ToWorld( HandOffset ), null);
		if ( bones is not null && bones.Any( b => b.Name.Equals( HoldBone, StringComparison.OrdinalIgnoreCase ) ) )
			return (holder.GameObject, HoldCorrection.ToWorld( HandOffset ), HoldBone);
		return (null, global::Transform.Zero, null);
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
		if ( npcApplied != HeldByNpc ) ApplyMode();
		UpdateLoop();
		UpdateBlockTimer();
	}

	protected override void OnDisabled()
	{
		base.OnDisabled();
		StopLoop( tail: false );
	}
}

/// <summary>Which of a two-gun weapon's guns a shot came from.</summary>
public enum EyeHand
{
	Main,
	Offhand,
	Both,
}
