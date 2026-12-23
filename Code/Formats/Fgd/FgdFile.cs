using System;
using System.Text;

namespace EyeMount.Formats.Fgd;

/// <summary>One choice of a choices or flags property: its value, its label and, for flags, whether it's on by default.</summary>
public sealed record FgdChoice( string Value, string Label, string Default );

/// <summary>A keyvalue an entity class declares.</summary>
public sealed record FgdProperty( string Name, string Type, string Label, string Default, string Description, IReadOnlyList<FgdChoice> Choices );

/// <summary>An input or output an entity class declares.</summary>
public sealed record FgdConnection( string Name, string Type, string Description );

/// <summary>
/// An entity class from a Hammer game data file: point, solid, NPC or base class, with its helpers
/// (base(...), studio(...), iconsprite(...)), its own keyvalues and its inputs and outputs. Inherited ones are
/// reached through <see cref="FgdFile.Properties"/>.
/// </summary>
public sealed class FgdClass
{
	public string Kind { get; init; }
	public string Name { get; init; }
	public string Description { get; init; }
	public List<string> Bases { get; } = [];
	public List<(string Name, List<string> Arguments)> Helpers { get; } = [];
	public List<FgdProperty> Properties { get; } = [];
	public List<FgdConnection> Inputs { get; } = [];
	public List<FgdConnection> Outputs { get; } = [];

	public bool IsBase => Kind.Equals( "BaseClass", StringComparison.OrdinalIgnoreCase );

	/// <summary>The first argument of a helper such as studio("models/x.mdl"), or null.</summary>
	public string Helper( string name ) =>
		Helpers.FirstOrDefault( h => h.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ).Arguments?.FirstOrDefault();

	public override string ToString() => $"@{Kind} {Name}";
}

/// <summary>
/// Reads Valve's FGD format, the entity definitions Hammer uses. E.Y.E. ships its own (modding/eye.fgd), which
/// names its NPC classes, their models and weapon choices, and every keyvalue, input and output its maps use.
/// Later definitions of a class replace earlier ones, as in Hammer.
/// </summary>
public sealed class FgdFile
{
	readonly Dictionary<string, FgdClass> classes = new( StringComparer.OrdinalIgnoreCase );

	public IReadOnlyDictionary<string, FgdClass> Classes => classes;

	public FgdClass Get( string name ) => name is not null && classes.TryGetValue( name, out var c ) ? c : null;

	/// <summary>A class's keyvalues, its own first, then each base's in order. A name declared twice keeps the first.</summary>
	public IEnumerable<FgdProperty> Properties( FgdClass entity )
	{
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var c in Lineage( entity ) )
			foreach ( var p in c.Properties )
				if ( seen.Add( p.Name ) ) yield return p;
	}

	public FgdProperty Property( FgdClass entity, string name ) =>
		Properties( entity ).FirstOrDefault( p => p.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>The class and every base it inherits from, depth first, each once.</summary>
	public IEnumerable<FgdClass> Lineage( FgdClass entity )
	{
		var seen = new HashSet<FgdClass>();
		var stack = new Stack<FgdClass>();
		if ( entity is not null ) stack.Push( entity );
		while ( stack.Count > 0 )
		{
			var c = stack.Pop();
			if ( !seen.Add( c ) ) continue;
			yield return c;
			for ( int i = c.Bases.Count - 1; i >= 0; i-- )
				if ( Get( c.Bases[i] ) is { } b ) stack.Push( b );
		}
	}

	public static FgdFile Parse( string text )
	{
		var file = new FgdFile();
		var t = new Tokenizer( text ?? "" );
		while ( t.Peek() is { } token )
		{
			if ( token.Text != "@" || token.Quoted ) { t.Next(); continue; }
			t.Next();
			var kind = t.Next()?.Text ?? "";
			if ( !kind.EndsWith( "Class", StringComparison.OrdinalIgnoreCase ) )
			{
				// @include "x.fgd", @mapsize(-16384, 16384), @MaterialExclusion [ ... ], @AutoVisGroup ...
				SkipDirective( t );
				continue;
			}
			var entity = ReadClass( t, kind );
			if ( entity is not null ) file.classes[entity.Name] = entity;
		}
		return file;
	}

	static void SkipDirective( Tokenizer t )
	{
		while ( t.Peek() is { } next && !(next.Text == "@" && !next.Quoted) )
		{
			var token = t.Next();
			if ( token.Text == "[" && !token.Quoted ) SkipBlock( t );
		}
	}

	static void SkipBlock( Tokenizer t )
	{
		int depth = 1;
		while ( depth > 0 && t.Next() is { } token )
		{
			if ( token.Quoted ) continue;
			if ( token.Text == "[" ) depth++;
			else if ( token.Text == "]" ) depth--;
		}
	}

	static FgdClass ReadClass( Tokenizer t, string kind )
	{
		var helpers = new List<(string, List<string>)>();
		while ( t.Peek() is { } token && !(token.Text == "=" && !token.Quoted) )
		{
			t.Next();
			if ( token.Quoted || !IsWord( token.Text ) ) continue;
			var arguments = new List<string>();
			if ( t.Peek() is { Text: "(", Quoted: false } )
			{
				t.Next();
				var current = new StringBuilder();
				while ( t.Next() is { } a && !(a.Text == ")" && !a.Quoted) )
				{
					if ( a.Text == "," && !a.Quoted ) { arguments.Add( current.ToString().Trim() ); current.Clear(); continue; }
					if ( current.Length > 0 ) current.Append( ' ' );
					current.Append( a.Text );
				}
				if ( current.Length > 0 || arguments.Count > 0 ) arguments.Add( current.ToString().Trim() );
			}
			helpers.Add( (token.Text, arguments) );
		}
		if ( t.Next() is null ) return null; // '='
		var name = t.Next()?.Text;
		if ( string.IsNullOrEmpty( name ) ) return null;

		string description = null;
		if ( t.Peek() is { Text: ":", Quoted: false } )
		{
			t.Next();
			description = ReadText( t );
		}
		var entity = new FgdClass { Kind = kind, Name = name, Description = description };
		foreach ( var (helper, arguments) in helpers )
		{
			entity.Helpers.Add( (helper, arguments) );
			if ( helper.Equals( "base", StringComparison.OrdinalIgnoreCase ) ) entity.Bases.AddRange( arguments.Where( a => a.Length > 0 ) );
		}

		if ( t.Peek() is not { Text: "[", Quoted: false } ) return entity;
		t.Next();
		while ( t.Peek() is { } token )
		{
			if ( token.Text == "]" && !token.Quoted ) { t.Next(); break; }
			if ( token.Text == "@" && !token.Quoted ) break; // unterminated class: stop at the next one
			t.Next();
			if ( token.Quoted || !IsWord( token.Text ) ) continue;

			bool connection = (token.Text.Equals( "input", StringComparison.OrdinalIgnoreCase ) || token.Text.Equals( "output", StringComparison.OrdinalIgnoreCase ))
				&& t.Peek() is { Quoted: false } n && IsWord( n.Text );
			if ( connection )
			{
				var ioName = t.Next().Text;
				var type = ReadParenthesized( t );
				string ioDescription = null;
				if ( t.Peek() is { Text: ":", Quoted: false } ) { t.Next(); ioDescription = ReadText( t ); }
				var list = token.Text.Equals( "input", StringComparison.OrdinalIgnoreCase ) ? entity.Inputs : entity.Outputs;
				list.Add( new FgdConnection( ioName, type, ioDescription ) );
				continue;
			}

			var propertyType = ReadParenthesized( t );
			// Modifiers between the type and the label: readonly, report.
			while ( t.Peek() is { Quoted: false } m && IsWord( m.Text ) && m.Text is "readonly" or "report" ) t.Next();
			var segments = new List<string>();
			while ( t.Peek() is { Text: ":", Quoted: false } )
			{
				t.Next();
				if ( t.Peek() is { Text: ":", Quoted: false } or { Text: "=", Quoted: false } or { Text: "]", Quoted: false } ) { segments.Add( null ); continue; }
				segments.Add( ReadText( t ) );
			}
			var choices = new List<FgdChoice>();
			if ( t.Peek() is { Text: "=", Quoted: false } )
			{
				t.Next();
				if ( t.Peek() is { Text: "[", Quoted: false } )
				{
					t.Next();
					ReadChoices( t, choices );
				}
			}
			entity.Properties.Add( new FgdProperty( token.Text, propertyType,
				segments.ElementAtOrDefault( 0 ), segments.ElementAtOrDefault( 1 ), segments.ElementAtOrDefault( 2 ), choices ) );
		}
		return entity;
	}

	static void ReadChoices( Tokenizer t, List<FgdChoice> choices )
	{
		while ( t.Peek() is { } token )
		{
			if ( token.Text == "]" && !token.Quoted ) { t.Next(); return; }
			if ( token.Text == "@" && !token.Quoted ) return;
			var value = t.Next().Text;
			string label = null, initial = null;
			if ( t.Peek() is { Text: ":", Quoted: false } ) { t.Next(); label = ReadText( t ); }
			if ( t.Peek() is { Text: ":", Quoted: false } ) { t.Next(); initial = ReadText( t ); }
			choices.Add( new FgdChoice( value, label, initial ) );
		}
	}

	static string ReadParenthesized( Tokenizer t )
	{
		if ( t.Peek() is not { Text: "(", Quoted: false } ) return null;
		t.Next();
		var sb = new StringBuilder();
		while ( t.Next() is { } token && !(token.Text == ")" && !token.Quoted) )
		{
			if ( sb.Length > 0 ) sb.Append( ' ' );
			sb.Append( token.Text );
		}
		return sb.ToString();
	}

	/// <summary>A value: a quoted string, possibly continued with + "more", or a bare word or number.</summary>
	static string ReadText( Tokenizer t )
	{
		var first = t.Next();
		if ( first is null ) return null;
		if ( !first.Quoted ) return first.Text;
		var sb = new StringBuilder( first.Text );
		while ( t.Peek() is { Text: "+", Quoted: false } )
		{
			t.Next();
			if ( t.Peek() is { Quoted: true } ) sb.Append( t.Next().Text );
		}
		return sb.ToString();
	}

	static bool IsWord( string s ) => s.Length > 0 && (char.IsLetterOrDigit( s[0] ) || s[0] is '_' or '-' or '.');

	sealed record Token( string Text, bool Quoted );

	sealed class Tokenizer( string text )
	{
		int position;
		Token peeked;

		public Token Peek() => peeked ??= Read();

		public Token Next()
		{
			var token = Peek();
			peeked = null;
			return token;
		}

		Token Read()
		{
			while ( position < text.Length )
			{
				char c = text[position];
				if ( char.IsWhiteSpace( c ) ) { position++; continue; }
				if ( c == '/' && position + 1 < text.Length && text[position + 1] == '/' )
				{
					while ( position < text.Length && text[position] != '\n' ) position++;
					continue;
				}
				if ( c == '"' )
				{
					int start = ++position;
					while ( position < text.Length && text[position] != '"' && text[position] != '\n' ) position++;
					var s = text[start..position];
					if ( position < text.Length && text[position] == '"' ) position++;
					return new Token( s, true );
				}
				if ( c is '@' or '(' or ')' or '[' or ']' or ':' or '=' or ',' or '+' )
				{
					position++;
					return new Token( c.ToString(), false );
				}
				int begin = position;
				while ( position < text.Length && !char.IsWhiteSpace( text[position] ) && text[position] is not ('"' or '@' or '(' or ')' or '[' or ']' or ':' or '=' or ',' or '+') )
				{
					if ( text[position] == '/' && position + 1 < text.Length && text[position + 1] == '/' ) break;
					position++;
				}
				return new Token( text[begin..position], false );
			}
			return null;
		}
	}
}
