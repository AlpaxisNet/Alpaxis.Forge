using System;
using System.Globalization;

namespace Alpaxis.Forge.TextEditing;

/// <summary>Where the characters of a text begin and end: an emoji or a letter with a separate accent takes several places.</summary>
public static class Characters
{
	private const char FirstJoining = '\u0300';

	/// <summary>The place after the character that begins at a place.</summary>
	/// <param name="text">The text.</param>
	/// <param name="at">Where the character begins.</param>
	public static int After(string text, int at)
	{
		ArgumentNullException.ThrowIfNull(text);
		if (at >= text.Length)
			return text.Length;
		return text[at] < FirstJoining && (at + 1 == text.Length || text[at + 1] < FirstJoining) ? at + 1 : at + StringInfo.GetNextTextElementLength(text.AsSpan(at));
	}

	/// <summary>Where the character begins that a place is in.</summary>
	/// <param name="text">The text.</param>
	/// <param name="at">The place.</param>
	public static int StartOf(string text, int at)
	{
		ArgumentNullException.ThrowIfNull(text);
		if (at <= 0 || at >= text.Length || text[at] < FirstJoining)
			return Math.Clamp(at, 0, text.Length);
		var from = at;
		while (from > 0 && text[from] >= FirstJoining)
			from--;
		while (After(text, from) is var next && next <= at)
			from = next;
		return from;
	}

	/// <summary>Where the character ends that a place is in; the place itself when one begins there.</summary>
	/// <param name="text">The text.</param>
	/// <param name="at">The place.</param>
	public static int EndOf(string text, int at) => StartOf(text, at) is var start && start < at ? After(text, start) : start;

	/// <summary>Where the character before a place begins.</summary>
	/// <param name="text">The text.</param>
	/// <param name="at">The place.</param>
	public static int Before(string text, int at) => StartOf(text, at - 1);
}
