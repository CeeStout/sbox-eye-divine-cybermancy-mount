using System;
using EyeMount.Entities;
using EyeMount.Formats.Mdl;
using EyeMount.Formats.Audio;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace EyeMount.Loaders;

/// <summary>Shared pieces of the entity prefab loaders.</summary>
internal abstract class EntityPrefabLoader : ResourceLoader<EyeGameMount>
{
	PrefabFile prefab;

	protected abstract string Category { get; }
	protected abstract PrefabFile Build();

	protected sealed override object Load()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		try
		{
			prefab = Build();
			Host.Report.Time( Category, timer.Elapsed.TotalMilliseconds );
			if ( prefab is null ) return Host.Report.Fail<PrefabFile>( Category, Path, "nothing to build", null );
			Host.Report.Success( Category );
			return prefab;
		}
		catch ( Exception e )
		{
			return Host.Report.Fail<PrefabFile>( Category, Path, e.Message, null );
		}
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
	}

	protected string MountPath( string relative ) => $"mount://{Host.Ident}/{relative}";

	protected Model LoadModel( string mdlPath )
	{
		var model = Model.Load( MountPath( Content.GameContent.Normalize( mdlPath ) + ".vmdl" ) );
		return model is null || model.IsError ? null : model;
	}

	/// <summary>A sound script entry as an embedded sound event, or null when the game has no such entry or none of its waves.</summary>
	protected SoundEvent Sound( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) || Host.SoundScripts is null || !Host.SoundScripts.Sounds.TryGetValue( name, out var script ) ) return null;
		var sound = SoundEventLoader.Build( Host, script.Waves, script.Volume, script.Pitch, script.SoundLevel );
		return sound is null ? null : MapLoader.Embed( sound );
	}

	/// <summary>The length of a sound script entry's first wave, in seconds; 0 when it can't be read.</summary>
	protected float WaveSeconds( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) || Host.SoundScripts is null || !Host.SoundScripts.Sounds.TryGetValue( name, out var script ) ) return 0;
		var wave = script.Waves.FirstOrDefault();
		var bytes = wave is null ? null : Host.Content.Read( "sound/" + wave );
		if ( bytes is null ) return 0;
		try
		{
			var wav = WavFile.Read( bytes );
			return wav.SampleRate > 0 && wav.Pcm16 is not null ? wav.SampleFrames / (float)wav.SampleRate : 0;
		}
		catch ( Exception ) { return 0; }
	}

	protected SoundEvent FirstSound( params string[] names )
	{
		foreach ( var name in names )
			if ( Sound( name ) is { } sound ) return sound;
		return null;
	}

	protected static SkinnedModelRenderer AddRenderer( GameObject go, Model model )
	{
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		return renderer;
	}

	/// <summary>
	/// Frames the spawn menu icon on the model alone (its drawn <paramref name="points"/>, see
	/// <see cref="ModelLoader.DrawnPoints"/>), from the angle a mounted prefab's icon is drawn at by default. Fitting
	/// the whole prefab would take in its colliders (an NPC's hull, a pickup's trigger) and leave the model small;
	/// fitting the points rather than their box keeps a long gun seen end-on from sitting small in empty space.
	/// </summary>
	protected static void AddThumbnailCamera( GameObject root, IEnumerable<Vector3> points )
	{
		const float FieldOfView = 25f;
		const float Padding = 0.1f;
		var rotation = Rotation.From( 20, 225, 0 );
		var min = new Vector3( float.MaxValue );
		var max = new Vector3( float.MinValue );
		foreach ( var point in points )
		{
			var local = rotation.Inverse * point;
			min = Vector3.Min( min, local );
			max = Vector3.Max( max, local );
		}
		if ( min.x > max.x ) return;

		// In the camera's space x is depth, y and z across the frame. The nearest point sits at the fitted distance.
		var centre = rotation * ((min + max) * 0.5f);
		var size = (max - min) * 0.5f;
		float distance = MathF.Max( size.y, size.z ) * (1f + Padding) / MathF.Tan( FieldOfView.DegreeToRadian() * 0.5f ) + size.x;

		// Not EditorOnly: that's stripped when the prefab loads into its cache scene, which isn't an editor scene.
		var thumbnail = new GameObject( root, true, "thumbnail" )
		{
			LocalRotation = rotation,
			LocalPosition = centre - rotation.Forward * distance
		};
		thumbnail.AddComponent<ThumbnailCamera>().FieldOfView = FieldOfView;
	}

	protected static List<string> Names( IEnumerable<SequenceInfo> sequences ) => sequences.Select( s => s.Name ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
}

/// <summary>
/// How a weapon handles. E.Y.E.'s scripts set the magazine size and sounds but leave damage at 0: its damage,
/// rate of fire and spread are in the game's code. These are the mount's own values per kind of weapon.
/// </summary>
internal sealed record WeaponHandling( string HoldType, float Damage, int Pellets, float Delay, bool Automatic, int Clip,
	Vector2 Spread, Vector2 SpreadGrowth, float NpcMinRange, float NpcMaxRange, int BurstMin, int BurstMax, float RestMin, float RestMax )
{
	public static readonly WeaponHandling Pistol = new( "pistol", 15, 1, 0.2f, false, 12, new( 0.4f, 0.4f ), new( 2f, 2f ), 0, 1400, 1, 3, 0.4f, 0.9f );
	public static readonly WeaponHandling Rifle = new( "rifle", 11, 1, 0.09f, true, 30, new( 0.6f, 0.6f ), new( 2.5f, 2.5f ), 0, 1800, 3, 7, 0.4f, 0.8f );
	public static readonly WeaponHandling Shotgun = new( "shotgun", 8, 8, 0.85f, false, 8, new( 4f, 4f ), new( 1f, 1f ), 0, 700, 1, 2, 0.8f, 1.4f );
	public static readonly WeaponHandling Sniper = new( "rifle", 70, 1, 1.2f, false, 5, new( 0.05f, 0.05f ), new( 4f, 4f ), 200, 4000, 1, 1, 1.5f, 2.5f );
	public static readonly WeaponHandling Melee = new( "melee", 35, 1, 0.6f, false, -1, new( 0, 0 ), new( 0, 0 ), 0, 80, 1, 1, 0.5f, 1.0f );
}

/// <summary>Builds entities/weapons/{weapon}.prefab: the weapon, lying in the world until picked up.</summary>
internal sealed class WeaponPrefabLoader( WeaponDefinition weapon ) : EntityPrefabLoader
{
	protected override string Category => "weapon prefab";

	protected override PrefabFile Build()
	{
		var script = weapon.Script;
		var worldModel = LoadModel( script.WorldModel ) ?? throw new InvalidOperationException( $"world model {script.WorldModel} didn't load" );
		var view = weapon.PlayerUsable ? SequenceTable.Read( Host, script.ViewModel ) : [];
		bool fires = view.First( "ACT_VM_PRIMARYATTACK" ) is not null || !weapon.PlayerUsable;
		bool swings = view.First( "ACT_VM_HITCENTER", "ACT_VM_MISSCENTER" ) is not null;
		var handling = Handling( script, fires );
		// E.Y.E.'s own clip, rate, spread, damage and kick, read from its weapon code; the handling defaults fill the rest.
		var stats = handling == WeaponHandling.Melee ? null : WeaponStats.Find( script.ClassName );
		var worldMdl = MdlFile.Read( Host.Content.Read( script.WorldModel ) );
		// The bind pose as the model loader builds it (the default sequence's first frame, see MdlFile.DrawnPose),
		// so the hand offset and barrel line up with the drawn mesh.
		var worldAni = worldMdl.AnimBlocks.Count == 0 ? null : Host.Content.Read( worldMdl.AnimBlockName ?? script.WorldModel[..^4] + ".ani" );
		var bind = worldMdl.DrawnPose( worldAni ) ?? worldMdl.BindPose();

		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", weapon.Title )
			.WithMetadata( "Group", "E.Y.E." )
			.WithMetadata( "Description", $"{weapon.Title} from E.Y.E.: Divine Cybermancy ({script.ClassName})." )
			.WithMetadata( "PreviewModel", MountPath( script.WorldModel + ".vmdl" ) );

		using ( builder.Scope() )
		{
			var root = new GameObject( true, weapon.Id );
			var w = root.AddComponent<EyeWeapon>();
			w.DisplayName = weapon.Title;
			w.DisplayIcon = Icon( script.ClassName );
			w.UsableByNpcs = true;
			w.HoldType = handling.HoldType;
			w.NpcStance = Stance( script, handling );
			(w.PreferredSlot, w.SlotOrder) = Slot( script, stats );

			bool melee = handling == WeaponHandling.Melee;
			w.PrimaryMelee = melee;
			w.SecondaryMelee = !melee && swings;
			w.MeleeSound = Sound( script.Sound( "special1" ) ?? script.Sound( "melee_miss" ) );
			var blade = WeaponStats.Blade( script.ClassName );
			w.MeleeDamage = blade.Damage / WeaponStats.DamageScale;
			w.MeleeDelay = blade.Delay;
			w.MeleeBlastRadius = blade.Blast;
			w.BlastSound = Sound( "BaseExplosionEffect.Sound" );

			w.UsesAmmo = !melee;
			w.ClipMaxSize = stats?.Clip ?? (script.ClipSize > 0 ? script.ClipSize : Math.Max( 1, handling.Clip ));
			// A finite reserve of the weapon's own ammo type (mount defaults, see AmmoTypes).
			if ( !melee && weapon.PlayerUsable && AmmoTypes.StartingReserve( script ) is > 0 and var reserve )
			{
				w.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( MountPath( AmmoTypes.PathFor( script.ClassName ) ) );
				w.StartingAmmo = reserve;
			}
			w.PrimaryDelay = stats?.Interval ?? handling.Delay;
			w.PrimaryAutomatic = stats?.Automatic ?? handling.Automatic;
			if ( stats is not null )
			{
				w.Kick = stats.Kick;
				w.FireMode = stats.Mode;
				w.AltDelay = stats.AltInterval;
				w.NpcDelay = stats.NpcInterval;
				w.Volley = stats.Volley;
				w.AltVolley = stats.AltVolley;
				w.Spread = WeaponStats.Spread( script.ClassName );
				if ( stats.Projectile is { } shot )
				{
					w.ProjectileSpeed = shot.Speed;
					w.ProjectileWaterSpeed = shot.WaterSpeed;
					w.ProjectileGravity = shot.Gravity;
					w.ProjectileProximity = shot.Proximity;
					w.ProjectileLifetime = shot.Lifetime;
					w.ProjectileModel = shot.Model is null ? null : LoadModel( shot.Model );
					w.BlastRadius = shot.Radius;
				}
			}
			w.AimZoom = SightZoom( view );
			w.SecondaryDelay = w.MeleeDelay;
			// E.Y.E.'s blades parry on the second button; the dual BK13 fires its left gun there.
			w.CanBlock = melee && view.First( "ACT_VM_PARADECENTER1" ) is not null;
			if ( melee && view.First( "ACT_VM_CHARGE_MELEE" ) is not null )
			{
				w.ChargeTime = blade.Charge;
				w.ChargeSound = Sound( "Weapon_Katana.Charge" );
				w.PrimaryAutomatic = true; // a button held since the last swing draws the blade back again
			}
			if ( !melee && WeaponStats.HasOffhandGun( script.ClassName ) )
			{
				w.OffhandGun = true;
				w.SecondaryDelay = w.PrimaryDelay;
				w.SecondaryAutomatic = w.PrimaryAutomatic;
			}
			w.Ballistics = new BaseCombatWeapon.BallisticConfig
			{
				Damage = stats is { DamageMax: > 0 } ? stats.Damage : handling.Damage,
				Pellets = stats?.Pellets ?? handling.Pellets,
				Range = melee ? 80 : 8192,
				Force = 300,
				// The cone NPCs shoot with; players' shots stray by EyeWeapon.Spread instead.
				SpreadBase = stats is not null ? new Vector2( stats.SpreadDegrees, stats.SpreadDegrees ) : handling.Spread,
				SpreadGrowth = stats is not null ? Vector2.Zero : handling.SpreadGrowth,
				SpreadRecovery = 0.25f,
			};
			w.Npc = new BaseCombatWeapon.NpcUsage
			{
				MinRange = handling.NpcMinRange,
				MaxRange = handling.NpcMaxRange,
				BurstMin = Math.Min( stats?.BurstMin ?? handling.BurstMin, Math.Max( 1, w.ClipMaxSize ) ),
				BurstMax = Math.Min( stats?.BurstMax ?? handling.BurstMax, Math.Max( 1, w.ClipMaxSize ) ),
				RestMin = handling.RestMin,
				RestMax = handling.RestMax,
			};
			// Some scripts only fill the NPC slot, or name a Half-Life 2 entry E.Y.E. has no waves for.
			w.AttackSound = melee ? null : FirstSound( script.Sound( "single_shot" ), script.Sound( "single_shot_npc" ), script.Sound( "double_shot" ) );
			w.DryFireSound = Sound( script.Sound( "empty" ) );
			if ( !melee )
			{
				var loops = WeaponStats.FireLoops( script.ClassName );
				SoundEvent Slot( string slot ) => slot is null ? null : Sound( script.Sound( slot ) );
				w.LoopSound = Slot( loops.Loop );
				w.LoopTailSound = Slot( loops.Tail );
				w.AltLoopSound = Slot( loops.AltLoop );
				w.AltLoopTailSound = Slot( loops.AltTail );
				// A "loop" no longer than one shot is that shot's sound: the game restarts it with every shot.
				w.LoopPerShot = WaveSeconds( loops.Loop is null ? null : script.Sound( loops.Loop ) ) is > 0 and var loop && loop <= w.PrimaryDelay + 0.02f;
				float altDelay = w.AltDelay > 0 ? w.AltDelay : w.PrimaryDelay;
				w.AltLoopPerShot = WaveSeconds( loops.AltLoop is null ? null : script.Sound( loops.AltLoop ) ) is > 0 and var altLoop && altLoop <= altDelay + 0.02f;
			}

			if ( view.First( "ACT_VM_RELOAD" ) is { Duration: > 0 } reload ) w.ReloadTime = Math.Clamp( reload.Duration, 0.4f, 5f );
			if ( view.First( "ACT_VM_DRAW" ) is { Duration: > 0 } draw ) w.DeployTime = Math.Clamp( draw.Duration, 0.15f, 1.5f );

			if ( weapon.PlayerUsable ) w.ViewModelPrefab = GameObject.GetPrefab( MountPath( weapon.ViewModelPrefabPath ) );
			w.WorldModelPrefab = GameObject.GetPrefab( MountPath( weapon.WorldModelPrefabPath ) );

			// The world model is authored around its holder's right hand bone: undo that bone's bind pose to sit on it.
			if ( worldMdl.Bones.Count > 0 )
			{
				w.HandBone = worldMdl.Bones[0].Name;
				w.HandOffset = bind[0].ToLocal( global::Transform.Zero );
			}
			// Citizen hold_R points +X down the barrel with +Z up. The barrel is the muzzle attachment's forward axis;
			// up is the model's +Z, which E.Y.E.'s world models use for the weapon's top (its height axis). Weapons
			// without a muzzle use the mean hand-to-hold turn measured on the guns, so they sit in the same grip.
			var muzzle = worldMdl.Attachments.FirstOrDefault( a => a.Name.Equals( "muzzle", StringComparison.OrdinalIgnoreCase ) );
			var hand = w.HandOffset.Rotation;
			if ( muzzle is not null && (uint)muzzle.Bone < bind.Length )
			{
				var barrel = (hand * bind[muzzle.Bone].Rotation * muzzle.Rotation).Forward;
				w.HoldCorrection = new Transform( Vector3.Zero, Rotation.LookAt( barrel, hand * Vector3.Up ).Inverse );
			}
			else if ( worldMdl.Bones.Count > 0 && worldMdl.Bones[0].Name.Contains( "R_Hand", StringComparison.OrdinalIgnoreCase ) )
				w.HoldCorrection = new Transform( Vector3.Zero, BipedHandToHold );

			// Lying in the world: the model, a body, and something to shoot and pick up.
			var pickup = new GameObject( root, true, "pickup" );
			AddRenderer( pickup, worldModel );
			w.PickupModel = pickup;
			AddThumbnailCamera( root, ModelLoader.DrawnPoints( Host, script.WorldModel ) ?? worldModel.Bounds.Corners );
			if ( worldModel.Physics is { Parts.Count: > 0 } )
			{
				var collider = root.AddComponent<ModelCollider>();
				collider.Model = worldModel;
			}
			else
			{
				var collider = root.AddComponent<BoxCollider>();
				collider.Center = worldModel.Bounds.Center;
				collider.Scale = Vector3.Max( worldModel.Bounds.Size, 2f );
			}
			root.AddComponent<Rigidbody>();
		}
		return builder.Create();
	}

	/// <summary>
	/// The numbered inventory tab, by category as in Half-Life 2 (and the Sandbox game, which follows it): melee,
	/// pistols, automatic guns, shotguns with precision rifles (where the crossbow goes), and explosives. Within a
	/// tab they come after the Sandbox game's own, lighter ones first.
	/// </summary>
	static (int Slot, int Order) Slot( Formats.Scripts.WeaponScript script, WeaponStats stats )
	{
		string[][] slots =
		[
			["dual_katana", "sinkatana", "damocles", "arrancadora"],
			["fko_black", "bk13", "dual_bk13", "gctg222", "bk444", "bk13_katana", "bk13_damocles", "bk444_katana"],
			["croon_hs", "motra", "rotten", "fko_ka93", "s6000", "sulfatum"],
			["depezador", "caw_hammer", "betty_boom", "bosco", "hunting", "trk"],
			["spiculum", "excidium"],
		];
		var name = AmmoTypes.ShortName( script.ClassName );
		for ( int i = 0; i < slots.Length; i++ )
			if ( Array.IndexOf( slots[i], name ) is >= 0 and var at ) return (i, 20 + at);
		return (stats is null ? 0 : stats.Pellets > 1 ? 3 : stats.Automatic ? 2 : 1, 50);
	}

	/// <summary>Field of view fractions for the sight levels the view model has: iron sight, then scope zooms (mount defaults).</summary>
	internal const float IronZoom = 0.8f, ScopeZoom1 = 0.5f, ScopeZoom2 = 0.25f;

	internal static List<float> SightZoom( List<SequenceInfo> view )
	{
		var zoom = new List<float>();
		if ( view.Named( "ironidle" ) is not null ) zoom.Add( IronZoom );
		if ( view.Named( "z1idle" ) is not null ) zoom.Add( ScopeZoom1 );
		if ( view.Named( "z2idle" ) is not null ) zoom.Add( ScopeZoom2 );
		return zoom;
	}

	/// <summary>
	/// The weapon selector icon: E.Y.E.'s inventory picture, materials/vgui/equipment/vgui_weapondefault_{name}.
	/// A few classes go by another name there; the single BK13, which has none, shows the pair's.
	/// </summary>
	Texture Icon( string className )
	{
		var name = className.StartsWith( "weapon_", StringComparison.OrdinalIgnoreCase ) ? className[7..] : className;
		name = name.ToLowerInvariant() switch
		{
			"sinkatana" => "katana",
			"bk444_katana" => "444_katana",
			"bk13" => "dual_bk13",
			_ => name,
		};
		var path = Content.GameContent.Normalize( $"materials/vgui/equipment/vgui_weapondefault_{name}.vtf" );
		if ( !Host.Content.Exists( path ) ) return null;
		var texture = Texture.Load( MountPath( path + ".vtex" ), false );
		return texture is { IsError: false } ? texture : null;
	}

	/// <summary>Turn from a Source biped right-hand bone frame to citizen hold_R. On all 22 E.Y.E. guns the barrel runs
	/// along the hand's +X (within 14°) and the weapon's top along its -Z (within 13°): a half roll.</summary>
	static readonly Rotation BipedHandToHold = Rotation.From( 0, 0, 180 );

	static WeaponHandling Handling( Formats.Scripts.WeaponScript script, bool fires )
	{
		if ( !fires ) return WeaponHandling.Melee;
		return script.AnimPrefix.ToLowerInvariant() switch
		{
			"pistol" or "melee" => WeaponHandling.Pistol,
			"shotgun" => WeaponHandling.Shotgun,
			"sniper" => WeaponHandling.Sniper,
			_ => WeaponHandling.Rifle,
		};
	}

	/// <summary>
	/// The NPC animation set to hold the weapon with. E.Y.E.'s NPC activities name some weapons outright
	/// (ACT_RUN_AIM_ROTTEN, ACT_IDLE_SULFATUM, ACT_RELOAD_HS010); others use the pistol (REVOLVER, GUN) or rifle sets.
	/// </summary>
	static string Stance( Formats.Scripts.WeaponScript script, WeaponHandling handling )
	{
		var name = script.ClassName.ToLowerInvariant() + " " + (script.WorldModel ?? "");
		foreach ( var (key, stance) in new[] { ("rotten", "ROTTEN"), ("sulfatum", "SULFATUM"), ("hs010", "HS010"), ("depezador", "DEPEZADOR"), ("motra", "MOTRA") } )
			if ( name.Contains( key ) ) return $"{stance},RIFLE,RIFFLE";
		if ( name.Contains( "croon" ) ) return "HS010,RIFLE,RIFFLE";
		if ( handling == WeaponHandling.Pistol ) return "REVOLVER,GUN";
		if ( handling == WeaponHandling.Sniper ) return "SNIPER,RIFLE,RIFFLE";
		// The game's NPCs have no blade animations: they hold one down, and out in front like a pistol to fight.
		if ( handling == WeaponHandling.Melee ) return "UNARMED,REVOLVER,GUN";
		return "RIFLE,RIFFLE";
	}
}

/// <summary>Builds a weapon's view model (with its arms, played by activity) or its world model.</summary>
internal sealed class WeaponPartLoader( WeaponDefinition weapon, bool viewModel ) : EntityPrefabLoader
{
	protected override string Category => viewModel ? "view model prefab" : "world model prefab";

	protected override PrefabFile Build()
	{
		var path = viewModel ? weapon.Script.ViewModel : weapon.Script.WorldModel;
		var model = LoadModel( path ) ?? throw new InvalidOperationException( $"{path} didn't load" );
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			var root = new GameObject( true, weapon.Id + (viewModel ? "_vm" : "_wm") );
			var part = root.AddComponent<EyeViewModel>();
			var child = new GameObject( root, true, viewModel ? "viewmodel" : "worldmodel" );
			var renderer = AddRenderer( child, model );
			renderer.CreateAttachments = true;
			part.Renderer = renderer;
			part.MuzzleAttachment = model.Attachments?.All?.FirstOrDefault( a => a.Name.Equals( "muzzle", StringComparison.OrdinalIgnoreCase ) )?.Name
				?? model.Attachments?.All?.FirstOrDefault( a => a.Name.Contains( "muzzle", StringComparison.OrdinalIgnoreCase ) )?.Name;

			if ( viewModel )
			{
				renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
				var table = SequenceTable.Read( Host, path );
				part.IdleSequence = table.First( "ACT_VM_IDLE" )?.Name;
				part.DrawSequence = table.First( "ACT_VM_DRAW" )?.Name;
				part.FireSequences = Names( table.ByActivity( "ACT_VM_PRIMARYATTACK" ) );
				part.DryFireSequence = table.First( "ACT_VM_DRYFIRE" )?.Name;
				part.ReloadSequence = table.First( "ACT_VM_RELOAD" )?.Name;
				part.HitSequences = Names( table.ByActivity( "ACT_VM_HITCENTER" ).Concat( table.ByActivity( "ACT_VM_HITLEFT" ) ).Concat( table.ByActivity( "ACT_VM_HITRIGHT" ) ) );
				part.MissSequences = Names( table.ByActivity( "ACT_VM_MISSCENTER" ).Concat( table.ByActivity( "ACT_VM_MISSLEFT" ) ).Concat( table.ByActivity( "ACT_VM_MISSRIGHT" ) ) );
				part.RecoilSequences = new[] { "ACT_VM_RECOIL1", "ACT_VM_RECOIL2", "ACT_VM_RECOIL3" }.Select( a => table.First( a )?.Name ).Where( n => n is not null ).ToList();
				part.AltFireSequence = table.First( "ACT_VM_SECONDARYATTACK" )?.Name;
				part.BlockSequence = table.First( "ACT_VM_PARADECENTER1" )?.Name;
				part.ChargeSequence = table.First( "ACT_VM_CHARGE_MELEE" )?.Name;
				if ( part.ChargeSequence is not null )
					part.PowerSequences = new[] { "ACT_VM_POWERHIT", "ACT_VM_POWERHITL", "ACT_VM_POWERHITR", "ACT_VM_POWERHITUP" }.Select( a => table.First( a )?.Name ).ToList();
				part.CrouchBlockSequence = table.First( "ACT_VM_CROUCH_PARADE" )?.Name;
				// A second muzzle marks a gun in each hand: its secondary attack is the left gun, ACT_VM_AUTO both.
				if ( model.Attachments?.All?.FirstOrDefault( a => a.Name.Equals( "muzzledual", StringComparison.OrdinalIgnoreCase ) ) is { } dual )
				{
					part.OffhandMuzzleAttachment = dual.Name;
					part.OffhandFireSequence = part.AltFireSequence;
					part.BothFireSequence = table.First( "ACT_VM_AUTO" )?.Name;
					part.AltFireSequence = null;
				}
				part.AutoplayTracks = SequenceTable.AutoplayTracks( Host, path );
				// The layers move bone objects (see EyeViewModel.ApplyAutoplay).
				if ( part.AutoplayTracks is { Count: > 0 } ) renderer.CreateBoneObjects = true;

				// Sight levels in the order WeaponPrefabLoader.SightZoom gives them; E.Y.E.'s models name them alike.
				foreach ( var (raise, idle, fire) in new[] { ("idletoiron", "ironidle", "ironattack"), ("draw_z1", "z1idle", "z1attack"), ("draw_z2", "z2idle", "z2attack") } )
				{
					if ( table.Named( idle ) is null ) continue;
					part.AimInSequences.Add( table.Named( raise )?.Name ?? "" );
					part.AimIdleSequences.Add( table.Named( idle ).Name );
					part.AimFireSequences.Add( table.Named( fire )?.Name ?? "" );
				}
				// The labels say which way these go (idletolow ends lowered); their activities are swapped in the models.
				part.LowerSequence = table.Named( "idletolow" )?.Name;
				part.LoweredIdleSequence = table.Named( "lowidle" )?.Name;
				part.RaiseSequence = table.Named( "lowtoidle" )?.Name;

				foreach ( var sequence in table.Where( s => s.Sounds is { Count: > 0 } ) )
					foreach ( var (cycle, name) in sequence.Sounds )
						if ( Sound( name ) is { } sound )
							part.SoundCues.Add( new EyeSoundCue { Sequence = sequence.Name, Cycle = cycle, Sound = sound } );
				// Casings leave by the sequences' own events, not with every shot as the engine's brass does.
				part.EjectBrass = null;
				AddCasings( part, model, table );
				if ( part.IdleSequence is not null )
				{
					renderer.Sequence.Name = part.IdleSequence;
					renderer.Sequence.Looping = true;
				}
				// What a launcher fires is seen in flight: no bullet tracer.
				if ( WeaponStats.Find( weapon.Script.ClassName )?.Projectile is not null ) part.TracerEffect = null;
				(part.ViewScale, part.WideViewScale) = ViewScale( path, part.IdleSequence );
				child.LocalScale = part.ViewScale;
			}
			else
			{
				part.EjectBrass = null;
				part.TracerEffect = null;
			}
		}
		return builder.Create();
	}

	/// <summary>Source throws casings from a view model's second attachment: "1" on every E.Y.E. gun that ejects, "1dual" for a left gun.</summary>
	void AddCasings( EyeViewModel part, Model model, List<SequenceInfo> table )
	{
		var kinds = new Dictionary<int, (Model Model, SoundEvent Bounce)>();
		foreach ( var sequence in table )
			foreach ( var (cycle, type, offhand) in sequence.Casings ?? [] )
			{
				var port = offhand ? "1dual" : "1";
				if ( model.Attachments?.All?.Any( a => a.Name == port ) != true ) continue;
				if ( !kinds.TryGetValue( type, out var kind ) )
				{
					var file = type switch { 1 => "rifleshell", 2 => "shotgun_shell", _ => "shell" };
					kinds[type] = kind = (LoadModel( $"models/weapons/{file}.mdl" ), Sound( type == 2 ? "Bounce.ShotgunShell" : "Bounce.Shell" ));
				}
				if ( kind.Model is null ) continue;
				part.CasingCues.Add( new EyeCasingCue { Sequence = sequence.Name, Cycle = cycle, Attachment = port, Model = kind.Model, Bounce = kind.Bounce } );
			}
	}

	/// <summary>How far in front of the camera the scaled view model's muzzle sits in its idle pose (mount default).</summary>
	const float ViewReach = 11.5f;

	/// <summary>The closest the scaled view model's visible geometry comes to the camera, kept clear of its near plane.</summary>
	const float ViewNearest = 1.2f;

	/// <summary>
	/// The scale a view model is drawn at, toward the camera it sits on. Scaling toward the eye leaves the picture
	/// unchanged, and the long E.Y.E. guns reach 30 to 60 units out: past the Sandbox flashlight, which shines from
	/// 16 units in front of the eyes and lit their barrels up. Scaled, the muzzle sits behind the light. The idle
	/// pose's muzzle (else the furthest vertex, for blades) decides it, with room for sequences that reach further.
	/// Returns the scale for fields of view up to 100 degrees across, and the one for 120 (no nearer than the first).
	/// </summary>
	(float Scale, float Wide) ViewScale( string file, string idle )
	{
		var points = ModelLoader.DrawnPoints( Host, file, idle );
		if ( points is null || Host.Content.Read( file ) is not { } bytes ) return (1, 1);
		var mdl = MdlFile.Read( bytes );
		var pose = ModelAnimations.FirstFrame( Host, file, mdl, idle );
		float reach = pose is null ? 0 : mdl.Attachments
			.Where( a => a.Name.StartsWith( "muzzle", StringComparison.OrdinalIgnoreCase ) && a.Bone >= 0 && a.Bone < pose.Length )
			.Select( a => pose[a.Bone].PointToWorld( a.Position ).x ).DefaultIfEmpty( 0 ).Max();
		if ( reach <= 0 ) reach = points.Max( p => p.x );
		if ( reach <= ViewReach ) return (1, 1);
		// Nearest geometry in view across a field of view at 16:9: 100 degrees (Sandbox's default is 90), and 120.
		float Fit( float tanAcross, float tanUp )
		{
			var nearest = points.Where( p => p.x > 0.01f && MathF.Abs( p.y ) < p.x * tanAcross && MathF.Abs( p.z ) < p.x * tanUp )
				.Select( p => p.x ).DefaultIfEmpty( ViewNearest ).Min();
			return Math.Clamp( ViewReach / reach, Math.Min( 1, ViewNearest / nearest ), 1 );
		}
		float scale = Fit( 1.2f, 0.7f );
		return (scale, Math.Max( scale, Fit( 1.732f, 0.974f ) ));
	}
}

/// <summary>
/// Builds entities/npcs/{class}.prefab: the engine's combat NPC with E.Y.E.'s model, sequences, sounds and
/// weapons. Characters are armed with one of the weapons the FGD lists for their class; creatures attack with
/// their own melee.
/// </summary>
internal sealed class NpcPrefabLoader( NpcDefinition npc ) : EntityPrefabLoader
{
	protected override string Category => "npc prefab";

	static readonly BBox HumanHull = new( new Vector3( -13, -13, 0 ), new Vector3( 13, 13, 72 ) );
	const float MaxNpcSpeed = 320f;

	/// <summary>
	/// The box an NPC stands and moves in. A model's own hull is the extent of its reference pose, arms, gun and soles
	/// included: off-centre, and reaching below the origin, it would hold the NPC up off the floor. Source gives each
	/// class one of a few boxes centred on its origin instead; people get about their size, creatures their width.
	/// </summary>
	static BBox StandingHull( BBox hull )
	{
		bool person = hull.Size.z is > 66 and < 112;
		float width = person ? 32f : Math.Clamp( Math.Min( hull.Size.x, hull.Size.y ), 16f, 128f );
		return new BBox( new Vector3( -width / 2, -width / 2, 0 ), new Vector3( width / 2, width / 2, Math.Max( hull.Maxs.z, 24f ) ) );
	}

	protected override PrefabFile Build()
	{
		var model = LoadModel( npc.Model ) ?? throw new InvalidOperationException( $"{npc.Model} didn't load" );
		var mdl = MdlFile.Read( Host.Content.Read( npc.Model ) );
		var table = SequenceTable.Read( Host, npc.Model );
		if ( table.First( "ACT_IDLE" ) is null ) throw new InvalidOperationException( $"{npc.Model} has no idle sequence" );

		var hull = mdl.Hull.Size.x > 4 && mdl.Hull.Size.z > 8 ? mdl.Hull : HumanHull;
		var standing = StandingHull( hull );
		var walk = table.First( "ACT_WALK" );
		var run = table.First( "ACT_RUN" );
		// Ground speeds as Source works them out (the cycle's extracted motion over its duration), kept within what
		// the navigation can steer: the Kraaknagul and the Deus Ex Machina are authored at 400 and 600 units/s.
		float walkSpeed = Math.Clamp( walk?.MoveSpeed is > 5 ? walk.MoveSpeed : 85f, 40f, MaxNpcSpeed );
		float runSpeed = Math.Clamp( run?.MoveSpeed is > 5 ? run.MoveSpeed : Math.Max( walkSpeed * 2.2f, 190f ), walkSpeed, MaxNpcSpeed );
		float walkCycle = walk?.MoveSpeed is > 5 ? walk.MoveSpeed : walkSpeed;
		float runCycle = run?.MoveSpeed is > 5 ? run.MoveSpeed : runSpeed;
		var shortName = EntityResources.ShortName( npc.Id );

		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", npc.Title )
			.WithMetadata( "Group", "E.Y.E." )
			.WithMetadata( "Description", $"{npc.Title} from E.Y.E.: Divine Cybermancy ({npc.Class.Name})." )
			.WithMetadata( "PreviewModel", MountPath( npc.Model + ".vmdl" ) )
			.WithMetadata( "PreviewSequence", table.First( "ACT_IDLE" ).Name );

		using ( builder.Scope() )
		{
			var root = new GameObject( true, npc.Id );
			root.Tags.Add( "npc" );

			var agent = root.AddComponent<NavMeshAgent>();
			agent.Radius = Math.Max( 8f, standing.Size.x * 0.5f );
			agent.Height = standing.Size.z;
			agent.MaxSpeed = runSpeed;
			agent.UpdateRotation = false;

			var body = new GameObject( root, true, "model" );
			var renderer = AddRenderer( body, model );
			renderer.CreateBoneObjects = true;
			renderer.Sequence.Name = table.First( "ACT_IDLE" ).Name;
			renderer.Sequence.Looping = true;
			AddThumbnailCamera( root, ModelLoader.DrawnPoints( Host, npc.Model, renderer.Sequence.Name ) ?? model.Bounds.Corners );

			var self = root.AddComponent<EyeNpc>();
			self.DisplayName = npc.Title;
			self.Faction = npc.Crew;
			self.ClassName = npc.Class.Name.ToLowerInvariant();
			self.Renderer = renderer;
			self.EyeHeight = mdl.EyePosition.z > 8 ? mdl.EyePosition.z : hull.Size.z * 0.9f;
			self.Health = Host.Skill.TryGetValue( $"sk_{shortName}_health", out var health ) && health > 0 ? health : 100f;
			self.IdleBehaviour = BaseCombatNpc.IdleBehaviours.Patrol;
			self.PainSound = Sound( npc.SoundPrefix + ".Pain" );
			self.DeathSound = Sound( npc.SoundPrefix + ".Die" );
			self.AlertSound = Sound( npc.SoundPrefix + ".AlertNear" ) ?? Sound( npc.SoundPrefix + ".Alert" );
			self.IdleSound = Sound( npc.SoundPrefix + ".Idle" );
			// Only weapons whose world model fits this skeleton: they're authored around a hand bone of their holder.
			var bones = new HashSet<string>( mdl.Bones.Select( b => b.Name ), StringComparer.OrdinalIgnoreCase );
			foreach ( var weapon in npc.Weapons )
				if ( Host.Weapons.TryGetValue( weapon, out var definition ) && HandBone( definition ) is { } hand && bones.Contains( hand ) )
					self.WeaponChoices.Add( GameObject.GetPrefab( MountPath( definition.PrefabPath ) ) );

			var navigation = root.AddComponent<NavigationLayer>();
			navigation.WalkSpeed = walkSpeed;
			navigation.RunSpeed = runSpeed;
			root.GetOrAddComponent<AnimationLayer>();
			var senses = root.AddComponent<SensesLayer>();
			senses.SightRange = 4096;
			senses.HearingRange = 1500;

			var rigidbody = root.AddComponent<Rigidbody>();
			rigidbody.MotionEnabled = false;
			rigidbody.Locking = new PhysicsLock { Pitch = true, Roll = true };
			rigidbody.MassOverride = 90;

			var animator = root.AddComponent<EyeNpcAnimator>();
			animator.Renderer = renderer;
			animator.WalkCycleSpeed = walkCycle;
			animator.RunCycleSpeed = runCycle;
			animator.Activities = table.Where( s => s.Activity.Length > 0 )
				.GroupBy( s => s.Activity, StringComparer.OrdinalIgnoreCase )
				.Select( g => $"{g.Key.ToUpperInvariant()}={string.Join( ",", g.Select( s => s.Name ) )}" ).ToList();

			// The hull keeps the NPC solid. With hitboxes, bullets go through it to them, which tell the hit where it
			// landed: it's tagged "playercontroller", which the Sandbox game's guns shoot past, as on its own NPCs.
			// Without hitboxes the hull is what gets shot.
			var hullObject = new GameObject( root, true, "collider" );
			var collider = hullObject.AddComponent<BoxCollider>();
			collider.Center = standing.Center;
			collider.Scale = standing.Size;
			if ( mdl.Hitboxes.Count > 0 )
			{
				hullObject.Tags.Add( "playercontroller" );
				var hitboxes = body.AddComponent<ModelHitboxes>();
				hitboxes.Renderer = renderer;
				hitboxes.Target = root;
			}

			// Creatures, and characters the FGD gives no weapon we have, fight with their own melee.
			if ( self.WeaponChoices.Count == 0 && table.First( "ACT_MELEE_ATTACK1" ) is not null )
			{
				var claws = new GameObject( root, true, "melee" );
				var natural = claws.AddComponent<EyeWeapon>();
				natural.DisplayName = npc.Title;
				natural.PrimaryMelee = true;
				natural.UsesAmmo = false;
				natural.CanBeDropped = false;
				natural.UsableByNpcs = true;
				natural.MeleeRange = Math.Max( 72f, hull.Size.x * 0.5f + 56f );
				natural.MeleeDamage = 20f;
				natural.MeleeDelay = Math.Clamp( table.First( "ACT_MELEE_ATTACK1" ).Duration, 0.5f, 2f );
				natural.MeleeSound = Sound( npc.SoundPrefix + ".Attack" );
				natural.Npc = new BaseCombatWeapon.NpcUsage { MinRange = 0, MaxRange = natural.MeleeRange, BurstMin = 1, BurstMax = 1, RestMin = 0.3f, RestMax = 0.8f };
				self.Weapon = natural;
			}
		}
		return builder.Create();
	}

	string HandBone( WeaponDefinition weapon )
	{
		var bytes = Host.Content.Read( weapon.Script.WorldModel );
		if ( bytes is null ) return null;
		var world = MdlFile.Read( bytes );
		return world.Bones.Count > 0 ? world.Bones[0].Name : null;
	}
}
