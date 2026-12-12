using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Alpaxis.Forge.UI.App;

/// <summary>A problem found in a script.</summary>
/// <param name="Line">The line, from 1.</param>
/// <param name="Column">The column, from 1.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Warning">Whether it is only a warning.</param>
public readonly record struct LintProblem(int Line, int Column, string Message, bool Warning)
{
	/// <summary>The problem as one line of text.</summary>
	public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"[line {Line}:{Column}] {Message}");
}

public sealed partial class ForgeEditor
{
	private static readonly Regex LintDoubleQuoted = new("\"(?:[^\"\\\\]|\\\\.)*\"", RegexOptions.CultureInvariant);
	private static readonly Regex LintSingleQuoted = new("'(?:[^'\\\\]|\\\\.)*'", RegexOptions.CultureInvariant);
	private static readonly Regex LintHeader = new(@"^\s*(if|else\s*if|elseif|while|for|function|switch|case|default|else|do|try|catch|finally)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	/// <summary>Finds the problems of a script: unbalanced brackets, unclosed strings and comments, missing parentheses and missing semicolons.</summary>
	public static List<LintProblem> LintScript(string src)
	{
		var code = src.EnumerateRunes().Select(rune => rune.Value).ToArray();
		var result = new List<LintProblem>();
		int i = 0, line = 1, col = 1;
		var open = new Dictionary<char, List<(int Line, int Column)>> { ['{'] = [], ['('] = [], ['['] = [] };
		void Report(int atLine, int atColumn, bool warning, string message) => result.Add(new LintProblem(atLine, atColumn, message, warning));
		int At(int offset) => offset < code.Length ? code[offset] : 0;
		int Advance()
		{
			var c = code[i];
			i++;
			if (c == '\n')
			{
				line++;
				col = 1;
			}
			else
			{
				col++;
			}
			return c;
		}
		void Space()
		{
			while (i < code.Length && (code[i] == ' ' || code[i] == '\t' || code[i] == '\r'))
				Advance();
		}
		static bool Letter(int c) => c <= 127 && char.IsLetter((char)c);
		static bool Starts(int c) => c == '_' || c == '$' || Letter(c);
		static bool Part(int c) => Starts(c) || (c >= '0' && c <= '9');
		string Word(Func<int, bool> match)
		{
			var from = i;
			while (i < code.Length && match(code[i]))
				Advance();
			return string.Concat(code[from..i].Select(value => char.ConvertFromUtf32(value)));
		}
		while (i < code.Length)
		{
			int sl = line, sc = col, ch = code[i];
			if (ch == '/' && At(i + 1) == '*')
			{
				Advance();
				Advance();
				var closed = false;
				while (i < code.Length && !closed)
				{
					closed = code[i] == '*' && At(i + 1) == '/';
					if (closed)
						Advance();
					Advance();
				}
				if (!closed)
					Report(sl, sc, false, "Unclosed block comment");
			}
			else if (ch == '/' && At(i + 1) == '/')
			{
				Word(c => c != '\n');
			}
			else if (ch == '"' || ch == '\'')
			{
				Advance();
				var closed = false;
				while (i < code.Length && !closed && code[i] != '\n')
				{
					if (code[i] == '\\')
					{
						Advance();
						if (i < code.Length)
							Advance();
						continue;
					}
					closed = Advance() == ch;
				}
				if (!closed)
					Report(sl, sc, false, "Unclosed string literal");
			}
			else if (ch is '{' or '(' or '[')
			{
				open[(char)ch].Add((sl, sc));
				Advance();
			}
			else if (ch is '}' or ')' or ']')
			{
				var key = ch == '}' ? '{' : ch == ')' ? '(' : '[';
				var stack = open[key];
				if (stack.Count > 0)
					stack.RemoveAt(stack.Count - 1);
				else
					Report(sl, sc, false, $"Unexpected '{(char)ch}'");
				Advance();
			}
			else if (Starts(ch))
			{
				var w = Word(Part);
				switch (w)
				{
					case "if" or "while" or "for":
						Space();
						if (At(i) != '(')
							Report(sl, sc, false, $"'{w}' missing '('");
						break;
					case "function":
						Space();
						if (Starts(At(i)))
						{
							Word(Part);
							Space();
						}
						if (At(i) != '(')
							Report(sl, sc, false, "'function' missing '('");
						break;
					case "else":
						Space();
						if (Letter(At(i)))
						{
							var from = i;
							var next = Word(Letter);
							if (next != "if" && At(i) != '{' && At(i) != '\n')
								i = from;
						}
						else if (i < code.Length && code[i] is not ('{' or '\n' or '/'))
						{
							Report(sl, sc, true, "'else' should be followed by '{' or 'if'");
						}
						break;
				}
			}
			else
			{
				Advance();
			}
		}
		foreach (var key in new[] { '{', '(', '[' })
		{
			foreach (var (openLine, openColumn) in open[key])
				Report(openLine, openColumn, false, $"Unclosed '{key}'");
		}
		var lines = src.Split('\n');
		for (var n = 0; n < lines.Length; n++)
		{
			var text = lines[n];
			var comment = text.IndexOf("//", StringComparison.Ordinal);
			if (comment >= 0)
				text = text[..comment];
			text = LintDoubleQuoted.Replace(text, "\"\"");
			text = LintSingleQuoted.Replace(text, "''");
			var trimmed = text.Trim();
			if (trimmed == "" || trimmed[0] is '{' or '}' || trimmed[^1] is '{' or '}' or ';' or ',' or '\\' || LintHeader.IsMatch(trimmed))
				continue;
			if (trimmed.EndsWith(')'))
				Report(n + 1, text.TrimEnd().EnumerateRunes().Count(), true, "Statement possibly missing ';'");
		}
		return result;
	}
}
