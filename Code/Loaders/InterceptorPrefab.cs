using System;
using EyeMount.Entities;

namespace EyeMount.Loaders;

/// <summary>
/// The interceptor to spawn (mount://eye/entities/npcs/npc_interceptor.prefab): the FGD's npc_interceptor model with
/// its collision, the game's attack-helicopter sounds (rotor loop, gun loop and its tail, crash) and
/// <see cref="EyeInterceptor"/> to fly and fight without a map route. The engine's ground NPCs can't fly, so it
/// isn't built by <see cref="NpcPrefabLoader"/>.
/// </summary>
internal sealed class InterceptorPrefabLoader( string title, string model ) : EntityPrefabLoader
{
	public const string ClassName = "npc_interceptor";
	public const string PrefabPath = $"entities/npcs/{ClassName}.prefab";

	protected override string Category => "interceptor prefab";

	protected override PrefabFile Build()
	{
		var mesh = LoadModel( model ) ?? throw new InvalidOperationException( $"{model} didn't load" );
		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", title )
			.WithMetadata( "Group", "E.Y.E." )
			.WithMetadata( "Description", $"{title} from E.Y.E.: Divine Cybermancy ({ClassName}). Circles the nearest player and strafes them." )
			.WithMetadata( "PreviewModel", MountPath( model + ".vmdl" ) );
		using ( builder.Scope() )
		{
			var root = new GameObject( true, ClassName );
			root.Tags.Add( "npc" );
			var renderer = AddRenderer( root, mesh );
			if ( mesh.AnimationNames.Contains( "idle" ) ) renderer.Sequence.Name = "idle";
			AddThumbnailCamera( root, ModelLoader.DrawnPoints( Host, model, mesh.AnimationNames.Contains( "idle" ) ? "idle" : null ) ?? mesh.Bounds.Corners );
			if ( mesh.Physics is not null ) root.AddComponent<ModelCollider>().Model = mesh;
			else
			{
				var box = root.AddComponent<BoxCollider>();
				box.Center = mesh.Bounds.Center;
				box.Scale = mesh.Bounds.Size;
			}
			// Flown by moving it; the body only takes over once it's shot down.
			var body = root.AddComponent<Rigidbody>();
			body.MotionEnabled = false;
			body.Gravity = false;

			var rotor = root.AddComponent<SoundPointComponent>();
			rotor.SoundEvent = Sound( "NPC_AttackHelicopter.Rotors" );
			rotor.PlayOnStart = rotor.SoundEvent is not null;

			var ship = root.AddComponent<EyeInterceptor>();
			ship.FireSound = Sound( "NPC_AttackHelicopter.FireGun" );
			ship.FireEndSound = Sound( "NPC_AttackHelicopter.ChargeDownGun" );
			ship.CrashSound = Sound( "NPC_AttackHelicopter.Crash" );
			root.NetworkMode = NetworkMode.Object;
		}
		return builder.Create();
	}
}
