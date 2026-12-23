using System;
using System.Text;

namespace EyeMount.Formats.KeyValues;

/// <summary>
/// A node of Valve's KeyValues text format (gameinfo.txt, VMT materials, sound scripts, soundscapes,
/// surface properties, weapon scripts). Keys are case-insensitive and may repeat, so children are a list.
/// </summary>
public sealed class KeyValue
{
	public string Key { get; set; }
	public string Value { get; set; }
	public List<KeyValue> Children { get; } = [];
	public bool HasChildren => Children.Count > 0;

	public KeyValue( string key, string value = null )
	{
		Key = key;
		Value = value;
	}

	public KeyValue Find( string key ) =>
		Children.FirstOrDefault( x => x.Key.Equals( key, StringComparison.OrdinalIgnoreCase ) );

	public IEnumerable<KeyValue> FindAll( string key ) =>
		Children.Where( x => x.Key.Equals( key, StringComparison.OrdinalIgnoreCase ) );

	public string Get( string key, string fallback = null ) => Find( key )?.Value ?? fallback;

	public override string ToString() => HasChildren ? $"{Key} {{ {Children.Count} }}" : $"{Key} = {Value}";

	/// <summary>Parse a document. Multiple top-level blocks become children of an unnamed root unless there is just one.</summary>
	public static KeyValue Parse( string text )
	{
		var root = ParseAll( text );
		return root.Children.Count == 1 ? root.Children[0] : root;
	}

	/// <summary>Parse a document, always returning an unnamed root holding every top-level entry.</summary>
	public static KeyValue ParseAll( string text )
	{
		var root = new KeyValue( "" );
		if ( string.IsNullOrEmpty( text ) ) return root;
		var tokenizer = new Tokenizer( text );
		ParseBlock( tokenizer, root, topLevel: true );
		return root;
	}

	static void ParseBlock( Tokenizer tokens, KeyValue parent, bool topLevel )
	{
		while ( tokens.Next( out var token, out var quoted ) )
		{
			if ( !quoted && token == "}" )
			{
				if ( topLevel ) continue; // stray brace: ignore like the engine does
				return;
			}
			if ( !quoted && token == "{" )
			{
				// An unnamed block: merge into the parent.
				ParseBlock( tokens, parent, false );
				continue;
			}

			// #include / #base directives are only used by tools for E.Y.E. content; skip their argument.
			if ( !quoted && token.StartsWith( '#' ) )
			{
				tokens.Next( out _, out _ );
				continue;
			}

			var key = token;
			if ( !tokens.Next( out var value, out var valueQuoted ) )
			{
				parent.Children.Add( new KeyValue( key, "" ) );
				return;
			}

			// Conditionals like [$WIN32] may follow a key or a value.
			if ( !valueQuoted && value.StartsWith( '[' ) && value.EndsWith( ']' ) && !tokens.Next( out value, out valueQuoted ) )
				return;

			if ( !valueQuoted && value == "{" )
			{
				var child = new KeyValue( key );
				ParseBlock( tokens, child, false );
				parent.Children.Add( child );
				tokens.SkipConditional();
				continue;
			}

			if ( !valueQuoted && value == "}" )
			{
				// A key with no value just before the end of a block.
				parent.Children.Add( new KeyValue( key, "" ) );
				if ( topLevel ) continue;
				return;
			}

			parent.Children.Add( new KeyValue( key, value ) );
			tokens.SkipConditional();
		}
	}

	sealed class Tokenizer( string text )
	{
		int position;

		public void SkipConditional()
		{
			var saved = position;
			if ( Next( out var token, out var quoted ) && !quoted && token.StartsWith( '[' ) && token.EndsWith( ']' ) ) return;
			position = saved;
		}

		public bool Next( out string token, out bool quoted )
		{
			token = null;
			quoted = false;
			SkipWhitespaceAndComments();
			if ( position >= text.Length ) return false;

			var c = text[position];
			if ( c == '"' )
			{
				quoted = true;
				position++;
				var sb = new StringBuilder();
				while ( position < text.Length )
				{
					c = text[position++];
					if ( c == '"' ) break;
					if ( c == '\\' && position < text.Length )
					{
						var n = text[position];
						if ( n == 'n' ) { sb.Append( '\n' ); position++; continue; }
						if ( n == 't' ) { sb.Append( '\t' ); position++; continue; }
						if ( n == '"' || n == '\\' ) { sb.Append( n ); position++; continue; }
					}
					sb.Append( c );
				}
				token = sb.ToString();
				return true;
			}

			if ( c == '{' || c == '}' )
			{
				position++;
				token = c.ToString();
				return true;
			}

			var start = position;
			while ( position < text.Length )
			{
				c = text[position];
				if ( char.IsWhiteSpace( c ) || c == '{' || c == '}' || c == '"' ) break;
				if ( c == '/' && position + 1 < text.Length && text[position + 1] == '/' ) break;
				position++;
			}
			token = text[start..position];
			return true;
		}

		void SkipWhitespaceAndComments()
		{
			while ( position < text.Length )
			{
				var c = text[position];
				if ( char.IsWhiteSpace( c ) || c == '﻿' ) { position++; continue; }
				if ( c == '/' && position + 1 < text.Length && text[position + 1] == '/' )
				{
					while ( position < text.Length && text[position] != '\n' ) position++;
					continue;
				}
				if ( c == '/' && position + 1 < text.Length && text[position + 1] == '*' )
				{
					var end = text.IndexOf( "*/", position + 2, StringComparison.Ordinal );
					position = end < 0 ? text.Length : end + 2;
					continue;
				}
				break;
			}
		}
	}
}
