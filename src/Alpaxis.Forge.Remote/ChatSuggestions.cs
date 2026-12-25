using System;
using System.Collections.Generic;
using System.Linq;
using Alpaxis.Forge.Protocol.Session;

namespace Alpaxis.Forge.Remote;

/// <summary>What is proposed while a line of the chat is typed: a command or a player.</summary>
/// <param name="Insert">The command or the account.</param>
/// <param name="Takes">What the command needs, or the nickname of the player.</param>
/// <param name="About">What the command does, or the community name of the player.</param>
/// <param name="IsPlayer">Whether it is a player.</param>
public sealed record ChatSuggestion(string Insert, string Takes, string About, bool IsPlayer = false);

/// <summary>Finds the commands and players that fit the word before the caret in a line of the chat.</summary>
public static class ChatSuggestions
{
	/// <summary>The commands that mean the own account when none is given.</summary>
	private static readonly string[] OwnAccount = ["/open", "/openacc", "/openaccess", "/openban", "/opencomments", "/openprofile", "/openrights", "/reset"];

	private static readonly string[] TakesAccount = [.. OwnAccount, "/clientstats", "/computers", "/disconnect", "/playerinfo"];

	private static readonly ChatSuggestion[] Commands =
	[
		new("/clear", "", "Empties the output"),
		new("/clear all", "", "Empties the output and all channels"),
		new("/clearnpcs", "level", "Deletes the NPCs scripts put in a level"),
		new("/clientstats", "account", "Shows the frame rate and ping of a player"),
		new("/computers", "account", "Lists the computers of an account"),
		new("/disconnect", "account reason", "Disconnects a player"),
		new("/find", "pattern", "Searches the files of the server"),
		new("/findmissing", "", "Lists files the levels need and the server lacks"),
		new("/help", "", "Shows the help of the server"),
		new("/memstats", "", "Shows how much memory the server uses"),
		new("/nc connect", "", "Connects to the NPC server"),
		new("/nc disconnect", "", "Disconnects from the NPC server"),
		new("/open", "account", "Opens the attributes of a player"),
		new("/openacc", "account", "Opens an account"),
		new("/openaccess", "account", "Opens the bans of an account"),
		new("/openban", "account", "Opens the ban history of an account"),
		new("/opencomments", "account", "Opens the comments about an account"),
		new("/openprofile", "account", "Opens the profile of a player"),
		new("/openrights", "account", "Opens the rights of an account"),
		new("/optionshelp", "", "Lists the server options"),
		new("/playerinfo", "account", "Shows where a player is"),
		new("/rchelp", "", "Lists the commands of this program"),
		new("/reconnect", "", "Connects to the server again"),
		new("/refreshfilelist", "", "Reads the folders of the server again"),
		new("/reloadipbans", "", "Reads the banned addresses again"),
		new("/reloadserver", "", "Reads the server options again"),
		new("/reloadweapons", "", "Reads the weapons again"),
		new("/reloadwordfilter", "", "Reads the word filter again"),
		new("/reset", "account", "Resets the attributes of an account"),
		new("/savenpcs", "", "Saves the NPCs of the NPC server"),
		new("/scripthelp", "text", "Asks the server about script functions"),
		new("/scripthelp2", "text", "Searches the script functions this program knows"),
		new("/scriptscan", "npcs|weapons|classes|scripts|levels|all text", "Searches the scripts of the server"),
		new("/stats", "", "Shows the state of the server"),
		new("/updatelevel", "level", "Reads a level again for the players in it"),
		new("/updatelevelall", "", "Reads all levels again"),
		new("/version", "", "Shows the version of the server"),
	];

	/// <summary>What fits the word before the caret, the commands first.</summary>
	/// <param name="line">The line.</param>
	/// <param name="caret">Where the caret is.</param>
	/// <param name="players">Who is online.</param>
	/// <param name="account">The own account, which is left out.</param>
	public static IReadOnlyList<ChatSuggestion> For(string line, int caret, IEnumerable<RcPlayer> players, string account)
	{
		var (at, word) = WordAt(line, caret);
		if (line.StartsWith('/') && Commands.Any(command => command.Insert.StartsWith(line[..caret], StringComparison.OrdinalIgnoreCase)))
			return [.. Commands.Where(command => command.Insert.StartsWith(line[..caret], StringComparison.OrdinalIgnoreCase))];
		var mention = word.StartsWith('@');
		if (!mention && !(at > 0 && TakesAccount.Contains(line[..at].Trim(), StringComparer.OrdinalIgnoreCase)))
			return [];
		var wanted = mention ? word[1..] : word;
		return
		[
			.. players.Where(player => player.Account != "" && !player.IsChannel && !player.IsNpcServer && !player.Account.Equals(account, StringComparison.OrdinalIgnoreCase)).DistinctBy(player => player.Account, StringComparer.OrdinalIgnoreCase)
				.Where(player => new[] { player.Account, player.Nickname, player.Community }.Any(name => name.Contains(wanted, StringComparison.OrdinalIgnoreCase)))
				.OrderBy(player => player.Account, StringComparer.OrdinalIgnoreCase)
				.Select(player => new ChatSuggestion(player.Account, player.Nickname.Equals(player.Account, StringComparison.OrdinalIgnoreCase) ? "" : player.Nickname, player.Community.Equals(player.Account, StringComparison.OrdinalIgnoreCase) || player.Community.Equals(player.Nickname, StringComparison.OrdinalIgnoreCase) ? "" : player.Community, true)),
		];
	}

	/// <summary>Puts a suggestion in the place of what was typed.</summary>
	/// <param name="line">The line.</param>
	/// <param name="caret">Where the caret is.</param>
	/// <param name="chosen">The suggestion.</param>
	/// <returns>The new line and caret.</returns>
	public static (string Line, int Caret) Put(string line, int caret, ChatSuggestion chosen)
	{
		var (at, word) = WordAt(line, caret);
		var start = chosen.IsPlayer ? line[..at] + (word.StartsWith('@') ? "@" : "") : "";
		var end = chosen.IsPlayer || chosen.Takes != "" ? " " : "";
		return (start + chosen.Insert + end + line[caret..].TrimStart(), start.Length + chosen.Insert.Length + end.Length);
	}

	/// <summary>Adds the own account to a command that needs one and has none.</summary>
	/// <param name="line">The line.</param>
	/// <param name="account">The own account.</param>
	public static string WithAccount(string line, string account) => OwnAccount.Contains(line, StringComparer.OrdinalIgnoreCase) ? line + " " + account : line;

	private static (int At, string Word) WordAt(string line, int caret)
	{
		var at = caret;
		while (at > 0 && !char.IsWhiteSpace(line[at - 1]))
			at--;
		return (at, line[at..caret]);
	}
}
