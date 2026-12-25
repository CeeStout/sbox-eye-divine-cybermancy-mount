using System;
using EyeMount.Content;
using EyeMount.Formats.Fgd;
using EyeMount.Formats.KeyValues;
using EyeMount.Formats.Mdl;
using EyeMount.Formats.Scripts;

namespace EyeMount.Loaders;

/// <summary>An E.Y.E. weapon as the mount builds it: its script, display name and where its prefabs go.</summary>
internal sealed record WeaponDefinition( WeaponScript Script, string Title, bool PlayerUsable )
{
	public string Id => Script.ClassName.ToLowerInvariant();
	public string PrefabPath => $"entities/weapons/{Id}.prefab";
	public string ViewModelPrefabPath => $"entities/parts/{Id}_vm.prefab";
	public string WorldModelPrefabPath => $"entities/parts/{Id}_wm.prefab";
}

/// <summary>An E.Y.E. NPC class from the game's FGD, with the model and crew the mount gives it.</summary>
internal sealed record NpcDefinition( FgdClass Class, string Title, string Model, string Crew, string SoundPrefix, List<string> Weapons )
{
	public string Id => Class.Name.ToLowerInvariant();
	public string PrefabPath => $"entities/npcs/{Id}.prefab";
}

/// <summary>
/// Registers E.Y.E.'s weapons and NPCs as spawnable entity prefabs, tagged "weapon" and "npc" the way games
/// such as the sandbox list mounted entities (mount://eye/entities/weapons/weapon_bk444.prefab,
/// mount://eye/entities/npcs/npc_culter_s.prefab). Weapons come from the game's weapon scripts, NPCs from the
/// NPC classes in its FGD (modding/eye.fgd), which also names them, their models and the weapons each can carry.
/// Only files and text are read here; models are read when a prefab is first built.
/// </summary>
internal static class EntityResources
{
	const string WeaponManifest = "scripts/weapon_manifest.txt";
	public const string FgdPath = "modding/eye.fgd";

	/// <summary>Animation prefixes of scripts that aren't weapons to hold: the cubemap tool, the medkit and grenades.</summary>
	static readonly HashSet<string> NotWeapons = new( StringComparer.OrdinalIgnoreCase ) { "envballs", "MedKit", "grenade" };

	public static void Register( EyeGameMount mount, MountContext context, GameContent content, Dictionary<string, int> counts )
	{
		void Count( string category ) => counts[category] = counts.GetValueOrDefault( category ) + 1;

		mount.Fgd = ReadFgd( mount );
		mount.Skill = ReadSkill( content );

		var weapons = new Dictionary<string, WeaponDefinition>( StringComparer.OrdinalIgnoreCase );
		WeaponScript medkit = null;
		foreach ( var (file, className) in WeaponFiles( content ) )
		{
			WeaponScript script;
			try
			{
				script = WeaponScript.Parse( className, content.ReadText( file ) );
			}
			catch ( Exception e )
			{
				mount.Report.Fail<object>( "weapon script", file, e.Message, null );
				continue;
			}
			if ( script.AnimPrefix.Equals( "MedKit", StringComparison.OrdinalIgnoreCase ) && script.WorldModel is not null && HasModel( content, script.WorldModel ) )
				medkit = script;
			if ( NotWeapons.Contains( script.AnimPrefix ) || script.WorldModel is null || !HasModel( content, script.WorldModel ) )
			{
				Count( "weapon scripts skipped" );
				continue;
			}
			// A weapon whose "view model" is a character (the Deus Ex Machina's gun) is only for NPCs.
			bool playerUsable = script.ViewModel is not null && script.ViewModel.StartsWith( "models/weapons/v_", StringComparison.Ordinal )
				&& HasModel( content, script.ViewModel );
			weapons[script.ClassName] = new WeaponDefinition( script, WeaponTitle( mount.Fgd, script.ClassName ), playerUsable );
		}
		mount.Weapons = weapons;

		foreach ( var weapon in weapons.Values )
		{
			var loader = new WeaponPrefabLoader( weapon );
			if ( weapon.PlayerUsable ) loader.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, weapon.PrefabPath, loader );
			if ( weapon.PlayerUsable )
				context.Add( ResourceType.PrefabFile, weapon.ViewModelPrefabPath, new WeaponPartLoader( weapon, viewModel: true ) { Flags = ResourceFlags.DeveloperOnly } );
			context.Add( ResourceType.PrefabFile, weapon.WorldModelPrefabPath, new WeaponPartLoader( weapon, viewModel: false ) { Flags = ResourceFlags.DeveloperOnly } );
			Count( weapon.PlayerUsable ? "weapons" : "npc weapons" );
		}
		// Reserve ammo for the guns players carry; NPCs hold an endless reserve (the engine's BaseNpcInventory).
		foreach ( var ammo in AmmoTypes.Build( weapons.Values.Where( w => w.PlayerUsable ) ).Values )
		{
			context.Add( ResourceType.GameResource, ammo.Path, new AmmoLoader( ammo ) );
			Count( "ammo types" );
			if ( !HasModel( content, AmmoPickupLoader.BoxModel ) ) continue;
			var pickup = new AmmoPickupLoader( ammo );
			pickup.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, ammo.PickupPath, pickup );
			Count( "ammo pickups" );
		}
		// The medkit is a weapon in the game; here it's a health pickup.
		if ( medkit is not null )
		{
			var loader = new MedikitPrefabLoader( medkit.WorldModel, medkit.Sound( "special2" ) );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, MedikitPrefabLoader.PrefabPath, loader );
			Count( "health pickups" );
		}

		if ( mount.Fgd is null ) return;
		var npcs = new List<NpcDefinition>();
		foreach ( var entity in mount.Fgd.Classes.Values )
		{
			if ( !entity.Kind.Equals( "NPCClass", StringComparison.OrdinalIgnoreCase ) || !entity.Name.StartsWith( "npc_", StringComparison.OrdinalIgnoreCase ) ) continue;
			var model = NpcModel( mount.Fgd, entity, content );
			if ( model is null ) continue;
			// The interceptor flies, which the engine's ground NPCs can't: it gets its own prefab and component.
			if ( mount.Fgd.Lineage( entity ).Any( c => c.Name.Equals( "BaseHelicopter", StringComparison.OrdinalIgnoreCase ) ) )
			{
				if ( !entity.Name.Equals( InterceptorPrefabLoader.ClassName, StringComparison.OrdinalIgnoreCase ) ) continue;
				var flier = new InterceptorPrefabLoader( NpcTitle( entity ), model );
				flier.Tags.Add( "npc" );
				context.Add( ResourceType.PrefabFile, InterceptorPrefabLoader.PrefabPath, flier );
				Count( "npcs" );
				continue;
			}

			var shortName = ShortName( entity.Name );
			var crew = Crew( shortName );
			var weaponChoices = mount.Fgd.Property( entity, "additionalequipment" )?.Choices
				.Select( c => c.Value ).Where( v => weapons.ContainsKey( v ) ).Distinct( StringComparer.OrdinalIgnoreCase ).ToList() ?? [];
			var definition = new NpcDefinition( entity, NpcTitle( entity ), model, crew, SoundPrefix( mount, shortName, crew ), weaponChoices );
			npcs.Add( definition );
			var loader = new NpcPrefabLoader( definition );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, definition.PrefabPath, loader );
			Count( "npcs" );
		}
		mount.Npcs = npcs;
	}

	static FgdFile ReadFgd( EyeGameMount mount )
	{
		try
		{
			var fs = mount.FileSystem;
			if ( fs is null || !fs.FileExists( FgdPath ) ) return null;
			return FgdFile.Parse( fs.ReadAllText( FgdPath ) );
		}
		catch ( Exception e )
		{
			mount.Report.Fail<object>( "fgd", FgdPath, e.Message, null );
			return null;
		}
	}

	/// <summary>The sk_ convars of cfg/skill.cfg. E.Y.E. sets only a few (Manduco health, creature slash damage).</summary>
	static Dictionary<string, float> ReadSkill( GameContent content )
	{
		var values = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );
		var text = content.Exists( "cfg/skill.cfg" ) ? content.ReadText( "cfg/skill.cfg" ) : null;
		if ( text is null ) return values;
		foreach ( var raw in text.Split( '\n' ) )
		{
			var line = raw.Split( "//" )[0].Trim();
			var parts = line.Split( (char[])[' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries );
			if ( parts.Length == 2 && float.TryParse( parts[1].Trim().Trim( '"' ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v ) )
				values[parts[0]] = v;
		}
		return values;
	}

	/// <summary>The weapon scripts the game loads, with each class name as the manifest spells it ("weapon_dual_BK13").</summary>
	static IEnumerable<(string Path, string ClassName)> WeaponFiles( GameContent content )
	{
		if ( content.Exists( WeaponManifest ) )
		{
			var manifest = KeyValue.Parse( content.ReadText( WeaponManifest ) );
			foreach ( var entry in manifest.FindAll( "file" ) )
			{
				var path = GameContent.Normalize( entry.Value ?? "" );
				if ( content.Exists( path ) ) yield return (path, System.IO.Path.GetFileNameWithoutExtension( entry.Value.Trim() ));
			}
			yield break;
		}
		foreach ( var path in content.Files.Where( f => f.StartsWith( "scripts/weapon_", StringComparison.Ordinal ) && f.EndsWith( ".txt", StringComparison.Ordinal )
			&& !f.EndsWith( "_manifest.txt", StringComparison.Ordinal ) ) )
			yield return (path, System.IO.Path.GetFileNameWithoutExtension( path ));
	}

	static bool HasModel( GameContent content, string path ) =>
		content.Exists( GameContent.Normalize( path ) ) && content.Exists( GameContent.Normalize( path )[..^4] + ".vvd" );

	/// <summary>"npc_culter_s" is "culter", "npc_kraak" is "kraak".</summary>
	internal static string ShortName( string className )
	{
		var name = className.ToLowerInvariant();
		if ( name.StartsWith( "npc_" ) ) name = name[4..];
		if ( name.EndsWith( "_s" ) ) name = name[..^2];
		return name;
	}

	/// <summary>
	/// The FGD's studio() helper is only Hammer's preview: the kraak's shows the carnophage. A model named for the
	/// class wins, then the class's default "model" keyvalue, then the preview.
	/// </summary>
	static string NpcModel( FgdFile fgd, FgdClass entity, GameContent content )
	{
		var shortName = ShortName( entity.Name );
		foreach ( var folder in new[] { "meta", "eye", "federal", "bandits", "animals" } )
		{
			var named = $"models/{folder}/{shortName}.mdl";
			if ( HasModel( content, named ) ) return named;
		}
		foreach ( var candidate in new[] { fgd.Property( entity, "model" )?.Default, entity.Helper( "studio" ) } )
		{
			if ( string.IsNullOrWhiteSpace( candidate ) ) continue;
			var path = GameContent.Normalize( candidate.Trim( '"' ) );
			if ( HasModel( content, path ) ) return path;
		}
		return null;
	}

	/// <summary>The crews from the FGD's sections: Streum creatures, Federals, Bandits and the two Secreta factions.</summary>
	static string Crew( string shortName ) => shortName switch
	{
		"culter" => "eye_culter",
		"jian" => "eye_jian",
		"cop" or "fs" or "military" or "scrab" => "eye_federal",
		"punk" => "eye_bandit",
		_ => "eye_streum",
	};

	/// <summary>The NPC sound script set: NPC_Culter.Pain and so on; federal troops share NPC_Federal, bandits NPC_Narco.</summary>
	static string SoundPrefix( EyeGameMount mount, string shortName, string crew )
	{
		var sounds = mount.SoundScripts?.Sounds;
		if ( sounds is null ) return null;
		var own = "NPC_" + char.ToUpperInvariant( shortName[0] ) + shortName[1..];
		if ( sounds.ContainsKey( own + ".Pain" ) || sounds.ContainsKey( own + ".Die" ) ) return own;
		var shared = crew switch { "eye_federal" => "NPC_Federal", "eye_bandit" => "NPC_Narco", _ => null };
		return shared is not null && sounds.ContainsKey( shared + ".Pain" ) ? shared : null;
	}

	/// <summary>"A Culter Warrior" is "Culter Warrior".</summary>
	static string NpcTitle( FgdClass entity )
	{
		var title = entity.Description?.Trim();
		if ( string.IsNullOrEmpty( title ) ) return Pretty( ShortName( entity.Name ) );
		foreach ( var article in new[] { "A ", "An " } )
			if ( title.StartsWith( article, StringComparison.Ordinal ) ) title = title[article.Length..];
		return char.ToUpperInvariant( title[0] ) + title[1..];
	}

	/// <summary>The FGD's name for the weapon ("444 Bear Killer"), or for the weapon it extends ("444 Bear Killer Katana").</summary>
	static string WeaponTitle( FgdFile fgd, string className )
	{
		// The game's own adverts and players call it by its full name; the FGD leaves the number out.
		if ( className.Equals( "weapon_CROON_HS", StringComparison.OrdinalIgnoreCase ) ) return "CROON HS-10";
		if ( fgd?.Get( className ) is { Description: { Length: > 0 } exact } ) return exact.Trim();
		if ( fgd is not null )
		{
			var best = fgd.Classes.Values
				.Where( c => c.Name.StartsWith( "weapon_", StringComparison.OrdinalIgnoreCase ) && !string.IsNullOrWhiteSpace( c.Description )
					&& className.StartsWith( c.Name + "_", StringComparison.OrdinalIgnoreCase ) )
				.OrderByDescending( c => c.Name.Length ).FirstOrDefault();
			if ( best is not null ) return $"{best.Description.Trim()} {Pretty( className[(best.Name.Length + 1)..] )}";
		}
		return Pretty( className.StartsWith( "weapon_", StringComparison.OrdinalIgnoreCase ) ? className[7..] : className );
	}

	/// <summary>"dual_BK13" is "Dual BK13", "KATANA" is "Katana".</summary>
	static string Pretty( string name ) => string.Join( ' ', name.Split( '_', StringSplitOptions.RemoveEmptyEntries ).Select( w =>
		w.Any( char.IsDigit ) || (w.Length <= 3 && w.All( char.IsUpper )) ? w : char.ToUpperInvariant( w[0] ) + w[1..].ToLowerInvariant() ) );
}

/// <summary>A sequence of a model or one of its $includemodel files, with the facts entity prefabs need.</summary>
internal sealed record SequenceInfo( string Name, string Activity, float Duration, float MoveSpeed, bool Looping,
	List<(float Cycle, string Sound)> Sounds = null, List<(float Cycle, int Type, bool Offhand)> Casings = null )
{
	/// <summary>
	/// The casings a sequence throws out: event 6001 (Source's EJECTBRASS1), whose option is the kind (0 pistol,
	/// 1 rifle, 2 shotgun). The dual BK13's left gun has 5091 where its right one has 6001, taken to be the same.
	/// </summary>
	public static List<(float Cycle, int Type, bool Offhand)> CasingEvents( MdlSequence sequence ) =>
		sequence.Events?.Where( e => e.Id is 6001 or 5091 )
			.Select( e => (Math.Clamp( e.Cycle, 0, 1 ), int.TryParse( e.Options, out int type ) ? type : 0, e.Id == 5091) ).ToList() ?? [];

	/// <summary>The sound script entries a sequence plays as it runs: AE_CL_PLAYSOUND, or the older event 5004, by name.</summary>
	public static List<(float Cycle, string Sound)> SoundEvents( MdlSequence sequence ) =>
		sequence.Events?.Where( e => e.Name?.Equals( "AE_CL_PLAYSOUND", StringComparison.OrdinalIgnoreCase ) == true || e.Id == 5004 )
			.Where( e => !string.IsNullOrWhiteSpace( e.Options ) )
			.Select( e => (Math.Clamp( e.Cycle, 0, 1 ), e.Options.Trim()) ).ToList() ?? [];
}

internal static class SequenceTable
{
	/// <summary>
	/// The model's own autoplay delta sequences (STUDIO_AUTOPLAY | STUDIO_DELTA, which Source layers onto every
	/// sequence, such as E.Y.E.'s animated sight reticles) as tracks for the bones they move.
	/// </summary>
	public static List<Entities.EyeBoneTrack> AutoplayTracks( EyeGameMount mount, string path )
	{
		var tracks = new List<Entities.EyeBoneTrack>();
		var bytes = mount.Content.Read( path );
		if ( bytes is null ) return tracks;
		var mdl = MdlFile.Read( bytes );
		byte[] ani = null;
		foreach ( var sequence in mdl.Sequences )
		{
			if ( (sequence.Flags & MdlFile.StudioAutoplay) == 0 || sequence.Animations.Length == 0 ) continue;
			var desc = mdl.Animations[sequence.Animations[0]];
			if ( (desc.Flags & MdlFile.StudioDelta) == 0 ) continue;
			if ( ani is null && mdl.AnimBlocks.Count > 0 ) ani = mount.Content.Read( mdl.AnimBlockName ?? path[..^4] + ".ani" ) ?? mount.Content.Read( path[..^4] + ".ani" );
			Transform[][] frames;
			try { frames = AnimationDecoder.Decode( mdl, desc, ani ); }
			catch ( Exception e )
			{
				mount.Report.Fail<object>( "animation", $"{path}:{sequence.Name}", e.Message, null );
				continue;
			}
			if ( frames.Length == 0 ) continue;
			for ( int b = 0; b < mdl.Bones.Count; b++ )
			{
				bool moves = false, turns = false;
				foreach ( var frame in frames )
				{
					if ( b >= frame.Length ) break;
					moves |= frame[b].Position.LengthSquared > 1e-6f;
					turns |= frame[b].Rotation.Angle() > 0.05f;
				}
				if ( !moves && !turns ) continue;
				tracks.Add( new Entities.EyeBoneTrack
				{
					Bone = mdl.Bones[b].Name,
					Fps = desc.Fps > 0 ? desc.Fps : 30,
					Offsets = frames.Select( f => b < f.Length ? f[b].Position : Vector3.Zero ).ToList(),
					Rotations = turns ? frames.Select( f => b < f.Length ? f[b].Rotation : Rotation.Identity ).ToList() : [],
				} );
			}
		}
		return tracks;
	}

	/// <summary>
	/// The sequences an s&amp;box model converted from this file has, in the same order and with the same
	/// de-duplication as <see cref="ModelAnimations"/>: its own, then each include's.
	/// </summary>
	public static List<SequenceInfo> Read( EyeGameMount mount, string path )
	{
		var result = new List<SequenceInfo>();
		var bytes = mount.Content.Read( path );
		if ( bytes is null ) return result;
		var mdl = MdlFile.Read( bytes );
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		void Add( MdlFile source )
		{
			foreach ( var sequence in source.Sequences )
			{
				if ( string.IsNullOrWhiteSpace( sequence.Name ) || sequence.Animations.Length == 0 || !seen.Add( sequence.Name ) ) continue;
				int anim = MdlFile.CentreAnimation( sequence );
				result.Add( new SequenceInfo( sequence.Name, sequence.Activity ?? "", source.Duration( anim ), source.MoveSpeed( anim ),
					(sequence.Flags & MdlFile.StudioLooping) != 0, SequenceInfo.SoundEvents( sequence ), SequenceInfo.CasingEvents( sequence ) ) );
			}
		}
		Add( mdl );
		foreach ( var include in mdl.IncludeModels )
		{
			var (source, _) = mount.Animations.Get( GameContent.Normalize( include ), mount.Content.Read );
			if ( source is not null ) Add( source );
		}
		return result;
	}

	public static List<SequenceInfo> ByActivity( this List<SequenceInfo> table, string activity ) =>
		table.Where( s => s.Activity.Equals( activity, StringComparison.OrdinalIgnoreCase ) ).ToList();

	public static SequenceInfo Named( this List<SequenceInfo> table, string name ) =>
		table.FirstOrDefault( s => s.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );

	public static SequenceInfo First( this List<SequenceInfo> table, params string[] activities )
	{
		foreach ( var activity in activities )
			if ( table.FirstOrDefault( s => s.Activity.Equals( activity, StringComparison.OrdinalIgnoreCase ) ) is { } found ) return found;
		return null;
	}
}
