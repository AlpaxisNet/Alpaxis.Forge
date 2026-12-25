using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Scripts;

namespace Alpaxis.Forge.Remote;

/// <summary>
///     Texts a server keeps that are not among its files but are opened and saved like them: its options, flags and folder configuration,
///     the flags and attributes of an NPC, the loaded levels and the NPCs of a level. They are named like files outside of any folder, where a server has none.
/// </summary>
public static partial class ServerTexts
{
	/// <summary>The options of the server.</summary>
	public const string Options = "Server Options";

	/// <summary>The flags all scripts of the server share.</summary>
	public const string Flags = "Server Flags";

	/// <summary>The folders the server looks for files in.</summary>
	public const string Folders = "Folder Config";

	/// <summary>The levels that are loaded on the server.</summary>
	public const string Levels = "Loaded Levels";

	private const string NpcFlags = " - Flags";
	private const string NpcAttributes = " - Attributes";
	private const string LevelNpcs = " - NPCs";

	/// <summary>The texts every server has.</summary>
	public static IReadOnlyList<string> Common { get; } = [Options, Flags, Folders];

	/// <summary>The name of the text with the flags of an NPC.</summary>
	/// <param name="name">The NPC's name.</param>
	/// <param name="id">Its id.</param>
	public static string FlagsOf(string name, int id) => Named(name, id) + NpcFlags;

	/// <summary>The name of the text with the attributes of an NPC.</summary>
	/// <param name="name">The NPC's name.</param>
	/// <param name="id">Its id.</param>
	public static string AttributesOf(string name, int id) => Named(name, id) + NpcAttributes;

	/// <summary>The name of the text that lists the NPCs of a level.</summary>
	/// <param name="level">The file name of the level.</param>
	public static string NpcsOf(string level) => level[(level.LastIndexOf('/') + 1)..] + LevelNpcs;

	/// <summary>Whether a path of a server names one of these texts.</summary>
	/// <param name="file">The path without the server.</param>
	public static bool Is(string file) => Common.Contains(file) || NpcOf(file) is not null || IsFixed(file);

	/// <summary>Whether a text can only be read.</summary>
	/// <param name="file">Its name.</param>
	public static bool IsFixed(string file) => file == Levels || LevelOf(file) is not null || AttributesNpcOf(file) is not null;

	/// <summary>Whether each line is a flag, which scripts may change at any time.</summary>
	/// <param name="file">Its name.</param>
	public static bool HoldsFlags(string file) => file == Flags || NpcOf(file) is not null;

	/// <summary>Whether two texts are the same but for line ends and blank lines at the end.</summary>
	/// <param name="one">A text.</param>
	/// <param name="other">Another one.</param>
	public static bool Same(string one, string other) => string.Equals(Plain(one), Plain(other), StringComparison.Ordinal);

	/// <summary>Puts the flags the user changed into those the server holds now; null when the server holds another value for one of them than both the user started from and wants.</summary>
	/// <param name="opened">What the user started from.</param>
	/// <param name="wanted">What the user made of it.</param>
	/// <param name="current">What the server holds.</param>
	/// <param name="force">Whether the user's value is taken where both changed one.</param>
	public static string? Merge(string opened, string wanted, string current, bool force)
	{
		var (before, mine, theirs) = (Read(opened), Read(wanted), Read(current));
		var changed = before.Keys.Union(mine.Keys).Where(name => before.GetValueOrDefault(name) != mine.GetValueOrDefault(name)).ToHashSet(StringComparer.Ordinal);
		if (!force && changed.Any(name => theirs.GetValueOrDefault(name) != before.GetValueOrDefault(name) && theirs.GetValueOrDefault(name) != mine.GetValueOrDefault(name)))
			return null;
		var kept = theirs.Where(flag => !changed.Contains(flag.Key) || mine.ContainsKey(flag.Key)).Select(flag => changed.Contains(flag.Key) ? mine[flag.Key] : flag.Value);
		return string.Join('\n', kept.Concat(mine.Where(flag => changed.Contains(flag.Key) && !theirs.ContainsKey(flag.Key)).Select(flag => flag.Value)));
	}

	/// <summary>Finds the parts of a text, named as in scripts: "comment", "keyword" for what stands before a value or a path, "delimiter" for signs between them, and "number" for wildcards.</summary>
	/// <param name="file">The name of the text.</param>
	/// <param name="text">The text.</param>
	/// <returns>The parts, in order.</returns>
	public static List<SyntaxToken> Tokens(string file, string text)
	{
		var tokens = new List<SyntaxToken>();
		if (!Is(file))
			return tokens;
		var start = 0;
		foreach (var line in text.Split('\n'))
		{
			var end = line.IndexOf(file == Folders ? ' ' : '=', StringComparison.Ordinal);
			if (line.TrimStart().StartsWith('#') || line.TrimStart().StartsWith("//", StringComparison.Ordinal))
				tokens.Add(new SyntaxToken(start, start + line.Length, "comment"));
			else if (end > 0)
			{
				tokens.Add(new SyntaxToken(start, start + end, "keyword"));
				if (file != Folders)
					tokens.Add(new SyntaxToken(start + end, start + end + 1, "delimiter"));
				for (var index = end + 1; index < line.Length; index++)
					if ((file == Folders ? line[index] switch { '*' or '?' => "number", '/' or '\\' => "delimiter", _ => "" } : line[index] == ',' ? "delimiter" : "") is { Length: > 0 } scope)
						tokens.Add(new SyntaxToken(start + index, start + index + 1, scope));
			}
			start += line.Length + 1;
		}
		return tokens;
	}

	/// <summary>The id of the NPC whose flags a text holds; null for other texts.</summary>
	/// <param name="file">The name of the text.</param>
	internal static int? NpcOf(string file) => IdOf(file, NpcFlags);

	/// <summary>The id of the NPC whose attributes a text lists; null for other texts.</summary>
	/// <param name="file">The name of the text.</param>
	internal static int? AttributesNpcOf(string file) => IdOf(file, NpcAttributes);

	/// <summary>The level whose NPCs a text lists; null for other texts.</summary>
	/// <param name="file">The name of the text.</param>
	internal static string? LevelOf(string file) => file.EndsWith(LevelNpcs, StringComparison.Ordinal) && file.Length > LevelNpcs.Length && !file.Contains('/', StringComparison.Ordinal) ? file[..^LevelNpcs.Length] : null;

	private static string Named(string name, int id) => string.Create(CultureInfo.InvariantCulture, $"{name.Replace('/', '-').Replace('\\', '-')} ({id})").TrimStart();

	private static int? IdOf(string file, string ending) => file.EndsWith(ending, StringComparison.Ordinal) && NpcName().Match(file[..^ending.Length]) is { Success: true } match && int.TryParse(match.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

	private static string Plain(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();

	/// <summary>Reads the lines by the name of their flag; of several with one name the last one counts.</summary>
	private static OrderedDictionary<string, string> Read(string text)
	{
		var flags = new OrderedDictionary<string, string>(StringComparer.Ordinal);
		foreach (var line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Where(line => line.Trim() != ""))
			flags[(line.IndexOf('=', StringComparison.Ordinal) is >= 0 and var at ? line[..at] : line).Trim()] = line;
		return flags;
	}

	[GeneratedRegex(@"^[^/]*\((\d+)\)$", RegexOptions.CultureInvariant)]
	private static partial Regex NpcName();
}
