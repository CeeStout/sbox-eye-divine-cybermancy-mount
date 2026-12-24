using System.Threading.Tasks;

namespace EyeMount.Entities;

/// <summary>
/// Gives this GameObject's <see cref="Skybox3D"/> the map's 3D skybox scene. A map scene can't name a mount
/// scene as a resource until that scene has been loaded, so it loads it by path when the map starts.
/// </summary>
public sealed class EyeSkybox : Component, Component.ExecuteInEditor
{
	[Property] public string SkyboxScenePath { get; set; }

	Task loading;

	protected override Task OnLoad() => loading ??= Load();

	protected override void OnEnabled() => loading ??= Load();

	async Task Load()
	{
		if ( string.IsNullOrEmpty( SkyboxScenePath ) ) return;
		var file = ResourceLibrary.Get<SceneFile>( SkyboxScenePath ) ?? await ResourceLibrary.LoadAsync<SceneFile>( SkyboxScenePath );
		if ( !this.IsValid() ) return;
		if ( file is null )
		{
			Log.Warning( $"[eye] no 3D skybox scene {SkyboxScenePath}" );
			return;
		}
		var skybox = GetComponent<Skybox3D>( true );
		if ( skybox.IsValid() && skybox.SkyboxScene != file ) skybox.SkyboxScene = file;
	}
}
