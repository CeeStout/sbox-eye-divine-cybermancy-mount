using System;
using System.Text;
using EyeMount.Entities;
using EyeMount.Formats.Bsp;
using EyeMount.Formats.Mdl;

using EyeMount.Formats.Scripts;
using EyeMount.Formats.KeyValues;

namespace EyeMount.Loaders;

internal sealed partial class MapLoader
{
	Dictionary<string, string> tokens;

	string Localize( string key )
	{
		if ( key?.StartsWith( '#' ) != true ) return key;
		if ( tokens is null )
		{
			tokens = new( StringComparer.OrdinalIgnoreCase );
			foreach ( var path in Host.Content.Files.Where( p => p.StartsWith( "resource/" ) && p.EndsWith( "_english.txt" ) ) )
			{
				var data = Host.Content.Read( path );
				if ( data is not { Length: > 2 } ) continue;
				var text = data[0] == 255 && data[1] == 254 ? Encoding.Unicode.GetString( data, 2, data.Length - 2 ) : Encoding.UTF8.GetString( data );
				// Some translations contain unmatched quotes. Keep damage local to that line.
				foreach ( var raw in text.Split( (char)10 ) )
				{
					var line = raw.Trim();
					if ( !line.StartsWith( '"' ) ) continue;
					int end = line.IndexOf( '"', 1 );
					if ( end < 2 ) continue;
					int first = line.IndexOf( '"', end + 1 ), last = line.LastIndexOf( '"' );
					if ( first < 0 || last <= first ) continue;
					tokens[line[1..end]] = line[(first + 1)..last].Replace( @"\n", "\n" );
				}
			}
		}
		return tokens.GetValueOrDefault( key[1..], key );
	}

	void AddSpecialModel( GameObject go, BspEntity e, string kind )
	{
		var node = go.GetComponent<EyeMapEntity>();
		if ( kind == "logic_choreographed_scene" && e.Get( "SceneFile" ) is { } scene &&
			scene.EndsWith( ".vcd", StringComparison.OrdinalIgnoreCase ) && !scene.Contains( ".." ) &&
			Host.Content.ReadText( scene ) is { } choreo ) node.Cues = ChoreoCue.Read( choreo );
		if ( kind == "dial_npc" && e.Get( "Scriptname" ) is { Length: > 0 } script &&
			!script.Contains( ".." ) && Host.Content.ReadText( $"scripts/dial/{MapName}/{script}.txt" ) is { Length: > 0 } text )
		{
			// The external dialogue table overrides the inline FGD defaults.
			var fields = KeyValue.Parse( text ).Children.Where( v => v.Value is not null &&
				!v.Key.StartsWith( "On", StringComparison.OrdinalIgnoreCase ) ).SelectMany( v => new[] { v.Key, v.Value } );
			node.Data.InsertRange( 0, fields );
		}
		if ( kind is "point_dialogue" or "info_objective" or "game_text" or "dial_npc" )
		{
			for ( int i = 1; i < node.Data.Count; i += 2 )
				node.Data[i] = Localize( node.Data[i] );
			if ( kind is "point_dialogue" or "dial_npc" )
				for ( int i = 0; i + 1 < node.Data.Count; i += 2 )
				{
					if ( !node.Data[i].StartsWith( "messagesound", StringComparison.OrdinalIgnoreCase ) ||
						!int.TryParse( node.Data[i][12..], out int number ) || node.Voices.ContainsKey( number ) ) continue;
					var wave = node.Data[i + 1];
					if ( string.IsNullOrWhiteSpace( wave ) ) continue;
					var sound = Host.SoundScripts?.Sounds.TryGetValue( wave.Trim(), out var entry ) == true
						? SoundEventLoader.Build( Host, entry.Waves, entry.Volume, entry.Pitch, 0 )
						: SoundEventLoader.Build( Host, [SoundScriptParser.WavePath( wave )], (1, 1), (100, 100), 0 );
					if ( sound is not null ) node.Voices[number] = Embed( sound );
				}
		}
		if ( kind is "env_fire" or "env_bubbles" or "env_steam" or "env_spark" or "env_dustpuff" or "info_particle_system" )
			AddParticleFallback( go, e, kind, Vector3.Zero );
		if ( kind == "color_correction" ) AddGrade( node, e );
		if ( kind == "func_useableladder" )
		{
			var a = e.GetVector( "point0" );
			var b = e.GetVector( "point1" );
			go.WorldPosition = (a + b) * 0.5f;
			go.WorldRotation = Rotation.Identity;
			var box = go.Components.Create<BoxCollider>();
			box.Scale = (b - a).Abs() + new Vector3( 24, 24, 4 );
			box.IsTrigger = true;
			go.Tags.Add( "ladder" );
			return;
		}
		string tower = e.GetInt( "TurretType" ) switch { 1 => "flak", 3 => "laser", 4 => "plasma", _ => "canon" };
		string side = e.GetInt( "TurretUp" ) == 1 ? "up" : "down";
		var path = kind switch
		{
			"npc_turret_floor" => "models/turrets/sentry.mdl",
			"npc_turretdown" => $"models/turrets/turret_{side}_{tower}_01.mdl",
			"npc_interceptor" => "models/vehicules/interceptor_01.mdl",
			"item_ammo_balckcrow" => "models/items/ammobox_01.mdl",
			"recovery_object" => e.Get( "model" ),
			_ => null
		};
		if ( path is not null && LoadModel( path ) is { } model )
		{
			var renderer = go.Components.Create<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			if ( model.AnimationCount > 0 ) renderer.Sequence.Name = model.AnimationNames.FirstOrDefault();
			if ( model.Physics is not null && kind.StartsWith( "npc_" ) ) go.Components.Create<ModelCollider>().Model = model;
			// The Black Crow crate shows the box's blackcrow label (the crate entity names no skin).
			if ( kind == "item_ammo_balckcrow" && Host.Content.Read( path ) is { } bytes
				&& AmmoPickupLoader.Skin( MdlFile.Read( bytes ), "blackcrow" ) is { } skin )
				renderer.MaterialGroup = skin;
		}
		if ( kind is "npc_turret_floor" or "npc_turretdown" or "npc_interceptor" or "npc_bullseye" )
		{
			go.Components.Create<EyeBreakable>().Health = Math.Max( 1, e.GetFloat( "health", 100 ) );
			if ( go.GetComponent<Collider>() is null ) go.Components.Create<BoxCollider>().Scale = new Vector3( 24, 24, 40 );
		}
		if ( kind is "recovery_object" or "info_artefact" or "item_ammo_balckcrow" )
		{
			var trigger = go.Components.Create<BoxCollider>();
			trigger.Scale = new Vector3( 36, 36, 48 );
			trigger.IsTrigger = true;
		}
	}

	void AddParticleFallback( GameObject go, BspEntity entity, string kind, Vector3 bounds )
	{
		string name = entity.Get( "effect_name" )?.ToLowerInvariant() ?? kind;
		bool fire = name.Contains( "fire" ) && !name.Contains( "firefly" ) || name.Contains( "flame" );
		bool drip = name.Contains( "waterleak" );
		bool spark = name.Contains( "spark" );
		bool smoke = name.Contains( "smoke" ) || name.Contains( "steam" ) || name.Contains( "dust" );
		if ( !fire && !spark && !smoke && !drip && !name.Contains( "firefly" ) && kind != "env_bubbles" ) return;
		var sprite = SpriteFor( "sprites/light_glow03", out _ );
		if ( sprite is null ) return;
		var effect = go.Components.Create<ParticleEffect>();
		effect.MaxParticles = 48;
		effect.Lifetime = spark ? 0.35f : fire ? 0.65f : 2;
		effect.ApplyShape = true;
		effect.InitialScale = fire ? 15 : smoke ? 12 : 2;
		effect.ApplyColor = true;
		effect.Tint = fire || spark ? new Color( 1, 0.45f, 0.08f ) : RenderColor( entity ).WithAlpha( 0.25f );
		effect.Force = true;
		effect.ForceDirection = spark || drip ? Vector3.Down : Vector3.Up;
		effect.ForceScale = spark ? 200 : 40;
		ParticleEmitter emitter;
		if ( bounds.Length > 0 )
		{
			var box = go.Components.Create<ParticleBoxEmitter>();
			box.Size = bounds;
			emitter = box;
		}
		else
		{
			var sphere = go.Components.Create<ParticleSphereEmitter>();
			sphere.Radius = fire ? 8 : 3;
			sphere.Velocity = spark ? 150 : 12;
			emitter = sphere;
		}
		emitter.Rate = fire ? 20 : 8;
		emitter.Loop = true;
		var renderer = go.Components.Create<ParticleSpriteRenderer>();
		renderer.Sprite = sprite;
		renderer.Additive = !smoke;
		renderer.Shadows = false;
	}
}
