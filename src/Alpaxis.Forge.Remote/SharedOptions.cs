using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Alpaxis.Forge.Remote;

/// <summary>The options this user shares with Remote Control, each with what holds where it was never set.</summary>
public sealed class SharedOptions
{
	private static readonly Dictionary<string, string> Defaults = new(StringComparer.Ordinal)
	{
		["nickname"] = "",
		["afkenabled"] = "false",
		["afktimeout"] = "15",
		["attachaway"] = "true",
		["globalhotkey"] = "",
		["nomassmessages"] = "false",
		["nomassifclienton"] = "false",
		["globalpms"] = "true",
		["buddytracking"] = "true",
		["showbuddies"] = "false",
		["nohtmlinpms"] = "false",
		["usenewbantype"] = "true",
		["nohtmlimages"] = "false",
		["newpmalerts"] = "true",
		["notificationsounds"] = "true",
		["autoreconnectnc"] = "true",
		["separatenc"] = "false",
		["separatefindresults"] = "true",
		["syncenabled"] = "false",
		["extensionsenabled"] = "false",
		["rctimestamps"] = "true",
		["logrcchat"] = "false",
		["chatlogfile"] = "logs/log.txt",
		["dontsavepassword"] = "false",
		["checkforupdates"] = "true",
		["closetotray"] = "true",
		["closetotrayalone"] = "false",
		["chatfontfamily"] = "Sans",
		["chatfontsize"] = "9",
		["filebrowserhoverpreview"] = "true",
		["downloadfolder"] = "downloads",
		["syntaxhighlighting"] = "true",
		["autoindenting"] = "true",
		["smarthomeend"] = "true",
		["showbrackets"] = "true",
		["highlightchanges"] = "true",
		["showlinenumbers"] = "true",
		["scriptdiagnostics"] = "true",
		["lsp"] = "true",
		["lspcontext"] = "true",
		["lspfinders"] = "true",
		["lsphover"] = "true",
		["lspsignature"] = "true",
		["lspclasses"] = "true",
		["lsplivetext"] = "true",
		["lspreferences"] = "true",
		["lspparamhints"] = "true",
		["scriptfolding"] = "false",
		["minimap"] = "false",
		["scriptkeybinds"] = "false",
		["scriptkeymap"] = "vscode",
		["scriptkeyprofiles"] = "",
		["lspdefinition"] = "true",
		["lspusages"] = "true",
		["lspusageranking"] = "true",
		["lspdetails"] = "true",
		["scriptusetabs"] = "false",
		["scripttabwidth"] = "2",
		["scriptfontfamily"] = "Monospace",
		["scriptfontsize"] = "10",
		["autocompletesource"] = "",
		["externaleditorscope"] = "off",
		["externaleditorcommand"] = "",
		["externaleditorworkspace"] = "ExternalEditor",
		["formatindentwidth"] = "2",
		["formatusetabs"] = "false",
		["formattrimtrailing"] = "true",
		["removelinecomments"] = "false",
		["removeblockcomments"] = "false",
		["preserveclientside"] = "true",
	};

	private readonly Dictionary<string, string> _values;

	/// <summary>Makes the options of a user who never set one.</summary>
	public SharedOptions() : this(Defaults) { }

	private SharedOptions(IDictionary<string, string> values) => _values = new Dictionary<string, string>(values, StringComparer.Ordinal);

	/// <summary>Reads the options.</summary>
	/// <param name="find">Gives the text of an option, null when it is not set.</param>
	public static SharedOptions Read(Func<string, string?> find) => new(Defaults.ToDictionary(option => option.Key, option => find(option.Key) is { } set && (set != "" || option.Value is "" or "Monospace") ? set : option.Value));

	/// <summary>The text of an option.</summary>
	/// <param name="name">Its name in the option file.</param>
	public string this[string name]
	{
		get => _values[name];
		set => _values[name] = _values.ContainsKey(name) ? value : throw new ArgumentException(name + " is not an option.", nameof(name));
	}

	/// <summary>Whether an option is switched on.</summary>
	/// <param name="name">Its name.</param>
	public bool On(string name) => this[name] == "true";

	/// <summary>Switches an option.</summary>
	/// <param name="name">Its name.</param>
	/// <param name="on">Whether it is on.</param>
	public void Set(string name, bool on) => this[name] = on ? "true" : "false";

	/// <summary>The value of an option that is a whole number; its default when the text is none.</summary>
	/// <param name="name">Its name.</param>
	/// <param name="low">The lowest value that is used.</param>
	/// <param name="high">The highest value that is used.</param>
	public int Number(string name, int low, int high) => Math.Clamp(int.TryParse(this[name], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : int.Parse(Defaults[name], CultureInfo.InvariantCulture), low, high);

	/// <summary>Makes a copy that is changed on its own.</summary>
	public SharedOptions Copy() => new(_values);

	/// <summary>The names of the options that differ from others.</summary>
	/// <param name="others">What they are compared with.</param>
	public IReadOnlyList<string> Differences(SharedOptions others) => [.. _values.Where(option => others._values[option.Key] != option.Value).Select(option => option.Key)];
}
