using System.Text;

namespace Alpaxis.Forge.Remote.Tools;

/// <summary>Bounded line ranges and searches of an editor buffer, and the guarded replace.</summary>
internal static class McpEditorText
{
	/// <summary>The most lines a line range or a search returns (and the most matches a search counts).</summary>
	public const int MaximumLines = 200;

	/// <summary>The most bytes (UTF-8) of a line range or search result, and of the expected and replacement texts of a guarded replace.</summary>
	public const int MaximumOutput = 65536;

	/// <summary>
	/// Lines <paramref name="startLine"/> to <paramref name="endLine"/> (1-based, at most <see cref="MaximumLines"/> and
	/// <see cref="MaximumOutput"/> bytes) as <c>N: line\n</c>.
	/// </summary>
	/// <param name="text">The buffer.</param>
	/// <param name="startLine">The first line (at least 1).</param>
	/// <param name="endLine">The last line.</param>
	/// <returns>The numbered lines, or empty when the start is past the end.</returns>
	public static string EditorLineRange(string text, int startLine, int endLine)
	{
		ArgumentNullException.ThrowIfNull(text);
		string[] source = Lines(text);
		startLine = Math.Max(1, startLine);
		endLine = Math.Max(startLine, endLine);
		endLine = (int)Math.Min(endLine, (long)startLine + MaximumLines - 1);
		if (startLine > source.Length) return string.Empty;
		endLine = Math.Min(endLine, source.Length);
		var result = new BoundedText();
		for (int line = startLine; line <= endLine; line++) result.AppendLine(line, source[line - 1]);
		return result.ToString();
	}

	/// <summary>
	/// The lines containing <paramref name="query"/> with <paramref name="contextLines"/> lines around them (0 to 20), numbered as
	/// <c>N: line\n</c>, separate groups divided by <c>--\n</c>; at most <see cref="MaximumLines"/> matches and lines and
	/// <see cref="MaximumOutput"/> bytes. Without <paramref name="caseSensitive"/> case is ignored (ordinal).
	/// </summary>
	/// <param name="text">The buffer.</param>
	/// <param name="query">The text to find; empty finds nothing.</param>
	/// <param name="caseSensitive">Whether case matters.</param>
	/// <param name="contextLines">Lines before and after each match.</param>
	/// <returns>The numbered lines, or empty.</returns>
	public static string EditorSearch(string text, string query, bool caseSensitive, int contextLines)
	{
		ArgumentNullException.ThrowIfNull(text);
		ArgumentNullException.ThrowIfNull(query);
		if (query.Length == 0) return string.Empty;
		string[] source = Lines(text);
		StringComparison comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
		contextLines = Math.Clamp(contextLines, 0, 20);
		var included = new bool[source.Length];
		int matches = 0;
		for (int index = 0; index < source.Length && matches < MaximumLines; index++)
		{
			if (source[index].IndexOf(query, comparison) < 0) continue;
			matches++;
			int first = Math.Max(0, index - contextLines);
			int last = Math.Min(source.Length - 1, index + contextLines);
			for (int line = first; line <= last; line++) included[line] = true;
		}
		var result = new BoundedText();
		int emitted = 0;
		int previous = -2;
		for (int index = 0; index < included.Length && emitted < MaximumLines && !result.Full; index++)
		{
			if (!included[index]) continue;
			if (previous >= 0 && index != previous + 1) result.AppendRaw("--\n");
			result.AppendLine(index + 1, source[index]);
			previous = index;
			emitted++;
		}
		return result.ToString();
	}

	/// <summary>
	/// Replaces the one occurrence of <paramref name="expected"/> in <paramref name="text"/>: the expected text
	/// must be non-empty, both texts at most <see cref="MaximumOutput"/> bytes, and the expected text must occur exactly once.
	/// </summary>
	/// <param name="text">The buffer.</param>
	/// <param name="expected">The text to replace.</param>
	/// <param name="replacement">The new text.</param>
	/// <param name="result">The new buffer.</param>
	/// <param name="error">Why not.</param>
	/// <returns><c>true</c> when replaced.</returns>
	public static bool TryGuardedReplace(string text, string expected, string replacement, out string result, out string error)
	{
		ArgumentNullException.ThrowIfNull(text);
		ArgumentNullException.ThrowIfNull(expected);
		ArgumentNullException.ThrowIfNull(replacement);
		result = string.Empty;
		error = string.Empty;
		if (expected.Length == 0) { error = "Expected text must not be empty"; return false; }
		if (Encoding.UTF8.GetByteCount(expected) > MaximumOutput || Encoding.UTF8.GetByteCount(replacement) > MaximumOutput) { error = "Partial edit is limited to 65536 bytes"; return false; }
		int found = text.IndexOf(expected, StringComparison.Ordinal);
		if (found < 0) { error = "Expected text was not found in the current buffer"; return false; }
		if (text.IndexOf(expected, found + expected.Length, StringComparison.Ordinal) >= 0) { error = "Expected text is not unique in the current buffer"; return false; }
		result = string.Concat(text.AsSpan(0, found), replacement, text.AsSpan(found + expected.Length));
		return true;
	}

	/// <summary>The script type an editor name starts with: <c>Weapon</c>, <c>Class</c>, <c>NPC</c> or empty.</summary>
	/// <param name="editorName">The editor name, such as <c>Weapon: bow</c>.</param>
	public static string ScriptTypeOf(string editorName) => new[] { "Weapon", "Class", "NPC" }.FirstOrDefault(type => editorName.StartsWith(type + ": ", StringComparison.Ordinal)) ?? string.Empty;

	private static string[] Lines(string text)
	{
		string[] lines = text.Split('\n');
		for (int index = 0; index < lines.Length; index++)
		{
			if (lines[index].EndsWith('\r')) lines[index] = lines[index][..^1];
		}
		return lines;
	}

	/// <summary>Text with a bound in UTF-8 bytes, cut at a character boundary.</summary>
	private sealed class BoundedText
	{
		private readonly StringBuilder _text = new();
		private int _bytes;

		public bool Full => _bytes >= MaximumOutput;

		public void AppendLine(int number, string line) => AppendRaw(number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ": " + line + "\n");

		public void AppendRaw(string value)
		{
			if (Full) return;
			int room = MaximumOutput - _bytes;
			int count = Encoding.UTF8.GetByteCount(value);
			if (count <= room)
			{
				_text.Append(value);
				_bytes += count;
				return;
			}
			int used = 0;
			int index = 0;
			while (index < value.Length)
			{
				int width = char.IsHighSurrogate(value[index]) && index + 1 < value.Length ? 2 : 1;
				int size = Encoding.UTF8.GetByteCount(value.AsSpan(index, width));
				if (used + size > room) break;
				used += size;
				index += width;
			}
			_text.Append(value, 0, index);
			_bytes = MaximumOutput;
		}

		public override string ToString() => _text.ToString();
	}
}
