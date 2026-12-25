using System;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace Alpaxis.Forge.Remote;

/// <summary>The texts of private messages as they are shown and stored.</summary>
internal static partial class MessageText
{
	/// <summary>Takes out the lines that only say "Private message:" and the spaces at the ends of lines.</summary>
	/// <param name="text">The message.</param>
	public static string WithoutLabel(string text) => string.Join('\n', text.Split('\n').Select(line => line.TrimEnd('\r', ' ', '\t')).Where(line => !line.TrimStart(' ', '\t').Equals("private message:", StringComparison.OrdinalIgnoreCase)));

	/// <summary>Reads simple HTML as text: breaks become new lines, images their names and all other tags nothing. Nothing is ever loaded.</summary>
	/// <param name="message">The message.</param>
	/// <param name="asTyped">Whether tags are shown as they were typed.</param>
	/// <param name="noImages">Whether images are left out.</param>
	public static string Show(string message, bool asTyped, bool noImages)
	{
		var text = WithoutLabel(message);
		if (asTyped || text.IndexOfAny(['<', '&']) < 0)
			return text;
		text = ImageTag().Replace(text, match =>
		{
			var source = match.Groups["src"].Value;
			var name = source[(source.LastIndexOfAny(['/', '\\']) + 1)..];
			return noImages ? "" : name == "" ? "[image]" : "[image: " + name + "]";
		});
		return WebUtility.HtmlDecode(AnyTag().Replace(BreakTag().Replace(text, "\n"), ""));
	}

	[GeneratedRegex("<img\\b(?:[^>]*?\\bsrc\\s*=\\s*[\"']?(?<src>[^\"'\\s>]*))?[^>]*>", RegexOptions.IgnoreCase)]
	private static partial Regex ImageTag();

	[GeneratedRegex("<\\s*(?:br|/?p|/div)\\b[^>]*>", RegexOptions.IgnoreCase)]
	private static partial Regex BreakTag();

	[GeneratedRegex("</?[a-zA-Z][^<>]*>")]
	private static partial Regex AnyTag();
}
