using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Alpaxis.Forge.Remote;

/// <summary>A kind of ban a server offers, with how long it lasts.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Seconds">How long it lasts; 0 when that is not known.</param>
internal sealed record BanType(string Name, long Seconds)
{
	/// <summary>Whether a ban has this type although the server does not offer it.</summary>
	public bool Unlisted { get; init; }

	/// <summary>The name with the length.</summary>
	public string Label => Unlisted ? (Name == "" ? "(no type)" : Name + " (not in the server's list)") : Name + " (" + BanRules.Duration(Seconds) + ")";
}

/// <summary>A ban that is in force.</summary>
/// <param name="Target">The account, or "pc:" with the number of a computer.</param>
/// <param name="World">"all" for every server.</param>
/// <param name="Type">The name of its type.</param>
/// <param name="Release">The seconds that are left or the time it ends, as the server sent it.</param>
/// <param name="Reason">Why.</param>
internal sealed record BanRecord(string Target, string World, string Type, string Release, string Reason)
{
	/// <summary>Where it holds: 0 this server, 1 all servers, 2 and 3 the same for a computer.</summary>
	public int Scope => (Target.StartsWith("pc:", StringComparison.Ordinal) ? 2 : 0) + (World == "all" ? 1 : 0);
}

/// <summary>Reads what servers send about bans and works out how long they last.</summary>
internal static partial class BanRules
{
	/// <summary>What is sent for a ban without an end.</summary>
	public const string NoEnd = "0";

	private const long Unlimited = 100_000_000;
	private const long FirstUnixTime = 1_000_000_000;

	/// <summary>A length in words.</summary>
	/// <param name="seconds">The length.</param>
	public static string Duration(long seconds)
	{
		static string Many(long count, string unit) => count.ToString(CultureInfo.InvariantCulture) + " " + unit + (count == 1 ? "" : "s");
		return seconds <= 0 ? "-" : seconds >= Unlimited ? "unlimited" : seconds >= 86400 ? Many(seconds / 86400, "day") : seconds >= 3600 ? Many(seconds / 3600, "hour") : Many(seconds / 60, "min");
	}

	/// <summary>Reads the types a server offers: a line each, with the seconds as the last value.</summary>
	/// <param name="content">What the server sent.</param>
	public static IReadOnlyList<BanType> Types(string content)
	{
		var types = new List<BanType>();
		foreach (var line in content.ReplaceLineEndings("\n").Split('\n').Where(line => line != ""))
		{
			var fields = Fields(line);
			var name = Trimmed(fields.Count == 1 ? fields[0] : string.Join(',', fields.Take(fields.Count - 1)));
			if (name != "")
				types.Add(new BanType(name, fields.Count > 1 && LeadingNumber().Match(fields[^1]) is { Success: true } number && long.TryParse(number.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) ? seconds : 0));
		}
		return types;
	}

	/// <summary>Reads the bans of an account.</summary>
	/// <param name="details">What the server sent.</param>
	public static IReadOnlyList<BanRecord> Bans(string details)
	{
		var bans = new List<BanRecord>();
		foreach (var line in details.ReplaceLineEndings("\n").Split('\n'))
		{
			var values = new Dictionary<string, string>(StringComparer.Ordinal);
			foreach (var part in Fields(line))
				if (part.IndexOf('=', StringComparison.Ordinal) is > 0 and var equals)
					values[part[..equals]] = part[(equals + 1)..];
			if (values.TryGetValue("account", out var target) && values.TryGetValue("world", out var world))
				bans.Add(new BanRecord(target, world, Trimmed(values.GetValueOrDefault("bantype") ?? ""), values.GetValueOrDefault("releasetime") ?? "", values.GetValueOrDefault("reason") ?? ""));
		}
		return bans;
	}

	/// <summary>Whether an answer has the older form, which only tells whether the account is banned.</summary>
	/// <param name="details">What the server sent.</param>
	public static bool IsLegacy(string details) => details.TrimStart().StartsWith("banned=", StringComparison.Ordinal) && !details.Contains("account=", StringComparison.Ordinal);

	/// <summary>Whether an answer of the older form says that the account is banned.</summary>
	/// <param name="details">What the server sent.</param>
	public static bool LegacyBanned(string details) => details.ReplaceLineEndings("\n").Split('\n').LastOrDefault(line => line.StartsWith("banned=", StringComparison.Ordinal)) is "banned=1" or "banned=true";

	/// <summary>Whether a text is the number of a computer.</summary>
	/// <param name="computer">The text.</param>
	public static bool IsComputer(string computer) => computer.All(char.IsAsciiDigit) && computer.TrimStart('0') != "";

	/// <summary>How long a ban still lasts, in words.</summary>
	/// <param name="release">The seconds or the time the server sent; empty when it sent none.</param>
	/// <param name="typeSeconds">The length of its type.</param>
	/// <param name="now">The time now.</param>
	public static string TimeLeft(string release, long typeSeconds, DateTimeOffset now)
	{
		if (!long.TryParse(release, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value <= 0)
			return Duration(typeSeconds);
		var left = value < FirstUnixTime ? value : value - now.ToUnixTimeSeconds();
		return Duration(left > 0 ? left : typeSeconds);
	}

	/// <summary>What is left of the seconds a server sent a while ago, and whether the ban has ended since.</summary>
	/// <param name="received">What the server sent.</param>
	/// <param name="elapsed">The seconds since then.</param>
	public static (string Release, bool Ended) Remaining(string received, long elapsed)
	{
		var text = received.Trim();
		if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value is <= 0 or >= Unlimited)
			return (text, false);
		var left = value - Math.Max(0, elapsed);
		return left > 0 ? (left.ToString(CultureInfo.InvariantCulture), false) : ("", true);
	}

	/// <summary>The seconds to send with a ban, empty when they are not known, and whether the ban it replaces has ended.</summary>
	/// <param name="received">What the server sent; empty for a new ban.</param>
	/// <param name="again">Whether the time starts again.</param>
	/// <param name="typeSeconds">The length of its type.</param>
	/// <param name="elapsed">The seconds since the server sent it.</param>
	public static (string Release, bool Ended) ToSend(string received, bool again, long typeSeconds, long elapsed)
	{
		var ended = false;
		if (!again && received.Trim() != "")
		{
			(var left, ended) = Remaining(received, elapsed);
			if (!ended)
				return (left, false);
		}
		return (typeSeconds > 0 ? typeSeconds.ToString(CultureInfo.InvariantCulture) : "", ended);
	}

	/// <summary>Sets the entries of a ban history or of a list of staff activity apart.</summary>
	/// <param name="content">What the server sent.</param>
	public static string HistoryText(string content)
	{
		var text = new StringBuilder();
		foreach (var line in content.ReplaceLineEndings("\n").Split('\n').Where(line => line != ""))
			text.Append(text.Length > 0 && EntryHeader().IsMatch(line) ? "\n" : "").Append(line).Append('\n');
		return text.Length == 0 ? "(none)" : text.ToString();
	}

	/// <summary>Splits a line at its commas; quoted values may hold commas, and two quotes or backslashes in them stand for one.</summary>
	private static List<string> Fields(string line) =>
		[.. Value().Matches("," + line).Select(match => match.Groups["quoted"].Success ? Escaped().Replace(match.Groups["quoted"].Value, "$1") + match.Groups["rest"].Value : match.Groups["plain"].Value)];

	private static string Trimmed(string name) => name.Trim(' ', '\t', '\r', '"');

	[GeneratedRegex(""",(?:"(?<quoted>(?:[^"]|"")*)(?:"|$)(?<rest>[^,]*)|(?<plain>[^,]*))""")]
	private static partial Regex Value();

	[GeneratedRegex("""(["\\])\1""")]
	private static partial Regex Escaped();

	[GeneratedRegex(@"^\s*[+-]?\d+")]
	private static partial Regex LeadingNumber();

	[GeneratedRegex(@"^\d{4}-\d\d-\d\d \d\d:\d\d(:\d\d.*:$| UTC .)")]
	private static partial Regex EntryHeader();
}
