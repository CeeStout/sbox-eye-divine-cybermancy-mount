using System;

namespace EyeMount.Entities;

/// <summary>
/// An E.Y.E. weapon. Firing, ammo, reloading, damage and NPC use are the engine's <see cref="BaseCombatWeapon"/>;
/// this adds what the game's models need: blades that swing instead of fire, a world model that sits on the
/// hand bone of E.Y.E.'s own skeletons (and on a citizen's hold bone), and the pickup model shown while the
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

	/// <summary>True while the swing in progress came from <see cref="SecondaryMelee"/> or <see cref="PrimaryMelee"/>.</summary>
	public bool LastAttackWasMelee { get; private set; }

	bool InNoFireZone => Holder?.GameObject?.GetComponent<EyeFireBlock>()?.Blocked == true;
	public override bool CanPrimaryAttack() => !InNoFireZone && base.CanPrimaryAttack();

	public override void PrimaryAttack()
	{
		if ( PrimaryMelee )
		{
			Swing();
			SetNextPrimaryFire( MeleeDelay );
			return;
		}
		LastAttackWasMelee = false;
		base.PrimaryAttack();
	}

	public override void SecondaryAttack()
	{
		if ( !SecondaryMelee ) return;
		Swing();
		SetNextFire( MeleeDelay );
	}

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
			base.OnShootEffects( shot );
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

	protected override void CreateWorldModel()
	{
		DestroyWorldModel();
		if ( WorldModelPrefab is null ) return;
		var holder = HolderRenderer;
		if ( holder is null ) return;

		var (parent, local) = Attachment( holder );
		WorldModel = WorldModelPrefab.Clone( new CloneConfig { Parent = parent, StartEnabled = true, Transform = local } );
		WorldModel.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
	}

	(GameObject Parent, Transform Local) Attachment( SkinnedModelRenderer holder )
	{
		var bones = holder.Model?.Bones?.AllBones;
		if ( bones is not null && !string.IsNullOrEmpty( HandBone ) )
		{
			// E.Y.E.'s rigs spell the same bone "SOSBiped", "SosBiped" and "sosBiped".
			for ( int i = 0; i < bones.Count; i++ )
			{
				if ( !bones[i].Name.Equals( HandBone, StringComparison.OrdinalIgnoreCase ) ) continue;
				if ( holder.GetBoneObject( i ) is { } hand ) return (hand, HandOffset);
				break;
			}
		}
		if ( holder.GetBoneObject( HoldBone ) is { } hold ) return (hold, HoldCorrection.ToWorld( HandOffset ));
		return (holder.GameObject, global::Transform.Zero);
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( PickupModel.IsValid() && PickupModel.Enabled == IsHeld ) PickupModel.Enabled = !IsHeld;
	}
}


