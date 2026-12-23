using System;

namespace EyeMount.Entities;

public sealed partial class EyeMapLogic
{
	public EyeMapEntity Conversation { get; internal set; }
	[Property] public bool UseDialogueKeys { get; set; } = true;

	void ReadDialogueInput()
	{
		if ( !Conversation.IsValid() || !UseDialogueKeys || Application.IsDedicatedServer ) return;
		if ( Input.Pressed( "Use" ) ) Conversation.Respond( 0 );
		else for ( int i = 1; i <= 3; i++ )
			if ( Input.Pressed( $"Slot{i}" ) ) { Conversation.Respond( i ); break; }
	}

	internal void CloseConversation()
	{
		Conversation = null;
		for ( int i = 0; i <= 3; i++ ) captions.Remove( -10 - i );
	}
}

public sealed partial class EyeMapEntity
{
	public int DialogueLine { get; private set; }
	GameObject listener;

	void ShowLine( int id, GameObject who )
	{
		if ( disabled || string.IsNullOrWhiteSpace( Keys.Get( $"message{id}" ) ) ) return;
		logic.CloseConversation();
		logic.Conversation = this;
		listener = who;
		DialogueLine = id;
		logic.Caption( -10, Keys.Get( $"message{id}" ), 120, new Vector2( 0.5f, 0.64f ), Color.White );
		if ( Voices.TryGetValue( id, out var sound ) && sound is not null ) GameObject.PlaySound( sound );
		if ( Keys.GetInt( $"dialoguetype{id}" ) != 2 )
			logic.Caption( -11, "[Use] Continue", 120, new Vector2( 0.5f, 0.78f ), Color.Yellow );
		else for ( int i = 1; i <= 3; i++ )
		{
			var choice = Keys.Get( $"playerresponse{id}_{i}" );
			if ( !string.IsNullOrWhiteSpace( choice ) )
				logic.Caption( -10 - i, $"[{i}] {choice}", 120, new Vector2( 0.5f, 0.71f + i * 0.06f ), Color.Yellow );
		}
	}

	public bool Respond( int choice )
	{
		if ( !logic.IsValid() || logic.Conversation != this || choice < 0 || choice > 3 ) return false;
		int id = DialogueLine;
		bool options = Keys.GetInt( $"dialoguetype{id}" ) == 2;
		if ( options != (choice > 0) ) return false;
		string suffix = options ? $"{id}_{choice}" : id.ToString();
		if ( options && string.IsNullOrWhiteSpace( Keys.Get( "playerresponse" + suffix ) ) ) return false;
		int mode = Keys.GetInt( (options ? "playeroutput" : "globaloutput") + suffix, 3 );
		int nextLine = Keys.GetInt( (options ? "nextdialplayer" : "nextdial") + suffix );
		logic.CloseConversation();
		if ( mode == 1 ) ShowLine( nextLine, listener );
		if ( mode == 2 )
		{
			Emit( $"OnDialogue{id}", listener );
			foreach ( var target in logic.Find( Keys.Get( "m_iszTargetEntityName" + suffix ) ) )
				target.Input( "Trigger", "", listener );
		}
		return true;
	}
}
