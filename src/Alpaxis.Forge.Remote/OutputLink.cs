using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Alpaxis.Forge.Protocol.Session;

namespace Alpaxis.Forge.Remote;

/// <summary>What a link in the output leads to.</summary>
public enum OutputLinkKind
{
	/// <summary>A web page.</summary>
	Web,

	/// <summary>A file of the server.</summary>
	File,

	/// <summary>A script of the server.</summary>
	Script,

	/// <summary>Nothing: the word stands for a picture.</summary>
	Emote,
}

/// <summary>A part of a line of the output that can be clicked.</summary>
/// <param name="At">Where it starts in the line.</param>
/// <param name="Length">How long it is.</param>
/// <param name="Kind">What it leads to.</param>
/// <param name="Target">The address, the path on the server, the name of the script or the word of the picture.</param>
public sealed partial record OutputLink(int At, int Length, OutputLinkKind Kind, string Target)
{
	/// <summary>The kind of the script.</summary>
	public ScriptKind Script { get; private init; }

	/// <summary>The line of the script as the server counts it, from 1; 0 when only the script is known.</summary>
	public int Line { get; private init; }

	/// <summary>What the server says is written in that line; may be cut off or empty.</summary>
	public string Written { get; private init; } = "";

	/// <summary>Finds the links of a line.</summary>
	/// <param name="source">Where the line comes from.</param>
	/// <param name="text">The line.</param>
	/// <returns>The links in their order.</returns>
	public static IReadOnlyList<OutputLink> Find(OutputSource source, string text)
	{
		if (source == OutputSource.Found && FoundFile().Match(text) is { Success: true } file)
			return [new OutputLink(file.Groups[1].Index, file.Groups[1].Length, OutputLinkKind.File, file.Groups[1].Value)];
		if (source == OutputSource.Nc && NamedScript().Match(text) is { Success: true } script)
			return [new OutputLink(script.Groups[2].Index, script.Groups[2].Length, OutputLinkKind.Script, script.Groups[2].Value) { Script = KindOf(script.Groups[1].Value) }];
		var pages = WebAddress().Matches(text).Select(match => PageAt(match.Index, match.Value)).OfType<OutputLink>().ToList();
		if (source is OutputSource.Rc or OutputSource.Channel or OutputSource.Talk or OutputSource.Own)
			pages.AddRange(EmoteWord().Matches(text).Where(match => match.Index > 0 && !pages.Exists(page => match.Index < page.At + page.Length && page.At < match.Index + match.Length))
				.Select(match => new OutputLink(match.Index, match.Length, OutputLinkKind.Emote, match.Value)).ToList());
		return [.. pages.OrderBy(link => link.At)];
	}

	/// <summary>The link to the line of a script a message of the compiler is about; null when it names none.</summary>
	/// <param name="text">The message.</param>
	/// <param name="script">The link to the script.</param>
	public static OutputLink? InScript(string text, OutputLink script) =>
		NamedLine().Match(text) is { Success: true } match && int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var line) && line > 0
			? script with { At = match.Groups[1].Index, Length = match.Groups[1].Length, Line = line, Written = match.Groups[3].Value.Trim() } : null;

	/// <summary>Whether a line starts the messages of the compiler about a script.</summary>
	/// <param name="text">The line.</param>
	internal static bool StartsCompilerOutput(string text) => text.StartsWith("Script compiler output for ", StringComparison.Ordinal);

	/// <summary>Whether a line is a message of the compiler.</summary>
	/// <param name="text">The line.</param>
	internal static bool IsCompilerOutput(string text) => text.StartsWith("error: ", StringComparison.Ordinal) || text.StartsWith("warning: ", StringComparison.Ordinal);

	/// <summary>The line of the whole script the link means: the server counts the lines of the clients' part on their own.</summary>
	/// <param name="script">The script.</param>
	/// <returns>The line, from 1.</returns>
	public int LineIn(string script)
	{
		var lines = script.Split('\n');
		var written = Written.EndsWith("...", StringComparison.Ordinal) ? Written[..^3] : Written;
		bool Fits(int line) => line <= lines.Length && (written == Written ? lines[line - 1].Trim() == written : lines[line - 1].Trim().StartsWith(written, StringComparison.Ordinal));
		var marker = Array.FindIndex(lines, line => line.TrimStart().StartsWith("//#CLIENTSIDE", StringComparison.Ordinal));
		if (written != "" && marker >= 0 && !Fits(Line))
		{
			var first = Array.FindIndex(lines, marker + 1, line => line.TrimEnd('\r') != "");
			if (first >= 0 && Fits(first + Line))
				return first + Line;
		}
		return Math.Clamp(Line, 1, lines.Length);
	}

	/// <summary>Whether an address leads to a web page.</summary>
	/// <param name="address">The address.</param>
	public static bool IsPage(string address) => address.Length <= 8192 && !address.Any(char.IsControl) && Uri.TryCreate(address, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.Host != "";

	private static OutputLink? PageAt(int at, string address)
	{
		while (address != "" && (".,;:!?".Contains(address[^1], StringComparison.Ordinal) || (address[^1] == ')' && !address.Contains('(', StringComparison.Ordinal))))
			address = address[..^1];
		var target = address.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + address : address;
		return address.Equals("www", StringComparison.OrdinalIgnoreCase) || !IsPage(target) ? null : new OutputLink(at, address.Length, OutputLinkKind.Web, target);
	}

	[GeneratedRegex(@"(?<![\p{L}\p{N}_])(?:Kappa|PMNormal|:v)(?![\p{L}\p{N}_])", RegexOptions.CultureInvariant)]
	private static partial Regex EmoteWord();

	private static ScriptKind KindOf(string word) => word.ToUpperInvariant() switch
	{
		"WEAPON" => ScriptKind.Weapon,
		"NPC" => ScriptKind.Npc,
		_ => ScriptKind.Class,
	};

	[GeneratedRegex(@"(?<![\p{L}\p{N}_])(?:https?://|www\.)[^\s<>""']+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
	private static partial Regex WebAddress();

	[GeneratedRegex(@"^Server: File found \(.*?\): (.+) \[[^\]]*\]$", RegexOptions.CultureInvariant)]
	private static partial Regex FoundFile();

	[GeneratedRegex(@"^Script(?: compiler output for|: .* of) (Weapon|Class|Script|NPC) (.+?)(?=:?$|: the |; it | took [\d.]+ seconds)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
	private static partial Regex NamedScript();

	[GeneratedRegex(@"\b(line (\d{1,7}))\b(?:: (.*))?", RegexOptions.CultureInvariant)]
	private static partial Regex NamedLine();
}
