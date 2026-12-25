using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Scripts;

namespace Alpaxis.Forge.Remote;

/// <summary>The lines that say which folders of a server an account may read and change, such as <c>rw levels/*</c>.</summary>
public static class FolderRightsText
{
	/// <summary>Finds the parts of the lines: "read" and "write" for the letters, "wildcard", "mark" for slashes and unknown letters, and "wrong" for lines the server does not use.</summary>
	/// <param name="text">The lines.</param>
	/// <returns>The parts, in order.</returns>
	public static List<SyntaxToken> Tokens(string text)
	{
		var tokens = new List<SyntaxToken>();
		foreach (var (start, line) in Lines(text))
		{
			if (line.Trim() == "")
				continue;
			if (!IsUsed(line))
			{
				tokens.Add(new SyntaxToken(start, start + line.Length, "wrong"));
				continue;
			}
			var space = line.IndexOf(' ', StringComparison.Ordinal);
			for (var index = 0; index < line.Length; index++)
			{
				var scope = index < space ? char.ToLowerInvariant(line[index]) switch { 'r' => "read", 'w' => "write", _ => "mark" } : line[index] switch { '*' or '?' => "wildcard", '/' or '\\' => "mark", _ => "" };
				if (scope != "")
					tokens.Add(new SyntaxToken(start + index, start + index + 1, scope));
			}
		}
		return tokens;
	}

	/// <summary>Finds the first line the server does not use.</summary>
	/// <param name="text">The lines.</param>
	/// <returns>Its number, counted from 1; null when it uses all of them.</returns>
	public static int? WrongLine(string text)
	{
		var number = 0;
		foreach (var (_, line) in Lines(text))
		{
			number++;
			if (line.Trim() != "" && !IsUsed(line))
				return number;
		}
		return null;
	}

	private static bool IsUsed(string line)
	{
		if (line.IndexOf(' ', StringComparison.Ordinal) is not (> 0 and var space))
			return false;
		var path = line[(space + 1)..].Trim().Replace('\\', '/');
		return path.Contains('/', StringComparison.Ordinal) && !path.StartsWith('/') && !path.Contains(':', StringComparison.Ordinal) && !path[..path.LastIndexOf('/')].Split('/').Any(part => part is "." or "..");
	}

	private static IEnumerable<(int Start, string Line)> Lines(string text)
	{
		var start = 0;
		foreach (var line in text.Split('\n'))
		{
			yield return (start, line.TrimEnd('\r'));
			start += line.Length + 1;
		}
	}
}
