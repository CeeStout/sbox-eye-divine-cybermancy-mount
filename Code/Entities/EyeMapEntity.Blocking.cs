using System;
using Sandbox.Npcs;

namespace EyeMount.Entities;

/// <summary>
/// Movers that meet a player or NPC. Each step sweeps the mover's collision bounds to its next pose; a character in
/// the way (and not riding on it) blocks the move. Following Source's CBaseDoor::Blocked: the blocker takes
/// the "dmg" damage, a door with a non-negative wait reverses along with same-named doors, and "forceclosed"
/// doors keep going. Other movers, and doors that never return (wait -1), pause until the way is clear rather
/// than crushing what's in front of them.
/// </summary>
public sealed partial class EyeMapEntity
{
	bool blocked;
	TimeUntil nextBlockDamage;

	bool IsDoor => Kind is "func_door" or "func_door_rotating" or "prop_door_rotating";

	Transform Pose( float at ) =>
		new( origin + travel * at, Rotation.FromAxis( axis, angle * at ) * rotation, WorldScale );

	/// <summary>The player or NPC this mover would run into on its way to <paramref name="to"/>, if any.</summary>
	internal GameObject FindBlocker( Transform to )
	{
		foreach ( var collider in GetComponents<Collider>() )
		{
			if ( !collider.Enabled || collider.IsTrigger ) continue;
			// The collider's oriented bounds, moved from here to the next pose. Brush doors and platforms are
			// boxes, so this is close to their real shape; it is shrunk a little so resting contact doesn't count.
			var local = collider.LocalBounds;
			if ( local.Size.x < 2 || local.Size.y < 2 || local.Size.z < 2 ) continue;
			var box = new BBox( local.Mins + 0.5f, local.Maxs - 0.5f );
			var trace = Scene.Trace.Box( box, WorldPosition, to.Position ).Rotated( to.Rotation )
				.IgnoreGameObjectHierarchy( GameObject ).IgnoreStatic();
			foreach ( var hit in trace.RunAll() )
			{
				if ( !hit.GameObject.IsValid() ) continue;
				if ( hit.GameObject.GetComponentInParent<PlayerController>() is { } player && player.IsValid() )
				{
					if ( player.GroundObject == GameObject ) continue;
					return player.GameObject;
				}
				if ( hit.GameObject.GetComponentInParent<BaseNpc>() is { } npc && npc.IsValid() )
				{
					if ( npc.GroundObject == GameObject ) continue;
					return npc.GameObject;
				}
			}
		}
		return null;
	}

	/// <summary>True when the move to <paramref name="to"/> should not happen this step.</summary>
	bool Obstructed( Transform to, bool opening )
	{
		var blocker = FindBlocker( to );
		if ( blocker is null )
		{
			if ( blocked )
			{
				blocked = false;
				Emit( opening ? "OnUnblockedOpening" : "OnUnblockedClosing", user );
			}
			return false;
		}

		float damage = Keys.GetFloat( "dmg" );
		if ( damage > 0 && nextBlockDamage <= 0 )
		{
			nextBlockDamage = 0.5f;
			blocker.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo( damage, GameObject, GameObject ) );
		}
		if ( !blocked )
		{
			blocked = true;
			Emit( opening ? "OnBlockedOpening" : "OnBlockedClosing", blocker );
		}
		if ( !IsDoor ) return true;
		if ( Keys.GetInt( "forceclosed" ) != 0 ) return false;
		if ( wait < 0 ) return true;

		Reverse();
		var name = Keys.Get( "targetname" );
		if ( !string.IsNullOrEmpty( name ) )
			foreach ( var twin in logic.Find( name ) )
				if ( twin != this && twin.IsDoor && twin.goal != twin.progress ) twin.Reverse();
		return true;
	}

	void Reverse()
	{
		goal = goal > progress ? 0 : 1;
		generation++;
		blocked = false;
		Emit( goal > progress ? "OnOpen" : "OnClose", user );
		logic.Track( this );
	}
}
