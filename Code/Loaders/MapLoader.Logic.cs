using System;
using EyeMount.Entities;
using EyeMount.Formats.Bsp;

namespace EyeMount.Loaders;

internal sealed partial class MapLoader
{
	void AddPointEntity( GameObject parent, BspEntity entity )
	{
		var kind = entity.ClassName.ToLowerInvariant();
		var path = Host.Npcs.FirstOrDefault( n => n.Id == kind )?.PrefabPath;
		if ( kind == "npc_guardian_s" && path is null ) path = Host.Npcs.FirstOrDefault( n => n.Id == "npc_manduco" )?.PrefabPath;
		if ( Host.Weapons.TryGetValue( kind, out var weapon ) && weapon.PlayerUsable ) path = weapon.PrefabPath;
		if ( path is null && !EyeMapEntity.Supports( kind ) && entity.Get( "targetname" ) is null ) return;

		var go = new GameObject( parent, true, entity.Get( "targetname" ) ?? kind );
		go.WorldPosition = entity.Origin;
		go.WorldRotation = entity.Angles.ToRotation();
		var node = BindEntity( go, entity, Vector3.Zero );
		AddSpecialModel( go, entity, kind );
		if ( kind == "npc_randomise_maker" )
		{
			foreach ( var (key, id) in MakerChoices )
			{
				int weight = Math.Clamp( entity.GetInt( key ), 0, 10000 );
				if ( weight == 0 || Host.Npcs.FirstOrDefault( n => n.Id == id ) is not { } npc ) continue;
				node.Choices[$"mount://{Host.Ident}/{npc.PrefabPath}"] = weight + node.Choices.GetValueOrDefault( $"mount://{Host.Ident}/{npc.PrefabPath}" );
			}
		}
		if ( path is not null )
			node.SpawnPath = $"mount://{Host.Ident}/{path}";
	}

	static readonly (string Key, string Id)[] MakerChoices = [
		("NPCCop","npc_cop_s"), ("NPCMilitary","npc_military_s"), ("NPCFs","npc_fs_s"), ("NPCLooter","npc_punk_s"),
		("NPCJianL","npc_jian_s"), ("NPCJianM","npc_jian_s"), ("NPCJianH","npc_jian_s"),
		("NPCCulterL","npc_culter_s"), ("NPCCulterM","npc_culter_s"), ("NPCCulterH","npc_culter_s"),
		("NPCManduco","npc_manduco"), ("NPCForma","npc_forma"), ("NPCCarno","npc_carno"),
		("NPCSynicle","npc_synicle_s"), ("NPCDeus","npc_deus_s"), ("NPCKraak","npc_kraak"), ("NPCScrab","npc_scrab")
	];

	static EyeMapEntity BindEntity( GameObject go, BspEntity entity, Vector3 size )
	{
		var node = go.Components.Create<EyeMapEntity>();
		node.Kind = entity.ClassName.ToLowerInvariant();
		node.Data = entity.Pairs.SelectMany( pair => new[] { pair.Key, pair.Value } ).ToList();
		node.Size = size;
		if ( EyeMapEntity.Moves( node.Kind ) ) go.Components.Create<EyeUse>();
		if ( node.Kind is "func_breakable" or "func_breakable_surf" or "func_physbox" )
			go.Components.Create<EyeBreakable>().Health = Math.Max( 1, entity.GetFloat( "health", 1 ) );
		return node;
	}
}

