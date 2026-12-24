using System;
using EyeMount.Entities;

namespace EyeMount.Loaders;

/// <summary>
/// A box of one ammo type to spawn: E.Y.E.'s ammo crate model with the engine's ammo pickup, which tops up the
/// player's reserve when they walk into it, and stays when that reserve is full.
/// </summary>
internal sealed class AmmoPickupLoader( AmmoDefinition ammo ) : EntityPrefabLoader
{
	public const string BoxModel = "models/items/ammobox_01.mdl";

	/// <summary>
	/// The box model has a skin per gun, each labelled by a texture named ammobox_&lt;gun&gt; (ammobox_motra,
	/// ammobox_222, ammobox_blackcrow). The material group whose label <paramref name="name"/> contains, or that
	/// contains it; null when none does.
	/// </summary>
	public static string Skin( Formats.Mdl.MdlFile mdl, string name )
	{
		name = name.ToLowerInvariant();
		var families = mdl.SkinFamilies;
		if ( families.Count < 2 ) return null;
		// Only the slots that change from skin to skin carry the label: the first family lists every texture.
		var slots = Enumerable.Range( 0, families[0].Length )
			.Where( slot => families.Any( f => slot < f.Length && f[slot] != families[0][slot] ) ).ToList();
		for ( int family = 0; family < families.Count; family++ )
		{
			foreach ( var slot in slots )
			{
				var texture = slot < families[family].Length ? families[family][slot] : -1;
				if ( texture < 0 || texture >= mdl.Textures.Count ) continue;
				var label = System.IO.Path.GetFileName( mdl.Textures[texture].Replace( '\\', '/' ) ).ToLowerInvariant();
				if ( !label.StartsWith( "ammobox_", StringComparison.Ordinal ) ) continue;
				label = label[8..];
				if ( label.Length > 0 && (name.Contains( label, StringComparison.Ordinal ) || label.Contains( name, StringComparison.Ordinal )) )
					return family == 0 ? "default" : $"skin{family}";
			}
		}
		return null;
	}

	protected override string Category => "ammo pickup prefab";

	protected override PrefabFile Build()
	{
		var model = LoadModel( BoxModel ) ?? throw new InvalidOperationException( $"{BoxModel} didn't load" );
		var type = GameResource.Load<BaseAmmoResource>( MountPath( ammo.Path ) ) ?? throw new InvalidOperationException( $"{ammo.Path} didn't load" );
		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", ammo.Title )
			.WithMetadata( "Group", "E.Y.E." )
			.WithMetadata( "Description", $"{ammo.BoxAmount} rounds of {ammo.Title} from E.Y.E.: Divine Cybermancy." )
			.WithMetadata( "PreviewModel", MountPath( BoxModel + ".vmdl" ) );
		using ( builder.Scope() )
		{
			var root = new GameObject( true, $"ammo_{ammo.Id}" );
			root.Tags.Add( "prop", "removable" );
			var renderer = root.AddComponent<ModelRenderer>();
			renderer.Model = model;
			if ( Host.Content.Read( BoxModel ) is { } bytes && Skin( Formats.Mdl.MdlFile.Read( bytes ), ammo.Id ) is { } skin )
				renderer.MaterialGroup = skin;
			var bounds = model.Bounds;
			AddThumbnailCamera( root, ModelLoader.DrawnPoints( Host, BoxModel ) ?? bounds.Corners );
			var collider = root.AddComponent<BoxCollider>();
			collider.Center = bounds.Center;
			collider.Scale = bounds.Size;
			root.AddComponent<Rigidbody>();
			// Walking into the box picks it up.
			var trigger = root.AddComponent<BoxCollider>();
			trigger.IsTrigger = true;
			trigger.Center = bounds.Center;
			trigger.Scale = bounds.Size + new Vector3( 24, 24, 16 );
			var pickup = root.AddComponent<EyeAmmoPickup>();
			pickup.DisplayName = ammo.Title;
			pickup.AmmoType = type;
			pickup.Amount = ammo.BoxAmount;
			pickup.Sound = Sound( "BaseCombatCharacter.AmmoPickup" );
			root.NetworkMode = NetworkMode.Object;
		}
		return builder.Create();
	}
}

/// <summary>
/// E.Y.E.'s Medikit to spawn: its injector model (the medkit weapon's world model) as a pickup that heals a player
/// who walks into it, playing the game's self-injection sound. The game heals through its medkit weapon; the
/// 25 health a kit restores is a mount default (the size of Half-Life 2's small health kit).
/// </summary>
internal sealed class MedikitPrefabLoader( string model, string sound ) : EntityPrefabLoader
{
	public const string PrefabPath = "entities/items/item_medikit.prefab";

	protected override string Category => "medikit prefab";

	protected override PrefabFile Build()
	{
		var mesh = LoadModel( model ) ?? throw new InvalidOperationException( $"{model} didn't load" );
		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", "Medikit" )
			.WithMetadata( "Group", "E.Y.E." )
			.WithMetadata( "Description", "A Medikit from E.Y.E.: Divine Cybermancy. Walk into it to heal 25 health." )
			.WithMetadata( "PreviewModel", MountPath( model + ".vmdl" ) );
		using ( builder.Scope() )
		{
			var root = new GameObject( true, "item_medikit" );
			root.Tags.Add( "prop", "removable" );
			root.AddComponent<ModelRenderer>().Model = mesh;
			var bounds = mesh.Bounds;
			AddThumbnailCamera( root, ModelLoader.DrawnPoints( Host, model ) ?? bounds.Corners );
			var collider = root.AddComponent<BoxCollider>();
			collider.Center = bounds.Center;
			collider.Scale = bounds.Size;
			root.AddComponent<Rigidbody>();
			var trigger = root.AddComponent<BoxCollider>();
			trigger.IsTrigger = true;
			trigger.Center = bounds.Center;
			trigger.Scale = bounds.Size + new Vector3( 24, 24, 16 );
			var pickup = root.AddComponent<EyeHealthPickup>();
			pickup.Sound = Sound( sound );
			root.NetworkMode = NetworkMode.Object;
		}
		return builder.Create();
	}
}
