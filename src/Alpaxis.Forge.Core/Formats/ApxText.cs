using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Alpaxis.Forge.Levels;
using Alpaxis.Forge.Text;

namespace Alpaxis.Forge.Formats;

/// <summary>The grammar the Alpaxis level, animation and map files share; FORMATS.md describes it.</summary>
public static class ApxText
{
	/// <summary>The version of the files that hold nothing newer.</summary>
	public const int First = 1;

	/// <summary>The version of levels with turned tiles, several tilesets or another size, and of maps with floors.</summary>
	public const int Second = 2;

	/// <summary>The first word of a level file.</summary>
	public const string LevelHeader = "APXLEVEL";

	/// <summary>The first word of an animation file.</summary>
	public const string AnimationHeader = "APXANI";

	/// <summary>The first word of a tileset file.</summary>
	public const string TilesetHeader = "APXTILES";

	/// <summary>The first word of a map file.</summary>
	public const string MapHeader = "APXMAP";

	/// <summary>The first word of an update package.</summary>
	public const string PackageHeader = "APXPACKAGE";

	/// <summary>Tells whether a file begins with a header.</summary>
	/// <param name="data">The bytes of the file.</param>
	/// <param name="header">The first word of the kind of file.</param>
	/// <returns>True when it does.</returns>
	public static bool Is(ReadOnlySpan<byte> data, string header)
	{
		if (data.StartsWith((ReadOnlySpan<byte>)[0xef, 0xbb, 0xbf]))
			data = data[3..];
		if (data.Length <= header.Length || data[header.Length] != ' ')
			return false;
		for (var index = 0; index < header.Length; index++)
			if (data[index] != header[index])
				return false;
		return true;
	}

	/// <summary>Reads the elements of a file.</summary>
	/// <param name="data">The bytes of the file.</param>
	/// <param name="header">The first word of the kind of file.</param>
	/// <returns>The elements, in order.</returns>
	public static List<ApxElement> Read(ReadOnlySpan<byte> data, string header)
	{
		if (!Is(data, header))
			throw new LevelFormatException("the file does not begin with " + header);
		var lines = ByteText.Decode(data).TrimStart('\ufeff').Split('\n');
		if (!int.TryParse(lines[0][(header.Length + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version < 1)
			throw new LevelFormatException(header + " has no version");
		if (version > (header is AnimationHeader or TilesetHeader or PackageHeader ? First : Second))
			throw new LevelFormatException(string.Create(CultureInfo.InvariantCulture, $"{header} {version} was made by a newer version of the program"));
		var elements = new List<ApxElement>();
		for (var index = 1; index < lines.Length; index++)
		{
			var line = lines[index].TrimEnd('\r');
			if (string.IsNullOrWhiteSpace(line))
				continue;
			var element = ReadElement(line, index + 1, out var opens);
			elements.Add(element);
			if (!opens)
				continue;
			element.Block = [];
			for (index++; ; index++)
			{
				if (index >= lines.Length)
					throw new LevelFormatException($"the block of {element.Name} has no end");
				line = lines[index].TrimEnd('\r');
				if (line == "end")
					break;
				element.Block.Add(line.StartsWith('\t') ? line[1..] : line);
			}
		}
		return elements;
	}

	/// <summary>Reads a line of a block as an element without a block.</summary>
	/// <param name="line">The line.</param>
	/// <returns>The element; null for an empty line.</returns>
	public static ApxElement? Line(string line) => string.IsNullOrWhiteSpace(line) ? null : ReadElement(line, 0, out _);

	/// <summary>Reads the words of a line of a block.</summary>
	/// <param name="line">The line.</param>
	/// <returns>The words, without the quotes around them.</returns>
	public static List<string> Words(string line) => Line(line) is { } element ? [element.Name, .. element.Values] : [];

	/// <summary>Begins the text of a file.</summary>
	/// <param name="header">The first word of the kind of file.</param>
	/// <param name="version">The lowest version that has everything the file holds.</param>
	/// <returns>The text with its first line.</returns>
	public static StringBuilder Begin(string header, int version = First) => new StringBuilder(header).Append(CultureInfo.InvariantCulture, $" {version}\n");

	/// <summary>Adds a plain value to a line.</summary>
	/// <param name="text">The text.</param>
	/// <param name="value">The value.</param>
	/// <returns>The text.</returns>
	public static StringBuilder Value(this StringBuilder text, string value)
	{
		text.Append(' ');
		return Quote(text, value);
	}

	/// <summary>Adds a named value to a line, unless it is the one readers assume.</summary>
	/// <param name="text">The text.</param>
	/// <param name="key">The name.</param>
	/// <param name="value">The value.</param>
	/// <param name="assumed">What readers take when it is missing; null writes the value always.</param>
	/// <returns>The text.</returns>
	public static StringBuilder Named(this StringBuilder text, string key, string value, string? assumed = null)
	{
		if (value == assumed)
			return text;
		text.Append(' ').Append(key).Append('=');
		return Quote(text, value);
	}

	/// <summary>Adds a named whole number to a line, unless it is the one readers assume.</summary>
	/// <param name="text">The text.</param>
	/// <param name="key">The name.</param>
	/// <param name="value">The number.</param>
	/// <param name="assumed">What readers take when it is missing; null writes the number always.</param>
	/// <returns>The text.</returns>
	public static StringBuilder Named(this StringBuilder text, string key, int value, int? assumed = null) => value == assumed ? text : text.Append(CultureInfo.InvariantCulture, $" {key}={value}");

	/// <summary>Adds a named number to a line, unless it is the one readers assume.</summary>
	/// <param name="text">The text.</param>
	/// <param name="key">The name.</param>
	/// <param name="value">The number.</param>
	/// <param name="assumed">What readers take when it is missing; null writes the number always.</param>
	/// <returns>The text.</returns>
	public static StringBuilder Named(this StringBuilder text, string key, double value, double? assumed = null) => value == assumed ? text : text.Append(' ').Append(key).Append('=').Append(GoNumber.FormatPlain(value));

	/// <summary>Ends a line with a block.</summary>
	/// <param name="text">The text.</param>
	/// <param name="lines">The lines of the block.</param>
	/// <returns>The text.</returns>
	public static StringBuilder Block(this StringBuilder text, IEnumerable<string> lines)
	{
		text.Append(":\n");
		foreach (var line in lines)
			(line == "" ? text : text.Append('\t').Append(line)).Append('\n');
		return text.Append("end\n");
	}

	/// <summary>Adds an element as it was read.</summary>
	/// <param name="text">The text.</param>
	/// <param name="element">The element.</param>
	/// <returns>The text.</returns>
	public static StringBuilder Element(this StringBuilder text, ApxElement element)
	{
		text.Append(element.Name);
		foreach (var value in element.Values)
			text.Value(value);
		foreach (var (key, value) in element.Named)
			text.Named(key, value);
		return element.Block is { } block ? text.Block(block) : text.Append('\n');
	}

	/// <summary>Splits a text into the lines of a block; a line end at its end begins no further line.</summary>
	/// <param name="text">The text.</param>
	/// <returns>The lines; none for an empty text.</returns>
	public static string[] Lines(string text)
	{
		text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
		return text == "" ? [] : (text.EndsWith('\n') ? text[..^1] : text).Split('\n');
	}

	private static StringBuilder Quote(StringBuilder text, string value)
	{
		var plain = value != "";
		foreach (var character in value)
			plain &= char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.' or ',' or '/' or '+' or '*' or '#' or '$' or '@';
		return plain ? text.Append(value) : text.Append('"').Append(value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "", StringComparison.Ordinal)).Append('"');
	}

	private static ApxElement ReadElement(string line, int number, out bool opens)
	{
		ApxElement? element = null;
		opens = false;
		var at = 0;
		while (true)
		{
			while (at < line.Length && line[at] is ' ' or '\t')
				at++;
			if (at >= line.Length)
				break;
			if (line[at] == ':' && line.AsSpan(at + 1).IsWhiteSpace())
			{
				opens = true;
				break;
			}
			var quoted = line[at] == '"';
			var word = ReadWord(line, ref at, number);
			if (element is null)
				element = new ApxElement(word);
			else if (!quoted && at < line.Length && line[at] == '=')
			{
				at++;
				element.Named.Add((word, ReadWord(line, ref at, number)));
			}
			else
				element.Values.Add(word);
		}
		return element ?? throw new LevelFormatException(string.Create(CultureInfo.InvariantCulture, $"line {number} has no word"));
	}

	private static string ReadWord(string line, ref int at, int number)
	{
		var word = new StringBuilder();
		if (at >= line.Length || line[at] != '"')
		{
			while (at < line.Length && line[at] is not (' ' or '\t' or '=' or ':' or '"'))
				word.Append(line[at++]);
			if (word.Length == 0 && at < line.Length && line[at] is not (' ' or '\t'))
				throw new LevelFormatException(string.Create(CultureInfo.InvariantCulture, $"line {number} has an unexpected {line[at]}"));
			return word.ToString();
		}
		for (at++; at < line.Length && line[at] != '"'; at++)
			word.Append(line[at] != '\\' || at + 1 >= line.Length ? line[at] : line[++at] == 'n' ? '\n' : line[at]);
		if (at >= line.Length)
			throw new LevelFormatException(string.Create(CultureInfo.InvariantCulture, $"line {number} has a text without its closing quote"));
		at++;
		return word.ToString();
	}
}
