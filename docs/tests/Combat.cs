// Play-mode check, run with sbox-cli run_csharp once the player has joined (the Sandbox game, any map):
// reserve ammo, the reload after an emptied magazine, the ammo box (and its skin) and Medikit, and bullets reaching NPC hitboxes.
var scene = Game.ActiveScene;
var player = scene.GetAllComponents<PlayerController>().FirstOrDefault();
if ( player is null ) return "FAIL no player";
var inventory = player.GameObject.Root.GetComponentInChildren<BaseInventoryComponent>( true );
if ( inventory is null ) return "FAIL no inventory";
var lines = new List<string>();
int failures = 0;
void Check( bool ok, string what ) { lines.Add( (ok ? "PASS " : "FAIL ") + what ); if ( !ok ) failures++; }
var forward = player.EyeAngles.WithPitch( 0 ).ToRotation().Forward;

// A gun with a finite reserve of its own ammo type.
const string id = "weapon_motra";
var gun = inventory.Pickup( $"mount://eye/entities/weapons/{id}.prefab" ) as EyeMount.Entities.EyeWeapon
	?? inventory.GetComponentsInChildren<EyeMount.Entities.EyeWeapon>( true ).FirstOrDefault( w => w.GameObject.Name.StartsWith( id ) );
if ( gun is null ) return "FAIL couldn't give " + id;
if ( inventory.ActiveItem != gun ) inventory.Switch( gun ); // Switch( gun, true ) would holster a gun already out
await Task.Delay( 1500 );
Check( gun.PrimaryAmmoType?.ResourcePath == "mount://eye/scripts/ammo/motra.ammo", $"ammo type {gun.PrimaryAmmoType?.ResourcePath}" );
Check( gun.Ammo1 > 0 && gun.Ammo1 <= gun.MaxReserveAmmo && gun.MaxReserveAmmo < 1000, $"reserve {gun.Ammo1} of {gun.MaxReserveAmmo}" );

// Emptying the magazine reloads it without another pull of the trigger.
int reserve = gun.Ammo1;
while ( gun.Clip1 > 0 ) { gun.PrimaryAttack(); await Task.Delay( (int)(gun.PrimaryDelay * 1000) + 30 ); }
bool reloaded = false;
for ( int i = 0; i < 50 && !reloaded; i++ ) { await Task.Delay( 100 ); reloaded = gun.Clip1 > 0; }
Check( reloaded && gun.Ammo1 < reserve, $"auto reload: clip {gun.Clip1}, reserve {reserve} -> {gun.Ammo1}" );

// Each gun's ammo box wears that gun's label (the box model has a skin per gun; motra is not the first).
var boxSkin = GameObject.GetPrefab( "mount://eye/entities/items/ammo_motra.prefab" )?.GetComponentInChildren<ModelRenderer>()?.MaterialGroup;
Check( !string.IsNullOrEmpty( boxSkin ) && boxSkin != "default", $"ammo box skin {boxSkin}" );

// Walking into an ammo box tops the reserve up and uses the box.
inventory.SetAmmo( gun.PrimaryAmmoType, 10 );
var box = GameObject.GetPrefab( "mount://eye/entities/items/ammo_motra.prefab" )?.Clone( player.WorldPosition + Vector3.Up * 30 );
await Task.Delay( 1500 );
Check( box is not null && !box.IsValid() && inventory.GetAmmo( gun.PrimaryAmmoType ) > 10, $"ammo box: reserve 10 -> {inventory.GetAmmo( gun.PrimaryAmmoType )}" );
if ( box.IsValid() ) box.Destroy();

// Walking into a Medikit heals 25.
if ( player.GameObject.GetComponentInParent<Component.IDamageable>() is { } body )
{
	float before = body.Health = 50;
	var kit = GameObject.GetPrefab( "mount://eye/entities/items/item_medikit.prefab" )?.Clone( player.WorldPosition + Vector3.Up * 30 );
	await Task.Delay( 1500 );
	Check( kit is not null && !kit.IsValid() && body.Health > before, $"medikit: health {before} -> {body.Health}" );
	if ( kit.IsValid() ) kit.Destroy();
	body.Health = body.MaxHealth > 0 ? body.MaxHealth : 100;
}

// Bullets go past an NPC's hull to its hitboxes, which name the hit group.
var npc = GameObject.GetPrefab( "mount://eye/entities/npcs/npc_cop_s.prefab" )?.Clone( player.WorldPosition + forward * 150 );
if ( npc is null ) { Check( false, "npc_cop_s prefab" ); return string.Join( "\n", lines ); }
await Task.Delay( 1500 );
Check( npc.GetComponentInChildren<ModelHitboxes>( true ) is not null, "NPC has hitboxes" );
var bulletTrace = typeof( EyeMount.Entities.EyeWeapon ).GetMethod( "BulletTrace", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance );
var aim = npc.WorldPosition + Vector3.Up * 50 - forward * 100;
var hit = ((SceneTrace)bulletTrace.Invoke( gun, new object[] { new Ray( aim, forward ), 300f, 0f } )).Run();
Check( hit.Hitbox is not null && hit.Hitbox.Tags.TryGetAll().Any(), $"bullet hits hitbox {hit.Hitbox?.Bone?.Name} ({string.Join( ",", hit.Hitbox?.Tags.TryGetAll() ?? [] )})" );
npc.Destroy();

lines.Insert( 0, failures == 0 ? "All combat checks passed" : $"{failures} combat check(s) failed" );
return string.Join( "\n", lines );
